using System.Windows;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Opcion "Usar este color en Windows" (Ajustes → Apariencia).</summary>
public partial class MainWindow
{
    private void WinColorsToggle_Click(object s, RoutedEventArgs e)
    {
        _settings.WinColors = WinColorsToggle.IsChecked == true;
        _settings.Save();
        SyncWinColors();
    }

    /// <summary>
    /// Deja Windows como dice la config: con la opcion activa aplica la paleta actual (solo si ha cambiado);
    /// desactivada, restaura los colores de antes si se habian cambiado.
    /// </summary>
    private void SyncWinColors()
    {
        bool on = _settings.WinColors;
        var pal = _settings.Palette;
        _ = Task.Run(() =>
        {
            try
            {
                if (on) { if (WinColors.Applied != pal) WinColors.Apply(pal); }
                else if (WinColors.Applied is not null) WinColors.Restore();
            }
            catch (Exception ex) { Logger.Error(T("lg.wc.fail", ex.Message)); }
        });
    }
}
