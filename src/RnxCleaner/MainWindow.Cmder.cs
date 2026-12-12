using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Windows → Terminal: Cmder dentro de Windows Terminal con el tema de RNX y fastfetch.</summary>
public partial class MainWindow
{
    private Cmder.Status? _cm;
    private bool _cmBusy;
    private string _cmProgress = "";

    private async Task LoadCmderAsync()
    {
        if (_cm is null) { CmderHost.Children.Clear(); CmderHost.Children.Add(new TextBlock { Text = T("cm.reading"), Style = (Style)FindResource("Sub") }); }
        try { _cm = await Task.Run(Cmder.Read); }
        catch (Exception ex) { Logger.Warn("Cmder: " + ex.Message); }
        RenderCmder();
    }

    private void RenderCmder()
    {
        CmderHost.Children.Clear();
        var st = _cm;
        if (st is null) return;

        var card = new Border { Style = (Style)FindResource("Card") };
        var sp = new StackPanel();
        string yes = T("cm.v.yes"), no = T("cm.v.no");
        sp.Children.Add(SpRow("Cmder", st.Installed ? T("cm.v.cmder", st.Version ?? "?", st.Root!) : T("cm.v.nocmder"), st.Installed ? "Ink" : "Warn"));
        sp.Children.Add(SpRow("Windows Terminal", st.TerminalSettings is null ? T("cm.v.nowt") : st.Profile ? (st.IsDefault ? T("cm.v.default") : T("cm.v.profile")) : T("cm.v.noprofile"),
                              st.TerminalSettings is null ? "Warn" : st.Profile ? "Ink" : "Muted"));
        sp.Children.Add(SpRow("fastfetch", st.Fastfetch ? yes : no, st.Fastfetch ? "Ink" : "Muted"));
        sp.Children.Add(SpRow("Fira Code Retina", st.FontInstalled ? yes : no, st.FontInstalled ? "Ink" : "Muted"));

        sp.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 14, 0, 14), Background = (Brush)FindResource("Line2") });
        var actions = new WrapPanel();
        void Btn(string text, bool primary, Func<Task> act)
        {
            var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(0, 0, 8, 8), IsEnabled = !_cmBusy };
            b.Click += async (_, _) => await act();
            actions.Children.Add(b);
        }
        if (st.TerminalSettings is null)
        {
            sp.Children.Add(Note(T("cm.n.nowt"), "Warn"));
            Btn(T("cm.b.getwt"), true, () => { OpenUrl("ms-windows-store://pdp/?ProductId=9N0DX20HK701"); return Task.CompletedTask; });
        }
        else
        {
            Btn(st.Complete ? T("cm.b.repair") : T("cm.b.install"), !st.Complete, CmderInstallAsync);
            if (st.Profile)
            {
                Btn(T("cm.b.open"), st.Complete, async () =>
                {
                    try
                    {
                        // Como usuario normal: abierta desde RNX (administrador) la terminal tambien lo seria
                        if (Unelevated.IsElevated) await Unelevated.RunAsync($"wt.exe -p \"{Cmder.ProfileGuid}\"", TimeSpan.FromSeconds(10), CancellationToken.None);
                        else Process.Start(new ProcessStartInfo("wt.exe", $"-p \"{Cmder.ProfileGuid}\"") { UseShellExecute = true });
                    }
                    catch (Exception ex) { ShowToast(ex.Message); }
                });
                Btn(T("cm.b.remove"), false, async () =>
                {
                    if (!await Confirm("CMDER", T("cm.un.t"), T("cm.un.x"), T("cm.b.remove"), T("dlg.cancel"))) return;
                    try { await Task.Run(Cmder.Uninstall); Logger.Info(T("cm.lg.removed")); ShowToast(T("cm.lg.removed")); }
                    catch (Exception ex) { ShowToast(T("cm.fail", ex.Message)); }
                    await LoadCmderAsync();
                });
            }
        }
        sp.Children.Add(actions);
        if (_cmBusy || _cmProgress.Length > 0)
        {
            var prog = new TextBlock { Text = _cmProgress, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            prog.SetResourceReference(TextBlock.ForegroundProperty, _cmBusy ? "Accent" : "Muted");
            sp.Children.Add(prog);
            if (_cmBusy) sp.Children.Add(new ProgressBar { Style = (Style)FindResource("ThinBar"), IsIndeterminate = true, Margin = new Thickness(0, 8, 0, 0) });
        }
        card.Child = sp;
        CmderHost.Children.Add(card);

        // ---- Que se instala
        var info = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0) };
        var ip = new StackPanel();
        ip.Children.Add(new TextBlock { Text = T("cm.what.t"), FontWeight = FontWeights.SemiBold });
        foreach (var k in new[] { "cm.what.1", "cm.what.2", "cm.what.3", "cm.what.4" })
            ip.Children.Add(new TextBlock { Text = "·  " + T(k), Style = (Style)FindResource("Sub"), FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        info.Child = ip;
        CmderHost.Children.Add(info);
    }

    private async Task CmderInstallAsync()
    {
        if (_cmBusy) return;
        _cmBusy = true; _cmProgress = T("cm.p.start"); RenderCmder();
        try
        {
            var p = new Progress<string>(s => { _cmProgress = T("cm.p." + s); RenderCmder(); });
            var root = await Cmder.InstallAsync(null, null, true, p, CancellationToken.None);
            Logger.Info(T("cm.lg.done", root));
            _cmProgress = T("cm.p.done");
            ShowToast(T("cm.p.done"));
        }
        catch (Exception ex)
        {
            Logger.Error(T("cm.fail", ex.Message));
            _cmProgress = T("cm.fail", ex.Message);
        }
        finally { _cmBusy = false; }
        await LoadCmderAsync();
    }

    // ---- Windows → Mods y arreglos: licencias de Office (script oficial de Microsoft)
    private async void OfficeLicense_Click(object s, RoutedEventArgs e)
    {
        if (_running) return;
        if (!await Confirm(T("dlg.warn"), T("ol.t"), T("ol.x"), T("ol.btn"), T("dlg.cancel"))) return;
        OfficeLicenseBtn.IsEnabled = false;
        try
        {
            ShowToast(T("ol.p.download"));
            var vbs = await OfficeLicense.PrepareAsync(CancellationToken.None);
            ShowToast(T("ol.p.run"));
            int code = await OfficeLicense.RunAsync(vbs, CancellationToken.None);
            Logger.Info(T("ol.lg.done", code));
            ShowToast(T("ol.done"));
        }
        catch (Exception ex) { Logger.Error(T("ol.fail", ex.Message)); ShowToast(T("ol.fail", ex.Message)); }
        finally { OfficeLicenseBtn.IsEnabled = true; }
    }

    // ---- Juegos → CS2: parametros de lanzamiento recomendados
    private void Cs2LaunchCopy_Click(object s, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Cs2LaunchBox.Text); ShowToast(T("cs2.launch.copied")); }
        catch (Exception ex) { ShowToast(ex.Message); }
    }
}
