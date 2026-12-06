using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RnxCleaner.Core;

/// <summary>
/// Motor de la red P2P: EasyTier (LGPL-3.0), como proceso aparte. Se descarga la primera vez de su GitHub oficial con
/// el hash fijado y se guarda en Archivos de programa (solo escribe un administrador). Del paquete se usan 4 archivos:
/// WinDivert no se instala nunca.
/// </summary>
public sealed partial class P2PEngine : IDisposable
{
    private const string Url = "https://github.com/EasyTier/EasyTier/releases/download/v2.6.4/easytier-windows-x86_64-v2.6.4.zip";
    private const long Size = 32_657_720;
    private const string ZipHash = "27af91e270e554709b048bd32327fefd2dfce5062ae1e8701af7550c6f525f84";
    private static readonly Dictionary<string, string> Files = new()
    {
        ["easytier-core.exe"] = "da7eb2d24b5416f3d3407636949e964a0750e3f9dc53a828cb6799a57ead445d",
        ["easytier-cli.exe"] = "d8783e851e944b44a9b71b39fd02f227ec0a2a82b3165c55ead5dd32dcde53a1",
        ["wintun.dll"] = "e5da8447dc2c320edc0fc52fa01885c103de8c118481f683643cacc3220dafce",
        ["Packet.dll"] = "c7c03a87eac7243ccbe331554624b18803010b740e311fc8cfddb573096eacac",
    };

    /// <summary>Solo las pruebas internas la cambian.</summary>
    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RNX Cache Cleaner", "P2P");

    private static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private static bool Intact() => Files.All(f =>
    {
        var p = Path.Combine(Folder, f.Key);
        return File.Exists(p) && Hash(File.ReadAllBytes(p)) == f.Value;
    });

    /// <summary>Deja el motor listo: si falta o algun archivo no es exactamente el esperado, se descarga.</summary>
    public static async Task PrepareAsync(IProgress<double>? progress, CancellationToken ct)
    {
        if (await Task.Run(Intact, ct)) return;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        using var r = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        await using var s = await r.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream((int)Size);
        var buf = new byte[128 * 1024];
        int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > Size) throw new InvalidDataException("EasyTier: unexpected size");
            progress?.Report((double)ms.Length / Size);
        }
        if (Hash(ms.ToArray()) != ZipHash) throw new InvalidDataException("EasyTier: SHA-256 mismatch");
        ms.Position = 0;
        using var zip = new ZipArchive(ms);
        Directory.CreateDirectory(Folder);
        foreach (var (name, hash) in Files)
        {
            using var es = zip.Entries.First(x => x.Name == name).Open();
            using var fs = new MemoryStream();
            await es.CopyToAsync(fs, ct);
            if (Hash(fs.ToArray()) != hash) throw new InvalidDataException(name + ": SHA-256 mismatch");
            await File.WriteAllBytesAsync(Path.Combine(Folder, name), fs.ToArray(), ct);
        }
        Logger.Info("P2P: EasyTier 2.6.4 installed");
    }

    // ------------------------------------------------------------------ Proceso
    private Process? _p;
    private IntPtr _job;
    private int _rpc;
    private readonly HashSet<string> _peers = [];

    public bool Running => _p is { HasExited: false };

    [GeneratedRegex(@"^(tcp|udp)://[A-Za-z0-9.-]{1,253}:\d{2,5}\z")] private static partial Regex PeerRx();

    internal static int FreePort()
    {
        while (true)
        {
            int port = RandomNumberGenerator.GetInt32(20000, 49000);
            try
            {
                using var t = new TcpListener(IPAddress.Any, port);
                t.Start();
                using var u = new UdpClient(port);
                return port;
            }
            catch (SocketException) { }
        }
    }

    public void Start(string network, string secret, string ip, string user, int port, IEnumerable<string> peers, bool adapter = true)
    {
        Stop();
        if (!Intact()) throw new InvalidOperationException("EasyTier files changed");
        _rpc = FreePort();
        var psi = new ProcessStartInfo(Path.Combine(Folder, "easytier-core.exe"))
        {
            WorkingDirectory = Folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var k in psi.Environment.Keys.Where(k => k.StartsWith("ET_", StringComparison.OrdinalIgnoreCase)).ToList()) psi.Environment.Remove(k);
        // Por variables de entorno: la clave no aparece en la linea de comandos
        psi.Environment["ET_NETWORK_NAME"] = network;
        psi.Environment["ET_NETWORK_SECRET"] = secret;
        void A(params string[] a) { foreach (var x in a) psi.ArgumentList.Add(x); }
        A("-i", ip + "/24", "--hostname", user, "-m", "rnx", "--dev-name", P2P.Adapter);
        A("-l", $"udp://0.0.0.0:{port}", "-l", $"tcp://0.0.0.0:{port}");
        A("--rpc-portal", $"127.0.0.1:{_rpc}", "--rpc-portal-whitelist", "127.0.0.1/32");
        A("--private-mode", "true", "--latency-first", "true", "--accept-dns", "false");
        if (!adapter) A("--no-tun", "true");
        _peers.Clear();
        foreach (var p in peers.Where(p => PeerRx().IsMatch(p))) { _peers.Add(p); A("-p", p); }

        _p = Process.Start(psi)!;
        BindToJob(_p);
        // Su salida incluye la clave de la sala: se lee para que no se bloquee y se descarta
        _p.OutputDataReceived += (_, _) => { };
        _p.ErrorDataReceived += (_, _) => { };
        _p.BeginOutputReadLine();
        _p.BeginErrorReadLine();
    }

    private async Task<string?> CliAsync(CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Folder, "easytier-cli.exe"))
        {
            WorkingDirectory = Folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in (string[])["-p", $"127.0.0.1:{_rpc}", .. args]) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        using var lim = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lim.CancelAfter(6000);
        try
        {
            var err = p.StandardError.ReadToEndAsync(lim.Token);
            var o = await p.StandardOutput.ReadToEndAsync(lim.Token);
            await err;
            await p.WaitForExitAsync(lim.Token);
            return p.ExitCode == 0 ? o : null;
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(); } catch { }
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Anade las direcciones nuevas y quita las que ya no valen, sin cortar la conexion.</summary>
    public async Task SetPeersAsync(IEnumerable<string> peers, CancellationToken ct)
    {
        var want = peers.Where(p => PeerRx().IsMatch(p)).ToHashSet();
        foreach (var p in want.Except(_peers).ToList()) if (await CliAsync(ct, "connector", "add", p) is not null) _peers.Add(p);
        foreach (var p in _peers.Except(want).ToList()) if (await CliAsync(ct, "connector", "remove", p) is not null) _peers.Remove(p);
    }

    /// <summary>Via: IP del miembro por el que pasa, si no es directa.</summary>
    public sealed record Link(string Ip, bool Direct, double? Ms, string? Via = null);

    /// <summary>A quien llega este PC ahora mismo. null si el motor no responde.</summary>
    public async Task<List<Link>?> LinksAsync(CancellationToken ct)
    {
        if (await CliAsync(ct, "-o", "json", "peer") is not { } json) return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            var l = new List<Link>();
            foreach (var e in d.RootElement.EnumerateArray())
            {
                string S(string n) => e.TryGetProperty(n, out var v) ? v.ToString() : "";
                if (S("cost") == "Local" || S("ipv4").Length == 0) continue;
                l.Add(new Link(S("ipv4"), S("cost") == "p2p", double.TryParse(S("lat_ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) ? ms : null));
            }
            if (l.All(x => x.Direct) || await CliAsync(ct, "-o", "json", "route") is not { } routes) return l;
            using var r = JsonDocument.Parse(routes);
            var via = new Dictionary<string, string>();
            foreach (var e in r.RootElement.EnumerateArray())
            {
                // Vienen como 10.77.2.3/24; el motor usa la ruta de menor latencia
                string S(string n) => e.TryGetProperty(n, out var v) ? v.ToString().Split('/')[0] : "";
                if (System.Net.IPAddress.TryParse(S("next_hop_ipv4_lat_first"), out var hop)) via[S("ipv4")] = hop.ToString();
            }
            return [.. l.Select(x => x.Direct ? x : x with { Via = via.GetValueOrDefault(x.Ip) })];
        }
        catch (JsonException) { return null; }
    }

    public void Stop()
    {
        try { if (_p is { HasExited: false }) { _p.Kill(true); _p.WaitForExit(4000); } } catch { }
        _p?.Dispose();
        _p = null;
        if (_job != IntPtr.Zero) { CloseHandle(_job); _job = IntPtr.Zero; }
    }

    public void Dispose() => Stop();

    // ---- Si RNX se cierra de golpe, Windows cierra tambien el motor (y con el, el adaptador)
    private void BindToJob(Process p)
    {
        _job = CreateJobObject(IntPtr.Zero, null);
        var info = new ExtendedLimit();
        info.Basic.LimitFlags = 0x2000; // KILL_ON_JOB_CLOSE
        if (_job == IntPtr.Zero || !SetInformationJobObject(_job, 9, ref info, Marshal.SizeOf(info)) || !AssignProcessToJobObject(_job, p.Handle))
            Logger.Detail("P2P: job object " + Marshal.GetLastWin32Error());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimit
    {
        public BasicLimit Basic;
        public ulong Io1, Io2, Io3, Io4, Io5, Io6;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateJobObject(IntPtr a, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int cls, ref ExtendedLimit info, int len);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}
