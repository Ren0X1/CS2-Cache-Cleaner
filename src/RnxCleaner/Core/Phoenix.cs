using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner.Core;

/// <summary>
/// Discord Phoenix (el cliente nativo de Discord, aun en alfa) y Sunbird (github.com/sunbird-tools/sunbird).
/// Phoenix se descarga del servidor de Discord, en la version que Sunbird admite y con su SHA-256. De Sunbird se usa su
/// propio lanzador, que es quien se instala, se actualiza y abre Discord; siempre como usuario normal.
/// El Discord de siempre (%LOCALAPPDATA%\Discord) no se toca.
/// </summary>
public static class Phoenix
{
    /// <summary>Solo las pruebas internas la cambian.</summary>
    internal static string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string App => Path.Combine(Local, "DiscordPhoenix", "app");
    public static string Sunbird => Path.Combine(Local, "Sunbird", "sunbird.exe");
    private static readonly string[] Clients = ["Discord.exe", "DiscordDevelopment.exe", "DiscordCanary.exe", "DiscordPTB.exe"];
    private const long MaxSize = 1L << 30;

    private static bool Arm => RuntimeInformation.OSArchitecture == Architecture.Arm64;

    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner/" + Updater.Current);
        return h;
    }

    public sealed record Build(string Version, string Url, string Sha256, long Size);

    public sealed record Status(string? Version, Build? Latest, string? SunbirdVersion)
    {
        public bool Installed => Version is not null;
        public bool SunbirdInstalled => SunbirdVersion is not null;
        /// <summary>Solo hacia delante: si Discord va por delante de la version recomendada, se deja como esta.</summary>
        public bool UpdateAvailable => Latest is not null && System.Version.TryParse(Version, out var have) && System.Version.TryParse(Latest.Version, out var rec) && rec > have;
    }

    // ------------------------------------------------------------------ Estado
    public static async Task<Status> ReadAsync(CancellationToken ct)
    {
        Build? latest = null;
        try
        {
            using var lim = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lim.CancelAfter(TimeSpan.FromSeconds(15));
            latest = await LatestAsync(lim.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Logger.Detail("Phoenix: " + ex.Message); }
        return new Status(Client() is { } exe ? FileVer(exe) : null, latest, File.Exists(Sunbird) ? FileVer(Sunbird) : null);
    }

    private static string FileVer(string exe)
    {
        try { return FileVersionInfo.GetVersionInfo(exe).FileVersion is { Length: > 0 } v ? v.Trim() : "?"; } catch { return "?"; }
    }

    /// <summary>El programa de Phoenix: el que dice su archivo de empaquetado o, si no, el de version mas alta de los conocidos.</summary>
    public static string? Client()
    {
        try
        {
            var pk = Path.Combine(App, "discord-packaging.json");
            if (File.Exists(pk))
            {
                using var d = JsonDocument.Parse(File.ReadAllText(pk));
                if (d.RootElement.TryGetProperty("runtime_executable", out var e) && e.GetString() is { Length: > 0 } n && Path.GetFileName(n) == n && File.Exists(Path.Combine(App, n)))
                    return Path.Combine(App, n);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { }
        return Clients.Select(c => Path.Combine(App, c)).Where(File.Exists)
            .MaxBy(f => System.Version.TryParse(FileVer(f), out var v) ? v : new System.Version(0, 0));
    }

    /// <summary>La version de Discord que Sunbird admite ahora mismo. La direccion tiene que ser del servidor de Discord.</summary>
    public static async Task<Build> LatestAsync(CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://update.sunbird.tools/discord.json", ct));
        var e = doc.RootElement.GetProperty("distros").GetProperty(Arm ? "windows-aarch64" : "windows-x86_64");
        var b = new Build(e.GetProperty("version").GetString()!, e.GetProperty("url").GetString()!, e.GetProperty("sha256").GetString()!, e.GetProperty("size").GetInt64());
        if (!Allowed(b.Url)) throw new InvalidDataException("Discord: unexpected address");
        if (b.Size is <= 0 or > MaxSize) throw new InvalidDataException("Discord: unexpected size");
        return b;
    }

    internal static bool Allowed(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && u.IsDefaultPort && u.UserInfo.Length == 0
        && u.Host.EndsWith(".dl2.discordapp.net", StringComparison.Ordinal) && u.AbsolutePath.StartsWith("/distro/phoenix/", StringComparison.Ordinal);

    // ------------------------------------------------------------------ Procesos de Phoenix (nunca los del Discord normal)
    private static List<Process> Processes()
    {
        var l = new List<Process>();
        var root = App + Path.DirectorySeparatorChar;
        foreach (var p in Process.GetProcesses())
        {
            bool mine = false;
            if (p.ProcessName.Contains("discord", StringComparison.OrdinalIgnoreCase) || p.ProcessName == "video-codec-probe")
                try { mine = p.MainModule?.FileName.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true; } catch { }
            if (mine) l.Add(p); else p.Dispose();
        }
        return l;
    }

    public static bool Running
    {
        get { var l = Processes(); l.ForEach(p => p.Dispose()); return l.Count > 0; }
    }

    private static async Task CloseAsync(CancellationToken ct)
    {
        foreach (var p in Processes())
            using (p)
                try
                {
                    p.Kill();
                    using var lim = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    lim.CancelAfter(8000);
                    await p.WaitForExitAsync(lim.Token);
                }
                catch (Exception) when (!ct.IsCancellationRequested) { }
    }

    // ------------------------------------------------------------------ Discord Phoenix
    /// <summary>Instala o actualiza. La version anterior no se toca hasta que la nueva esta descargada, comprobada y descomprimida.</summary>
    public static async Task InstallAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var b = await LatestAsync(ct);
        var home = Path.GetDirectoryName(App)!;
        string pack = Path.Combine(home, "rnx-download.tmp"), fresh = App + ".rnx-new", old = App + ".rnx-old";
        Directory.CreateDirectory(home);
        try
        {
            await DownloadAsync(b, pack, progress, ct);
            progress?.Report(T("dx.p.unpack"));
            if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
            await UnpackAsync(pack, fresh, ct);
            if (!Clients.Any(c => File.Exists(Path.Combine(fresh, c)))) throw new InvalidDataException("Discord: incomplete package");
            await CloseAsync(ct);
            if (Directory.Exists(App))
            {
                if (Directory.Exists(old)) Directory.Delete(old, true);
                await MoveAsync(App, old, ct);
            }
            try { await MoveAsync(fresh, App, ct); }
            catch { if (Directory.Exists(old) && !Directory.Exists(App)) Directory.Move(old, App); throw; }
            try { if (Directory.Exists(old)) Directory.Delete(old, true); } catch { }
            Logger.Ok(T("lg.dx.installed", b.Version));
        }
        finally
        {
            try { File.Delete(pack); } catch { }
            try { if (Directory.Exists(fresh)) Directory.Delete(fresh, true); } catch { }
        }
    }

    private static async Task DownloadAsync(Build b, string file, IProgress<string>? progress, CancellationToken ct)
    {
        using var r = await Http.GetAsync(b.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        await using var s = await r.Content.ReadAsStreamAsync(ct);
        await using var f = File.Create(file);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buf = new byte[256 * 1024];
        long done = 0;
        int n, pct = -1;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            done += n;
            if (done > b.Size) throw new InvalidDataException("Discord: unexpected size");
            sha.AppendData(buf, 0, n);
            await f.WriteAsync(buf.AsMemory(0, n), ct);
            int now = (int)(done * 100 / b.Size);
            if (now != pct) progress?.Report(T("dx.p.download", b.Version, pct = now));
        }
        if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(b.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Discord: SHA-256 mismatch");
    }

    /// <summary>El paquete es un tar comprimido con Brotli; el programa va dentro de "files/".</summary>
    private static async Task UnpackAsync(string pack, string dest, CancellationToken ct)
    {
        var root = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
        await using var f = File.OpenRead(pack);
        await using var br = new BrotliStream(f, CompressionMode.Decompress);
        await using var tar = new TarReader(br);
        while (await tar.GetNextEntryAsync(false, ct) is { } e)
        {
            if (e.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || !e.Name.StartsWith("files/", StringComparison.Ordinal)) continue;
            var path = Path.GetFullPath(Path.Combine(root, e.Name["files/".Length..]));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Discord: unexpected path");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await e.ExtractToFileAsync(path, true, ct);
        }
    }

    /// <summary>Al cerrar Discord (o con el antivirus mirando), los archivos tardan un momento en quedar libres.</summary>
    private static async Task MoveAsync(string from, string to, CancellationToken ct)
    {
        for (int i = 0; ; i++)
            try { Directory.Move(from, to); return; }
            catch (Exception ex) when (i < 12 && ex is (IOException or UnauthorizedAccessException)) { await Task.Delay(500, ct); }
    }

    /// <summary>Quita el programa. La sesion y los ajustes de Phoenix se quedan por si se vuelve a instalar.</summary>
    public static async Task UninstallAsync(CancellationToken ct)
    {
        await CloseAsync(ct);
        if (Directory.Exists(App))
        {
            // Primero se aparta: si algo sigue en uso, no queda a medio borrar
            var gone = App + ".rnx-old";
            if (Directory.Exists(gone)) Directory.Delete(gone, true);
            await MoveAsync(App, gone, ct);
            Directory.Delete(gone, true);
        }
        Logger.Ok(T("lg.dx.removed"));
    }

    // ------------------------------------------------------------------ Sunbird
    /// <summary>Descarga su lanzador oficial y lo comprueba con el SHA-256 que publica GitHub.</summary>
    internal static async Task<byte[]> DownloadSunbirdAsync(CancellationToken ct)
    {
        var name = Arm ? "sunbird-windows-aarch64.exe" : "sunbird-windows-x86_64.exe";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://api.github.com/repos/sunbird-tools/sunbird/releases/latest", ct));
        var a = doc.RootElement.GetProperty("assets").EnumerateArray().First(x => x.GetProperty("name").GetString() == name);
        var digest = a.GetProperty("digest").GetString() ?? "";
        var tag = Uri.EscapeDataString(doc.RootElement.GetProperty("tag_name").GetString()!);
        var bytes = await Http.GetByteArrayAsync($"https://github.com/sunbird-tools/sunbird/releases/download/{tag}/{name}", ct);
        if (!digest.Equals("sha256:" + Convert.ToHexString(SHA256.HashData(bytes)), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Sunbird: SHA-256 mismatch");
        return bytes;
    }

    /// <summary>Su lanzador se instala solo la primera vez que se abre, crea los accesos directos y abre Discord.</summary>
    public static async Task InstallSunbirdAsync(IProgress<string>? progress, CancellationToken ct)
    {
        if (Client() is null) throw new InvalidOperationException(T("dx.needphoenix"));
        progress?.Report(T("dx.p.sunbird"));
        var bytes = await DownloadSunbirdAsync(ct);
        await FromTempAsync(f => File.WriteAllBytesAsync(f, bytes, ct), "", ct);
        if (!File.Exists(Sunbird)) throw new InvalidOperationException(T("dx.sunfail"));
        Logger.Ok(T("lg.dx.sunbird", FileVer(Sunbird)));
    }

    /// <summary>Su propio desinstalador, desde una copia: Windows no deja borrar un programa que esta abierto.</summary>
    public static async Task UninstallSunbirdAsync(CancellationToken ct)
    {
        await CloseAsync(ct);
        await FromTempAsync(f => { File.Copy(Sunbird, f); return Task.CompletedTask; }, "--uninstall", ct);
        if (File.Exists(Sunbird)) throw new InvalidOperationException(T("dx.sununfail"));
        Logger.Ok(T("lg.dx.sunremoved"));
    }

    private static async Task FromTempAsync(Func<string, Task> write, string args, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rnx_sunbird_" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(dir);
        try
        {
            var exe = Path.Combine(dir, "sunbird.exe");
            await write(exe);
            var r = await Unelevated.RunAsync($"\"{exe}\" {args}", TimeSpan.FromMinutes(5), ct);
            if (r.ExitCode != 0) throw new InvalidOperationException(T("dx.sunfail"));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Abre Discord con Sunbird (o sin sus plugins), o Phoenix solo si Sunbird no esta.</summary>
    public static async Task OpenAsync(bool plugins, CancellationToken ct)
    {
        var line = File.Exists(Sunbird) ? $"\"{Sunbird}\"{(plugins ? "" : " --no-runtime")}"
                                        : $"/d \"{App}\" \"{Client() ?? throw new InvalidOperationException(T("dx.needphoenix"))}\"";
        await Unelevated.RunAsync("start \"\" " + line, TimeSpan.FromSeconds(30), ct);
    }
}
