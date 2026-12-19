using System.Windows;
using System.Windows.Controls;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

public partial class MainWindow
{
    private void RenderWuDrv()
    {
        bool on = WuDrivers.Blocked();
        WuDrvToggle.IsChecked = on;
        WuDrvState.Text = T(on ? "wud.on" : "wud.off");
        WuDrvState.SetResourceReference(TextBlock.ForegroundProperty, on ? "Good" : "Muted");
    }

    private void WuDrv_Click(object s, RoutedEventArgs e)
    {
        bool on = WuDrvToggle.IsChecked == true;
        try { WuDrivers.Set(on); _settings.WuDriversBlock = on; _settings.Save(); }
        catch (UnauthorizedAccessException) { ShowToast(T("wud.admin")); }
        catch (Exception ex) { ShowToast(T("lg.wt.fail", ex.Message)); }
        RenderWuDrv();
    }
}
