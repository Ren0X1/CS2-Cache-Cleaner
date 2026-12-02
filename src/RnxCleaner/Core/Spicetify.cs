using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner.Core;

/// <summary>
/// Spicetify (personalizacion de Spotify): instalar, actualizar, volver a aplicar tras una actualizacion de Spotify,
/// Marketplace, restaurar y desinstalar. Los comandos de spicetify se ejecutan como usuario normal (no admite
/// administrador). Instalacion igual que el script oficial: CLI en %LOCALAPPDATA%\spicetify, datos en %APPDATA%\spicetify.
/// </summary>
public static class Spicetify
{
    public static string CliDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "spicetify");
    public static string Cli => Path.Combine(CliDir, "spicetify.exe");
    public static string UserData => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "spicetify");
    public static string Config => Path.Combine(UserData, "config-xpui.ini");
    public static string SpotifyDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spotify");
    public static string SpotifyExe => Path.Combine(SpotifyDir, "Spotify.exe");
    private static string Apps => Path.Combine(SpotifyDir, "Apps");

    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner/" + Updater.Current);
        return h;
    }

    public enum Patch { NoSpotify, NotApplied, Applied, NeedsReapply }

    public sealed record Status(bool SpotifyInstalled, string? SpotifyVersion, bool StoreSpotify, string? CliVersion, string? Latest,
                                Patch State, bool Marketplace, string? Theme)
    {
        public bool CliInstalled => CliVersion is not null;
        public bool UpdateAvailable => CliVersion is not null && Latest is not null && V(Latest) > V(CliVersion);
        private static Version V(string s) => Version.TryParse(s.TrimStart('v').Split('-')[0], out var v) ? v : new Version(0, 0);
    }

    // ------------------------------------------------------------------
    //  Estado
    // ------------------------------------------------------------------
    public static async Task<Status> ReadAsync(CancellationToken ct)
    {
        bool spotify = File.Exists(SpotifyExe);
        string? spVer = null;
        if (spotify) try { spVer = FileVersionInfo.GetVersionInfo(SpotifyExe).FileVersion; } catch { }
        bool store = !spotify && StoreSpotify();
        string? cli = null;
        if (File.Exists(Cli)) try { cli = FileVersionInfo.GetVersionInfo(Cli).ProductVersion?.Split('+')[0]; } catch { }
        if (File.Exists(Cli) && string.IsNullOrWhiteSpace(cli)) cli = await CliVersionAsync(ct) ?? "?";
        string? latest = null;
        try { latest = await LatestAsync(ct); } catch { }
        var ini = File.Exists(Config) ? await File.ReadAllLinesAsync(Config, ct) : [];
        string? Ini(string key) => ini.Select(l => l.Split('=', 2)).Where(p => p.Length == 2 && p[0].Trim() == key).Select(p => p[1].Trim()).FirstOrDefault();
        var market = (Ini("custom_apps") ?? "").Split('|', ' ').Contains("marketplace") && Directory.Exists(Path.Combine(UserData, "CustomApps", "marketplace"));
        return new Status(spotify, spVer, store, cli, latest, PatchState(), market, Ini("current_theme"));
    }

    /// <summary>Spotify parcheado = la interfaz esta descomprimida (Apps\xpui) y no hay xpui.spa original.
    /// Cuando Spotify se actualiza vuelve a dejar su xpui.spa: hay que volver a aplicar.</summary>
    public static Patch PatchState()
    {
        if (!File.Exists(SpotifyExe)) return Patch.NoSpotify;
        bool spa = File.Exists(Path.Combine(Apps, "xpui.spa"));
        bool dir = Directory.Exists(Path.Combine(Apps, "xpui"));
        if (!spa && dir) return Patch.Applied;
        if (spa && File.Exists(Cli) && File.Exists(Config) && File.ReadAllText(Config).Contains("[Backup]") && BackupVersion() is { Length: > 0 }) return Patch.NeedsReapply;
        return Patch.NotApplied;
    }

    private static string? BackupVersion()
    {
        try
        {
            var lines = File.ReadAllLines(Config);
            int i = Array.FindIndex(lines, l => l.Trim() == "[Backup]");
            if (i < 0) return null;
            return lines.Skip(i + 1).Select(l => l.Split('=', 2)).Where(p => p.Length == 2 && p[0].Trim() == "version").Select(p => p[1].Trim()).FirstOrDefault();
        }
        catch { return null; }
    }

    private static bool StoreSpotify()
    {
        try
        {
            var pk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            return Directory.Exists(pk) && Directory.EnumerateDirectories(pk, "SpotifyAB.SpotifyMusic*").Any();
        }
        catch { return false; }
    }

    private static async Task<string?> CliVersionAsync(CancellationToken ct)
    {
        try
        {
            var r = await Unelevated.RunAsync($"\"{Cli}\" -v", TimeSpan.FromSeconds(30), ct);
            return r.Output.Trim().Split('\n')[0].Trim();
        }
        catch { return null; }
    }

    private static string? _latest;
    private static DateTime _latestAt;

    public static async Task<string> LatestAsync(CancellationToken ct)
    {
        if (_latest is not null && DateTime.Now - _latestAt < TimeSpan.FromHours(3)) return _latest;
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://api.github.com/repos/spicetify/cli/releases/latest", ct));
        _latest = doc.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v');
        _latestAt = DateTime.Now;
        return _latest;
    }

    // ------------------------------------------------------------------
    //  Comandos de spicetify (como usuario normal)
    // ------------------------------------------------------------------
    /// <summary>Ejecuta uno o varios comandos de spicetify seguidos ("backup apply", "config ...").</summary>
    public static async Task<Unelevated.Result> RunAsync(CancellationToken ct, params string[] commands)
    {
        if (!File.Exists(Cli)) throw new FileNotFoundException(Cli);
        var line = string.Join(" & ", commands.Select(c => $"\"{Cli}\" {c}"));
        var r = await Unelevated.RunAsync(line, TimeSpan.FromMinutes(5), ct);
        Logger.Info(T("lg.spice.cmd", string.Join(" · ", commands), r.ExitCode));
        return r;
    }

    /// <summary>Vuelve a aplicar despues de una actualizacion de Spotify (si la copia es de otra version, se rehace).</summary>
    public static async Task<Unelevated.Result> ReapplyAsync(CancellationToken ct)
    {
        var r = await RunAsync(ct, "backup apply");
        var o = r.Output.ToLowerInvariant();
        if (r.ExitCode != 0 || o.Contains("spicetify restore") || o.Contains("mismatch") || o.Contains("is not backed up") || PatchState() != Patch.Applied)
        {
            // Copia antigua de otra version de Spotify: se borra y se vuelve a crear con la nueva
            r = await RunAsync(ct, "clear", "backup apply");
        }
        return r;
    }

    /// <summary>Instala o actualiza el programa (la ultima version de GitHub) y lo deja en el PATH del usuario.</summary>
    public static async Task InstallCliAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var ver = await LatestAsync(ct);
        var arch = RuntimeInformation.OSArchitecture switch { Architecture.Arm64 => "arm64", Architecture.X86 => "x32", _ => "x64" };
        var url = $"https://github.com/spicetify/cli/releases/download/v{ver}/spicetify-{ver}-windows-{arch}.zip";
        progress?.Report(T("sp.p.download", ver));
        var zip = Path.Combine(Path.GetTempPath(), $"spicetify-{ver}.zip");
        await File.WriteAllBytesAsync(zip, await Http.GetByteArrayAsync(url, ct), ct);
        progress?.Report(T("sp.p.extract"));
        Directory.CreateDirectory(CliDir);
        ZipFile.ExtractToDirectory(zip, CliDir, true);
        try { File.Delete(zip); } catch { }
        AddToPath(CliDir);
        Logger.Ok(T("lg.spice.installed", ver));
    }

    /// <summary>Marketplace: igual que su instalador oficial (sin preguntas: si ya tienes un tema propio, se respeta).</summary>
    public static async Task InstallMarketplaceAsync(IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report(T("sp.p.market"));
        var app = Path.Combine(UserData, "CustomApps", "marketplace");
        var theme = Path.Combine(UserData, "Themes", "marketplace");
        if (Directory.Exists(app)) Directory.Delete(app, true);
        Directory.CreateDirectory(app);
        Directory.CreateDirectory(theme);
        var zip = Path.Combine(Path.GetTempPath(), "rnx_marketplace.zip");
        await File.WriteAllBytesAsync(zip, await Http.GetByteArrayAsync("https://github.com/spicetify/marketplace/releases/latest/download/marketplace.zip", ct), ct);
        var tmp = Path.Combine(Path.GetTempPath(), "rnx_marketplace");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        ZipFile.ExtractToDirectory(zip, tmp, true);
        var src = Directory.Exists(Path.Combine(tmp, "marketplace-dist")) ? Path.Combine(tmp, "marketplace-dist") : tmp;
        CopyDir(src, app);
        try { File.Delete(zip); Directory.Delete(tmp, true); } catch { }
        await File.WriteAllBytesAsync(Path.Combine(theme, "color.ini"),
            await Http.GetByteArrayAsync("https://raw.githubusercontent.com/spicetify/marketplace/main/resources/color.ini", ct), ct);

        var cur = (await RunAsync(ct, "config current_theme")).Output.Trim().Split('\n').LastOrDefault()?.Trim() ?? "";
        var cmds = new List<string> { "config custom_apps spicetify-marketplace- -q", "config custom_apps marketplace", "config inject_css 1 replace_colors 1" };
        if (cur.Length == 0 || cur.Equals("marketplace", StringComparison.OrdinalIgnoreCase) || cur.Equals("SpicetifyDefault", StringComparison.OrdinalIgnoreCase))
            cmds.Add("config current_theme marketplace");
        await RunAsync(ct, cmds.ToArray());
        Logger.Ok(T("lg.spice.market"));
    }

    /// <summary>Deja Spotify original y borra Spicetify por completo (programa, datos y PATH).</summary>
    public static async Task UninstallAsync(CancellationToken ct)
    {
        if (File.Exists(Cli)) await RunAsync(ct, "restore");
        foreach (var d in new[] { CliDir, UserData })
            try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch (Exception ex) { Logger.Warn(T("lg.spice.fail", ex.Message)); }
        RemoveFromPath(CliDir);
        Logger.Ok(T("lg.spice.removed"));
    }

    private static void CopyDir(string src, string dst)
    {
        foreach (var d in Directory.EnumerateDirectories(src, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(dst, Path.GetRelativePath(src, d)));
        foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(dst, Path.GetRelativePath(src, f)), true);
    }

    // ---- PATH del usuario (como el instalador oficial)
    private static void AddToPath(string dir)
    {
        using var k = Registry.CurrentUser.CreateSubKey("Environment");
        var cur = k.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
        var parts = cur.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Any(p => p.TrimEnd('\\').Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) return;
        parts.Add(dir);
        k.SetValue("Path", string.Join(';', parts), RegistryValueKind.ExpandString);
        BroadcastEnv();
    }

    private static void RemoveFromPath(string dir)
    {
        using var k = Registry.CurrentUser.CreateSubKey("Environment");
        var cur = k.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
        var parts = cur.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.RemoveAll(p => p.TrimEnd('\\').Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) == 0) return;
        k.SetValue("Path", string.Join(';', parts), RegistryValueKind.ExpandString);
        BroadcastEnv();
    }

    private static void BroadcastEnv() => SendMessageTimeout((IntPtr)0xFFFF, 0x001A, IntPtr.Zero, "Environment", 0x0002, 3000, out _);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
