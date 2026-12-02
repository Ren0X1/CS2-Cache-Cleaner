using System.IO;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Spicetify: cuando Spotify se actualiza solo, deja su interfaz original y se pierde la personalizacion.
/// Mientras RNX este abierta (tambien en la bandeja) se vigila la carpeta de Spotify y se vuelve a aplicar sola.
/// No se programa nada en Windows.
/// </summary>
public partial class App
{
    private static FileSystemWatcher? _spiceWatch;
    private static DispatcherTimer? _spiceTimer;
    private static bool _spiceBusy;

    /// <summary>Aviso para la ventana: (correcto, version de Spotify).</summary>
    public static event Action<bool, string>? SpiceReapplied;

    public static void ApplySpiceAuto()
    {
        bool on = Shared.SpiceAuto && !SnapMode && File.Exists(Spicetify.Cli) && Directory.Exists(Path.Combine(Spicetify.SpotifyDir, "Apps"));
        if (!on)
        {
            _spiceWatch?.Dispose(); _spiceWatch = null;
            _spiceTimer?.Stop(); _spiceTimer = null;
            return;
        }
        if (_spiceWatch is not null) return;
        _spiceWatch = new FileSystemWatcher(Path.Combine(Spicetify.SpotifyDir, "Apps"), "xpui.spa") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite, EnableRaisingEvents = true };
        _spiceWatch.Created += (_, _) => Current?.Dispatcher.BeginInvoke(() => _ = CheckSpiceAsync(TimeSpan.FromSeconds(60)));
        _spiceWatch.Renamed += (_, _) => Current?.Dispatcher.BeginInvoke(() => _ = CheckSpiceAsync(TimeSpan.FromSeconds(60)));
        // Por si la actualizacion fue con RNX cerrada: al arrancar y cada 20 minutos
        _spiceTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(20) };
        _spiceTimer.Tick += (_, _) => _ = CheckSpiceAsync(TimeSpan.Zero);
        _spiceTimer.Start();
        _ = CheckSpiceAsync(TimeSpan.FromSeconds(90));
    }

    private static async Task CheckSpiceAsync(TimeSpan wait)
    {
        if (_spiceBusy) return;
        _spiceBusy = true;
        try
        {
            // Se deja terminar al actualizador de Spotify antes de tocar nada
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            if (Spicetify.PatchState() != Spicetify.Patch.NeedsReapply) return;
            string ver = "";
            try { ver = System.Diagnostics.FileVersionInfo.GetVersionInfo(Spicetify.SpotifyExe).FileVersion ?? ""; } catch { }
            if (ver.Length > 0 && Shared.SpiceAutoDone == ver) return;   // ya se intento con esta version
            Logger.Info(T("lg.spice.update", ver));
            var r = await Spicetify.ReapplyAsync(CancellationToken.None);
            bool ok = Spicetify.PatchState() == Spicetify.Patch.Applied;
            Shared.SpiceAutoDone = ver;
            Shared.Save();
            if (ok) Logger.Ok(T("lg.spice.reapplied", ver)); else Logger.Warn(T("lg.spice.fail", r.Output.Split('\n').LastOrDefault()?.Trim() ?? ""));
            SpiceReapplied?.Invoke(ok, ver);
        }
        catch (Exception ex) { Logger.Warn(T("lg.spice.fail", ex.Message)); }
        finally { _spiceBusy = false; }
    }
}
