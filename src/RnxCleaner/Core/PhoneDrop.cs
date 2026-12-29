using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RnxCleaner.Core;

/// <summary>
/// RNX Drop (antes WinDrop, de Ren0X1): recibir fotos, videos y archivos del movil por Wi-Fi. Un servidor HTTP minimo
/// en la red local, solo mientras esta activo, con una clave nueva en cada sesion dentro del QR. Los archivos se
/// escriben como .part y se renombran al terminar (nunca quedan a medias), conservan su fecha y nunca se sobrescriben.
/// </summary>
public static class PhoneDrop
{
    public const string RuleName = "RNX - Drop";
    private static readonly int[] Ports = [8080, 8000, 8888, 9000, 0];
    private const int Chunk = 1024 * 1024;

    public sealed class Item
    {
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";
        public long Size { get; set; }
        public long Done { get; set; }
        public DateTime When { get; set; } = DateTime.Now;
        public bool Failed { get; set; }
        public bool Finished => !Failed && Done >= Size;
    }

    private static TcpListener? _listener;
    private static CancellationTokenSource? _cts;
    private static readonly object Lock = new();
    private static readonly List<Item> _items = [];

    public static bool Running => _listener is not null;
    public static string Token { get; private set; } = "";
    public static string Folder { get; private set; } = "";
    public static string Url { get; private set; } = "";
    public static int Port { get; private set; }
    public static DateTime LastPhone { get; private set; }

    /// <summary>Pagina del movil ya montada (idioma, color, nombre del PC). La pone la ventana al activar.</summary>
    public static Func<byte[]>? Page { get; set; }
    public static byte[]? Icon { get; set; }

    /// <summary>Algo ha cambiado (archivo nuevo, progreso, fin): la ventana refresca la lista.</summary>
    public static event Action? Changed;

    public static List<Item> Items { get { lock (Lock) return [.. _items]; } }

    public static string DefaultFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "RNX Drop");

    public static async Task StartAsync(string folder, int port)
    {
        if (Running) return;
        Folder = string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder;
        Directory.CreateDirectory(Folder);
        Token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(6)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        TcpListener? l = null;
        foreach (var p in port > 0 ? [port] : Ports)
        {
            try { l = new TcpListener(IPAddress.Any, p); l.Start(); break; }
            catch (SocketException) { l = null; }
        }
        if (l is null) throw new InvalidOperationException($"Port {port} in use");
        _listener = l;
        Port = ((IPEndPoint)l.LocalEndpoint).Port;
        Url = $"http://{OpenNat.LocalIp() ?? "127.0.0.1"}:{Port}/?k={Token}";
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(() => AcceptLoop(l, ct));
        try { await OpenFirewallAsync(Port); } catch (Exception ex) { Logger.Detail("DROP firewall: " + ex.Message); }
    }

    public static async Task StopAsync()
    {
        if (!Running) { await CloseFirewallAsync(); return; }
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        Url = "";
        Changed?.Invoke();
        await CloseFirewallAsync();
    }

    /// <summary>Al salir de la app: sin esperar a PowerShell (la regla tambien se quita al abrirla si quedo).</summary>
    public static void StopForExit()
    {
        if (!Running) return;
        try { _cts?.Cancel(); _listener?.Stop(); } catch { }
        _listener = null;
        // En otro hilo: esperar en el de la ventana bloqueaba sus continuaciones y la salida se congelaba 4 s
        try { Task.Run(() => NetTweaks.PowerShellAsync($"Remove-NetFirewallRule -DisplayName '{RuleName}' -ErrorAction SilentlyContinue", CancellationToken.None)).Wait(4000); } catch { }
    }

    public static void ClearList()
    {
        lock (Lock) _items.RemoveAll(i => i.Finished || i.Failed);
        Changed?.Invoke();
    }

    // Solo la red local, solo TCP, solo ese puerto, y solo mientras esta activo
    private static Task OpenFirewallAsync(int port) => NetTweaks.PowerShellAsync(
        $"Remove-NetFirewallRule -DisplayName '{RuleName}' -ErrorAction SilentlyContinue; " +
        $"New-NetFirewallRule -DisplayName '{RuleName}' -Direction Inbound -Protocol TCP -LocalPort {port} -RemoteAddress LocalSubnet -Action Allow -Profile Any -Enabled True | Out-Null",
        CancellationToken.None);

    public static Task CloseFirewallAsync() => NetTweaks.PowerShellAsync(
        $"Remove-NetFirewallRule -DisplayName '{RuleName}' -ErrorAction SilentlyContinue", CancellationToken.None);

    // ------------------------------------------------------------------ HTTP minimo
    private static async Task AcceptLoop(TcpListener l, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => Serve(c, ct));
        }
    }

    private sealed record Req(string Method, string Path, Dictionary<string, string> Query, Dictionary<string, string> Headers, long Length);

    private static async Task Serve(TcpClient c, CancellationToken ct)
    {
        using var _ = c;
        c.NoDelay = true;
        try
        {
            using var ns = c.GetStream();
            var bs = new BufferedStream(ns, 65536);
            while (!ct.IsCancellationRequested)
            {
                var req = await ReadHead(bs, ct);
                if (req is null) return;
                bool keep = await Handle(req, bs, (IPEndPoint)c.Client.RemoteEndPoint!, ct);
                await bs.FlushAsync(ct);
                if (!keep) return;
            }
        }
        catch { }
    }

    private static async Task<Req?> ReadHead(Stream s, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var one = new byte[1];
        int crlf = 0;
        while (crlf < 4)
        {
            if (await s.ReadAsync(one, ct) == 0) return null;
            char ch = (char)one[0];
            sb.Append(ch);
            crlf = (ch == '\r' && crlf % 2 == 0) || (ch == '\n' && crlf % 2 == 1) ? crlf + 1 : 0;
            if (sb.Length > 16384) return null;
        }
        var lines = sb.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var first = lines[0].Split(' ');
        if (first.Length < 2) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in lines.Skip(1))
        {
            int i = h.IndexOf(':');
            if (i > 0) headers[h[..i].Trim()] = h[(i + 1)..].Trim();
        }
        var target = first[1];
        int q = target.IndexOf('?');
        var path = q >= 0 ? target[..q] : target;
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (q >= 0)
            foreach (var kv in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int e = kv.IndexOf('=');
                query[Uri.UnescapeDataString(e >= 0 ? kv[..e] : kv)] = e >= 0 ? Uri.UnescapeDataString(kv[(e + 1)..].Replace('+', ' ')) : "";
            }
        long.TryParse(headers.GetValueOrDefault("Content-Length"), out var len);
        return new Req(first[0].ToUpperInvariant(), path, query, headers, len);
    }

    private static async Task Send(Stream s, int code, byte[] body, string type, CancellationToken ct, bool keep = true)
    {
        var status = code switch { 200 => "OK", 403 => "Forbidden", 404 => "Not Found", 411 => "Length Required", 507 => "Insufficient Storage", _ => "Error" };
        var head = $"HTTP/1.1 {code} {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\n" +
                   $"X-Content-Type-Options: nosniff\r\nConnection: {(keep ? "keep-alive" : "close")}\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        await s.WriteAsync(body, ct);
    }

    private static Task Text(Stream s, int code, string text, CancellationToken ct, bool keep = true) =>
        Send(s, code, Encoding.UTF8.GetBytes(text), "text/plain; charset=utf-8", ct, keep);

    private static async Task Drain(Stream s, long left, CancellationToken ct)
    {
        var buf = new byte[65536];
        while (left > 0)
        {
            int n = await s.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, left)), ct);
            if (n == 0) break;
            left -= n;
        }
    }

    private static bool KeyOk(Req r) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(r.Headers.GetValueOrDefault("X-Key") ?? r.Query.GetValueOrDefault("k") ?? ""), Encoding.UTF8.GetBytes(Token));

    private static async Task<bool> Handle(Req r, Stream s, IPEndPoint from, CancellationToken ct)
    {
        if (r.Method == "GET" && r.Path == "/")
        {
            await Send(s, 200, Page?.Invoke() ?? Encoding.UTF8.GetBytes("RNX Drop"), "text/html; charset=utf-8", ct);
            return true;
        }
        if (r.Method == "GET" && (r.Path == "/icon.png" || r.Path == "/apple-touch-icon.png") && Icon is { } ic)
        {
            await Send(s, 200, ic, "image/png", ct);
            return true;
        }
        if (r.Method == "GET" && r.Path == "/ping")
        {
            bool ok = KeyOk(r);
            if (ok) LastPhone = DateTime.Now;
            await Text(s, ok ? 200 : 403, ok ? "ok" : "key", ct);
            return true;
        }
        if (r.Method == "PUT" && r.Path == "/upload")
        {
            if (r.Length <= 0 && !r.Headers.ContainsKey("Content-Length")) { await Text(s, 411, "length required", ct, false); return false; }
            if (!KeyOk(r)) { await Drain(s, r.Length, ct); await Text(s, 403, "key", ct); return true; }
            LastPhone = DateTime.Now;
            return await Receive(r, s, ct);
        }
        await Drain(s, r.Length, ct);
        await Text(s, 404, "not found", ct);
        return true;
    }

    public static string SafeName(string name)
    {
        name = System.IO.Path.GetFileName(name.Replace('\\', '/').Split('/').Last());
        name = Regex.Replace(name, "[<>:\"/\\\\|?*\\x00-\\x1f]", "_").Trim(' ', '.');
        if (name.Length == 0) name = "file";
        return name.Length > 180 ? name[..180] : name;
    }

    public static string UniquePath(string folder, string name)
    {
        var b = System.IO.Path.GetFileNameWithoutExtension(name);
        var e = System.IO.Path.GetExtension(name);
        var p = System.IO.Path.Combine(folder, name);
        for (int i = 1; File.Exists(p) || File.Exists(p + ".part"); i++) p = System.IO.Path.Combine(folder, $"{b} ({i}){e}");
        return p;
    }

    private static async Task<bool> Receive(Req r, Stream s, CancellationToken ct)
    {
        var name = SafeName(r.Query.GetValueOrDefault("name") ?? "file");
        Item it;
        string path;
        lock (Lock)
        {
            path = UniquePath(Folder, name);
            File.WriteAllBytes(path + ".part", []);   // reserva el nombre
            it = new Item { Name = System.IO.Path.GetFileName(path), Path = path, Size = r.Length };
            _items.Add(it);
        }
        Changed?.Invoke();
        var tmp = path + ".part";
        try
        {
            var buf = new byte[Chunk];
            long left = r.Length;
            var last = DateTime.Now;
            await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true))
            {
                while (left > 0)
                {
                    int n = await s.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, left)), ct);
                    if (n == 0) throw new IOException("connection lost");
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    left -= n;
                    it.Done += n;
                    if ((DateTime.Now - last).TotalMilliseconds > 250) { last = DateTime.Now; Changed?.Invoke(); }
                }
            }
            File.Move(tmp, path);
            if (long.TryParse(r.Query.GetValueOrDefault("t"), out var ms) && ms > 0)
                try { var d = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime; File.SetLastWriteTime(path, d); File.SetCreationTime(path, d); } catch { }
            it.When = DateTime.Now;
            Changed?.Invoke();
            Logger.Detail($"DROP: {it.Name} ({r.Length / 1024} KB)");
            await Text(s, 200, "ok", ct);
            return true;
        }
        catch (Exception ex)
        {
            it.Failed = true;
            try { File.Delete(tmp); } catch { }
            Changed?.Invoke();
            Logger.Detail($"DROP: {name} - {ex.Message}");
            bool full = ex is IOException io && (io.HResult & 0xFFFF) is 112 or 39;
            try { await Text(s, full ? 507 : 500, "error", ct, false); } catch { }
            return false;
        }
    }
}
