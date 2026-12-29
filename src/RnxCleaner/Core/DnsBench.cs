using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner.Core;

/// <summary>
/// DNS mas rapido: mide cuanto tarda cada servidor en contestar (consultas DNS reales por UDP, sin programas
/// externos), pone el elegido en los adaptadores conectados y permite volver al de antes (Undo).
/// Solo cambia lo que tarda en abrirse una web o conectar a un servicio, no el ping dentro de una partida.
/// </summary>
public static class DnsBench
{
    public sealed record Provider(string Name, string Primary, string Secondary)
    {
        public IReadOnlyList<string> Servers => Secondary.Length > 0 ? [Primary, Secondary] : [Primary];
    }

    public static readonly Provider[] Known =
    [
        new("Cloudflare", "1.1.1.1", "1.0.0.1"),
        new("Google", "8.8.8.8", "8.8.4.4"),
        new("Quad9", "9.9.9.9", "149.112.112.112"),
    ];

    /// <summary>Webs que se consultan en cada medida (las mismas para todos los servidores).</summary>
    private static readonly string[] Domains =
        ["steamcommunity.com", "store.steampowered.com", "google.com", "youtube.com", "discord.com", "faceit.com", "twitch.tv", "wikipedia.org"];

    public sealed record Result(Provider Provider, double? MedianMs, int Ok, int Total, bool Current);

    /// <summary>Servidores IPv4 validos de un texto ("1.1.1.1,8.8.8.8"); null si alguno no es una IP. Vacio = automaticos.</summary>
    public static List<string>? ParseServers(string? text)
    {
        var res = new List<string>();
        foreach (var part in (text ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!IPAddress.TryParse(part, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return null;
            res.Add(ip.ToString());
        }
        return res;
    }

    /// <summary>DNS IPv4 que usa ahora cada adaptador conectado (incluidos los que da el router).</summary>
    public static List<string> CurrentServers()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Where(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .SelectMany(n => n.GetIPProperties().DnsAddresses)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.ToString())
                .Distinct()];
        }
        catch { return []; }
    }

    /// <summary>Nombre conocido de unos DNS (Cloudflare...) o null si son otros (los del operador o el router).</summary>
    public static Provider? Match(IReadOnlyList<string> servers) =>
        servers.Count == 0 ? null : Known.FirstOrDefault(k => k.Servers.Contains(servers[0]));

    // ---------------- Medir ----------------
    private static byte[] Query(ushort id, string name)
    {
        var b = new List<byte> { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in name.Split('.'))
        {
            b.Add((byte)label.Length);
            b.AddRange(System.Text.Encoding.ASCII.GetBytes(label));
        }
        b.AddRange([0, 0, 1, 0, 1]);   // fin del nombre, tipo A, clase IN
        return [.. b];
    }

    /// <summary>Una consulta: milisegundos hasta la respuesta, o null si no contesta a tiempo.</summary>
    public static async Task<double?> PingAsync(string server, string domain, int timeoutMs = 1500, CancellationToken ct = default)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        var id = (ushort)Random.Shared.Next(1, 65535);
        var q = Query(id, domain);
        var ep = new IPEndPoint(IPAddress.Parse(server), 53);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        var sw = Stopwatch.StartNew();
        try
        {
            await udp.SendAsync(q, ep, cts.Token);
            while (true)
            {
                var r = await udp.ReceiveAsync(cts.Token);
                // Misma consulta y respuesta sin error de servidor (RCODE 2)
                if (r.Buffer.Length >= 12 && r.Buffer[0] == q[0] && r.Buffer[1] == q[1] && (r.Buffer[2] & 0x80) != 0 && (r.Buffer[3] & 0x0f) != 2)
                    return sw.Elapsed.TotalMilliseconds;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (SocketException) { return null; }
    }

    /// <summary>Mide un servidor: una consulta para calentar y luego una por web; devuelve la mediana.</summary>
    public static async Task<(double? Median, int Ok, int Total)> MeasureAsync(string server, CancellationToken ct = default)
    {
        await PingAsync(server, Domains[0], 1500, ct);
        var times = new List<double>();
        foreach (var d in Domains)
            if (await PingAsync(server, d, 1500, ct) is { } ms) times.Add(ms);
        if (times.Count == 0) return (null, 0, Domains.Length);
        times.Sort();
        double med = times.Count % 2 == 1 ? times[times.Count / 2] : (times[times.Count / 2 - 1] + times[times.Count / 2]) / 2;
        return (Math.Round(med, 1), times.Count, Domains.Length);
    }

    /// <summary>Mide los conocidos y los que usa ahora el PC (si son otros). Ordenado de mas rapido a mas lento.</summary>
    public static async Task<List<Result>> RunAsync(string currentName, CancellationToken ct = default)
    {
        var current = CurrentServers();
        var list = Known.ToList();
        var cur = Match(current);
        if (cur is null && current.Count > 0) list.Add(new Provider(currentName, current[0], current.Count > 1 ? current[1] : ""));
        var res = new List<Result>();
        foreach (var p in list)
        {
            var (med, ok, total) = await MeasureAsync(p.Primary, ct);
            res.Add(new Result(p, med, ok, total, cur is null ? p.Name == currentName : p == cur));
        }
        return [.. res.OrderBy(r => r.MedianMs ?? double.MaxValue)];
    }

    // ---------------- Poner ----------------
    /// <summary>Pone unos DNS (vacio = automaticos) en un adaptador por su nombre y comprueba que quedan.</summary>
    public static async Task<bool> SetAsync(string adapter, IReadOnlyList<string> servers, CancellationToken ct = default)
    {
        if (ParseServers(string.Join(",", servers)) is null) return false;
        var name = adapter.Replace("'", "''");
        await NetTweaks.PowerShellAsync(servers.Count == 0
            ? $"Set-DnsClientServerAddress -InterfaceAlias '{name}' -ResetServerAddresses"
            : $"Set-DnsClientServerAddress -InterfaceAlias '{name}' -ServerAddresses ({string.Join(",", servers.Select(x => $"'{x}'"))})", ct);
        if (servers.Count == 0) return true;   // automaticos: los que de el router
        var now = (await NetTweaks.PowerShellAsync($"(Get-DnsClientServerAddress -InterfaceAlias '{name}' -AddressFamily IPv4).ServerAddresses -join ','", ct)).Trim();
        return now.StartsWith(string.Join(",", servers), StringComparison.Ordinal);
    }

    /// <summary>Pone un proveedor en todos los adaptadores fisicos conectados (guardando antes los de antes).</summary>
    public static async Task<(int Ok, int Total)> ApplyAsync(Provider p, CancellationToken ct = default)
    {
        var adapters = await NetTweaks.AdaptersAsync(ct);
        if (adapters.Count == 0) return (0, 0);
        await Undo.SaveDnsAsync(adapters, ct);
        int ok = 0;
        foreach (var a in adapters)
        {
            if (await SetAsync(a.Name, p.Servers, ct)) { ok++; Logger.Ok(T("lg.net.dns", a.Name)); }
            else Logger.Error(T("lg.net.fail", a.Name));
        }
        await Sys.RunAsync("ipconfig.exe", "/flushdns", 30, ct);
        return (ok, adapters.Count);
    }
}
