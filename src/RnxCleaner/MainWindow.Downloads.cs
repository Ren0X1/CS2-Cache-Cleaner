using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Herramientas → Descargas: Prism gestionado desde RNX (instalar, actualizar, extension del navegador, IDM) y su lista
/// de descargas. La lista se pide a Prism cada 1,5 s solo mientras la pagina esta a la vista.
/// </summary>
public partial class MainWindow
{
    private enum DlState { Loading, NotInstalled, Stopped, Disabled, Ready, Error }

    private DlState _dlState = DlState.Loading;
    private string _dlError = "";
    private List<PrismDm.Download> _dlItems = [];
    private long _dlTotal;
    private string? _dlVersion, _dlLatest;
    private List<PrismDm.Browser> _dlBrowsers = [];
    internal int _dlPolls;
    private bool _dlIdm, _dlBusy, _dlLimitSent, _dlPolling;
    private string _dlProgress = "", _dlFilter = "all";
    private DispatcherTimer? _dlTimer;
    private TextBox? _dlUrl;
    private StackPanel? _dlList;
    private TextBlock? _dlSpeed, _dlCount;
    private string _dlListKey = "";

    private async Task LoadDownloadsAsync()
    {
        if (_dlTimer is null)
        {
            // Solo con la pagina Descargas a la vista (otra pagina, ventana oculta o minimizada: nada). Cada 1,5 s si algo
            // se esta descargando o esperando; si no, cada 5 s: cada pregunta arranca el ayudante de Prism, que es otro programa
            _dlTimer = new DispatcherTimer { Interval = DlInterval() };
            _dlTimer.Tick += async (_, _) =>
            {
                if (!DownloadsOnScreen()) { _dlTimer.Stop(); return; }
                await PollDownloadsAsync(false);
            };
            // Al volver a la ventana (restaurar, maximizar, venir del navegador) o a la pagina se pide al momento
            void Back(bool always)
            {
                if (!DownloadsOnScreen() || _dlState == DlState.Loading) return;
                if (!_dlTimer.IsEnabled) _dlTimer.Start();
                else if (!always) return;
                _ = PollDownloadsAsync(false);
            }
            PageDownloads.IsVisibleChanged += (_, _) => Back(false);
            StateChanged += (_, _) => Back(true);
            Activated += (_, _) => Back(true);
        }
        _dlState = DlState.Loading;
        RenderDownloads();
        await RefreshDownloadsInfoAsync();
        await PollDownloadsAsync(true);
        _dlTimer.Start();
    }

    private static IEnumerable<T> FindKids<T>(DependencyObject o) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is T t) yield return t;
            foreach (var x in FindKids<T>(c)) yield return x;
        }
    }

    private static IEnumerable<string> WalkTexts(DependencyObject o) =>
        FindKids<TextBlock>(o).Where(t => t.IsVisible && t.Text.Length > 0).Select(t => t.Text);

    private TimeSpan DlInterval() =>
        TimeSpan.FromSeconds(_dlItems.Any(d => PrismDm.Active(d.Status) || PrismDm.Waiting(d.Status)) ? 1.5 : 5);

    private bool DownloadsOnScreen() => PageDownloads.IsVisible && WindowState != WindowState.Minimized;

    /// <summary>Lo que cambia poco: version instalada y publicada, navegadores, IDM.</summary>
    private async Task RefreshDownloadsInfoAsync()
    {
        _dlVersion = PrismDm.InstalledVersion();
        try { _dlBrowsers = await Task.Run(PrismDm.Browsers); } catch (Exception ex) { Logger.Detail("PRISM: " + ex.Message); _dlBrowsers = []; }
        try { _dlIdm = await Task.Run(PrismDm.IdmInstalled); } catch { _dlIdm = false; }
        try { using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)); _dlLatest = (await PrismDm.LatestAsync(cts.Token)).Version; }
        catch (Exception ex) { Logger.Detail("PRISM: " + ex.Message); }
    }

    private async Task PollDownloadsAsync(bool full)
    {
        if (_dlPolling || _dlBusy) return;
        _dlPolling = true;
        var before = _dlState;
        try
        {
            if (!PrismDm.Installed) { _dlState = DlState.NotInstalled; return; }
            var r = await PrismDm.CallAsync(["list", "--limit", "200"], CancellationToken.None);
            if (r.Fail == PrismDm.Fail.Stopped) { _dlState = DlState.Stopped; return; }
            if (r.Fail == PrismDm.Fail.Disabled) { _dlState = DlState.Disabled; return; }
            if (r.Fail != PrismDm.Fail.None) { _dlState = DlState.Error; _dlError = r.Message; return; }
            _dlItems = PrismDm.ParseList(r.Data);
            _dlPolls++;
            _dlState = DlState.Ready;
            if (full || before != DlState.Ready)
            {
                var st = await PrismDm.CallAsync(["stats"], CancellationToken.None);
                if (st.Fail == PrismDm.Fail.None) _dlTotal = PrismDm.TotalBytes(st.Data);
                // El limite guardado en RNX (por ejemplo tras restaurar el backup) se aplica una vez por sesion
                if (!_dlLimitSent && _settings.DlLimitKbNow > 0) { _dlLimitSent = true; await PrismDm.CallAsync(["limit", _settings.DlLimitKbNow + "K"], CancellationToken.None); }
            }
        }
        catch (Exception ex) { _dlState = DlState.Error; _dlError = ex.Message; }
        finally
        {
            _dlPolling = false;
            // Tras cada lectura (tambien la de despues de anadir o pausar) se ajusta el ritmo; cambiarlo reinicia la cuenta
            if (_dlTimer is { } tm && tm.Interval != DlInterval()) tm.Interval = DlInterval();
            // Solo se rehace la pagina entera si cambia el estado; si no, solo la lista y los numeros
            if (before != _dlState || full) RenderDownloads(); else UpdateDownloadList();
        }
    }

    // ================================================================== pagina

    private void RenderDownloads()
    {
        DownloadsHost.Children.Clear();
        _dlList = null; _dlSpeed = null; _dlCount = null; _dlListKey = "";
        switch (_dlState)
        {
            case DlState.Loading:
                DownloadsHost.Children.Add(new TextBlock { Text = T("dl.reading"), Style = (Style)FindResource("Sub") });
                return;
            case DlState.NotInstalled: RenderDlInstall(); return;
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
        var left = new StackPanel();
        var right = new StackPanel();
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);

        if (_dlState == DlState.Stopped) { left.Children.Add(DlStoppedCard()); left.Children.Add(DlAddBox()); }
        else if (_dlState == DlState.Disabled) left.Children.Add(DlEnableSteps());
        else if (_dlState == DlState.Error) left.Children.Add(DlCard(DlText(T("dl.err", _dlError), 13.5, "Error", wrap: true)));
        else
        {
            left.Children.Add(DlAddBox());
            left.Children.Add(DlStats());
            left.Children.Add(DlFilters());
            _dlList = new StackPanel();
            var listCard = DlCard(_dlList);
            listCard.Padding = new Thickness(18, 8, 18, 8);
            left.Children.Add(listCard);
            left.Children.Add(DlText(T("dl.note.remove"), 12.5, "Faint", wrap: true));
            UpdateDownloadList();
        }

        right.Children.Add(DlPrismCard());
        right.Children.Add(DlBrowsersCard());
        if (_dlIdm || _dlBrowsers.Any(b => b.HasIdm)) right.Children.Add(DlIdmCard());
        DownloadsHost.Children.Add(grid);
    }

    // ------------------------------------------------------------------ sin instalar

    private void RenderDlInstall()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var sp = new StackPanel();
        sp.Children.Add(DlText("Prism", 18, null, bold: true));
        sp.Children.Add(DlText(T("dl.by"), 12.5, "Muted", wrap: true));
        var feats = new UniformGrid { Columns = 2, Margin = new Thickness(0, 14, 0, 16) };
        foreach (var k in new[] { "conn", "browser", "video", "torrent" })
        {
            var f = new StackPanel { Margin = new Thickness(0, 0, 18, 10) };
            f.Children.Add(DlText(T("dl.f." + k), 13.5, null, bold: true));
            f.Children.Add(DlText(T("dl.f." + k + ".x"), 13, "Muted", wrap: true));
            feats.Children.Add(f);
        }
        sp.Children.Add(feats);
        var row = new WrapPanel();
        row.Children.Add(DlButton(T("dl.b.install"), true, () => DlDo(T("dl.p.download"), async (p, ct) => { await PrismDm.InstallAsync(p, ct); }, T("dl.installed"))));
        var size = DlText(T("dl.install.note"), 12.5, "Faint", wrap: true);
        size.Margin = new Thickness(4, 8, 0, 0);
        row.Children.Add(size);
        sp.Children.Add(row);
        sp.Children.Add(DlProgressLine());
        g.Children.Add(DlCard(sp));

        var what = new StackPanel();
        what.Children.Add(DlText(T("dl.what"), 14, null, bold: true));
        for (int i = 1; i <= 3; i++)
        {
            var t = DlText(i + ".  " + T("dl.what." + i), 13, "Muted", wrap: true);
            t.Margin = new Thickness(0, 8, 0, 0);
            what.Children.Add(t);
        }
        if (_dlIdm) { var n = DlText(T("dl.idm.both"), 12.5, "Faint", wrap: true); n.Margin = new Thickness(0, 14, 0, 0); what.Children.Add(n); }
        var wc = DlCard(what);
        Grid.SetColumn(wc, 2);
        g.Children.Add(wc);
        DownloadsHost.Children.Add(g);
    }

    // ------------------------------------------------------------------ falta activar MCP & CLI

    private Border DlEnableSteps()
    {
        var sp = new StackPanel();
        sp.Children.Add(DlText(T("dl.en.t"), 14.5, null, bold: true));
        sp.Children.Add(DlText(T("dl.en.x"), 13, "Muted", wrap: true));
        for (int i = 1; i <= 4; i++)
        {
            var t = DlText(i + ".  " + T("dl.en." + i), 13.5, null, wrap: true);
            t.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(t);
        }
        var b = DlButton(T("dl.b.open"), true, async () => { try { await PrismDm.ShowAsync(CancellationToken.None); } catch (Exception ex) { ShowToast(ex.Message); } });
        b.HorizontalAlignment = HorizontalAlignment.Left;
        b.Margin = new Thickness(0, 16, 0, 0);
        sp.Children.Add(b);
        var c = DlCard(sp);
        c.SetResourceReference(Border.BorderBrushProperty, "Accent");
        return c;
    }

    // ------------------------------------------------------------------ anadir enlace

    private Border DlAddBox()
    {
        var sp = new StackPanel();
        var row = new DockPanel();
        var go = DlButton(T("dl.b.add"), true, () => _ = AddDownloadAsync());
        go.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(go, Dock.Right);
        row.Children.Add(go);
        _dlUrl = new TextBox { Height = 38, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0), FontSize = 13.5 };
        System.Windows.Automation.AutomationProperties.SetName(_dlUrl, T("dl.url"));
        _dlUrl.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) _ = AddDownloadAsync(); };
        row.Children.Add(HintBox(_dlUrl, T("dl.url")));
        sp.Children.Add(row);

        var opts = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        opts.Children.Add(DlLabel(T("dl.quality")));
        string[] q = ["best", "1080", "720", "audio"];
        opts.Children.Add(Seg([.. q.Select(x => T("dl.q." + x))], Math.Max(0, Array.IndexOf(q, _settings.DlQuality)), i => { _settings.DlQuality = q[i]; _settings.Save(); }));
        var fl = DlLabel(T("dl.folder"));
        fl.Margin = new Thickness(18, 0, 6, 0);
        opts.Children.Add(fl);
        var folder = DlText(_settings.DlFolder.Length > 0 ? Path.GetFileName(_settings.DlFolder.TrimEnd('\\')) : T("dl.folder.prism"), 13, "Muted");
        folder.ToolTip = _settings.DlFolder.Length > 0 ? _settings.DlFolder : null;
        folder.VerticalAlignment = VerticalAlignment.Center;
        opts.Children.Add(folder);
        var change = DlButton(T("dl.folder.change"), false, () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = T("dl.folder"), InitialDirectory = _settings.DlFolder.Length > 0 ? _settings.DlFolder : null };
            if (dlg.ShowDialog(this) != true) return;
            _settings.DlFolder = dlg.FolderName; _settings.Save(); RenderDownloads();
        }, small: true);
        change.Margin = new Thickness(8, 0, 0, 0);
        opts.Children.Add(change);
        if (_settings.DlFolder.Length > 0)
        {
            var reset = DlButton(T("dl.folder.reset"), false, () => { _settings.DlFolder = ""; _settings.Save(); RenderDownloads(); }, small: true);
            reset.Margin = new Thickness(6, 0, 0, 0);
            opts.Children.Add(reset);
        }
        sp.Children.Add(opts);
        return DlCard(sp);
    }

    private async Task AddDownloadAsync()
    {
        if (_dlUrl is null) return;
        var links = _dlUrl.Text.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || l.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                     || l.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) || l.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
                     || (l.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(l))).ToList();
        if (links.Count == 0) { ShowToast(T("dl.badurl")); return; }
        var args = new List<string> { "add" };
        args.AddRange(links);
        if (_settings.DlFolder.Length > 0 && Directory.Exists(_settings.DlFolder)) { args.Add("--folder"); args.Add(_settings.DlFolder); }
        if (_settings.DlQuality != "best") { args.Add("--quality"); args.Add(_settings.DlQuality); }
        var r = await PrismDm.CallAsync([.. args], CancellationToken.None, start: true);
        if (r.Fail == PrismDm.Fail.None)
        {
            _dlUrl.Text = "";
            int n = r.Data.TryGetProperty("added", out var a) && a.ValueKind == JsonValueKind.Array ? a.GetArrayLength() : links.Count;
            ShowToast(T("dl.added", n));
            Logger.Info($"PRISM: {n} download(s) added");
        }
        else ShowToast(r.Fail == PrismDm.Fail.Disabled ? T("dl.en.t") : T("dl.err", r.Message));
        await PollDownloadsAsync(false);
    }

    // ------------------------------------------------------------------ numeros y filtros

    private UIElement DlStats()
    {
        var g = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 12) };
        Border Stat(out TextBlock big, string small)
        {
            var sp = new StackPanel();
            big = new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)FindResource("Display") };
            sp.Children.Add(big);
            sp.Children.Add(DlText(small, 13, "Muted"));
            var c = DlCard(sp);
            c.Margin = new Thickness(6, 0, 6, 0);
            return c;
        }
        g.Children.Add(Stat(out var speed, T("dl.st.speed")));
        speed.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        _dlSpeed = speed;
        g.Children.Add(Stat(out var count, T("dl.st.active")));
        _dlCount = count;
        g.Children.Add(Stat(out var total, T("dl.st.total")));
        total.Text = DlSize(_dlTotal);
        return g;
    }

    private UIElement DlFilters()
    {
        var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var row = new DockPanel();
        outer.Children.Add(row);
        // Limite: los rapidos (sin limite, 10, 5 y 2 MB/s) o uno a mano (Otro)
        int[] limits = [0, 10 * 1024, 5 * 1024, 2 * 1024];
        int now = _settings.DlLimitKbNow;
        int sel = Array.IndexOf(limits, now);
        if (sel < 0) sel = limits.Length;
        var custom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0),
                                      Visibility = sel == limits.Length ? Visibility.Visible : Visibility.Collapsed };
        var box = new TextBox { Width = 90, Height = 32, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center,
                                Text = now > 0 ? (now / 1024.0).ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) : "" };
        System.Windows.Automation.AutomationProperties.SetName(box, T("dl.lim.custom"));
        var lbl = DlLabel(T("dl.lim.custom"));
        lbl.Margin = new Thickness(0, 0, 8, 0);
        custom.Children.Add(lbl);
        custom.Children.Add(box);
        var unit = DlLabel("MB/s");
        unit.Margin = new Thickness(6, 0, 8, 0);
        custom.Children.Add(unit);
        void ApplyCustom()
        {
            var t = box.Text.Trim().Replace(',', '.');
            if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mb) || mb < 0.05 || mb > 10000)
            { ShowToast(T("dl.lim.bad")); return; }
            SetLimit((int)Math.Round(mb * 1024));
            ShowToast(T("dl.lim.set", DlSize((long)Math.Round(mb * 1024) * 1024) + "/s"));
        }
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) ApplyCustom(); };
        custom.Children.Add(DlButton(T("dl.lim.apply"), false, ApplyCustom, small: true));
        void SetLimit(int kb)
        {
            _settings.DlLimitKb = kb == 0 ? -1 : kb; _settings.Save(); _dlLimitSent = true;
            _ = PrismDm.CallAsync(["limit", kb == 0 ? "off" : kb + "K"], CancellationToken.None);
        }
        var lim = Seg([.. limits.Select(l => l == 0 ? T("dl.lim.none") : l / 1024 + " MB/s"), T("dl.lim.other")], sel, i =>
        {
            custom.Visibility = i == limits.Length ? Visibility.Visible : Visibility.Collapsed;
            if (i == limits.Length) { box.Focus(); box.SelectAll(); return; }
            SetLimit(limits[i]);
        });
        DockPanel.SetDock(lim, Dock.Right);
        row.Children.Add(lim);
        var ll = DlLabel(T("dl.limit"));
        DockPanel.SetDock(ll, Dock.Right);
        ll.Margin = new Thickness(12, 0, 6, 0);
        row.Children.Add(ll);
        string[] f = ["all", "active", "done", "failed"];
        var filters = Seg([.. f.Select(x => T("dl.f." + x))], Math.Max(0, Array.IndexOf(f, _dlFilter)), i => { _dlFilter = f[i]; _dlListKey = ""; UpdateDownloadList(); });
        row.Children.Add(filters);
        outer.Children.Add(custom);
        return outer;
    }

    // ------------------------------------------------------------------ lista

    private void UpdateDownloadList()
    {
        if (_dlList is null) return;
        var items = _dlItems.Where(d => _dlFilter switch
        {
            "active" => PrismDm.Active(d.Status) || PrismDm.Waiting(d.Status) || PrismDm.Paused(d.Status),
            "done" => PrismDm.Finished(d.Status),
            "failed" => PrismDm.Failed(d.Status),
            _ => true,
        }).ToList();
        int active = _dlItems.Count(d => PrismDm.Active(d.Status)), paused = _dlItems.Count(d => PrismDm.Paused(d.Status) && !PrismDm.Finished(d.Status));
        if (_dlSpeed is not null) _dlSpeed.Text = DlSize((long)_dlItems.Where(d => PrismDm.Active(d.Status)).Sum(d => d.Speed)) + "/s";
        if (_dlCount is not null) _dlCount.Text = paused > 0 ? T("dl.st.activep", active, paused) : active.ToString();

        // Si solo cambian los numeros, se actualizan las filas que ya hay (sin parpadeo)
        var key = string.Join("|", items.Select(d => d.Id + ":" + d.Status));
        if (items.Count > 0 && key == _dlListKey && _dlList.Children.Count == items.Count)
        {
            for (int i = 0; i < items.Count; i++) if (_dlList.Children[i] is FrameworkElement fe && fe.Tag is Action<PrismDm.Download> upd) upd(items[i]);
            return;
        }
        _dlListKey = key;
        _dlList.Children.Clear();
        if (items.Count == 0)
        {
            var none = DlText(T(_dlItems.Count == 0 ? "dl.none" : "dl.none.filter"), 13.5, "Muted", wrap: true);
            none.Margin = new Thickness(0, 10, 0, 10);
            _dlList.Children.Add(none);
            return;
        }
        foreach (var d in items) _dlList.Children.Add(DlRow(d, _dlList.Children.Count == 0));
    }

    private FrameworkElement DlRow(PrismDm.Download d, bool first)
    {
        var g = new Grid { Margin = new Thickness(0, first ? 2 : 0, 0, 0) };
        foreach (var w in new[] { 46.0, -1, 200 })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
        var wrap = new Border { Child = g, Padding = new Thickness(0, 11, 0, 11), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
        wrap.SetResourceReference(Border.BorderBrushProperty, "Line2");

        var ico = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        ico.SetResourceReference(Border.BackgroundProperty, "Seg");
        var icoT = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ico.Child = icoT;
        g.Children.Add(ico);

        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var top = new DockPanel();
        var nums = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(nums, Dock.Right);
        top.Children.Add(nums);
        top.Children.Add(DlText(d.Name, 13.5, null, bold: true));
        mid.Children.Add(top);
        var bar = new ProgressBar { Style = (Style)FindResource("ThinBar"), Margin = new Thickness(0, 7, 0, 0), Maximum = 100 };
        mid.Children.Add(bar);
        var meta = DlText("", 12.5, "Faint");
        meta.Margin = new Thickness(0, 4, 0, 0);
        mid.Children.Add(meta);
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);

        TextBlock Num(string? brush)
        {
            var t = DlText("", 12.5, brush);
            t.Margin = new Thickness(12, 0, 0, 0);
            nums.Children.Add(t);
            return t;
        }
        var size = Num("Muted");
        var speed = Num("Accent");
        var eta = Num("Muted");

        var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(acts, 2);
        g.Children.Add(acts);

        string actsKey = "";
        void Update(PrismDm.Download x)
        {
            bool done = PrismDm.Finished(x.Status), fail = PrismDm.Failed(x.Status), act = PrismDm.Active(x.Status), paused = PrismDm.Paused(x.Status), wait = PrismDm.Waiting(x.Status);
            icoT.Text = done ? "\uE73E" : fail ? "\uE7BA" : x.Kind == "torrent" ? "\uE8B7" : x.Kind is "video" or "hls" or "dash" ? "\uE714" : "\uE896";
            icoT.SetResourceReference(TextBlock.ForegroundProperty, done ? "Good" : fail ? "Error" : "Ink");
            bar.Value = Math.Clamp(x.Percent ?? (x.Size is > 0 ? x.Downloaded * 100.0 / x.Size.Value : 0), 0, 100);
            bar.IsIndeterminate = act && x.Percent is null && x.Size is null;
            bar.SetResourceReference(Control.ForegroundProperty, done ? "Good" : fail ? "Error" : paused || wait ? "Faint" : "Accent");
            string host = Uri.TryCreate(x.Url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : x.Kind == "torrent" ? "Torrent" : "";
            meta.Text = fail ? T("dl.failed", x.Error ?? "?")
                      : done ? T("dl.done", x.Finished is { } f ? Ago(f) : "", x.Folder is { Length: > 0 } fo ? Path.GetFileName(fo.TrimEnd('\\')) : "")
                      : string.Join("  ·  ", new[] { host, x.Detail, paused ? T("dl.s.paused") : wait ? T("dl.s.queued") : x.Status == "processing" ? T("dl.s.processing") : null }.Where(s => !string.IsNullOrEmpty(s)));
            meta.SetResourceReference(TextBlock.ForegroundProperty, fail ? "Error" : "Faint");
            size.Text = done ? DlSize(x.Size ?? x.Downloaded) : x.Size is > 0 ? DlSize(x.Downloaded) + " / " + DlSize(x.Size.Value) : x.Downloaded > 0 ? DlSize(x.Downloaded) : "—";
            speed.Text = act && x.Speed > 0 ? DlSize((long)x.Speed) + "/s" : "";
            speed.Visibility = speed.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            eta.Text = act && x.Eta is { } e ? DlEta(e) : "";
            eta.Visibility = eta.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            var k = done ? "done" : fail ? "fail" : act || wait ? "run" : "paused";
            if (k == actsKey) return;
            actsKey = k;
            acts.Children.Clear();
            Button B(string text, Func<Task> click)
            {
                var b = DlButton(text, false, () => _ = click(), small: true);
                b.Margin = new Thickness(6, 0, 0, 0);
                acts.Children.Add(b);
                return b;
            }
            if (done)
            {
                B(T("dl.b.openfile"), () => { DlOpen(x.Path, false); return Task.CompletedTask; });
                B(T("dl.b.folder"), () => { DlOpen(x.Path ?? x.Folder, true); return Task.CompletedTask; });
            }
            else if (fail) B(T("dl.b.retry"), () => DlCmd("resume", x.Id));
            else if (act || wait) B(T("dl.b.pause"), () => DlCmd("pause", x.Id));
            else B(T("dl.b.resume"), () => DlCmd("resume", x.Id));
            var more = B("\u22EF", () => Task.CompletedTask);
            var menu = new ContextMenu();
            void Item(string text, Action a) { var mi = new MenuItem { Header = text }; mi.Click += (_, _) => a(); menu.Items.Add(mi); }
            if (x.Folder is { Length: > 0 } || x.Path is { Length: > 0 }) Item(T("dl.b.folder"), () => DlOpen(x.Path ?? x.Folder, true));
            if (x.Url.Length > 0 && !x.Url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) Item(T("dl.b.copy"), () => { try { Clipboard.SetText(x.Url); ShowToast(T("copied")); } catch { } });
            Item(T("dl.b.remove"), () => _ = DlCmd("remove", x.Id));
            more.Click += (_, _) => { menu.PlacementTarget = more; menu.IsOpen = true; };
        }
        Update(d);
        wrap.Tag = (Action<PrismDm.Download>)Update;
        return wrap;
    }

    private async Task DlCmd(string cmd, string id)
    {
        var r = await PrismDm.CallAsync([cmd, id], CancellationToken.None);
        if (r.Fail != PrismDm.Fail.None) ShowToast(T("dl.err", r.Message.Length > 0 ? r.Message : r.Fail.ToString()));
        else if (cmd == "remove") ShowToast(T("dl.removed"));
        await PollDownloadsAsync(false);
    }

    /// <summary>Abre el archivo o su carpeta con el usuario normal (nunca como administrador).</summary>
    private void DlOpen(string? path, bool folder)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (folder) _ = Unelevated.RunAsync(File.Exists(path) ? $"explorer.exe /select,\"{path}\"" : $"explorer.exe \"{path}\"", TimeSpan.FromSeconds(15), CancellationToken.None);
            else if (File.Exists(path)) OpenUnelevated(path);
            else ShowToast(T("dl.missing"));
        }
        catch (Exception ex) { ShowToast(ex.Message); }
    }

    // ------------------------------------------------------------------ tarjetas de la derecha

    private Border DlPrismCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(DlText("Prism", 14, null, bold: true));
        bool newer = PrismDm.Newer(_dlLatest, _dlVersion);
        sp.Children.Add(DlKv(T("dl.k.version"), (_dlVersion ?? "?") + (newer ? "  ·  " + T("dl.k.new", _dlLatest!) : _dlLatest is not null ? "  ·  " + T("dl.k.uptodate") : ""), newer ? "Warn" : "Good"));
        bool running = PrismDm.Running;
        sp.Children.Add(DlKv(T("dl.k.state"), running ? T("dl.k.running") : T("dl.k.closed"), running ? "Good" : "Muted"));

        // Arrancar con Windows (como en el Administrador de tareas: Prism lo respeta)
        var auto = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
        var tg = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = PrismDm.StartsWithWindows(), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(tg, T("dl.k.startup"));
        tg.Click += (_, _) =>
        {
            try { PrismDm.SetStartsWithWindows(tg.IsChecked == true); ShowToast(T(tg.IsChecked == true ? "dl.startup.on" : "dl.startup.off")); }
            catch (Exception ex) { ShowToast(ex.Message); tg.IsChecked = PrismDm.StartsWithWindows(); }
        };
        DockPanel.SetDock(tg, Dock.Right);
        auto.Children.Add(tg);
        auto.Children.Add(DlText(T("dl.k.startup"), 13, "Muted"));
        sp.Children.Add(auto);

        var acts = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        acts.Children.Add(DlButton(T("dl.b.open"), false, async () => { try { await PrismDm.ShowAsync(CancellationToken.None); } catch (Exception ex) { ShowToast(ex.Message); } }, small: true, margin: true));
        if (running) acts.Children.Add(DlButton(T("dl.b.stop"), false, () => _ = StopPrismAsync(), small: true, margin: true));
        else acts.Children.Add(DlButton(T("dl.b.start"), true, () => _ = StartPrismAsync(), small: true, margin: true));
        if (newer) acts.Children.Add(DlButton(T("dl.b.update", _dlLatest!), true, () => DlDo(T("dl.p.download"), async (p, ct) => await PrismDm.InstallAsync(p, ct), T("dl.updated")), small: true, margin: true));
        acts.Children.Add(HoldButton(T("dl.b.uninstall"),
            () => Confirm("PRISM", T("dl.un.t"), T("dl.un.x"), T("dl.b.uninstall"), T("dlg.cancel")),
            () => DlDo(T("dl.p.uninstall"), async (_, ct) => await PrismDm.UninstallAsync(ct), T("dl.uninstalled")), !_dlBusy));
        sp.Children.Add(acts);
        sp.Children.Add(DlProgressLine());
        return DlCard(sp);
    }

    private Border DlBrowsersCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(DlText(T("dl.ext"), 14, null, bold: true));
        var sub = DlText(_dlBrowsers.Any(b => !b.HasPrism) ? T("dl.ext.sub") : T("dl.ext.ok"), 12.5, "Muted", wrap: true);
        sub.Margin = new Thickness(0, 2, 0, 6);
        sp.Children.Add(sub);
        if (_dlBrowsers.Count == 0) sp.Children.Add(DlText(T("dl.ext.none"), 13, "Muted", wrap: true));
        foreach (var b in _dlBrowsers)
        {
            var row = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
            FrameworkElement right;
            if (b.HasPrism) right = DlText(T("dl.ext.added"), 13, "Good");
            else
            {
                var bb = b;
                right = DlButton(T("dl.ext.add"), true, async () =>
                {
                    try { await PrismDm.OpenStoreAsync(bb, CancellationToken.None); ShowToast(T("dl.ext.opened", bb.Name)); }
                    catch (Exception ex) { ShowToast(ex.Message); }
                }, small: true);
            }
            right.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            var name = new StackPanel();
            name.Children.Add(DlText(b.Name, 13));
            if (b.HasIdm) name.Children.Add(DlText(T("dl.ext.idm"), 12, "Warn", wrap: true));
            row.Children.Add(name);
            sp.Children.Add(row);
        }
        if (_dlBrowsers.Any(b => !b.HasPrism))
        {
            var how = DlText(T("dl.ext.how"), 12, "Faint", wrap: true);
            how.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(how);
        }
        var refresh = DlButton(T("sv.refresh"), false, async () => { await RefreshDownloadsInfoAsync(); RenderDownloads(); }, small: true);
        refresh.HorizontalAlignment = HorizontalAlignment.Left;
        refresh.Margin = new Thickness(0, 10, 0, 0);
        sp.Children.Add(refresh);
        return DlCard(sp);
    }

    private Border DlIdmCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(DlText(T(_dlIdm ? "dl.idm.t" : "dl.idm.ext.t"), 13.5, null, bold: true, wrap: true));
        sp.Children.Add(DlText(T("dl.idm.x"), 12.5, "Muted", wrap: true));
        if (_dlIdm && PrismDm.IdmUninstaller() is not null)
        {
            var b = DlButton(T("dl.idm.b"), false, async () =>
            {
                if (!await Confirm("IDM", T("dl.idm.q"), T("dl.idm.qx"), T("dl.idm.b"), T("dlg.cancel"))) return;
                try { PrismDm.UninstallIdm(); } catch (Exception ex) { ShowToast(ex.Message); }
            }, small: true);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(b);
        }
        var c = DlCard(sp);
        c.SetResourceReference(Border.BorderBrushProperty, "Warn");
        return c;
    }

    // ------------------------------------------------------------------ parar y arrancar

    private Border DlStoppedCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(DlText(T("dl.stopped.t"), 14.5, null, bold: true));
        sp.Children.Add(DlText(T("dl.stopped.x"), 13, "Muted", wrap: true));
        var b = DlButton(T("dl.b.start"), true, () => _ = StartPrismAsync());
        b.HorizontalAlignment = HorizontalAlignment.Left;
        b.Margin = new Thickness(0, 14, 0, 0);
        sp.Children.Add(b);
        return DlCard(sp);
    }

    private async Task StopPrismAsync()
    {
        int active = _dlItems.Count(d => PrismDm.Active(d.Status) || PrismDm.Waiting(d.Status));
        if (active > 0 && !await Confirm("PRISM", T("dl.stop.q"), T("dl.stop.x", active), T("dl.b.stop"), T("dlg.cancel"))) return;
        await DlDo(T("dl.p.stop"), async (_, ct) => await PrismDm.StopAsync(ct), T("dl.stopped"));
    }

    private Task StartPrismAsync() => DlDo(T("dl.p.start"), async (_, ct) => await PrismDm.StartAsync(ct), T("dl.started"));

    // ------------------------------------------------------------------ acciones largas

    private async Task DlDo(string what, Func<IProgress<string>, CancellationToken, Task> act, string done)
    {
        if (_dlBusy) return;
        _dlBusy = true; _dlProgress = what;
        _dlTimer?.Stop();
        RenderDownloads();
        try
        {
            var p = new Progress<string>(s => { _dlProgress = T("dl.p." + s); RenderDownloads(); });
            await act(p, CancellationToken.None);
            _dlProgress = "";
            ShowToast(done);
        }
        catch (Exception ex) { Logger.Warn("PRISM: " + ex.Message); _dlProgress = T("dl.err", ex.Message); }
        finally
        {
            _dlBusy = false;
            await RefreshDownloadsInfoAsync();
            await PollDownloadsAsync(true);
            if (PageDownloads.Visibility == Visibility.Visible) _dlTimer?.Start();
        }
    }

    private UIElement DlProgressLine()
    {
        var sp = new StackPanel();
        if (!_dlBusy && _dlProgress.Length == 0) return sp;
        var t = DlText(_dlProgress, 12.5, _dlBusy ? "Accent" : "Error", wrap: true);
        t.Margin = new Thickness(0, 10, 0, 0);
        sp.Children.Add(t);
        if (_dlBusy) sp.Children.Add(new ProgressBar { Style = (Style)FindResource("ThinBar"), IsIndeterminate = true, Margin = new Thickness(0, 8, 0, 0) });
        return sp;
    }

    /// <summary>Lista inventada para las capturas (--snap downloadsdemo): no toca Prism.</summary>
    private void DownloadsDemo()
    {
        _dlTimer?.Stop();
        var now = DateTime.Now;
        var dl = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads";
        _dlItems =
        [
            new("1", "blender-4.5.2-windows-x64.msi", "https://download.blender.org/release/blender-4.5.2-windows-x64.msi", "http", "downloading", 63, 231L << 20, 366L << 20, 12.1 * (1 << 20), 11, "16 conexiones", dl, null, null, now, null),
            new("2", "Rick Astley - Never Gonna Give You Up.mp4", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", "video", "downloading", 28, 24L << 20, 86L << 20, 6.3 * (1 << 20), 10, "1080p", dl, null, null, now, null),
            new("3", "ubuntu-24.04.3-desktop-amd64.iso", "magnet:?xt=urn:btih:demo", "torrent", "paused", 41, 2460L << 20, 6040L << 20, 0, null, null, dl, null, null, now, null),
            new("4", "NVIDIA_app_v11.0.5.266.exe", "https://us.download.nvidia.com/nvapp/NVIDIA_app_v11.0.5.266.exe", "http", "completed", 100, 152L << 20, 152L << 20, 0, null, null, dl, dl + "\\NVIDIA_app_v11.0.5.266.exe", null, now.AddMinutes(-40), now.AddMinutes(-20)),
            new("5", "driver_setup_old.zip", "https://example.com/driver_setup_old.zip", "http", "failed", 8, 3L << 20, 40L << 20, 0, null, null, dl, null, "el servidor ya no tiene el archivo (404)", now, null),
        ];
        _dlTotal = 46_200L << 20;
        _dlState = DlState.Ready;
        RenderDownloads();
    }

    // ------------------------------------------------------------------ piezas

    private Border DlCard(UIElement child) => new() { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 12), Child = child };

    private static TextBlock DlText(string text, double size = 13.5, string? brush = null, bool bold = false, bool wrap = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (brush is not null) t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private static TextBlock DlLabel(string text)
    {
        var t = DlText(text, 12.5, "Faint");
        t.VerticalAlignment = VerticalAlignment.Center;
        t.Margin = new Thickness(0, 0, 6, 0);
        return t;
    }

    private DockPanel DlKv(string k, string v, string brush)
    {
        var d = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
        var vt = DlText(v, 13, brush);
        DockPanel.SetDock(vt, Dock.Right);
        d.Children.Add(vt);
        d.Children.Add(DlText(k, 13, "Muted"));
        return d;
    }

    private Button DlButton(string text, bool primary, Action click, bool small = false, bool margin = false)
    {
        var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, IsEnabled = !_dlBusy };
        if (small) { b.Height = 30; b.Padding = new Thickness(12, 0, 12, 0); b.FontSize = 12.5; }
        if (margin) b.Margin = new Thickness(0, 0, 8, 8);
        b.Click += (_, _) => click();
        return b;
    }

    private Button DlButton(string text, bool primary, Func<Task> click, bool small = false, bool margin = false) => DlButton(text, primary, () => { _ = click(); }, small, margin);

    internal static string DlSize(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0.0} MB" : b >= 1024 ? $"{b / 1024.0:0} KB" : $"{b} B";

    internal static string DlEta(long s) => s >= 3600 ? $"{s / 3600} h {s % 3600 / 60} min" : s >= 60 ? $"{s / 60} min {s % 60} s" : $"{s} s";
}
