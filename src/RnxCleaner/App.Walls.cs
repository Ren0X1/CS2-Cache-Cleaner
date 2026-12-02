using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Cambio automatico del fondo entre los favoritos, cada X tiempo, mientras RNX este abierta (tambien en la bandeja).
/// No se programa nada en Windows: si RNX se cierra, el fondo se queda como esta.
/// </summary>
public partial class App
{
    private static DispatcherTimer? _wallTimer;
    private static DateTime _wallLast = DateTime.Now;
    private static bool _wallBusy;

    public static event Action? WallChanged;

    public static void ApplyWallAuto()
    {
        var s = Shared;
        bool on = s.WallAuto && s.WallFavs.Count > 0 && !SnapMode;
        if (!on) { _wallTimer?.Stop(); _wallTimer = null; return; }
        if (_wallTimer is not null) return;
        _wallLast = DateTime.Now;
        _wallTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _wallTimer.Tick += (_, _) => { if (DateTime.Now - _wallLast >= TimeSpan.FromMinutes(Math.Max(5, Shared.WallAutoMinutes))) _ = NextWallAsync(); };
        _wallTimer.Start();
    }

    /// <summary>Pone el siguiente favorito (se descarga si hace falta).</summary>
    public static async Task NextWallAsync()
    {
        var s = Shared;
        if (_wallBusy || s.WallFavs.Count == 0) return;
        _wallBusy = true;
        _wallLast = DateTime.Now;
        try
        {
            var i = ((s.WallAutoNext % s.WallFavs.Count) + s.WallFavs.Count) % s.WallFavs.Count;
            var it = s.WallFavs[i];
            var file = await Wallpapers.DownloadAsync(it, null, CancellationToken.None);
            await Task.Run(() => Wallpapers.Apply(file, s.WallMonitor, s.WallFit));
            s.WallAutoNext = i + 1;
            s.Save();
            WallChanged?.Invoke();
        }
        catch (Exception ex) { Logger.Warn(T("lg.wall.fail", ex.Message)); }
        finally { _wallBusy = false; }
    }
}
