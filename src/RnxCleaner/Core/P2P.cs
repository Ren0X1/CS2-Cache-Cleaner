using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RnxCleaner.Core;

/// <summary>
/// Salas P2P: una red local virtual entre los miembros (10.77.sala.usuario). Supabase guarda las salas (24 h) y reparte
/// las direcciones; el trafico va cifrado entre los PCs. De la contrasena salen dos claves en el propio PC: una demuestra
/// al servidor que se conoce y la otra cifra la red y nunca se envia.
/// </summary>
public static class P2P
{
    public const string Adapter = "RNX P2P";
    private const string Rule = "RNX P2P Block";

    public enum Phase { Off, Busy, On }
    public sealed record Member(string Name, string Ip, bool Me, bool Owner, bool Online, bool Linked = false, bool Direct = false, double? Ms = null);
    public sealed record Room(int Num, string Name, string Owner, bool Mine, long Left, int Online);

    public static Phase State { get; private set; }
    /// <summary>Clave de texto de lo que se esta haciendo, y su progreso (0 a 1) si lo hay.</summary>
    public static string Step { get; private set; } = "";
    public static double Progress { get; private set; }
    public static string RoomName { get; private set; } = "";
    public static string Ip { get; private set; } = "";
    public static bool IsOwner { get; private set; }
    public static DateTime Expires { get; private set; }
    public static List<Member> Members { get; private set; } = [];
    /// <summary>true: los demas pueden conectar con este PC desde fuera. null: aun no se sabe.</summary>
    public static bool? Reachable { get; private set; }
    public static bool ServerDown { get; private set; }

    public static event Action? Changed;
    /// <summary>La sala se ha terminado sola (caducada, cerrada o fallo del motor): clave del texto.</summary>
    public static event Action<string>? Ended;

    public sealed class Failure(string code) : Exception(code)
    {
        public string Code => Message;
    }

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly P2PEngine Engine = new();
    private static CancellationTokenSource? _cts;
    private static Task? _loop;
    private static Upnp? _router;
    private static int _port;
    private static string _auth = "", _secret = "", _network = "";
    private static DateTime _mapped;

    internal static (string Auth, string Secret) Derive(string room, string password)
    {
        var salt = SHA256.HashData(Encoding.UTF8.GetBytes("rnx-p2p-v1|" + room.Trim().ToLowerInvariant()));
        var k = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, 300_000, HashAlgorithmName.SHA256, 64);
        return (Convert.ToHexString(k, 0, 32).ToLowerInvariant(), Convert.ToHexString(k, 32, 32).ToLowerInvariant());
    }

    private static async Task<JsonElement> Call(string fn, object args, CancellationToken ct)
    {
        JsonElement j;
        try { j = await Cloud.CallAsync(fn, args, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Logger.Detail("P2P: " + ex.Message); throw new Failure("server"); }
        return j.GetProperty("ok").GetBoolean() ? j : throw new Failure(j.GetProperty("error").GetString() ?? "server");
    }

    public static async Task<List<Room>> RoomsAsync(CancellationToken ct)
    {
        await UserAccount.CompletePendingAsync();
        var j = await Call("p2p_rooms", new { p_token = UserAccount.Token() }, ct);
        return [.. j.GetProperty("rooms").EnumerateArray().Select(r => new Room(r.GetProperty("num").GetInt32(), r.GetProperty("name").GetString()!,
            r.GetProperty("owner").GetString()!, r.GetProperty("mine").GetBoolean(), r.GetProperty("left").GetInt64(), r.GetProperty("online").GetInt32()))];
    }

    private static void Set(Phase s, string step = "") { State = s; Step = step; Progress = 0; Changed?.Invoke(); }

    /// <summary>Crea la sala o entra en ella, y conecta. Lanza Failure con el codigo del motivo.</summary>
    public static async Task EnterAsync(string room, string password, bool create)
    {
        await Gate.WaitAsync();
        try
        {
            if (State != Phase.Off) return;
            var ct = (_cts = new CancellationTokenSource()).Token;
            bool joined = false;
            try
            {
                Set(Phase.Busy, "p2p.step.engine");
                try { await P2PEngine.PrepareAsync(new Progress<double>(v => { if (Step == "p2p.step.engine") { Progress = v; Changed?.Invoke(); } }), ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { Logger.Warn("P2P: " + ex.Message); throw new Failure("engine"); }

                Set(Phase.Busy, "p2p.step.room");
                await UserAccount.CompletePendingAsync();
                (_auth, _secret) = await Task.Run(() => Derive(room, password), ct);
                var j = await Call(create ? "p2p_create" : "p2p_join", new { p_token = UserAccount.Token(), p_name = room.Trim(), p_key = _auth }, ct);
                joined = true;
                Read(j);

                Set(Phase.Busy, "p2p.step.net");
                await ProtectAsync(ct);
                _port = P2PEngine.FreePort();
                await OpenPortAsync(ct);
                j = await SyncAsync(ct);
                Engine.Start(_network, _secret, Ip, UserAccount.Name ?? "rnx", _port, Peers(j));
                await Task.Delay(2500, ct);
                if (!Engine.Running) throw new Failure("engine");
                Logger.Info($"P2P: {RoomName} ({Ip})");
                Set(Phase.On);
                _loop = Task.Run(() => LoopAsync(ct), CancellationToken.None);
            }
            catch (Exception ex)
            {
                await CloseAsync(joined, create && joined);
                if (ct.IsCancellationRequested) return;
                if (ex is Failure) throw;
                Logger.Warn("P2P: " + ex.Message);
                throw new Failure("engine");
            }
        }
        finally { Gate.Release(); }
    }

    /// <summary>Sale de la sala (o cancela la entrada). close: ademas la borra, solo quien la creo.</summary>
    public static async Task LeaveAsync(bool close)
    {
        _cts?.Cancel();
        await Gate.WaitAsync();
        try
        {
            if (State == Phase.Off) return;
            Set(Phase.Busy, "p2p.step.leave");
            if (_loop is { } l) try { await l; } catch { }
            await CloseAsync(true, close);
        }
        finally { Gate.Release(); }
    }

    private static async Task CloseAsync(bool tellServer, bool closeRoom)
    {
        Engine.Stop();
        using var lim = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        if (_router is { } r) { try { await r.CloseAsync(_port, lim.Token); } catch { } }
        _router = null;
        _mapped = default;
        if (tellServer) try { await Call("p2p_leave", new { p_token = UserAccount.Token(), p_close = closeRoom }, lim.Token); } catch { }
        try { await UnprotectAsync(); } catch (Exception ex) { Logger.Detail("P2P: " + ex.Message); }
        _loop = null;
        _auth = _secret = _network = Ip = RoomName = "";
        Members = [];
        IsOwner = ServerDown = false;
        Reachable = null;
        Set(Phase.Off);
    }

    /// <summary>Al salir de RNX: cierre rapido. Si el aviso no llega, el servidor libera la plaza solo.</summary>
    public static void StopForExit()
    {
        if (State == Phase.Off) return;
        _cts?.Cancel();
        Engine.Stop();
        Task.Run(async () =>
        {
            using var lim = new CancellationTokenSource(4000);
            var t = new List<Task> { UnprotectAsync(), Call("p2p_leave", new { p_token = UserAccount.Token(), p_close = false }, lim.Token) };
            if (_router is { } r) t.Add(r.CloseAsync(_port, lim.Token));
            try { await Task.WhenAll(t); } catch { }
        }).Wait(5000);
    }

    /// <summary>Solo para las capturas internas: datos de ejemplo, sin conectar nada.</summary>
    internal static void Demo()
    {
        RoomName = "Viernes LAN"; Ip = "10.77.2.1"; IsOwner = true; Expires = DateTime.Now.AddHours(21.4); Reachable = true;
        Members = [new("Alex", "10.77.2.1", true, true, true), new("Marcos", "10.77.2.2", false, false, true, true, true, 23), new("Lucia", "10.77.2.3", false, false, true, true, false, 61),
                   new("Dani", "10.77.2.4", false, false, true), new("Pablo", "10.77.2.5", false, false, false)];
        Set(Phase.On);
    }

    // ------------------------------------------------------------------ Conexion
    private static void Read(JsonElement j)
    {
        _network = "rnx-" + j.GetProperty("room").GetString();
        RoomName = j.GetProperty("name").GetString()!;
        Ip = j.GetProperty("ip").GetString()!;
        IsOwner = j.GetProperty("owner").GetBoolean();
        Expires = DateTime.Now.AddSeconds(j.GetProperty("left").GetInt64());
        var old = Members.ToDictionary(m => m.Ip);
        Members = [.. j.GetProperty("members").EnumerateArray().Select(m =>
        {
            var ip = m.GetProperty("ip").GetString()!;
            old.TryGetValue(ip, out var o);
            return new Member(m.GetProperty("name").GetString()!, ip, m.GetProperty("me").GetBoolean(), m.GetProperty("owner").GetBoolean(),
                m.GetProperty("online").GetBoolean(), o?.Linked ?? false, o?.Direct ?? false, o?.Ms);
        })];
    }

    private static List<string> Peers(JsonElement j) => [.. j.GetProperty("peers").EnumerateArray().Select(p => p.GetString()!)];

    private static async Task OpenPortAsync(CancellationToken ct)
    {
        _mapped = default;
        try
        {
            _router ??= await Upnp.FindAsync(ct);
            if (_router is not null && await _router.OpenAsync(_port, ct)) _mapped = DateTime.UtcNow;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Logger.Detail("UPNP: " + ex.Message); }
    }

    private static async Task<JsonElement> SyncAsync(CancellationToken ct)
    {
        bool open = _mapped != default;
        var j = await Call("p2p_sync", new { p_token = UserAccount.Token(), p_public_port = open ? _port : (int?)null, p_lan_ip = Upnp.Lan()?.Local.ToString(), p_lan_port = _port }, ct);
        Read(j);
        // Accesible: puerto abierto y el router tiene la misma IP que ve Internet. Si no, hay otro router delante (CG-NAT)
        string? ext = null;
        if (open) try { ext = (await _router!.ExternalIpAsync(ct))?.ToString(); } catch (Exception) when (!ct.IsCancellationRequested) { }
        Reachable = ext is not null && ext == j.GetProperty("public_ip").GetString();
        return j;
    }

    private static async Task LoopAsync(CancellationToken ct)
    {
        var nextSync = DateTime.UtcNow.AddSeconds(5);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(3000, ct);
                if (!Engine.Running) { Finish("p2p.end.engine"); return; }
                if (DateTime.UtcNow >= nextSync)
                {
                    nextSync = DateTime.UtcNow.AddSeconds(20);
                    if (_mapped != default && DateTime.UtcNow - _mapped > TimeSpan.FromMinutes(25)) await OpenPortAsync(ct);
                    try
                    {
                        await Engine.SetPeersAsync(Peers(await SyncAsync(ct)), ct);
                        ServerDown = false;
                    }
                    catch (Failure f) when (f.Code == "not_member")
                    {
                        // Plaza perdida (p. ej. el PC estuvo suspendido) o sala terminada: se intenta volver a entrar
                        var ip = Ip;
                        try { Read(await Call("p2p_join", new { p_token = UserAccount.Token(), p_name = RoomName, p_key = _auth }, ct)); }
                        catch (Failure g) when (g.Code is "no_room" or "bad_password") { Finish("p2p.end.room"); return; }
                        var j = await SyncAsync(ct);
                        if (Ip != ip) Engine.Start(_network, _secret, Ip, UserAccount.Name ?? "rnx", _port, Peers(j));
                    }
                    catch (Failure) { ServerDown = true; }   // los PCs ya conectados siguen conectados
                }
                if (DateTime.Now >= Expires) { Finish("p2p.end.room"); return; }
                if (await Engine.LinksAsync(ct) is { } links)
                {
                    var by = links.GroupBy(l => l.Ip).ToDictionary(g => g.Key, g => g.First());
                    Members = [.. Members.Select(m => by.TryGetValue(m.Ip, out var l)
                        ? m with { Linked = true, Direct = l.Direct, Ms = l.Ms }
                        : m with { Linked = false, Direct = false, Ms = null })];
                }
                Changed?.Invoke();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { Logger.Detail("P2P: " + ex.Message); }
        }
    }

    private static void Finish(string reason) => _ = Task.Run(async () =>
    {
        await LeaveAsync(false);
        Ended?.Invoke(reason);
    });

    // ------------------------------------------------------------------ Firewall
    // EasyTier permite todo el trafico del adaptador. Los bloqueos ganan a los permisos: desde la sala no se llega a las
    // carpetas compartidas, el escritorio remoto ni la administracion remota de este PC. Sin los bloqueos no se conecta.
    private static async Task ProtectAsync(CancellationToken ct)
    {
        const string common = "-Direction Inbound -Action Block -Profile Any -Enabled True -RemoteAddress 10.77.0.0/16";
        var o = await NetTweaks.PowerShellAsync(
            $"Remove-NetFirewallRule -DisplayName '{Rule}*' -ErrorAction SilentlyContinue; " +
            $"New-NetFirewallRule -DisplayName '{Rule} TCP' {common} -Protocol TCP -LocalPort 22,135,139,445,3389,5985,5986 | Out-Null; " +
            $"New-NetFirewallRule -DisplayName '{Rule} UDP' {common} -Protocol UDP -LocalPort 135,137,138,445,3389 | Out-Null; " +
            $"@(Get-NetFirewallRule -DisplayName '{Rule}*' -ErrorAction SilentlyContinue).Count", ct);
        if (o.Trim() != "2") throw new Failure("firewall");
    }

    /// <summary>Quita los bloqueos y las reglas que EasyTier crea para el adaptador y su programa.</summary>
    public static Task UnprotectAsync() => NetTweaks.PowerShellAsync(
        $"Get-NetFirewallRule -DisplayName '{Rule}*','EasyTier {Adapter} - *','EasyTier {P2PEngine.Folder}\\*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule");
}
