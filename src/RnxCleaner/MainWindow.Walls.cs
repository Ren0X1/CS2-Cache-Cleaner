using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Personalizacion → Fondos de pantalla.</summary>
public partial class MainWindow
{
    private const int WallPageSize = 24;

    private string _wTab = "wh";                 // wh (Wallhaven), gh (colecciones de GitHub), fav, dl
    private string _wStyle = "";                 // "" = todas las categorias
    private string _wCol = Wallpapers.BingId;    // coleccion elegida
    private string _wText = "";                  // busqueda dentro de la coleccion
    private bool _wLoadingMore, _wScrolledWhileLoading;
    private Wallpapers.WhQuery _wq = new(Cats: "111");
    private int _wPage = 1, _wLast = 1, _wShown;
    private List<Wallpapers.Item> _wItems = [];
    private CancellationTokenSource? _wCts;
    private bool _wBuilt, _wBusy;

    private StackPanel _wTabs = null!, _wMonitors = null!, _wFits = null!, _wFilters = null!;
    private UniformGrid _wGrid = null!;
    private TextBlock _wStatus = null!;
    private Button _wMore = null!;
    private Border _wAuto = null!;

    private void LoadWalls()
    {
        if (!_wBuilt) BuildWalls();
        RenderWallOptions();
        _ = ReloadWallsAsync();
    }

    // ------------------------------------------------------------------
    //  Estructura de la pagina (una vez)
    // ------------------------------------------------------------------
    private void BuildWalls()
    {
        _wBuilt = true;
        App.WallChanged += () => Dispatcher.BeginInvoke(() => { if (PageWalls.Visibility == Visibility.Visible && _wTab == "dl") _ = ReloadWallsAsync(); });

        // Donde y como se aplica
        var opts = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 16) };
        var os = new StackPanel();
        _wMonitors = new StackPanel { Orientation = Orientation.Horizontal };
        _wFits = new StackPanel { Orientation = Orientation.Horizontal };
        os.Children.Add(OptRow(T("walls.applyon"), _wMonitors));
        os.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 12, 0, 12), Background = (Brush)FindResource("Line2") });
        os.Children.Add(OptRow(T("walls.fit"), _wFits));
        opts.Child = os;
        WallsHost.Children.Add(opts);

        // Pestanas de origen
        _wTabs = new StackPanel { Orientation = Orientation.Horizontal };
        var tabsBox = new Border { Style = (Style)FindResource("SegBox"), HorizontalAlignment = HorizontalAlignment.Left, Child = _wTabs, Margin = new Thickness(0, 0, 0, 14) };
        WallsHost.Children.Add(tabsBox);

        _wFilters = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        WallsHost.Children.Add(_wFilters);

        // Cambio automatico (solo en Favoritos)
        _wAuto = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 14), Visibility = Visibility.Collapsed };
        WallsHost.Children.Add(_wAuto);

        _wStatus = new TextBlock { Style = (Style)FindResource("Sub"), FontSize = 12.5, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
        WallsHost.Children.Add(_wStatus);

        _wGrid = new UniformGrid { Columns = 4 };
        WallsHost.Children.Add(_wGrid);
        PageWalls.SizeChanged += (_, _) => FitWallColumns();
        // Al bajar, se cargan mas solos
        PageWalls.ScrollChanged += async (_, e) =>
        {
            if (e.ExtentHeightChange != 0 || (e.VerticalChange == 0 && e.ViewportHeightChange == 0)) return;   // solo cuando el usuario baja, no cuando crece la lista
            if (_wLoadingMore) { _wScrolledWhileLoading = true; return; }
            if (NearWallsEnd()) await MoreWallsAsync();
        };

        _wMore = new Button { Style = (Style)FindResource("GhostButton"), Content = T("walls.more"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        _wMore.Click += async (_, _) => await MoreWallsAsync();
        WallsHost.Children.Add(_wMore);

        var credit = new TextBlock { Text = T("walls.credit"), Style = (Style)FindResource("Sub"), FontSize = 11.5, Margin = new Thickness(0, 18, 0, 0), TextWrapping = TextWrapping.Wrap };
        WallsHost.Children.Add(credit);
    }

    private FrameworkElement OptRow(string label, Panel seg)
    {
        var dp = new DockPanel();
        var box = new Border { Style = (Style)FindResource("SegBox"), Child = seg };
        DockPanel.SetDock(box, Dock.Right);
        dp.Children.Add(box);
        dp.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("H2"), VerticalAlignment = VerticalAlignment.Center });
        return dp;
    }

    private void FitWallColumns()
    {
        if (_wGrid is null) return;
        var w = PageWalls.ActualWidth - 72;
        _wGrid.Columns = Math.Clamp((int)(w / 230), 2, 6);
    }

    /// <summary>Monitor, ajuste y pestanas (cambian con los ajustes y el numero de favoritos).</summary>
    private void RenderWallOptions()
    {
        var s = _settings;
        var mons = new List<Wallpapers.Monitor>();
        try { mons = Wallpapers.Monitors(); } catch (Exception ex) { Logger.Warn(T("lg.wall.fail", ex.Message)); }
        if (s.WallMonitor.Length > 0 && !mons.Any(m => m.Id == s.WallMonitor)) s.WallMonitor = "";
        var items = new List<(string, string)> { ("", T("walls.all")) };
        for (int i = 0; i < mons.Count; i++)
        {
            var m = mons[i];
            items.Add((m.Id, T(m.Left == 0 && m.Top == 0 ? "hud.monitor.primary" : "hud.monitor.n", i + 1, m.Width, m.Height)));
        }
        Seg(_wMonitors, "wallmon", items.Count > 2 ? items.ToArray() : [("", T("walls.all"))], s.WallMonitor, v => { s.WallMonitor = v; s.Save(); });
        Seg(_wFits, "wallfit", Wallpapers.Fits.Select(f => (f, T("walls.fit." + f))).ToArray(), s.WallFit, v => { s.WallFit = v; s.Save(); });
        Seg(_wTabs, "walltab", [("wh", "Wallhaven"), ("gh", T("walls.tab.gh")), ("fav", T("walls.tab.fav", s.WallFavs.Count)), ("dl", T("walls.tab.dl"))], _wTab,
            v => { _wTab = v; _ = ReloadWallsAsync(); });
        FitWallColumns();
    }

    // ------------------------------------------------------------------
    //  Cargar la lista de la pestana activa
    // ------------------------------------------------------------------
    private async Task ReloadWallsAsync()
    {
        _wCts?.Cancel();
        var cts = _wCts = new CancellationTokenSource();
        _wGrid.Children.Clear();
        _wShown = 0; _wPage = 1; _wLast = 1; _wScrolledWhileLoading = false;
        _wItems = [];
        _wMore.Visibility = Visibility.Collapsed;
        _wAuto.Visibility = _wTab == "fav" ? Visibility.Visible : Visibility.Collapsed;
        if (_wTab == "fav") RenderWallAuto();
        _wFilters.Children.Clear();
        _wStatus.Text = T("walls.loading");
        try
        {
            switch (_wTab)
            {
                case "gh":
                    var col = Wallpapers.Collections.FirstOrDefault(c => c.Id == _wCol) ?? Wallpapers.Collections[0];
                    RenderCollectionChips();
                    var all = await Wallpapers.CollectionAsync(col, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    RenderStyleChips(all, col.Id == Wallpapers.BingId);
                    IEnumerable<Wallpapers.Item> q = all;
                    if (_wStyle.Length > 0) q = q.Where(i => i.Style == _wStyle);
                    if (_wText.Trim().Length > 0) q = q.Where(i => i.Name.Contains(_wText.Trim(), StringComparison.OrdinalIgnoreCase) || i.Style.Contains(_wText.Trim(), StringComparison.OrdinalIgnoreCase));
                    // Bing ya viene de mas nuevo a mas antiguo; el resto, mezclado para que no salga todo de la misma carpeta
                    if (col.Id != Wallpapers.BingId && _wStyle.Length == 0) q = q.OrderBy(i => Hash32(i.Id));
                    _wItems = q.ToList();
                    _wStatus.Text = T("walls.count", _wItems.Count);
                    ShowMoreFromList();
                    break;
                case "wh":
                    RenderWhFilters();
                    await LoadWhPageAsync(cts.Token);
                    break;
                case "fav":
                    _wItems = _settings.WallFavs.ToList();
                    _wStatus.Text = _wItems.Count == 0 ? T("walls.empty.fav") : T("walls.count", _wItems.Count);
                    ShowMoreFromList();
                    break;
                case "dl":
                    var open = new Button { Style = (Style)FindResource("GhostButton"), Content = T("walls.openfolder"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
                    open.Click += (_, _) => { Directory.CreateDirectory(Wallpapers.DownloadDir); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Wallpapers.DownloadDir}\"") { UseShellExecute = true }); };
                    _wFilters.Children.Add(open);
                    _wItems = Wallpapers.Downloaded().Select(f => new Wallpapers.Item("local", f, Path.GetFileNameWithoutExtension(f), "", f, f)).ToList();
                    _wStatus.Text = _wItems.Count == 0 ? T("walls.empty.dl") : T("walls.count", _wItems.Count);
                    ShowMoreFromList();
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!cts.IsCancellationRequested) _wStatus.Text = T("walls.error", ex.Message); }
    }

    private static int Hash32(string s) { unchecked { int h = 23; foreach (var c in s) h = h * 31 + c; return h; } }

    private void ShowMoreFromList()
    {
        foreach (var it in _wItems.Skip(_wShown).Take(WallPageSize)) AddWallCard(it);
        _wShown = Math.Min(_wItems.Count, _wShown + WallPageSize);
        _wMore.Visibility = _wShown < _wItems.Count ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task MoreWallsAsync()
    {
        if (_wLoadingMore) return;
        _wLoadingMore = true;
        try
        {
            if (_wTab == "wh") { _wPage++; await LoadWhPageAsync(_wCts?.Token ?? CancellationToken.None); }
            else ShowMoreFromList();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _wStatus.Text = T("walls.error", ex.Message); }
        finally { _wLoadingMore = false; }
        // Si bajo mientras cargaba y sigue abajo del todo, una tanda mas (nunca en bucle)
        if (_wScrolledWhileLoading)
        {
            _wScrolledWhileLoading = false;
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            if (NearWallsEnd()) await MoreWallsAsync();
        }
    }

    private bool NearWallsEnd() =>
        PageWalls.Visibility == Visibility.Visible && _wMore.Visibility == Visibility.Visible && _wMore.IsEnabled && !_wLoadingMore &&
        PageWalls.VerticalOffset + PageWalls.ViewportHeight >= PageWalls.ExtentHeight - 700;

    private async Task LoadWhPageAsync(CancellationToken ct)
    {
        _wMore.IsEnabled = false;
        try
        {
            var (items, last) = await Wallpapers.WallhavenAsync(_wq, _wPage, ct);
            if (ct.IsCancellationRequested) return;
            _wLast = last;
            foreach (var it in items) AddWallCard(it);
            _wShown += items.Count;
            _wStatus.Text = _wShown == 0 ? T("walls.none") : T("walls.count.wh", _wShown);
            _wMore.Visibility = _wPage < _wLast ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _wMore.IsEnabled = true; }
    }

    // ------------------------------------------------------------------
    //  Filtros
    // ------------------------------------------------------------------
    /// <summary>Colecciones de GitHub y buscador dentro de la coleccion.</summary>
    private void RenderCollectionChips()
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var c in Wallpapers.Collections)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = c.Name, GroupName = "wallcol", IsChecked = c.Id == _wCol, ToolTip = string.Join(" · ", c.Repos.Select(r => "github.com/" + r.Name)) };
            var id = c.Id;
            rb.Click += (_, _) => { _wCol = id; _wStyle = ""; _wText = ""; _ = ReloadWallsAsync(); };
            wrap.Children.Add(rb);
        }
        _wFilters.Children.Add(new TextBlock { Text = T("walls.collection"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        _wFilters.Children.Add(wrap);
        _wFilters.Children.Add(SearchRow(_wText, T(_wCol == Wallpapers.BingId ? "walls.search.bing" : "walls.search.col"), t => { _wText = t; _ = ReloadWallsAsync(); }));
    }

    /// <summary>Caja de busqueda con texto de ayuda y boton.</summary>
    private FrameworkElement SearchRow(string text, string hintText, Action<string> go)
    {
        var search = new TextBox { Text = text, Padding = new Thickness(10, 7, 10, 7), MinWidth = 320, VerticalContentAlignment = VerticalAlignment.Center };
        search.SetResourceReference(BackgroundProperty, "Scope");
        search.SetResourceReference(ForegroundProperty, "Ink");
        search.SetResourceReference(BorderBrushProperty, "Edge");
        var btn = new Button { Style = (Style)FindResource("PrimaryButton"), Content = T("walls.search"), Margin = new Thickness(8, 0, 0, 0) };
        btn.Click += (_, _) => go(search.Text);
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter) go(search.Text); };
        var hint = new TextBlock { Text = hintText, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
                                   Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        search.TextChanged += (_, _) => hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var box = new Grid();
        box.Children.Add(search); box.Children.Add(hint);
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false };
        row.Children.Add(box); row.Children.Add(btn);
        return row;
    }

    private void RenderStyleChips(List<Wallpapers.Item> all, bool years)
    {
        var wrap = new WrapPanel();
        void Chip(string value, string label)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = label, GroupName = "wallstyle", IsChecked = value == _wStyle };
            rb.Click += (_, _) => { _wStyle = value; _ = ReloadWallsAsync(); };
            wrap.Children.Add(rb);
        }
        Chip("", T("walls.style.all", all.Count));
        foreach (var (st, n) in Wallpapers.Styles(all, years)) Chip(st, $"{st}  {n}");
        _wFilters.Children.Add(wrap);
    }

    private void RenderWhFilters()
    {
        _wFilters.Children.Add(SearchRow(_wq.Text, T("walls.search.hint"), t => { _wq = _wq with { Text = t }; _ = ReloadWallsAsync(); }));

        // Orden, categoria y resolucion
        var segs = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        Border Box(string group, (string, string)[] items, string cur, Action<string> pick)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            Seg(sp, group, items, cur, pick);
            return new Border { Style = (Style)FindResource("SegBox"), Child = sp, Margin = new Thickness(0, 0, 10, 10) };
        }
        segs.Children.Add(Box("whsort", [("toplist", T("walls.sort.top")), ("date_added", T("walls.sort.new")), ("views", T("walls.sort.views")), ("random", T("walls.sort.random"))],
            _wq.Sort, v => { _wq = _wq with { Sort = v }; _ = ReloadWallsAsync(); }));
        segs.Children.Add(Box("whcat", [("111", T("walls.cat.all")), ("100", T("walls.cat.general")), ("010", "Anime"), ("001", T("walls.cat.people"))],
            _wq.Cats, v => { _wq = _wq with { Cats = v }; _ = ReloadWallsAsync(); }));
        segs.Children.Add(Box("whres", [("", T("walls.res.any")), ("1920x1080", "1080p"), ("2560x1440", "1440p"), ("3840x2160", "4K")],
            _wq.MinRes, v => { _wq = _wq with { MinRes = v }; _ = ReloadWallsAsync(); }));
        _wFilters.Children.Add(segs);

        // Color
        var colors = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        colors.Children.Add(new TextBlock { Text = T("walls.color"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        var any = new RadioButton { Style = (Style)FindResource("Chip"), Content = T("walls.color.any"), GroupName = "whcolor", IsChecked = _wq.Color.Length == 0, Margin = new Thickness(0, 0, 8, 0) };
        any.Click += (_, _) => { _wq = _wq with { Color = "" }; _ = ReloadWallsAsync(); };
        colors.Children.Add(any);
        foreach (var hex in Wallpapers.WhColors)
        {
            var c = (Color)ColorConverter.ConvertFromString("#" + hex);
            var rb = new RadioButton { Style = (Style)FindResource("SwatchPick"), Background = new SolidColorBrush(c), GroupName = "whcolor", IsChecked = _wq.Color == hex, ToolTip = "#" + hex, Margin = new Thickness(0, 0, 2, 0) };
            var h = hex;
            rb.Click += (_, _) => { _wq = _wq with { Color = h }; _ = ReloadWallsAsync(); };
            colors.Children.Add(rb);
        }
        _wFilters.Children.Add(colors);
    }

    private void RenderWallAuto()
    {
        var s = _settings;
        var sp = new StackPanel();
        var toggle = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = s.WallAuto };
        var head = new StackPanel();
        head.Children.Add(new TextBlock { Text = T("walls.auto"), Style = (Style)FindResource("H2") });
        head.Children.Add(new TextBlock { Text = T("walls.auto.sub"), Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        toggle.Content = head;
        toggle.Click += (_, _) => { s.WallAuto = toggle.IsChecked == true; s.Save(); App.ApplyWallAuto(); };
        sp.Children.Add(toggle);
        sp.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 12, 0, 12), Background = (Brush)FindResource("Line2") });
        var every = new StackPanel { Orientation = Orientation.Horizontal };
        Seg(every, "wallevery", [("15", "15 min"), ("30", "30 min"), ("60", "1 h"), ("180", "3 h"), ("1440", T("walls.auto.day"))], s.WallAutoMinutes.ToString(),
            v => { s.WallAutoMinutes = int.Parse(v); s.Save(); });
        var next = new Button { Style = (Style)FindResource("GhostButton"), Content = T("walls.auto.next"), Margin = new Thickness(10, 0, 0, 0) };
        next.Click += async (_, _) => { next.IsEnabled = false; await App.NextWallAsync(); next.IsEnabled = true; ShowToast(T("walls.applied")); };
        var row = new DockPanel();
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(new Border { Style = (Style)FindResource("SegBox"), Child = every });
        right.Children.Add(next);
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(new TextBlock { Text = T("walls.auto.every"), Style = (Style)FindResource("H2"), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(row);
        _wAuto.Child = sp;
    }

    // ------------------------------------------------------------------
    //  Tarjeta de un fondo
    // ------------------------------------------------------------------
    private void AddWallCard(Wallpapers.Item it)
    {
        var card = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 12), ClipToBounds = true };
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        card.SetResourceReference(Border.BackgroundProperty, "Scope");
        var sp = new StackPanel();
        var img = new Image { Stretch = Stretch.UniformToFill, Cursor = Cursors.Hand, ToolTip = T("walls.apply") };
        var imgBox = new Border { CornerRadius = new CornerRadius(9, 9, 0, 0), ClipToBounds = true, Child = img };
        imgBox.SetResourceReference(Border.BackgroundProperty, "Track");
        card.SizeChanged += (_, _) => imgBox.Height = Math.Max(60, card.ActualWidth * 9 / 16);
        sp.Children.Add(imgBox);

        var bar = new DockPanel { Margin = new Thickness(10, 6, 6, 6) };
        Button IconBtn(string glyph, string tip)
        {
            var b = new Button { Style = (Style)FindResource("FootButton"), ToolTip = tip, Padding = new Thickness(6, 2, 6, 2),
                                 Content = new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("Icons"), FontSize = 14 } };
            DockPanel.SetDock(b, Dock.Right);
            return b;
        }
        var apply = IconBtn("", T("walls.apply"));
        apply.Click += async (_, _) => await ApplyWallAsync(it);
        bar.Children.Add(apply);
        var lockBtn = IconBtn("\uE72E", T("walls.lock"));
        lockBtn.Click += async (_, _) => await ApplyLockAsync(it);
        bar.Children.Add(lockBtn);
        if (it.Source == "local")
        {
            var del = IconBtn("", T("walls.delete"));
            del.Click += (_, _) => { try { File.Delete(it.Full); } catch { } _ = ReloadWallsAsync(); };
            bar.Children.Add(del);
        }
        else
        {
            var star = IconBtn(IsFav(it) ? "" : "", IsFav(it) ? T("walls.fav.remove") : T("walls.fav.add"));
            ((TextBlock)star.Content).SetResourceReference(TextBlock.ForegroundProperty, IsFav(it) ? "Accent" : "Nav");
            star.Click += (_, _) =>
            {
                ToggleFav(it);
                bool f = IsFav(it);
                var tb = (TextBlock)star.Content;
                tb.Text = f ? "" : "";
                tb.SetResourceReference(TextBlock.ForegroundProperty, f ? "Accent" : "Nav");
                star.ToolTip = f ? T("walls.fav.remove") : T("walls.fav.add");
                RenderWallOptions();
                if (_wTab == "fav") _ = ReloadWallsAsync();
            };
            bar.Children.Add(star);
        }
        var label = it.Source == "wh" ? $"{it.Width}×{it.Height}" : it.Name;
        var name = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = it.Source == "gh" ? $"{it.Style} · {it.Name}" : it.Name };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        bar.Children.Add(name);
        sp.Children.Add(bar);
        card.Child = sp;
        img.MouseLeftButtonUp += async (_, _) => await ApplyWallAsync(it);
        _wGrid.Children.Add(card);
        _ = LoadThumbAsync(it, img);
    }

    private async Task LoadThumbAsync(Wallpapers.Item it, Image img)
    {
        try
        {
            var ct = _wCts?.Token ?? CancellationToken.None;
            var file = it.Source == "local" ? it.Full : await Wallpapers.ThumbAsync(it, ct);
            if (file is null || ct.IsCancellationRequested) return;
            var bmp = await Task.Run(() =>
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.DecodePixelWidth = 480;
                b.UriSource = new Uri(file);
                b.EndInit();
                b.Freeze();
                return b;
            }, ct);
            img.Source = bmp;
        }
        catch { }
    }

    private bool IsFav(Wallpapers.Item it) => _settings.WallFavs.Any(f => f.Source == it.Source && f.Id == it.Id);

    private void ToggleFav(Wallpapers.Item it)
    {
        var s = _settings;
        if (IsFav(it)) s.WallFavs.RemoveAll(f => f.Source == it.Source && f.Id == it.Id);
        else s.WallFavs.Add(it);
        s.Save();
        App.ApplyWallAuto();
    }

    private async Task ApplyWallAsync(Wallpapers.Item it)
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
            var s = _settings;
            await Task.Run(() => Wallpapers.Apply(file, s.WallMonitor, s.WallFit));
            _wStatus.Text = prev;
            ShowToast(T("walls.applied"));
        }
        catch (Exception ex)
        {
            _wStatus.Text = T("walls.error", ex.Message);
            Logger.Warn(T("lg.wall.fail", ex.Message));
        }
        finally { _wBusy = false; }
    }
}
