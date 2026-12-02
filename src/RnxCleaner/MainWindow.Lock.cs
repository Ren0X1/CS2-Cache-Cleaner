using System.Windows;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Pantalla de bloqueo: aplicar un fondo y el arreglo de Mods y arreglos.</summary>
public partial class MainWindow
{
    private void RenderLockFix()
    {
        try
        {
            var st = LockScreenFix.Read();
            LockFixState.Text = st.Broken ? T("lockfix.state.broken") : st.SystemSpotlight ? T("lockfix.state.spotlight") : T("lockfix.state.ok");
            LockFixState.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, st.Broken ? "Warn" : "Muted");
            LockFixBtn.IsEnabled = st.Broken;
        }
        catch (Exception ex) { LockFixState.Text = T("lg.fix.fail", ex.Message); }
        LockUndoBtn.Visibility = LockScreenFix.CanUndo ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void LockFix_Click(object s, RoutedEventArgs e)
    {
        if (!await Confirm(T("lockfix.title").ToUpper(Culture), T("lockfix.confirm.t"), T("lockfix.confirm.x"), T("lockfix.btn"), T("dlg.cancel"))) return;
        LockFixBtn.IsEnabled = false;
        try
        {
            await LockScreenFix.FixAsync();
            Logger.Info(T("lg.lockfix.done"));
            ShowToast(T("lockfix.done"));
        }
        catch (Exception ex) { Logger.Error(T("lg.fix.fail", ex.Message)); ShowToast(T("lg.fix.fail", ex.Message)); }
        RenderLockFix();
    }

    private void LockUndo_Click(object s, RoutedEventArgs e)
    {
        try
        {
            LockScreenFix.Undo();
            Logger.Info(T("lg.lockfix.undo"));
            ShowToast(T("lockfix.undone"));
        }
        catch (Exception ex) { Logger.Error(T("lg.fix.fail", ex.Message)); ShowToast(T("lg.fix.fail", ex.Message)); }
        RenderLockFix();
    }

    /// <summary>Fondos: aplicar a la pantalla de bloqueo (se descarga primero si hace falta).</summary>
    private async Task ApplyLockAsync(Wallpapers.Item it)
    {
        if (_wBusy) return;
        _wBusy = true;
        var prev = _wStatus.Text;
        try
        {
            string file = it.Full;
            if (it.Source != "local")
            {
                var prog = new Progress<double>(p => _wStatus.Text = T("walls.downloading", (int)(p * 100)));
                _wStatus.Text = T("walls.downloading", 0);
                file = await Wallpapers.DownloadAsync(it, prog, CancellationToken.None);
            }
            await LockScreen.SetAsync(file);
            _wStatus.Text = prev;
            Logger.Info(T("lg.wall.lock", System.IO.Path.GetFileName(file)));
            bool broken = false;
            try { broken = LockScreenFix.Read().Broken; } catch { }
            ShowToast(broken ? T("walls.lock.applied.fix") : T("walls.lock.applied"));
        }
        catch (Exception ex)
        {
            _wStatus.Text = T("walls.error", ex.Message);
            Logger.Warn(T("lg.wall.fail", ex.Message));
        }
        finally { _wBusy = false; }
    }
}
