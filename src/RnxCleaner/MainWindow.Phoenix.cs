using System.Windows;
using System.Windows.Controls;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Windows → Discord (Discord Phoenix y Sunbird).</summary>
public partial class MainWindow
{
    private Phoenix.Status? _dx;
    private bool _dxBusy, _dxSun;
    private string _dxProgress = "";
    private TextBlock? _dxLine;

    private async Task LoadPhoenixAsync()
    {
        if (_dx is null) { DiscordHost.Children.Clear(); DiscordHost.Children.Add(new TextBlock { Text = T("dx.reading"), Style = (Style)FindResource("Sub") }); }
        try { _dx = await Phoenix.ReadAsync(CancellationToken.None); }
        catch (Exception ex) { Logger.Warn(T("lg.dx.fail", ex.Message)); }
        RenderPhoenix();
    }

    private void RenderPhoenix()
    {
        DiscordHost.Children.Clear();
        _dxLine = null;
        if (_dx is not { } st) return;

        // ---- Discord Phoenix
        var (card, sp, actions) = DxCard("Discord Phoenix", T("dx.phoenix.sub"));
        sp.Children.Add(SpRow(T("sp.l.state"), !st.Installed ? T("sp.v.nocli") : st.UpdateAvailable ? T("sp.v.cliupd", st.Version!, st.Latest!.Version) : st.Latest is null ? st.Version! : T("sp.v.cli", st.Version!),
            st.UpdateAvailable ? "Warn" : st.Installed ? "ok" : "Muted"));
        if (st.Latest is null) sp.Children.Add(Note(T("dx.offline"), "Warn"));
        if (st.Latest is { } b && (!st.Installed || st.UpdateAvailable))
        {
            var text = st.Installed ? T("sp.b.update", b.Version) : T("dx.b.install", b.Size / 1_000_000);
            DxBtn(actions, text, true, async () => { if (await DxClosed()) await DxDo(false, st.Installed ? text : T("dx.b.installshort"), Phoenix.InstallAsync); });
        }
        if (st.Installed && !st.SunbirdInstalled)
            DxBtn(actions, T("dx.b.open"), false, () => DxDo(false, T("dx.b.open"), (_, ct) => Phoenix.OpenAsync(true, ct)));
        if (st.Installed)
            DxBtn(actions, T("dx.b.uninstall"), false, async () =>
            {
                if (await Confirm("DISCORD PHOENIX", T("dx.un.t"), T("dx.un.x"), T("dx.b.uninstall"), T("dlg.cancel")))
                    await DxDo(false, T("dx.b.uninstall"), (_, ct) => Phoenix.UninstallAsync(ct));
            });
        DxEnd(sp, actions, false);
        DiscordHost.Children.Add(card);

        // ---- Sunbird
        (card, sp, actions) = DxCard("Sunbird", T("dx.sunbird.sub"));
        card.Margin = new Thickness(0, 16, 0, 0);
        sp.Children.Add(SpRow(T("sp.l.state"), st.SunbirdVersion ?? T("sp.v.nocli"), st.SunbirdInstalled ? "ok" : "Muted"));
        var risk = Note(T("dx.risk"), "Warn");
        risk.Margin = new Thickness(0, 8, 0, 0);
        sp.Children.Add(risk);
        if (st.SunbirdInstalled)
        {
            if (st.Installed)
            {
                DxBtn(actions, T("dx.b.opensun"), true, () => DxDo(true, T("dx.b.opensun"), (_, ct) => Phoenix.OpenAsync(true, ct)));
                DxBtn(actions, T("dx.b.noplug"), false, () => DxDo(true, T("dx.b.noplug"), (_, ct) => Phoenix.OpenAsync(false, ct)));
            }
            DxBtn(actions, T("dx.b.uninstall"), false, async () =>
            {
                if (await Confirm("SUNBIRD", T("dx.sun.un.t"), T("dx.sun.un.x"), T("dx.b.uninstall"), T("dlg.cancel")))
                    await DxDo(true, T("dx.b.uninstall"), (_, ct) => Phoenix.UninstallSunbirdAsync(ct));
            });
        }
        else if (st.Installed)
            DxBtn(actions, T("dx.b.sunbird"), true, async () =>
            {
                if (await Confirm("SUNBIRD", T("dx.sun.t"), T("dx.sun.x"), T("dx.b.sunbird"), T("dlg.cancel")))
                    await DxDo(true, T("dx.b.sunbird"), Phoenix.InstallSunbirdAsync);
            });
        if (!st.Installed) sp.Children.Add(new TextBlock { Text = T("dx.needphoenix"), FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
        DxBtn(actions, "sunbird.tools", false, () => { OpenUrl("https://sunbird.tools/"); return Task.CompletedTask; });
        DxEnd(sp, actions, true);
        DiscordHost.Children.Add(card);

        DiscordHost.Children.Add(new TextBlock { Text = T("dx.credit"), Style = (Style)FindResource("Sub"), FontSize = 11.5, Margin = new Thickness(0, 18, 0, 0), TextWrapping = TextWrapping.Wrap });
    }

    private (Border Card, StackPanel Body, WrapPanel Actions) DxCard(string title, string sub)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("H2") });
        sp.Children.Add(new TextBlock { Text = sub, Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 4, 0, 12), TextWrapping = TextWrapping.Wrap });
        return (new Border { Style = (Style)FindResource("Card"), Child = sp }, sp, new WrapPanel { Margin = new Thickness(0, 14, 0, 0) });
    }

    private void DxBtn(WrapPanel host, string text, bool primary, Func<Task> act)
    {
        var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(0, 0, 8, 8), IsEnabled = !_dxBusy };
        b.Click += async (_, _) => await act();
        host.Children.Add(b);
    }

    /// <summary>Botones y, en la tarjeta de la ultima accion, su progreso o resultado.</summary>
    private void DxEnd(StackPanel sp, WrapPanel actions, bool sunbird)
    {
        sp.Children.Add(actions);
        if (_dxSun != sunbird || _dxProgress.Length == 0) return;
        _dxLine = new TextBlock { Text = _dxProgress, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        _dxLine.SetResourceReference(TextBlock.ForegroundProperty, _dxBusy ? "Accent" : "Muted");
        sp.Children.Add(_dxLine);
        if (_dxBusy) sp.Children.Add(new ProgressBar { Style = (Style)FindResource("ThinBar"), IsIndeterminate = true, Margin = new Thickness(0, 8, 0, 0) });
    }

    /// <summary>Si Phoenix esta abierto, se pregunta antes de cerrarlo.</summary>
    private async Task<bool> DxClosed() =>
        !Phoenix.Running || await Confirm("DISCORD PHOENIX", T("dx.close.t"), T("dx.close.x"), T("dx.close.b"), T("dlg.cancel"));

    private async Task DxDo(bool sunbird, string what, Func<IProgress<string>, CancellationToken, Task> act)
    {
        if (_dxBusy) return;
        (_dxBusy, _dxSun, _dxProgress) = (true, sunbird, what + "…");
        RenderPhoenix();
        var p = new Progress<string>(m => { if (!_dxBusy) return; _dxProgress = m; if (_dxLine is not null) _dxLine.Text = m; });
        try
        {
            await act(p, CancellationToken.None);
            _dxProgress = T("sp.done", what);
        }
        catch (Exception ex)
        {
            _dxProgress = T("sp.failed.ex", what, ex is TimeoutException ? T("dx.sunfail") : ex.Message);
            Logger.Warn(T("lg.dx.fail", ex.Message));
        }
        _dxBusy = false;
        ShowToast(_dxProgress);
        await LoadPhoenixAsync();
    }
}
