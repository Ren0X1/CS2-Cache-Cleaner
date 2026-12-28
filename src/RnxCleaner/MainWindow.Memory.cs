using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using RnxCleaner.Core;

namespace RnxCleaner;

/// <summary>
/// Con la ventana en la bandeja mas de un minuto se suelta memoria: lo que las paginas vuelven a crear al abrirlas
/// (miniaturas de fondos, la lista de descargas, el texto del registro) si no son la pagina actual, y despues se le
/// devuelve a Windows la memoria que ya no se usa. Al volver a abrir RNX todo funciona igual.
/// </summary>
public partial class MainWindow
{
    private DispatcherTimer? _trimTimer;

    private void HookMemoryTrim()
    {
        _trimTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _trimTimer.Tick += (_, _) => { _trimTimer.Stop(); if (!IsVisible) TrimMemory(); };
        IsVisibleChanged += (_, _) => { _trimTimer.Stop(); if (!IsVisible && !SnapMode) _trimTimer.Start(); };
    }

    internal void TrimMemory()
    {
        try
        {
            // Solo paginas que se rehacen enteras al volver a abrirlas, y nunca la que se esta viendo
            if (PageWalls.Visibility != Visibility.Visible && _wGrid is not null)
            {
                _wCts?.Cancel();
                _wGrid.Children.Clear();
                _wItems = [];
            }
            if (PageDownloads.Visibility != Visibility.Visible)
            {
                DownloadsHost.Children.Clear();
                _dlList = null; _dlSpeed = null; _dlCount = null; _dlListKey = "";
            }
            if (PageLog.Visibility != Visibility.Visible) LogBox.Text = "";

            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            SetProcessWorkingSetSize(me.Handle, (IntPtr)(-1), (IntPtr)(-1));
            Logger.Detail("MEMORY: trimmed while in the tray");
        }
        catch (Exception ex) { Logger.Detail("MEMORY: " + ex.Message); }
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);
}
