using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Juegos → Steam → Logros: desbloquear o bloquear logros y editar estadisticas (como Steam Achievement Manager).</summary>
public partial class MainWindow
{
    private List<SteamStats.Game>? _saGames;
    private string _saSearch = "", _saAchSearch = "", _saStatus = "", _saView = "all";
    private int _saShown;
    private bool _saBusy, _saStatEdit;
    private SteamStats.Session? _saSession;
    private SteamStats.GameData? _saData;
    private readonly Dictionary<string, bool> _saPending = [];
    private readonly Dictionary<string, double> _saStatPending = [];
    private CancellationTokenSource? _saBulkCts;
    private readonly Dictionary<string, BitmapImage> _saImg = [];
    private Dictionary<uint, SteamStats.Progress> _saProg = [];

    private async Task RefreshSteamProgressAsync()
    {
        if (_saGames is null) return;
        var ids = _saGames.Select(g => g.Id).ToList();
        _saProg = await Task.Run(() => SteamStats.ReadProgress(ids));
    }

    /// <summary>Juegos a los que les faltan logros (segun lo que Steam tiene guardado en este PC).</summary>
    private List<SteamStats.Game> SaMissingGames() => _saGames?.Where(g => _saProg.TryGetValue(g.Id, out var p) && p.Missing).ToList() ?? [];

    private static string SteamErr(Exception ex) => ex is SteamStats.SteamError se
        ? se.Code switch
        {
            "nosteam" => T("sa.e.nosteam"),
            "notrunning" or "offline" => T("sa.e.notrunning"),
            "notowned" => T("sa.e.notowned"),
            "schema" => T("sa.e.schema"),
            "timeout" => T("sa.e.timeout"),
            "store" => T("sa.e.store"),
            _ => T("sa.e.other", se.Code),
        }
        : T("sa.e.other", ex.Message);

    private BitmapImage? SaImage(string? url, int width)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (_saImg.TryGetValue(url, out var img)) return img;
        try
        {
            img = new BitmapImage();
            img.BeginInit();
            img.UriSource = new Uri(url);
            img.DecodePixelWidth = width;
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.EndInit();
            _saImg[url] = img;
            return img;
        }
        catch { return null; }
    }

    private void CloseSteamGame()
    {
        _saSession?.Dispose();
        _saSession = null;
        _saData = null;
        _saPending.Clear();
        _saStatPending.Clear();
        _saStatEdit = false;
    }

    private async Task LoadSteamAchAsync(bool reload = false)
    {
        if (_saData is not null) { RenderSteamAch(); return; }
        if (_saGames is not null && !reload) { RenderSteamAch(); return; }
        if (_saBusy) return;
        _saBusy = true;
        _saStatus = T("sa.loading");
        RenderSteamAch();
        try
        {
            _saGames = await SteamStats.ListGamesAsync(CancellationToken.None);
            await RefreshSteamProgressAsync();
            _saStatus = "";
            Logger.Info(T("lg.sa.list", _saGames.Count));
        }
        catch (Exception ex) { _saStatus = SteamErr(ex); Logger.Warn(T("lg.sa.fail", ex.Message)); }
        finally { _saBusy = false; }
        RenderSteamAch();
    }

    private void RenderSteamAch()
    {
        SteamAchHost.Children.Clear();
        if (_saData is not null) { RenderSteamGame(); return; }

        // ---- Cabecera: estado y boton para todos los juegos
        var card = new Border { Style = (Style)FindResource("Card") };
        var sp = new StackPanel();
        if (_saGames is not null)
        {
            sp.Children.Add(new TextBlock { Text = T("sa.count", _saGames.Count), Style = (Style)FindResource("H2") });
            sp.Children.Add(new TextBlock { Text = T("sa.protected.sub"), Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 4, 0, 12), TextWrapping = TextWrapping.Wrap });
        }
        if (_saStatus.Length > 0) sp.Children.Add(Note(_saStatus, _saBusy || _saBulkCts is not null ? "Accent" : _saGames is null ? "Warn" : "Muted"));
        if (_saBusy || _saBulkCts is not null) sp.Children.Add(new ProgressBar { Style = (Style)FindResource("ThinBar"), IsIndeterminate = _saBulkCts is null, Value = _saBulkProgress, Maximum = 1, Margin = new Thickness(0, 0, 0, 12) });
        var actions = new WrapPanel();
        if (_saBulkCts is not null)
        {
            var stop = new Button { Style = (Style)FindResource("GhostButton"), Content = T("sa.b.stop"), Margin = new Thickness(0, 0, 8, 0) };
            stop.Click += (_, _) => _saBulkCts?.Cancel();
            actions.Children.Add(stop);
        }
        else
        {
            var refresh = new Button { Style = (Style)FindResource("GhostButton"), Content = T("sa.b.refresh"), Margin = new Thickness(0, 0, 8, 0), IsEnabled = !_saBusy };
            refresh.Click += async (_, _) => await LoadSteamAchAsync(true);
            actions.Children.Add(refresh);
            if (_saGames is { Count: > 0 })
            {
                bool onlyMissing = _settings.SteamAchMissing;
                int targets = onlyMissing ? SaMissingGames().Count(g => _saProg[g.Id].Unlockable > 0) : _saGames.Count;
                var all = new Button { Style = (Style)FindResource("PrimaryButton"), Content = onlyMissing ? T("sa.b.unlockmissing", targets) : T("sa.b.unlockeverything"), Margin = new Thickness(0, 0, 8, 0), IsEnabled = !_saBusy && targets > 0 };
                all.Click += async (_, _) => await UnlockEverythingAsync();
                actions.Children.Add(all);
            }
        }
        sp.Children.Add(actions);
        card.Child = sp;
        SteamAchHost.Children.Add(card);
        if (_saGames is null || _saGames.Count == 0) return;

        // ---- Lista de juegos
        var search = SaSearchBox(_saSearch, T("sa.search.games"), t => { _saSearch = t; FillSteamGrid(); });
        var bar = new DockPanel { Margin = new Thickness(0, 20, 0, 12), LastChildFill = false };
        var onlyRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var onlyLbl = new TextBlock { Text = T("sa.onlymissing", SaMissingGames().Count), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, ToolTip = T("sa.onlymissing.tip") };
        onlyLbl.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var only = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = _settings.SteamAchMissing, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
                                  IsEnabled = _saBulkCts is null, ToolTip = T("sa.onlymissing.tip") };
        only.Click += (_, _) =>
        {
            _settings.SteamAchMissing = only.IsChecked == true;
            if (!App.SnapMode) _settings.Save();
            RenderSteamAch();
        };
        onlyRow.Children.Add(onlyLbl); onlyRow.Children.Add(only);
        DockPanel.SetDock(onlyRow, Dock.Right);
        bar.Children.Add(onlyRow);
        bar.Children.Add(search);
        SteamAchHost.Children.Add(bar);
        _saGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = SaColumns(), Margin = new Thickness(-6, -6, -6, 0), VerticalAlignment = VerticalAlignment.Top };
        SteamAchHost.Children.Add(_saGrid);
        _saMore = new TextBlock { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        _saMore.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        SteamAchHost.Children.Add(_saMore);
        if (!_saHooked)
        {
            _saHooked = true;
            // Columnas segun el ancho de la ventana, y mas juegos al llegar abajo
            SteamAchHost.SizeChanged += (_, _) => { if (_saGrid is not null) _saGrid.Columns = SaColumns(); };
            PageSteamAch.ScrollChanged += (_, e) =>
            {
                if (_saData is null && _saGrid is not null && _saShown < _saFiltered.Count && PageSteamAch.VerticalOffset + PageSteamAch.ViewportHeight > PageSteamAch.ExtentHeight - 700)
                    AddSteamTiles(60);
            };
        }
        FillSteamGrid();
    }

    private System.Windows.Controls.Primitives.UniformGrid? _saGrid;
    private TextBlock? _saMore;
    private bool _saHooked;
    private List<SteamStats.Game> _saFiltered = [];

    /// <summary>Tantas columnas como quepan con portadas de al menos 200 px.</summary>
    private int SaColumns() => Math.Max(2, (int)((SteamAchHost.ActualWidth > 0 ? SteamAchHost.ActualWidth : 900) + 12) / (200 + 12));

    private void FillSteamGrid()
    {
        if (_saGrid is null || _saGames is null) return;
        _saGrid.Children.Clear();
        _saShown = 0;
        _saFiltered = (_settings.SteamAchMissing ? SaMissingGames() : _saGames).Where(g => _saSearch.Length == 0 || g.Name.Contains(_saSearch, StringComparison.CurrentCultureIgnoreCase) || g.Id.ToString() == _saSearch).ToList();
        AddSteamTiles(Math.Max(60, SaColumns() * 8));
    }

    private void AddSteamTiles(int count)
    {
        if (_saGrid is null) return;
        foreach (var g in _saFiltered.Skip(_saShown).Take(count))
        {
            var b = new Border { Margin = new Thickness(6), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), BorderThickness = new Thickness(1),
                                 Cursor = _saBulkCts is null ? Cursors.Hand : Cursors.Arrow, ToolTip = g.Name };
            b.SetResourceReference(Border.BackgroundProperty, "Scope");
            b.SetResourceReference(Border.BorderBrushProperty, "Edge");
            b.MouseEnter += (_, _) => { if (_saBulkCts is null) b.SetResourceReference(Border.BorderBrushProperty, "Accent"); };
            b.MouseLeave += (_, _) => b.SetResourceReference(Border.BorderBrushProperty, "Edge");
            b.MouseLeftButtonUp += async (_, _) => { if (_saBulkCts is null) await OpenSteamGameAsync(g); };
            var st = new StackPanel();
            // Portada con la proporcion de las de Steam (231x87) a cualquier ancho
            var ph = new Border { Height = 82, CornerRadius = new CornerRadius(5), ClipToBounds = true };
            ph.SizeChanged += (_, e) => { if (e.WidthChanged) ph.Height = Math.Round(e.NewSize.Width * 87 / 231); };
            ph.SetResourceReference(Border.BackgroundProperty, "Line2");
            if (SaImage(g.Image, 460) is { } img) ph.Child = new Image { Source = img, Stretch = Stretch.UniformToFill };
            st.Children.Add(ph);
            var name = new TextBlock { Text = g.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 8, 2, 2), TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            st.Children.Add(name);
            if (_saProg.TryGetValue(g.Id, out var pr))
            {
                var pg = new TextBlock { Text = T("sa.progress", pr.Got, pr.Total), FontSize = 11.5, Margin = new Thickness(2, 0, 2, 2) };
                pg.SetResourceReference(TextBlock.ForegroundProperty, pr.Missing ? "Faint" : "Accent");
                st.Children.Add(pg);
            }
            b.Child = st;
            _saGrid.Children.Add(b);
        }
        _saShown = Math.Min(_saFiltered.Count, _saShown + count);
        if (_saMore is not null)
        {
            _saMore.Text = _saFiltered.Count == 0 ? T("sa.nomatch") : T("sa.shown", _saShown, _saFiltered.Count);
            _saMore.Visibility = _saFiltered.Count == 0 || _saShown < _saFiltered.Count ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>
    /// Texto de ayuda de una caja de texto, en el mismo sitio, tamaño y letra que lo que se escribe
    /// (borde de 1 px + el relleno de la caja, que el tema aplica dos veces: al borde y al texto, + 2 px de WPF).
    /// </summary>
    internal static TextBlock Placeholder(TextBox box, string text)
    {
        var hint = new TextBlock { Text = text, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                                   Margin = new Thickness(1 + box.Padding.Left * 2 + 2, 0, box.Padding.Right * 2 + 3, 0),
                                   Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        hint.SetBinding(TextBlock.FontSizeProperty, new System.Windows.Data.Binding(nameof(TextBox.FontSize)) { Source = box });
        hint.SetBinding(TextBlock.FontFamilyProperty, new System.Windows.Data.Binding(nameof(TextBox.FontFamily)) { Source = box });
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        return hint;
    }

    private FrameworkElement SaSearchBox(string text, string hintText, Action<string> changed)
    {
        var search = new TextBox { Text = text, Padding = new Thickness(10, 7, 10, 7), MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 320, VerticalContentAlignment = VerticalAlignment.Center };
        search.SetResourceReference(BackgroundProperty, "Scope");
        search.SetResourceReference(ForegroundProperty, "Ink");
        search.SetResourceReference(BorderBrushProperty, "Edge");
        search.SetResourceReference(TextBox.CaretBrushProperty, "Accent");
        var hint = Placeholder(search, hintText);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => { timer.Stop(); changed(search.Text.Trim()); };
        search.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
        var box = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        box.Children.Add(search); box.Children.Add(hint);
        return box;
    }

    private async Task OpenSteamGameAsync(SteamStats.Game g)
    {
        if (_saBusy) return;
        CloseSteamGame();
        _saBusy = true;
        _saStatus = T("sa.opening", g.Name);
        RenderSteamAch();
        try
        {
            _saSession = SteamStats.Session.Open(g.Id);
            _saData = await _saSession.LoadAsync(CancellationToken.None);
            _saData = _saData with { Name = g.Name };
            _saStatus = "";
            _saAchSearch = "";
            _saView = "all";
        }
        catch (Exception ex)
        {
            CloseSteamGame();
            _saStatus = g.Name + ": " + SteamErr(ex);
            Logger.Warn(T("lg.sa.fail", g.Name + ": " + ex.Message));
        }
        finally { _saBusy = false; }
        RenderSteamAch();
    }

    private void RenderSteamGame()
    {
        var d = _saData!;
        bool Now(SteamStats.Achievement a) => _saPending.TryGetValue(a.Id, out var v) ? v : a.Achieved;
        int got = d.Achievements.Count(Now), prot = d.Achievements.Count(a => a.Protected);

        // ---- Cabecera del juego
        var card = new Border { Style = (Style)FindResource("Card") };
        var sp = new StackPanel();
        var top = new DockPanel();
        var back = new Button { Style = (Style)FindResource("GhostButton"), Content = "← " + T("sa.b.back"), IsEnabled = !_saBusy, VerticalAlignment = VerticalAlignment.Top };
        back.Click += async (_, _) =>
        {
            if ((_saPending.Count > 0 || _saStatPending.Count > 0) && !await Confirm("STEAM", T("sa.discard.t"), T("sa.discard.x"), T("sa.b.discard"), T("dlg.cancel"))) return;
            CloseSteamGame();
            await RefreshSteamProgressAsync();
            RenderSteamAch();
        };
        DockPanel.SetDock(back, Dock.Right);
        top.Children.Add(back);
        var head = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        head.Children.Add(new TextBlock { Text = d.Name, Style = (Style)FindResource("H2"), TextTrimming = TextTrimming.CharacterEllipsis });
        head.Children.Add(new TextBlock { Text = T("sa.game.count", got, d.Achievements.Count) + (prot > 0 ? " · " + T("sa.game.prot", prot) : ""), Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 4, 0, 0) });
        top.Children.Add(head);
        sp.Children.Add(top);
        sp.Children.Add(new ProgressBar { Style = (Style)FindResource("ThinBar"), Maximum = Math.Max(1, d.Achievements.Count), Value = got, Margin = new Thickness(0, 12, 0, 12) });
        sp.Children.Add(Note(T("sa.playing"), "Muted"));
        if (prot > 0) sp.Children.Add(Note(T("sa.protected.note"), "Error"));
        if (_saStatus.Length > 0) sp.Children.Add(Note(_saStatus, _saBusy ? "Accent" : "Muted"));

        var actions = new WrapPanel();
        Button Btn(string text, bool primary, Action act)
        {
            var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(0, 0, 8, 8), IsEnabled = !_saBusy };
            b.Click += (_, _) => act();
            actions.Children.Add(b);
            return b;
        }
        void SetAll(Func<SteamStats.Achievement, bool> want)
        {
            foreach (var a in d.Achievements.Where(a => !a.Protected))
            {
                bool v = want(a);
                if (v == a.Achieved) _saPending.Remove(a.Id); else _saPending[a.Id] = v;
            }
            RenderSteamAch();
        }
        Btn(T("sa.b.unlockall"), false, () => SetAll(_ => true));
        Btn(T("sa.b.lockall"), false, () => SetAll(_ => false));
        Btn(T("sa.b.invert"), false, () => SetAll(a => !Now(a)));
        int changes = _saPending.Count + _saStatPending.Count;
        if (changes > 0)
        {
            Btn(T("sa.b.save", changes), true, async () => await SaveSteamAsync());
            Btn(T("sa.b.undo"), false, () => { _saPending.Clear(); _saStatPending.Clear(); RenderSteamAch(); });
        }
        sp.Children.Add(actions);
        card.Child = sp;
        SteamAchHost.Children.Add(card);

        // ---- Filtros
        var bar = new WrapPanel { Margin = new Thickness(0, 20, 0, 12) };
        void Chip(string v, string label)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = label, GroupName = "saview", IsChecked = v == _saView };
            rb.Click += (_, _) => { _saView = v; RenderSteamAch(); };
            bar.Children.Add(rb);
        }
        Chip("all", T("sa.v.all", d.Achievements.Count));
        Chip("got", T("sa.v.got", got));
        Chip("locked", T("sa.v.locked", d.Achievements.Count - got));
        SteamAchHost.Children.Add(bar);
        SteamAchHost.Children.Add(SaSearchBox(_saAchSearch, T("sa.search.ach"), t => { _saAchSearch = t; RenderSteamAch(); }));

        // ---- Logros
        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var shown = d.Achievements.Where(a => _saView == "all" || (_saView == "got") == Now(a))
                                  .Where(a => _saAchSearch.Length == 0 || a.Name.Contains(_saAchSearch, StringComparison.CurrentCultureIgnoreCase) || a.Desc.Contains(_saAchSearch, StringComparison.CurrentCultureIgnoreCase));
        foreach (var a in shown)
        {
            bool on = Now(a), pending = _saPending.ContainsKey(a.Id);
            var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 6), BorderThickness = new Thickness(1) };
            row.SetResourceReference(Border.BackgroundProperty, "Scope");
            row.SetResourceReference(Border.BorderBrushProperty, a.Protected ? "Error" : pending ? "Accent" : "Edge");
            var dp = new DockPanel();
            var icon = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(5), ClipToBounds = true, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            icon.SetResourceReference(Border.BackgroundProperty, "Line2");
            var file = on ? a.Icon : a.IconGray;
            if (file is not null && SaImage(SteamStats.IconUrl(d.Id, file), 96) is { } img) icon.Child = new Image { Source = img };
            DockPanel.SetDock(icon, Dock.Left);
            dp.Children.Add(icon);
            var tg = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = on, IsEnabled = !a.Protected && !_saBusy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
                                    ToolTip = a.Protected ? T("sa.protected.tip") : null };
            tg.Click += (_, _) =>
            {
                bool v = tg.IsChecked == true;
                if (v == a.Achieved) _saPending.Remove(a.Id); else _saPending[a.Id] = v;
                RenderSteamAch();
            };
            DockPanel.SetDock(tg, Dock.Right);
            dp.Children.Add(tg);
            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = a.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            name.SetResourceReference(TextBlock.ForegroundProperty, a.Protected ? "Error" : "Ink");
            txt.Children.Add(name);
            if (a.Desc.Length > 0) txt.Children.Add(new TextBlock { Text = a.Desc, Style = (Style)FindResource("Sub"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            string meta = a.Protected ? T("sa.protected") : pending ? (on ? T("sa.willunlock") : T("sa.willlock"))
                        : a.Achieved && a.Unlock > 0 ? T("sa.unlocked", DateTimeOffset.FromUnixTimeSeconds(a.Unlock).LocalDateTime.ToString("g", CultureInfo.CurrentCulture)) : "";
            if (meta.Length > 0)
            {
                var m = new TextBlock { Text = meta, FontSize = 11.5, Margin = new Thickness(0, 3, 0, 0) };
                m.SetResourceReference(TextBlock.ForegroundProperty, a.Protected ? "Error" : pending ? "Accent" : "Faint");
                txt.Children.Add(m);
            }
            dp.Children.Add(txt);
            row.Child = dp;
            list.Children.Add(row);
        }
        if (list.Children.Count == 0) list.Children.Add(Note(d.Achievements.Count == 0 ? T("sa.noach") : T("sa.nomatch"), "Muted"));
        SteamAchHost.Children.Add(list);

        // ---- Estadisticas
        if (d.Stats.Count == 0) return;
        var sc = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0) };
        var ss = new StackPanel();
        var edit = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = _saStatEdit, IsEnabled = !_saBusy };
        var eh = new StackPanel();
        eh.Children.Add(new TextBlock { Text = T("sa.stats", d.Stats.Count), Style = (Style)FindResource("H2") });
        eh.Children.Add(new TextBlock { Text = T("sa.stats.sub"), Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        edit.Content = eh;
        edit.Click += (_, _) => { _saStatEdit = edit.IsChecked == true; if (!_saStatEdit) _saStatPending.Clear(); RenderSteamAch(); };
        ss.Children.Add(edit);
        ss.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 14, 0, 8), Background = (Brush)FindResource("Line2") });
        foreach (var s in d.Stats)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            var l = new TextBlock { Text = s.Name + (s.Protected ? "  · " + T("sa.protected") : s.IncrementOnly ? "  · " + T("sa.inconly") : ""), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, ToolTip = s.Id };
            l.SetResourceReference(TextBlock.ForegroundProperty, s.Protected ? "Error" : "Ink");
            double cur = _saStatPending.TryGetValue(s.Id, out var pv) ? pv : s.Value;
            var box = new TextBox { Text = cur.ToString(CultureInfo.CurrentCulture), IsReadOnly = !_saStatEdit || s.Protected, Padding = new Thickness(8, 4, 8, 4), HorizontalContentAlignment = HorizontalAlignment.Right };
            box.SetResourceReference(BackgroundProperty, "Scope");
            box.SetResourceReference(ForegroundProperty, s.Protected ? "Error" : _saStatPending.ContainsKey(s.Id) ? "Accent" : "Ink");
            box.SetResourceReference(BorderBrushProperty, _saStatPending.ContainsKey(s.Id) ? "Accent" : "Edge");
            box.LostFocus += (_, _) =>
            {
                if (box.IsReadOnly) return;
                if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v)) { box.Text = cur.ToString(CultureInfo.CurrentCulture); return; }
                if (!s.IsFloat) v = Math.Round(v);
                if (s.IncrementOnly && v < s.Value) v = s.Value;
                if (v == s.Value) _saStatPending.Remove(s.Id); else _saStatPending[s.Id] = v;
                RenderSteamAch();
            };
            Grid.SetColumn(box, 1);
            g.Children.Add(l); g.Children.Add(box);
            ss.Children.Add(g);
        }
        sc.Child = ss;
        SteamAchHost.Children.Add(sc);
    }

    private async Task SaveSteamAsync()
    {
        if (_saSession is null || _saData is null || _saBusy) return;
        int nu = _saPending.Count(p => p.Value), nl = _saPending.Count(p => !p.Value);
        if (!await Confirm("STEAM", T("sa.save.t", _saData.Name), T("sa.save.x", nu, nl, _saStatPending.Count), T("sa.b.savenow"), T("dlg.cancel"))) return;
        _saBusy = true;
        _saStatus = T("sa.saving");
        RenderSteamAch();
        try
        {
            var (na, ns) = await _saSession.StoreAsync(new SteamStats.Changes(new(_saPending), new(_saStatPending)), CancellationToken.None);
            Logger.Info(T("lg.sa.saved", _saData.Name, na, ns));
            _saPending.Clear();
            _saStatPending.Clear();
            _saData = (await _saSession.LoadAsync(CancellationToken.None)) with { Name = _saData.Name };
            _saStatus = T("sa.saved", na, ns);
            ShowToast(_saStatus);
        }
        catch (Exception ex) { _saStatus = SteamErr(ex); Logger.Warn(T("lg.sa.fail", ex.Message)); }
        finally { _saBusy = false; }
        RenderSteamAch();
    }

    private double _saBulkProgress;

    /// <summary>Desbloquea todos los logros posibles de todos los juegos (los protegidos no se pueden).</summary>
    private async Task UnlockEverythingAsync()
    {
        if (_saGames is null || _saBusy || _saBulkCts is not null) return;
        // Con "solo los que faltan" activado, solo esos juegos (y sin los que solo tienen pendientes protegidos)
        bool only = _settings.SteamAchMissing;
        var list = only ? SaMissingGames().Where(g => _saProg[g.Id].Unlockable > 0).ToList() : _saGames.ToList();
        if (list.Count == 0) return;
        if (!await Confirm("STEAM", only ? T("sa.miss.t") : T("sa.every.t"), only ? T("sa.miss.x", list.Count) : T("sa.every.x", list.Count),
                           only ? T("sa.b.unlockmissing", list.Count) : T("sa.b.unlockeverything"), T("dlg.cancel"))) return;
        _saBulkCts = new CancellationTokenSource();
        var ct = _saBulkCts.Token;
        int games = 0, total = 0, failed = 0, i = 0;
        foreach (var g in list)
        {
            if (ct.IsCancellationRequested) break;
            i++;
            _saBulkProgress = (double)i / list.Count;
            _saStatus = T("sa.every.p", i, list.Count, g.Name, total);
            RenderSteamAch();
            try
            {
                using var s = SteamStats.Session.Open(g.Id);
                var d = await s.LoadAsync(ct);
                var todo = d.Achievements.Where(a => !a.Achieved && !a.Protected).ToDictionary(a => a.Id, _ => true);
                if (todo.Count == 0) continue;
                var (na, _) = await s.StoreAsync(new SteamStats.Changes(todo, []), ct);
                total += na;
                games++;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { failed++; Logger.Warn(T("lg.sa.fail", g.Name + ": " + ex.Message)); }
        }
        _saBulkCts = null;
        await RefreshSteamProgressAsync();
        _saStatus = T("sa.every.done", total, games, failed);
        Logger.Info(_saStatus);
        ShowToast(_saStatus);
        RenderSteamAch();
    }
}
