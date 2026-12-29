using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace RnxCleaner.Core;

/// <summary>
/// Herramientas → Descargas: Prism (github.com/FortoGraphy/prism-download-manager, MIT), un gestor de descargas libre
/// en lugar de Internet Download Manager. RNX instala el Prism oficial (comprobando su SHA256), lo abre siempre sin
/// administrador y lo maneja con su ayudante de linea de comandos (prism-native-host --json). Nada de su codigo va
/// dentro de RNX y RNX nunca activa por su cuenta el permiso de Prism para que otros programas lo controlen.
/// </summary>
public static class PrismDm
{
    public const string Repo = "FortoGraphy/prism-download-manager";
    public const string ChromeStore = "https://chromewebstore.google.com/detail/prism-download-manager/mmcdeiglkbfbicdjboocmhehodogilfl";
    public const string FirefoxStore = "https://addons.mozilla.org/firefox/addon/prism-download-manager/";
    private const string ChromeExtId = "mmcdeiglkbfbicdjboocmhehodogilfl";
    private const string IdmExtId = "ngpampappnmepgilojfohadhhmbhlaek";   // IDM Integration Module

    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner/" + Updater.Current);
        return h;
    }

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Prism");
    public static string Exe => Path.Combine(Dir, "prism.exe");
    public static string Host => Path.Combine(Dir, "prism-native-host.exe");
    public static bool Installed => File.Exists(Exe) && File.Exists(Host);

    public static string? InstalledVersion()
    {
        if (!File.Exists(Exe)) return null;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(Exe);
            return (v.ProductVersion ?? v.FileVersion)?.Split('+')[0].Trim();
        }
        catch { return null; }
    }

    public static bool Running => Process.GetProcessesByName("prism").Any(p => { try { return string.Equals(p.MainModule?.FileName, Exe, StringComparison.OrdinalIgnoreCase); } catch { return true; } finally { p.Dispose(); } });

    // ================================================================== version publicada

    public sealed record Release(string Version, string SetupUrl, string SumsUrl, string SetupName);
    private static (Release Rel, DateTime At)? _latest;

    /// <summary>Ultima version en GitHub (se guarda 30 minutos para no gastar el limite de la API).</summary>
    public static async Task<Release> LatestAsync(CancellationToken ct)
    {
        if (_latest is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(30)) return c.Rel;
        var json = await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = (root.TryGetProperty("tag_name", out var t) ? t.GetString() : null) ?? throw new InvalidDataException("Prism tag");
        string? setup = null, setupName = null, sums = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                if (name.EndsWith("_x64-setup.exe", StringComparison.OrdinalIgnoreCase)) { setup = url; setupName = name; }
                else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) sums = url;
            }
        if (setup is null || sums is null || setupName is null) throw new InvalidDataException("Prism x64-setup.exe / SHA256SUMS.txt");
        var rel = new Release(tag.TrimStart('v'), setup, sums, setupName);
        _latest = (rel, DateTime.UtcNow);
        return rel;
    }

    public static bool Newer(string? latest, string? installed) =>
        latest is not null && installed is not null && AppVer.Parse(latest) is { } l && AppVer.Parse(installed) is { } i && l.CompareTo(i) > 0;

    /// <summary>SHA256 que da SHA256SUMS.txt para un archivo ("hash  nombre" o "hash *nombre").</summary>
    internal static string? SumFor(string sums, string file)
    {
        foreach (var line in sums.Split('\n'))
        {
            var parts = line.Trim().Split((char[])[' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[1].Trim().TrimStart('*').Equals(file, StringComparison.OrdinalIgnoreCase) && parts[0].Length == 64)
                return parts[0].ToLowerInvariant();
        }
        return null;
    }

    // ================================================================== instalar, actualizar, quitar

    /// <summary>Descarga el instalador oficial, comprueba su SHA256 y lo instala en el usuario (sin administrador).</summary>
    public static async Task InstallAsync(IProgress<string> step, CancellationToken ct)
    {
        step.Report("download");
        var rel = await LatestAsync(ct);
        var dir = Path.Combine(Path.GetTempPath(), "rnx_prism_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, rel.SetupName);
        try
        {
            using (var res = await Http.GetAsync(rel.SetupUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                await using var fs = File.Create(file);
                await res.Content.CopyToAsync(fs, ct);
            }
            step.Report("verify");
            var expected = SumFor(await Http.GetStringAsync(rel.SumsUrl, ct), rel.SetupName) ?? throw new InvalidDataException("SHA256SUMS");
            string got;
            await using (var fs = File.OpenRead(file)) got = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct));
            if (got != expected) throw new InvalidDataException("SHA256 no coincide");
            Logger.Info($"PRISM: installer {rel.SetupName} verified (SHA256 {got[..12]}…)");

            step.Report("install");
            bool wasRunning = Running;
            var r = await Unelevated.RunAsync($"\"{file}\" /S", TimeSpan.FromMinutes(5), ct);
            for (int i = 0; i < 30 && !Installed; i++) await Task.Delay(500, ct);
            if (!Installed) throw new IOException("Prism no se ha instalado (" + r.ExitCode + ")");
            Logger.Info("PRISM: installed " + InstalledVersion());
            if (wasRunning) await StartAsync(ct);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    public static async Task UninstallAsync(CancellationToken ct)
    {
        var un = Path.Combine(Dir, "uninstall.exe");
        if (!File.Exists(un)) return;
        foreach (var p in Process.GetProcessesByName("prism")) { try { if (string.Equals(p.MainModule?.FileName, Exe, StringComparison.OrdinalIgnoreCase)) p.Kill(); } catch { } finally { p.Dispose(); } }
        await Unelevated.RunAsync($"\"{un}\" /S", TimeSpan.FromMinutes(3), ct);
        for (int i = 0; i < 30 && File.Exists(Exe); i++) await Task.Delay(500, ct);
        Logger.Info("PRISM: uninstalled");
    }

    /// <summary>Abre Prism en segundo plano, siempre con el usuario normal (nunca como administrador).</summary>
    public static async Task StartAsync(CancellationToken ct)
    {
        if (!Installed || Running) return;
        await Unelevated.RunAsync($"start \"\" \"{Exe}\" --background", TimeSpan.FromSeconds(20), ct);
        for (int i = 0; i < 40 && !Running; i++) await Task.Delay(250, ct);
        await Task.Delay(800, ct);   // su servidor interno tarda un momento en contestar
    }

    /// <summary>
    /// Para Prism: primero pausa las descargas (asi guarda donde iba) y luego cierra prism.exe y lo que haya abierto
    /// (yt-dlp, ffmpeg). Prism esta hecho para seguir donde lo dejo aunque se cierre de golpe.
    /// </summary>
    public static async Task StopAsync(CancellationToken ct)
    {
        if (!Running) return;
        try { await CallAsync(["pause", "--all"], ct, start: false); await Task.Delay(1200, ct); } catch { }
        _stopping = true;
        try
        {
        // Se espera a que acabe cualquier orden que ya estuviera en marcha (la lista se pide cada segundo y medio)
        for (int i = 0; i < 120 && Volatile.Read(ref _inFlight) > 0; i++) await Task.Delay(100, ct);
        foreach (var p in Process.GetProcessesByName("prism"))
        {
            try { if (string.Equals(p.MainModule?.FileName, Exe, StringComparison.OrdinalIgnoreCase)) p.Kill(entireProcessTree: true); }
            catch (Exception ex) { Logger.Detail("PRISM: " + ex.Message); }
            finally { p.Dispose(); }
        }
        for (int i = 0; i < 20 && Running; i++) await Task.Delay(250, ct);
        }
        finally { _stopping = false; }
        Logger.Info("PRISM: stopped from RNX");
    }

    // ================================================================== arrancar con Windows

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>
    /// Si Prism arranca con Windows. Se mira igual que el Administrador de tareas: la entrada "Prism" de Run y su
    /// estado en StartupApproved (02 = activado, 03 = desactivado por el usuario).
    /// </summary>
    public static bool StartsWithWindows()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (run?.GetValue("Prism") is not string) return false;
            using var ap = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return ap?.GetValue("Prism") is not byte[] b || b.Length == 0 || (b[0] & 1) == 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// Activa o desactiva el arranque con Windows como lo hace el Administrador de tareas. Prism respeta que el usuario
    /// lo haya desactivado ahi y no lo vuelve a poner por su cuenta.
    /// </summary>
    public static void SetStartsWithWindows(bool on)
    {
        if (on)
        {
            using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
                if (run.GetValue("Prism") is not string) run.SetValue("Prism", "\"" + Exe + "\" --background");
            using var ap = Registry.CurrentUser.CreateSubKey(ApprovedKey);
            ap.SetValue("Prism", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        }
        else
        {
            var data = new byte[12];
            data[0] = 3;
            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
            using var ap = Registry.CurrentUser.CreateSubKey(ApprovedKey);
            ap.SetValue("Prism", data, RegistryValueKind.Binary);
        }
        Logger.Info("PRISM: start with Windows " + (on ? "on" : "off"));
    }

    /// <summary>Ventana de Prism al frente.</summary>
    public static async Task ShowAsync(CancellationToken ct)
    {
        if (!Running) await Unelevated.RunAsync($"start \"\" \"{Exe}\"", TimeSpan.FromSeconds(20), ct);
        else await CallAsync(["open"], ct, start: false);
    }

    // ================================================================== control (prism-native-host --json)

    public enum Fail { None, NotInstalled, Stopped, Disabled, Error }
    public sealed record Reply(Fail Fail, JsonElement Data, string Message);

    /// <summary>
    /// Una orden al ayudante de Prism. Con Prism cerrado no se hace nada (Stopped) salvo que se pida abrirlo: RNX no
    /// arranca Prism por su cuenta, y si lo abre es sin admin (si no, el ayudante lo abriria como administrador).
    /// </summary>
    public static async Task<Reply> CallAsync(string[] args, CancellationToken ct, bool start = false)
    {
        if (!Installed) return new(Fail.NotInstalled, default, "");
        // Mientras se para no sale ninguna orden: si una llega con Prism a medio cerrar, el ayudante lo vuelve a abrir
        if (_stopping) return new(Fail.Stopped, default, "");
        Interlocked.Increment(ref _inFlight);
        try { return await CallCoreAsync(args, ct, start); }
        finally { Interlocked.Decrement(ref _inFlight); }
    }

    private static HashSet<int> PrismPids()
    {
        var set = new HashSet<int>();
        foreach (var x in Process.GetProcessesByName("prism")) { set.Add(x.Id); x.Dispose(); }
        return set;
    }

    private static bool CloseRelaunched(HashSet<int> before, int helper)
    {
        bool closed = false;
        foreach (var x in Process.GetProcessesByName("prism"))
        {
            try
            {
                if (before.Contains(x.Id)) continue;
                using var q = new System.Management.ManagementObjectSearcher($"SELECT ParentProcessId FROM Win32_Process WHERE ProcessId={x.Id}");
                foreach (var m in q.Get())
                    if (Convert.ToInt32(m["ParentProcessId"]) == helper)
                    {
                        x.Kill(entireProcessTree: true);
                        closed = true;
                        Logger.Info("PRISM: closed it again (the helper reopened it while reading the list)");
                    }
            }
            catch (Exception ex) { Logger.Detail("PRISM: " + ex.Message); }
            finally { x.Dispose(); }
        }
        return closed;
    }

    private static volatile bool _stopping;
    private static int _inFlight;

    private static async Task<Reply> CallCoreAsync(string[] args, CancellationToken ct, bool start)
    {
        if (!Running)
        {
            if (!start) return new(Fail.Stopped, default, "");
            await StartAsync(ct);
            if (!Running) return new(Fail.Error, default, "Prism no arranca");
        }
        var psi = new ProcessStartInfo(Host) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                                               StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Dir };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--json");
        var outp = new StringBuilder();
        var errp = new StringBuilder();
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (outp) outp.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (errp) errp.AppendLine(e.Data); };
        var before = start ? null : PrismPids();
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        // Se mira la salida del proceso y no el final de su salida: si el ayudante abriera Prism, este heredaria la tuberia
        var end = DateTime.UtcNow.AddSeconds(25);
        while (!p.HasExited)
        {
            if (DateTime.UtcNow > end) { try { p.Kill(); } catch { } return new(Fail.Error, default, "timeout"); }
            await Task.Delay(60, ct);
        }
        await Task.Delay(60, ct);
        // Si Prism se cerro justo mientras se pedia la lista, el ayudante lo vuelve a abrir (no tiene opcion para evitarlo).
        // RNX no lo abre por su cuenta: un Prism nuevo hijo de este ayudante se cierra al momento.
        if (before is not null && CloseRelaunched(before, p.Id)) return new(Fail.Stopped, default, "");
        string o, e;
        lock (outp) o = outp.ToString();
        lock (errp) e = errp.ToString();
        if (e.Contains("MCP & CLI", StringComparison.Ordinal) || o.Contains("\"disabled\"", StringComparison.Ordinal)) return new(Fail.Disabled, default, "");
        try
        {
            var brace = o.IndexOf('{');
            if (brace >= 0) return new(Fail.None, JsonDocument.Parse(o[brace..]).RootElement.Clone(), "");
        }
        catch (JsonException) { }
        var msg = (e.Length > 0 ? e : o).Trim();
        if (msg.StartsWith("Prism: ", StringComparison.Ordinal)) msg = msg[7..];
        return new(Fail.Error, default, msg.Split('\n')[0].Trim());
    }

    public sealed record Download(string Id, string Name, string Url, string Kind, string Status, double? Percent, long Downloaded, long? Size,
                                  double Speed, long? Eta, string? Detail, string? Folder, string? Path, string? Error, DateTime? Added, DateTime? Finished);

    internal static Download ParseDownload(JsonElement d)
    {
        static string? S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static double? D(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        static DateTime? T(JsonElement e, string n)
        {
            if (!e.TryGetProperty(n, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number) { var x = v.GetDouble(); return (x > 1e11 ? DateTimeOffset.FromUnixTimeMilliseconds((long)x) : DateTimeOffset.FromUnixTimeSeconds((long)x)).LocalDateTime; }
            return v.ValueKind == JsonValueKind.String && DateTime.TryParse(v.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : null;
        }
        var path = S(d, "path");
        var name = S(d, "fileName") is { Length: > 0 } fn ? fn : path is not null ? System.IO.Path.GetFileName(path) : S(d, "url") ?? "?";
        return new(S(d, "id") ?? "", name, S(d, "url") ?? "", S(d, "kind") ?? "", S(d, "status") ?? "", D(d, "percent"), (long)(D(d, "downloaded") ?? 0),
                   D(d, "size") is { } sz ? (long)sz : null, D(d, "speed") ?? 0, D(d, "etaSeconds") is { } eta ? (long)eta : null, S(d, "detail"),
                   S(d, "folder"), path, S(d, "error"), T(d, "addedAt"), T(d, "finishedAt"));
    }

    public static List<Download> ParseList(JsonElement j) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty("downloads", out var a) && a.ValueKind == JsonValueKind.Array ? [.. a.EnumerateArray().Select(ParseDownload)] : [];

    public static long TotalBytes(JsonElement stats) =>
        stats.ValueKind == JsonValueKind.Object && stats.TryGetProperty("statistics", out var s) && s.TryGetProperty("total", out var t)
        && t.TryGetProperty("bytes", out var b) && b.ValueKind == JsonValueKind.Number ? b.GetInt64() : 0;

    // Estados de Prism (prism-core model.rs): idle, queued, connecting, downloading, retrying, paused, processing, completed, failed
    public static bool Active(string status) => status is "connecting" or "downloading" or "retrying" or "processing";
    public static bool Finished(string status) => status is "completed";
    public static bool Failed(string status) => status is "failed";
    public static bool Paused(string status) => status is "paused" or "idle";
    public static bool Waiting(string status) => status is "queued";

    // ================================================================== navegadores y la extension

    public sealed record Browser(string Name, string? ExePath, bool HasPrism, bool HasIdm, bool Firefox);

    /// <summary>Navegadores instalados y si tienen la extension de Prism (y la de IDM) en algun perfil.</summary>
    public static List<Browser> Browsers()
    {
        var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var ra = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var list = new List<Browser>();
        void Chromium(string name, string userData, string exeName)
        {
            if (!Directory.Exists(userData)) return;
            bool Has(string id)
            {
                try { return Directory.EnumerateDirectories(userData).Any(p => Directory.Exists(System.IO.Path.Combine(p, "Extensions", id))); }
                catch { return false; }
            }
            list.Add(new(name, ExeOf(exeName), Has(ChromeExtId), Has(IdmExtId), false));
        }
        Chromium("Google Chrome", System.IO.Path.Combine(la, "Google", "Chrome", "User Data"), "chrome.exe");
        Chromium("Microsoft Edge", System.IO.Path.Combine(la, "Microsoft", "Edge", "User Data"), "msedge.exe");
        Chromium("Brave", System.IO.Path.Combine(la, "BraveSoftware", "Brave-Browser", "User Data"), "brave.exe");
        Chromium("Vivaldi", System.IO.Path.Combine(la, "Vivaldi", "User Data"), "vivaldi.exe");
        Chromium("Opera", System.IO.Path.Combine(ra, "Opera Software", "Opera Stable"), "opera.exe");
        // Opera guarda el perfil en la propia carpeta (sin subcarpetas de perfil)
        if (list.FirstOrDefault(b => b.Name == "Opera") is { } op)
        {
            var root = System.IO.Path.Combine(ra, "Opera Software", "Opera Stable", "Extensions");
            list[list.IndexOf(op)] = op with { HasPrism = op.HasPrism || Directory.Exists(System.IO.Path.Combine(root, ChromeExtId)), HasIdm = op.HasIdm || Directory.Exists(System.IO.Path.Combine(root, IdmExtId)) };
        }
        var ff = System.IO.Path.Combine(ra, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(ff))
        {
            bool prism = false, idm = false;
            try
            {
                foreach (var prof in Directory.EnumerateDirectories(ff))
                {
                    var ej = System.IO.Path.Combine(prof, "extensions.json");
                    if (!File.Exists(ej)) continue;
                    var t = File.ReadAllText(ej);
                    prism |= t.Contains("Prism Download Manager", StringComparison.OrdinalIgnoreCase) || t.Contains("prism-download-manager", StringComparison.OrdinalIgnoreCase);
                    idm |= t.Contains("mozilla_cc3@internetdownloadmanager.com", StringComparison.OrdinalIgnoreCase) || t.Contains("IDM Integration", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { }
            list.Add(new("Firefox", ExeOf("firefox.exe"), prism, idm, true));
        }
        return list;
    }

    /// <summary>Ruta del navegador segun "App Paths" del registro.</summary>
    private static string? ExeOf(string exe)
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            try
            {
                using var k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                if (k?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
            }
            catch { }
        return null;
    }

    /// <summary>Abre la pagina de la extension en ese navegador (con el usuario normal).</summary>
    public static async Task OpenStoreAsync(Browser b, CancellationToken ct)
    {
        var url = b.Firefox ? FirefoxStore : ChromeStore;
        if (b.ExePath is { } exe) await Unelevated.RunAsync($"start \"\" \"{exe}\" \"{url}\"", TimeSpan.FromSeconds(20), ct);
        else await Unelevated.RunAsync($"start \"\" \"{url}\"", TimeSpan.FromSeconds(20), ct);
    }

    // ================================================================== Internet Download Manager

    /// <summary>Desinstalador de IDM si esta instalado (null si no).</summary>
    public static string? IdmUninstaller()
    {
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            try
            {
                using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var k = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Internet Download Manager");
                if (k?.GetValue("UninstallString") is string u && u.Length > 0) return u;
            }
            catch { }
        return null;
    }

    public static bool IdmInstalled()
    {
        if (IdmUninstaller() is not null) return true;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\DownloadManager");
            return k?.GetValue("ExePath") is string p && File.Exists(p);
        }
        catch { return false; }
    }

    /// <summary>Abre el desinstalador de IDM (con su propia ventana: el usuario decide alli).</summary>
    public static void UninstallIdm()
    {
        var u = IdmUninstaller();
        if (u is null) return;
        string file = u, args = "";
        if (u.StartsWith('"')) { var end = u.IndexOf('"', 1); file = u[1..end]; args = u[(end + 1)..].Trim(); }
        else if (u.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is var i and > 0) { file = u[..(i + 4)]; args = u[(i + 4)..].Trim(); }
        Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
        Logger.Info("PRISM: opened the IDM uninstaller");
    }
}
