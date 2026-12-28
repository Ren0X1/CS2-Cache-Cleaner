using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Mantenimiento > Windows 26H2: por que no llega la actualizacion y prepararla por Windows Update.</summary>
public partial class MainWindow
{
    internal WinUpgrade.Info? _winUpDemo;   // capturas (--snap winup*): datos inventados

    /// <summary>Al abrir RNX: la bolita si falta la 26H2, y si ya se actualizo, quitar la fijacion que puso RNX.</summary>
    private async Task WinUpStartupAsync()
    {
        bool need = await Task.Run(() => { WinUpgrade.CleanupIfDone(); return WinUpgrade.NeedsUpgrade(); });
        WinUpBadge.Visibility = need ? Visibility.Visible : Visibility.Collapsed;
        UpdateGroupBadges();
    }

    private async Task LoadWinUpAsync()
    {
        WinUpBody.Children.Clear();
        WinUpBody.Children.Add(Txt(T("wup.checking"), 13.5, "Muted"));
        WinUpgrade.Info info;
        try { info = _winUpDemo ?? await Task.Run(WinUpgrade.Read); }
        catch (Exception ex) { WinUpBody.Children.Clear(); WinUpBody.Children.Add(Txt(ex.Message, 13.5, "Warn", wrap: true)); return; }
        RenderWinUp(info);
    }

    private void RenderWinUp(WinUpgrade.Info i)
    {
        WinUpBody.Children.Clear();
        WinUpBadge.Visibility = i.UpToDate ? Visibility.Collapsed : Visibility.Visible;
        UpdateGroupBadges();

        // Estado
        var head = new StackPanel();
        var ver = (i.Win11 ? "Windows 11" : "Windows 10") + (i.Display.Length > 0 ? " " + i.Display : "");
        head.Children.Add(Txt(T("wup.now", ver, i.Build), 20, bold: true));
        head.Children.Add(Txt(i.UpToDate ? T("wup.ok") : T(i.Win11 ? "wup.avail" : "wup.avail10"), 13.5, i.UpToDate ? "Accent" : "Muted", wrap: true));
        WinUpBody.Children.Add(Card(head, 0));
        if (i.UpToDate) return;

        // Comprobaciones
        var checks = new StackPanel();
        void Row(bool? good, string text, string? sub = null)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            var icon = new TextBlock { Text = good switch { true => "\uE73E", false => "\uE7BA", null => "\uE946" }, Style = (Style)FindResource("Icon"), FontSize = 14,
                                       VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 12, 0) };
            icon.SetResourceReference(TextBlock.ForegroundProperty, good switch { true => "Good", false => "Warn", null => "Muted" });
            DockPanel.SetDock(icon, Dock.Left);
            dp.Children.Add(icon);
            var sp = new StackPanel();
            sp.Children.Add(Txt(text, 13.5, wrap: true));
            if (sub is not null) sp.Children.Add(Txt(sub, 12, "Muted", wrap: true));
            dp.Children.Add(sp);
            checks.Children.Add(dp);
        }
        checks.Children.Add(Txt(T("wup.checks"), 15, bold: true));
        if (i.PinnedOld) Row(false, T("wup.pin.old", i.PinnedTo), T("wup.pin.old.x"));
        else if (i.PinnedTo is not null) Row(true, T(WinUpgrade.Prepared ? "wup.pin.rnx" : "wup.pin.target"), WinUpgrade.Prepared ? T("wup.pin.rnx.x") : null);
        else Row(true, T("wup.pin.none"));
        if (i.CpuOrTpmRed) Row(false, T("wup.red", string.Join(", ", i.Red)), T("wup.red.x"));
        else Row(true, T("wup.red.none"));
        Row(i.Tpm2, i.Tpm2 switch { true => T("wup.tpm.ok"), false => T("wup.tpm.no"), null => T("wup.tpm.unknown") });
        Row(i.SecureBoot == true ? true : null, T(i.SecureBoot == true ? "wup.sb.on" : "wup.sb.off"));
        bool space = i.FreeBytes >= 30L * 1024 * 1024 * 1024;
        Row(space, T(space ? "wup.space.ok" : "wup.space.low", Sys.FormatBytes(i.FreeBytes)));
        WinUpBody.Children.Add(Card(checks, 14));

        // Que hacer
        var act = new StackPanel();
        act.Children.Add(Txt(T("wup.how"), 15, bold: true));
        act.Children.Add(Txt(T("wup.how.x"), 13, "Muted", wrap: true));
        ((FrameworkElement)act.Children[^1]).Margin = new Thickness(0, 4, 0, 12);
        CheckBox? bypass = null;
        if ((i.CpuOrTpmRed || i.Tpm2 == false) && !i.Bypass)
        {
            bypass = new CheckBox { Content = T("wup.bypass"), Margin = new Thickness(0, 0, 0, 4) };
            act.Children.Add(bypass);
            act.Children.Add(Txt(T("wup.bypass.x"), 12, "Muted", wrap: true));
            ((FrameworkElement)act.Children[^1]).Margin = new Thickness(26, 0, 0, 12);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (!WinUpgrade.Prepared)
        {
            var prep = new Button { Style = (Style)FindResource("PrimaryButton"), Content = T("wup.prepare") };
            prep.Click += async (_, _) => await PrepareWinUpAsync(bypass?.IsChecked == true);
            buttons.Children.Add(prep);
        }
        else
        {
            var open = new Button { Style = (Style)FindResource("PrimaryButton"), Content = T("wup.open"), Margin = new Thickness(0, 0, 8, 0) };
            open.Click += (_, _) => WinUpgrade.OpenWindowsUpdate();
            buttons.Children.Add(open);
            var undo = new Button { Style = (Style)FindResource("GhostButton"), Content = T("wup.undo") };
            undo.Click += async (_, _) =>
            {
                if (!await Confirm(T("nav.winup").ToUpper(Culture), T("wup.undo.t"), T("wup.undo.x"), T("wup.undo"), T("dlg.cancel"))) return;
                try { WinUpgrade.Undo(Registry.LocalMachine, WinUpgrade.SavedFile, upgraded: false); Logger.Info(T("lg.wup.undone")); ShowToast(T("wup.undone")); }
                catch (Exception ex) { Logger.Error(T("lg.wup.fail", ex.Message)); ShowToast(T("lg.wup.fail", ex.Message)); }
                await LoadWinUpAsync();
            };
            buttons.Children.Add(undo);
        }
        act.Children.Add(buttons);
        act.Children.Add(Txt(T("wup.fail.x"), 12, "Faint", wrap: true));
        ((FrameworkElement)act.Children[^1]).Margin = new Thickness(0, 12, 0, 0);
        WinUpBody.Children.Add(Card(act, 14));
    }

    private async Task PrepareWinUpAsync(bool allowUnsupported)
    {
        if (!await Confirm(T("nav.winup").ToUpper(Culture), T("wup.dlg.t"), T(allowUnsupported ? "wup.dlg.x.bypass" : "wup.dlg.x"), T("wup.prepare"), T("dlg.cancel"))) return;
        try
        {
            WinUpgrade.Prepare(Registry.LocalMachine, WinUpgrade.SavedFile, allowUnsupported);
            Logger.Ok(T("lg.wup.prepared", allowUnsupported ? T("wup.log.bypass") : ""));
            WinUpgrade.OpenWindowsUpdate();
            ShowToast(T("wup.prepared"));
        }
        catch (Exception ex) { Logger.Error(T("lg.wup.fail", ex.Message)); ShowToast(T("lg.wup.fail", ex.Message)); }
        await LoadWinUpAsync();
    }
}
