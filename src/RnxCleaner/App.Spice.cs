using System.IO;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Spicetify: cuando Spotify se actualiza solo, deja su interfaz original y se pierde la personalizacion.
/// Mientras RNX este abierta (tambien en la bandeja) se mira cada minuto si hay que volver a aplicarlo.
/// Es una comprobacion de archivos, sin coste: no se programa nada en Windows.
/// </summary>
public partial class App
{
    private static DispatcherTimer? _spiceTimer;
    private static bool _spiceBusy;
    /// <summary>Intentos con la version actual de Spotify; con otra version se empieza de cero.</summary>
    private static string _spiceTriedVer = "";
    private static int _spiceTries;
    private static DateTime _spiceNext;
    private const int SpiceMaxTries = 3;

    /// <summary>Aviso para la ventana: (correcto, version de Spotify).</summary>
    public static event Action<bool, string>? SpiceReapplied;

    public static void ApplySpiceAuto()
    {
        bool on = Shared.SpiceAuto && !SnapMode && File.Exists(Spicetify.Cli);
        if (!on) { _spiceTimer?.Stop(); _spiceTimer = null; return; }
        if (_spiceTimer is not null) return;
        _spiceTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _spiceTimer.Tick += (_, _) => _ = CheckSpiceAsync();
        _spiceTimer.Start();
        _ = CheckSpiceAsync();
    }

    private static async Task CheckSpiceAsync()
    {
        if (_spiceBusy || DateTime.Now < _spiceNext) return;
        _spiceBusy = true;
        try
        {
            if (Spicetify.PatchState() != Spicetify.Patch.NeedsReapply) return;
            // Con la interfaz recien escrita, el actualizador de Spotify puede no haber terminado: se espera al minuto siguiente
            var spa = Path.Combine(Spicetify.SpotifyDir, "Apps", "xpui.spa");
            if (DateTime.Now - File.GetLastWriteTime(spa) < TimeSpan.FromSeconds(60)) return;
            string ver = "";
            try { ver = System.Diagnostics.FileVersionInfo.GetVersionInfo(Spicetify.SpotifyExe).FileVersion ?? ""; } catch { }
            if (ver != _spiceTriedVer) { _spiceTriedVer = ver; _spiceTries = 0; }
            if (_spiceTries >= SpiceMaxTries) return;   // ya se ha intentado con esta version; queda el boton de la pagina
            _spiceTries++;
            Logger.Info(T("lg.spice.update", ver));
            var r = await Spicetify.ReapplyAsync(CancellationToken.None);
            bool ok = Spicetify.PatchState() == Spicetify.Patch.Applied;
            if (ok) { Shared.SpiceAutoDone = ver; Shared.Save(); Logger.Ok(T("lg.spice.reapplied", ver)); }
            else
            {
                Logger.Warn(T("lg.spice.fail", r.Output.Split('\n').LastOrDefault()?.Trim() ?? ""));
                _spiceNext = DateTime.Now.AddMinutes(3);
            }
            // Se avisa del exito y del ultimo intento fallido, no de cada reintento
            if (ok || _spiceTries >= SpiceMaxTries) SpiceReapplied?.Invoke(ok, ver);
        }
        catch (Exception ex) { Logger.Warn(T("lg.spice.fail", ex.Message)); _spiceNext = DateTime.Now.AddMinutes(3); }
        finally { _spiceBusy = false; }
    }

    /// <summary>Al aplicar a mano desde la pagina se puede volver a intentar solo con la misma version.</summary>
    public static void ResetSpiceTries() { _spiceTries = 0; _spiceNext = DateTime.MinValue; }
}
