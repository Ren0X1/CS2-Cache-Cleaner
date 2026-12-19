using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Windows → Spicetify (personalizacion de Spotify).</summary>
public partial class MainWindow
{
    private Spicetify.Status? _sp;
    private bool _spBusy, _spHooked, _spMarket = true;
    private string _spProgress = "", _spOutput = "";

    private async Task LoadSpiceAsync()
    {
        if (!_spHooked)
        {
            _spHooked = true;
            App.SpiceReapplied += (ok, ver) => Dispatcher.BeginInvoke(async () =>
            {
                if (IsVisible) ShowToast(ok ? T("sp.toast.auto", ver) : T("sp.toast.autofail"));
                if (PageSpice.Visibility == Visibility.Visible) await LoadSpiceAsync();
            });
        }
        if (_sp is null) { SpiceHost.Children.Clear(); SpiceHost.Children.Add(new TextBlock { Text = T("sp.reading"), Style = (Style)FindResource("Sub") }); }
        try { _sp = await Spicetify.ReadAsync(CancellationToken.None); }
        catch (Exception ex) { Logger.Warn(T("lg.spice.fail", ex.Message)); }
        RenderSpice();
    }

    private void RenderSpice()
    {
        SpiceHost.Children.Clear();
        var st = _sp;
        if (st is null) return;

        // ---- Estado
        var card = new Border { Style = (Style)FindResource("Card") };
        var sp = new StackPanel();
        string spotify = st.SpotifyInstalled ? T("sp.v.spotify", st.SpotifyVersion ?? "?") : st.StoreSpotify ? T("sp.v.store") : T("sp.v.nospotify");
        string cli = !st.CliInstalled ? T("sp.v.nocli") : st.UpdateAvailable ? T("sp.v.cliupd", st.CliVersion!, st.Latest!) : st.Latest is null ? st.CliVersion! : T("sp.v.cli", st.CliVersion!);
        var (state, stateBrush) = st.State switch
        {
            Spicetify.Patch.Applied => (T("sp.s.applied"), "ok"),
            Spicetify.Patch.NeedsReapply => (T("sp.s.reapply"), "Warn"),
            Spicetify.Patch.NoSpotify => ("-", "Muted"),
            _ => (st.CliInstalled ? T("sp.s.notapplied") : "-", st.CliInstalled ? "Warn" : "Muted"),
        };
        sp.Children.Add(SpRow("Spotify", spotify, st.SpotifyInstalled ? "Ink" : "Warn"));
        sp.Children.Add(SpRow("Spicetify", cli, st.UpdateAvailable ? "Warn" : "Ink"));
        sp.Children.Add(SpRow(T("sp.l.state"), state, stateBrush));
        sp.Children.Add(SpRow("Marketplace", st.Marketplace ? T("sp.v.market") : T("sp.v.nomarket"), "Ink"));
        if (st.Theme is { Length: > 0 } th) sp.Children.Add(SpRow(T("sp.l.theme"), th, "Ink"));

        // ---- Acciones
        sp.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 14, 0, 14), Background = (Brush)FindResource("Line2") });
        var actions = new WrapPanel();
        Button Btn(string text, bool primary, Func<Task> act)
        {
            var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(0, 0, 8, 8), IsEnabled = !_spBusy };
            b.Click += async (_, _) => await act();
            actions.Children.Add(b);
            return b;
        }
        if (st.StoreSpotify && !st.SpotifyInstalled)
        {
            sp.Children.Add(Note(T("sp.n.store"), "Warn"));
            Btn(T("sp.b.getspotify"), true, () => { OpenUrl("https://www.spotify.com/download/windows/"); return Task.CompletedTask; });
        }
        else if (!st.SpotifyInstalled)
        {
            sp.Children.Add(Note(T("sp.n.nospotify"), "Muted"));
            Btn(T("sp.b.getspotify"), true, () => { OpenUrl("https://www.spotify.com/download/windows/"); return Task.CompletedTask; });
        }
        else if (!st.CliInstalled)
        {
            var mk = new CheckBox { Content = T("sp.b.withmarket"), IsChecked = _spMarket, Foreground = (Brush)FindResource("Ink"), Margin = new Thickness(0, 0, 0, 12) };
            mk.Click += (_, _) => _spMarket = mk.IsChecked == true;
            sp.Children.Add(mk);
            Btn(T("sp.b.install"), true, () => SpiceDo(T("sp.b.install"), async (p, ct) =>
            {
                await Spicetify.InstallCliAsync(p, ct);
                if (_spMarket) await Spicetify.InstallMarketplaceAsync(p, ct);
                p.Report(T("sp.p.apply"));
                return await Spicetify.RunAsync(ct, "backup apply");
            }));
        }
        else
        {
            if (st.State != Spicetify.Patch.Applied)
                Btn(T("sp.b.reapply"), true, () => SpiceDo(T("sp.b.reapply"), (p, ct) => { p.Report(T("sp.p.apply")); return Spicetify.ReapplyAsync(ct); }));
            if (st.UpdateAvailable)
                Btn(T("sp.b.update", st.Latest!), st.State == Spicetify.Patch.Applied, () => SpiceDo(T("sp.b.update", st.Latest!), async (p, ct) =>
                {
                    await Spicetify.InstallCliAsync(p, ct);
                    p.Report(T("sp.p.apply"));
                    return await Spicetify.ReapplyAsync(ct);
                }));
            if (st.State == Spicetify.Patch.Applied)
                Btn(T("sp.b.apply"), false, () => SpiceDo(T("sp.b.apply"), (p, ct) => { p.Report(T("sp.p.apply")); return Spicetify.RunAsync(ct, "apply"); }));
            if (!st.Marketplace)
                Btn(T("sp.b.market"), false, () => SpiceDo(T("sp.b.market"), async (p, ct) =>
                {
                    await Spicetify.InstallMarketplaceAsync(p, ct);
                    p.Report(T("sp.p.apply"));
                    return await Spicetify.RunAsync(ct, "backup apply");
                }));
            if (st.State == Spicetify.Patch.Applied)
                Btn(T("sp.b.restore"), false, () => SpiceDo(T("sp.b.restore"), (p, ct) => { p.Report(T("sp.p.restore")); return Spicetify.RunAsync(ct, "restore"); }));
            actions.Children.Add(HoldButton(T("sp.b.uninstall"),
                () => Confirm("SPICETIFY", T("sp.un.t"), T("sp.un.x"), T("sp.b.uninstall"), T("dlg.cancel")),
                () => SpiceDo(T("sp.b.uninstall"), async (p, ct) => { p.Report(T("sp.p.restore")); await Spicetify.UninstallAsync(ct); return new Unelevated.Result(0, ""); }), !_spBusy));
        }
        sp.Children.Add(actions);
        if (_spBusy || _spProgress.Length > 0)
        {
            var prog = new TextBlock { Text = _spProgress, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            prog.SetResourceReference(TextBlock.ForegroundProperty, _spBusy ? "Accent" : "Muted");
            sp.Children.Add(prog);
            if (_spBusy) sp.Children.Add(new ProgressBar { Style = (Style)FindResource("ThinBar"), IsIndeterminate = true, Margin = new Thickness(0, 8, 0, 0) });
        }
        card.Child = sp;
        SpiceHost.Children.Add(card);

        if (st.CliInstalled && st.SpotifyInstalled)
        {
            // ---- Aplicaciones dentro de Spotify
            SpiceHost.Children.Add(SpiceApps(st));

            // ---- Reaplicar solo
            var auto = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0) };
            var tg = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = _settings.SpiceAuto };
            var head = new StackPanel();
            head.Children.Add(new TextBlock { Text = T("sp.auto"), Style = (Style)FindResource("H2") });
            head.Children.Add(new TextBlock { Text = T("sp.auto.sub"), Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
            tg.Content = head;
            tg.Click += (_, _) => { _settings.SpiceAuto = tg.IsChecked == true; _settings.SpiceAutoDone = ""; _settings.Save(); App.ResetSpiceTries(); App.ApplySpiceAuto(); };
            var asp = new StackPanel();
            asp.Children.Add(tg);
            asp.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 14, 0, 14), Background = (Brush)FindResource("Line2") });
            // Actualizaciones de Spotify
            var up = new DockPanel();
            var ub = new StackPanel { Orientation = Orientation.Horizontal };
            var block = new Button { Style = (Style)FindResource("GhostButton"), Content = T("sp.b.block"), Margin = new Thickness(0, 0, 8, 0), IsEnabled = !_spBusy };
            block.Click += async (_, _) => await SpiceDo(T("sp.b.block"), (p, ct) => Spicetify.RunAsync(ct, "spotify-updates block"));
            var unblock = new Button { Style = (Style)FindResource("GhostButton"), Content = T("sp.b.unblock"), IsEnabled = !_spBusy };
            unblock.Click += async (_, _) => await SpiceDo(T("sp.b.unblock"), (p, ct) => Spicetify.RunAsync(ct, "spotify-updates unblock"));
            ub.Children.Add(block); ub.Children.Add(unblock);
            DockPanel.SetDock(ub, Dock.Right);
            up.Children.Add(ub);
            var ut = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
            ut.Children.Add(new TextBlock { Text = T("sp.upd"), Style = (Style)FindResource("H2") });
            ut.Children.Add(new TextBlock { Text = T("sp.upd.sub"), Style = (Style)FindResource("Sub"), FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
            up.Children.Add(ut);
            asp.Children.Add(up);
            auto.Child = asp;
            SpiceHost.Children.Add(auto);
        }

        // ---- Salida del ultimo comando
        if (_spOutput.Length > 0)
        {
            SpiceHost.Children.Add(new TextBlock { Text = T("sp.output"), Style = (Style)FindResource("Overline"), Margin = new Thickness(0, 22, 0, 8) });
            var box = new TextBox { Text = _spOutput, IsReadOnly = true, FontFamily = (FontFamily)FindResource("Mono"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
                                    MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12, 10, 12, 10) };
            box.SetResourceReference(BackgroundProperty, "Scope");
            box.SetResourceReference(ForegroundProperty, "Ink");
            box.SetResourceReference(BorderBrushProperty, "Edge");
            SpiceHost.Children.Add(box);
        }
        SpiceHost.Children.Add(new TextBlock { Text = T("sp.credit"), Style = (Style)FindResource("Sub"), FontSize = 11.5, Margin = new Thickness(0, 18, 0, 0), TextWrapping = TextWrapping.Wrap });
    }

    private readonly Dictionary<string, BitmapImage> _spPreviews = [];

    private Border SpiceApps(Spicetify.Status st)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = T("sp.apps"), Style = (Style)FindResource("H2") });
        body.Children.Add(new TextBlock { Text = T("sp.apps.sub"), Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap });
        foreach (var app in Spicetify.CustomApps)
        {
            bool on = st.Apps.Contains(app.Id);
            body.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 12, 0, 12), Background = (Brush)FindResource("Line2") });
            var row = new DockPanel();
            if (!_spPreviews.TryGetValue(app.Id, out var img))
            {
                img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(app.Preview);
                img.DecodePixelWidth = 300;
                img.EndInit();
                _spPreviews[app.Id] = img;
                img.DownloadFailed += (_, _) => _spPreviews.Remove(app.Id);   // sin red: se vuelve a intentar la proxima vez
            }
            row.Children.Add(new Border { Width = 150, Height = 84, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 16, 0), Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill } });
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            void Btn(string text, bool primary, Func<IProgress<string>, CancellationToken, Task<Unelevated.Result>> act)
            {
                var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(8, 0, 0, 0), IsEnabled = !_spBusy };
                b.Click += async (_, _) => await SpiceDo($"{app.Name}: {text}", act);
                btns.Children.Add(b);
            }
            if (on)
            {
                Btn(T("sp.b.appupd"), false, (p, ct) => Spicetify.InstallAppAsync(app, p, ct));
                Btn(T("sp.b.appdel"), false, (p, ct) => Spicetify.RemoveAppAsync(app, p, ct));
            }
            else Btn(T("sp.b.appadd"), true, (p, ct) => Spicetify.InstallAppAsync(app, p, ct));
            DockPanel.SetDock(btns, Dock.Right);
            row.Children.Add(btns);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            t.Children.Add(new TextBlock { Text = app.Name, FontWeight = FontWeights.SemiBold, FontSize = 14 });
            t.Children.Add(new TextBlock { Text = T("sp.app." + app.Id), Style = (Style)FindResource("Sub"), FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            if (on) t.Children.Add(new TextBlock { Text = T("sp.v.market"), FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50)) });
            row.Children.Add(t);
            body.Children.Add(row);
        }
        return new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0), Child = body };
    }

    private FrameworkElement SpRow(string label, string value, string brush)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var l = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, FontSize = 13.5 };
        var v = new TextBlock { Text = value, FontSize = 13.5, TextWrapping = TextWrapping.Wrap };
        if (brush == "ok") v.Foreground = new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50)); else v.SetResourceReference(TextBlock.ForegroundProperty, brush);
        Grid.SetColumn(v, 1);
        g.Children.Add(l); g.Children.Add(v);
        return g;
    }

    private TextBlock Note(string text, string brush)
    {
        var t = new TextBlock { Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    /// <summary>Ejecuta una accion de Spicetify con progreso, y al acabar enseña la salida y el estado nuevo.</summary>
    private async Task SpiceDo(string what, Func<IProgress<string>, CancellationToken, Task<Unelevated.Result>> act)
    {
        if (_spBusy) return;
        _spBusy = true;
        _spProgress = what + "…";
        RenderSpice();
        var p = new Progress<string>(m => { _spProgress = m; RenderSpice(); });
        try
        {
            var r = await act(p, CancellationToken.None);
            _spOutput = r.Output;
            _spProgress = r.ExitCode == 0 ? T("sp.done", what) : T("sp.failed", what, r.ExitCode);
            ShowToast(_spProgress);
        }
        catch (Exception ex)
        {
            _spProgress = T("sp.failed.ex", what, ex.Message);
            Logger.Warn(T("lg.spice.fail", ex.Message));
        }
        finally
        {
            _spBusy = false;
            App.ApplySpiceAuto();
            await LoadSpiceAsync();
        }
    }
}
