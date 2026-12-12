using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Win32;

namespace RnxCleaner.Core;

/// <summary>
/// Escritorio remoto con RustDesk (open source, AGPL-3.0): instala la version oficial de GitHub, muestra el ID,
/// pone una contraseña fija y conecta con el ID de otro equipo. RNX no incluye RustDesk: lo descarga al pulsar
/// el boton y usa sus opciones de linea de comandos documentadas (--silent-install, --get-id, --password, --connect).
/// </summary>
public static class RemoteDesk
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RustDesk");
    public static string Exe => Path.Combine(Dir, "rustdesk.exe");
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RustDesk";

    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner/" + Updater.Current);
        return h;
    }

    public sealed record Release(string Version, string Url);
    public sealed record Status(string? Version, string? Latest, string? Id, bool ServiceRunning)
    {
        public bool Installed => Version is not null;
        public bool UpdateAvailable => Version is not null && Latest is not null && V(Latest) > V(Version);
        private static Version V(string s) => System.Version.TryParse(s.TrimStart('v').Split('-')[0], out var v) ? v : new Version(0, 0);
    }

    public static string? InstalledVersion()
    {
        if (!File.Exists(Exe)) return null;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(UninstallKey);
            if (k?.GetValue("Version") is string v && v.Length > 0) return v;
        }
        catch { }
        try { return FileVersionInfo.GetVersionInfo(Exe).ProductVersion?.Split('+')[0]; } catch { return "?"; }
    }

    public static bool ServiceRunning()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), "query RustDesk")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000);
            return o.Contains("RUNNING", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <summary>Ultima version de Windows (x86_64 .exe) publicada en GitHub.</summary>
    public static async Task<Release> LatestAsync(CancellationToken ct)
    {
        var json = await Http.GetStringAsync("https://api.github.com/repos/rustdesk/rustdesk/releases/latest", ct);
        using var doc = JsonDocument.Parse(json);
        var tag = doc.RootElement.GetProperty("tag_name").GetString()!;
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (name.StartsWith("rustdesk-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-x86_64.exe", StringComparison.OrdinalIgnoreCase))
                return new Release(tag, a.GetProperty("browser_download_url").GetString()!);
        }
        throw new InvalidDataException("RustDesk x86_64.exe");
    }

    public static async Task<Status> ReadAsync(CancellationToken ct)
    {
        var ver = InstalledVersion();
        string? latest = null, id = null;
        try { latest = (await LatestAsync(ct)).Version; } catch { }
        if (ver is not null) try { id = await GetIdAsync(ct); } catch { }
        return new Status(ver, latest, id, ver is not null && ServiceRunning());
    }

    /// <summary>Descarga e instala (o actualiza) RustDesk en silencio, con su servicio. Necesita administrador.</summary>
    public static async Task InstallAsync(IProgress<string> step, CancellationToken ct)
    {
        step.Report("download");
        var rel = await LatestAsync(ct);
        var tmp = Path.Combine(Path.GetTempPath(), "rnx_rustdesk_" + rel.Version + ".exe");
        using (var res = await Http.GetAsync(rel.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            res.EnsureSuccessStatusCode();
            await using var fs = File.Create(tmp);
            await res.Content.CopyToAsync(fs, ct);
        }
        try
        {
            step.Report("install");
            using (var p = Process.Start(new ProcessStartInfo(tmp, "--silent-install") { UseShellExecute = false, CreateNoWindow = true }))
                if (p is not null) await p.WaitForExitAsync(ct);
            // El instalador sigue trabajando en segundo plano: se espera al ejecutable y al servicio
            for (int i = 0; i < 90 && !(File.Exists(Exe) && ServiceRunning()); i++) await Task.Delay(1000, ct);
            if (!File.Exists(Exe)) throw new IOException("RustDesk no se ha instalado");
            if (!ServiceRunning())
            {
                step.Report("service");
                await RunDetachedAsync("--install-service", ct, 90);
                for (int i = 0; i < 30 && !ServiceRunning(); i++) await Task.Delay(1000, ct);
                if (!ServiceRunning()) throw new IOException("El servicio no ha arrancado");
            }
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    public static async Task<string?> GetIdAsync(CancellationToken ct)
    {
        var (_, output) = await RunAsync("--get-id", ct, 20);
        var id = output.Trim().Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return string.IsNullOrEmpty(id) ? null : id;
    }

    /// <summary>Contraseña fija para entrar sin que nadie acepte en este PC. La escribe el usuario.</summary>
    public static async Task SetPasswordAsync(string password, CancellationToken ct)
    {
        if (password.Length < 8 || password.Any(char.IsWhiteSpace) || password.Contains('"')) throw new ArgumentException("password");
        var (code, _) = await RunAsync($"--password \"{password}\"", ct, 30);
        if (code != 0) throw new IOException("rustdesk --password: " + code);
    }

    /// <summary>
    /// Arranca o para el servicio igual que RustDesk: su "Detener servicio" (tambien el del icono de la bandeja)
    /// no lo para, lo borra (--uninstall-service) y lo marca como parado; arrancar lo vuelve a crear
    /// (--install-service). Parado no arranca con Windows y nadie puede conectarse a este PC.
    /// </summary>
    public static async Task SetServiceAsync(bool on, CancellationToken ct)
    {
        if (on && ServiceExists())
        {
            // Existe pero esta parado (por ejemplo desde services.msc): basta con arrancarlo
            await ScAsync("config RustDesk start= auto", ct);
            await ScAsync("start RustDesk", ct);
        }
        else if (on || ServiceExists()) await RunDetachedAsync(on ? "--install-service" : "--uninstall-service", ct, 90);
        for (int i = 0; i < 40 && ServiceRunning() != on; i++) await Task.Delay(500, ct);
        if (ServiceRunning() != on) throw new IOException(on ? "El servicio no ha arrancado" : "El servicio no se ha parado");
    }

    public static bool ServiceExists()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), "query RustDesk")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            p.StandardOutput.ReadToEnd(); p.WaitForExit(5000);
            return p.ExitCode == 0; // 1060 = el servicio no existe
        }
        catch { return false; }
    }

    private static async Task ScAsync(string args, CancellationToken ct)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        await p.StandardOutput.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
    }

    /// <summary>
    /// Ordenes de servicio de RustDesk: lanzan scripts de cmd y terminan con exit(0). Sin redirigir la salida (los hijos
    /// heredarian la tuberia y la espera no acabaria) y sin matar el arbol si tarda, para no cortar el script a medias.
    /// </summary>
    private static async Task RunDetachedAsync(string args, CancellationToken ct, int timeoutSec)
    {
        using var p = Process.Start(new ProcessStartInfo(Exe, args) { UseShellExecute = false, CreateNoWindow = true }) ?? throw new InvalidOperationException("rustdesk");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        try { await p.WaitForExitAsync(cts.Token); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    /// <summary>Quita RustDesk con su propio desinstalador (registro de Windows).</summary>
    public static async Task UninstallAsync(CancellationToken ct)
    {
        string? cmd = null;
        try { using var k = Registry.LocalMachine.OpenSubKey(UninstallKey); cmd = k?.GetValue("UninstallString") as string; } catch { }
        if (string.IsNullOrWhiteSpace(cmd)) { await RunAsync("--uninstall", ct, 120); return; }
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c \"{cmd}\"") { UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        await p.WaitForExitAsync(ct);
        for (int i = 0; i < 60 && File.Exists(Exe); i++) await Task.Delay(1000, ct);
    }

    private static async Task<(int code, string output)> RunAsync(string args, CancellationToken ct, int timeoutSec)
    {
        var psi = new ProcessStartInfo(Exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("rustdesk");
        var read = p.StandardOutput.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { try { p.Kill(true); } catch { } throw new TimeoutException("rustdesk " + args.Split(' ')[0]); }
        return (p.ExitCode, await read);
    }
}
