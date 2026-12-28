using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RnxCleaner.Core;

namespace RnxCleaner;

/// <summary>
/// Navegacion: secciones a la izquierda y, arriba, las pestanas de la seccion. Las paginas que van juntas (CS2, Steam,
/// Drivers...) cuelgan de una pestana desplegable. El desplegable es parte de la ventana, no un Popup: asi todas las
/// paginas son un solo grupo de RadioButton y basta con marcar una desde cualquier sitio para ir a ella.
/// </summary>
public partial class MainWindow
{
    private sealed record TabGroup(ToggleButton Toggle, Panel Items);
    private sealed class Section(RadioButton rail, Panel tabs)
    {
        public RadioButton Rail { get; } = rail;
        public Panel Tabs { get; } = tabs;
        public List<RadioButton> Pages { get; } = [];
        public RadioButton? Last { get; set; }
    }

    private Section[]? _sections;
    private TabGroup[]? _groups;
    private Section? _section;
    private int _navAt;
    private bool _navSync;

    private TabGroup[] Groups => _groups ??=
    [
        new(NavCs2Group, NavCs2Items), new(NavSteamGroup, NavSteamItems), new(NavMaintGroup, NavMaintItems), new(NavProgramsGroup, NavProgramsItems),
        new(NavDriversGroup, NavDriversItems), new(NavLinkGroup, NavLinkItems), new(NavActivityGroup, NavActivityItems),
    ];

    private Section[] Sections
    {
        get
        {
            if (_sections is not null) return _sections;
            _sections =
            [
                new(RailHome, TabsHome), new(RailGames, TabsGames), new(RailDisplay, TabsDisplay), new(RailWin, TabsWin),
                new(RailTools, TabsTools), new(RailStyle, TabsStyle), new(RailSettings, TabsSettings), new(RailAdmin, TabsAdmin),
            ];
            foreach (var s in _sections)
                foreach (UIElement c in s.Tabs.Children)
                {
                    if (c is RadioButton r) s.Pages.Add(r);
                    else if (Groups.FirstOrDefault(g => g.Toggle == c) is { } g) s.Pages.AddRange(g.Items.Children.OfType<RadioButton>());
                }
            return _sections;
        }
    }

    private IEnumerable<RadioButton> AllPages => Sections.SelectMany(s => s.Pages);

    /// <summary>1 si la pagina nueva esta mas abajo o a la derecha que la anterior, -1 si no: por ahi entra.</summary>
    private int _navDir = 1;

    /// <summary>Coloca la seccion, las pestanas y el subrayado en la pagina marcada.</summary>
    private void SyncNav(object sender)
    {
        // Durante InitializeComponent "Limpieza" se marca antes de que exista el resto
        if (sender is not RadioButton page || NavActivityItems is null || TabInd is null) return;
        if (Sections.FirstOrDefault(s => s.Pages.Contains(page)) is not { } sec) return;
        int at = AllPages.ToList().IndexOf(page);
        _navDir = at >= _navAt ? 1 : -1;
        _navAt = at;
        sec.Last = page;
        bool changed = _section != sec;
        _section = sec;
        _navSync = true;
        sec.Rail.IsChecked = true;
        _navSync = false;
        foreach (var s in Sections) s.Tabs.Visibility = s == sec ? Visibility.Visible : Visibility.Collapsed;
        foreach (var g in Groups) g.Toggle.Tag = g.Items.Children.Contains(page) ? "here" : null;
        CloseNavMenu();
        MoveIndicators(changed);
        if (changed && IsLoaded) BuildIcon(sec.Rail);
    }

    private void MoveIndicators(bool newSection)
    {
        if (_section is not { Last: { } page } sec || !IsLoaded) return;
        // Las pestanas acaban de hacerse visibles: hay que esperar a que tengan tamano
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_section != sec || sec.Last != page) return;
            FrameworkElement tab = Groups.FirstOrDefault(g => g.Items.Children.Contains(page))?.Toggle ?? (FrameworkElement)page;
            if (tab.ActualWidth > 0)
            {
                Motion.To(TabInd.RenderTransform, TranslateTransform.XProperty, tab.TranslatePoint(new Point(), Tabs).X, 320, Motion.Spring);
                Motion.To(TabInd, WidthProperty, tab.ActualWidth, 260);
            }
            Motion.To(RailInd.RenderTransform, TranslateTransform.YProperty, sec.Rail.TranslatePoint(new Point(), Nav).Y, 340, Motion.Spring);
        });
    }

    /// <summary>El icono de la seccion se dibuja trazo a trazo.</summary>
    private static void BuildIcon(RadioButton rail) => (rail.Template.FindName("icon", rail) as StrokeIcon)?.Build();

    private void Rail_Checked(object sender, RoutedEventArgs e)
    {
        if (_navSync || NavActivityItems is null || !IsInitialized) return;
        if (Sections.FirstOrDefault(s => s.Rail == sender) is { } s && (s.Last ?? s.Pages.FirstOrDefault(p => p.Visibility == Visibility.Visible)) is { } p)
            p.IsChecked = true;
    }

    /// <summary>Con los detalles de una limpieza terminada en pantalla, pulsar la seccion o la pestana ya marcada vuelve a su pagina.</summary>
    private void Rail_Click(object sender, RoutedEventArgs e)
    {
        BuildIcon((RadioButton)sender);
        if (_section?.Last is { } p && _section.Rail == sender) Nav_Click(p, e);
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        CloseNavMenu();
        if (!_running && PageRun.Visibility == Visibility.Visible) Nav_Checked(sender, e);
    }

    private void NavGroup_Click(object s, RoutedEventArgs e)
    {
        if (Groups.FirstOrDefault(x => x.Toggle == s) is not { } g) return;
        if (g.Toggle.IsChecked != true) { CloseNavMenu(); return; }
        foreach (var o in Groups)
        {
            o.Toggle.IsChecked = o == g;
            o.Items.Visibility = o == g ? Visibility.Visible : Visibility.Collapsed;
        }
        Canvas.SetLeft(NavMenu, g.Toggle.TranslatePoint(new Point(), Root).X - 18 - Root.Padding.Left);
        bool was = NavMenu.Visibility == Visibility.Visible;
        NavMenu.Visibility = Visibility.Visible;
        if (was || NavMenu.RenderTransform is not TransformGroup t) return;
        Motion.From(NavMenu, OpacityProperty, 0, 130);
        Motion.From(t.Children[0], ScaleTransform.ScaleYProperty, 0.9, 260, 0, Motion.Spring);
        Motion.From(t.Children[1], TranslateTransform.YProperty, -8, 260, 0, Motion.Spring);
        int n = 0;
        foreach (UIElement i in g.Items.Children) Motion.SlideIn(i, 0, -6, 200, n++ * 24);
    }

    private void CloseNavMenu()
    {
        if (NavMenu is null || NavMenu.Visibility != Visibility.Visible) return;
        NavMenu.Visibility = Visibility.Collapsed;
        foreach (var g in Groups) g.Toggle.IsChecked = false;
    }

    /// <summary>Un clic fuera o Escape cierran el desplegable; Ctrl+K abre el buscador.</summary>
    private void HookNav()
    {
        PreviewMouseDown += (_, e) =>
        {
            if (NavMenu.Visibility != Visibility.Visible || e.OriginalSource is not DependencyObject d) return;
            if (!Inside(d, NavMenu) && !Groups.Any(g => Inside(d, g.Toggle))) CloseNavMenu();
        };
        Deactivated += (_, _) => CloseNavMenu();
        SizeChanged += (_, _) => CloseNavMenu();
        Loaded += (_, _) => { SyncNav(AllPages.First(p => p.IsChecked == true)); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && NavMenu.Visibility == Visibility.Visible) { CloseNavMenu(); e.Handled = true; }
            else if (e.Key == Key.Escape && UpdateLayer.Visibility == Visibility.Visible && Dialog.Visibility != Visibility.Visible) { UpdateLater_Click(this, e); e.Handled = true; }
            else if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) { ToggleSearch(); e.Handled = true; }
        };
        IsVisibleChanged += (_, _) => { if (IsVisible && PageHome.Visibility == Visibility.Visible) _ = MeasureHomeAsync(false); };
        // Al cambiar de idioma las pestanas cambian de ancho
        Loc.Changed += () => MoveIndicators(false);
    }

    /// <summary>Boton que borra o desinstala: mantenerlo pulsado un segundo confirma; un clic corto pregunta como siempre.</summary>
    private Button HoldButton(string text, Func<Task<bool>> ask, Func<Task> run, bool enabled = true)
    {
        var b = new Button { Style = (Style)FindResource("GhostButton"), Content = text, Margin = new Thickness(0, 0, 8, 8), IsEnabled = enabled, ToolTip = Loc.T("hold.tip") };
        Motion.Hold(b, () => _ = run(), async () => { if (await ask()) await run(); });
        return b;
    }

    private void CopyFrom(object button, string text, string? done = null)
    {
        try
        {
            Clipboard.SetText(text);
            if (Motion.On && button is Button { Content: string } b) Motion.Flash(b, Loc.T("copied")); else ShowToast(done ?? Loc.T("copied"));
        }
        catch (Exception ex) { ShowToast(ex.Message); }
    }

    private static bool Inside(DependencyObject? d, DependencyObject parent)
    {
        for (; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d == parent) return true;
        return false;
    }

    /// <summary>Los avisos (driver NVIDIA nuevo, problema en un disco) se ven tambien en la seccion, como un punto en el icono.</summary>
    private void UpdateGroupBadges()
    {
        if (RailWin is null || DiskBadge is null) return;
        // Drivers esta en Windows desde 5.8.5: el aviso de un disco (Warn) manda sobre el de driver NVIDIA nuevo (Accent)
        if (DiskBadge.Visibility == Visibility.Visible) RailWin.SetResourceReference(BorderBrushProperty, "Warn");
        else if (NvBadge.Visibility == Visibility.Visible || WinUpBadge.Visibility == Visibility.Visible) RailWin.SetResourceReference(BorderBrushProperty, "Accent");
        else RailWin.BorderBrush = Brushes.Transparent;
    }

    /// <summary>Prueba de la navegacion y de una limpieza simulada (--snap x.png navtest): los pasos solo esperan, no borran nada.</summary>
    private async Task<List<string>> NavTestAsync()
    {
        var log = new List<string>();
        void Check(bool ok, string what) => log.Add((ok ? "OK   " : "FALLO ") + what);
        foreach (var level in Motion.Levels)
        {
            Motion.Level = level;
            foreach (var sec in Sections)
                foreach (var p in sec.Pages.Where(x => x.Visibility == Visibility.Visible))
                {
                    if (level != "full" && p != sec.Pages[0]) continue;
                    p.IsChecked = true;
                    await Task.Delay(1300);
                    var tab = Groups.FirstOrDefault(g => g.Items.Children.Contains(p))?.Toggle ?? (FrameworkElement)p;
                    double x = TabInd.TranslatePoint(new Point(), Tabs).X, y = RailInd.TranslatePoint(new Point(), Nav).Y;
                    Check(PageFor(p).IsVisible && sec.Rail.IsChecked == true && sec.Tabs.IsVisible && Math.Abs(x - tab.TranslatePoint(new Point(), Tabs).X) < 1
                          && Math.Abs(y - sec.Rail.TranslatePoint(new Point(), Nav).Y) < 1 && AllPages.Count(q => q.IsChecked == true) == 1, $"{level} {p.Name} x={x:0} y={y:0}");
                }
        }
        Motion.Level = "full";
        NavPcDrivers.IsChecked = true; RailHome.IsChecked = true; RailWin.IsChecked = true;
        Check(NavPcDrivers.IsChecked == true && PagePcDrivers.IsVisible, "la seccion recuerda su ultima pagina");
        NavDriversGroup.IsChecked = true; NavGroup_Click(NavDriversGroup, new RoutedEventArgs());
        Check(NavMenu.IsVisible && NavDriversItems.IsVisible && !NavLinkItems.IsVisible, "se abre el desplegable");
        NavNvDriver.IsChecked = true;
        Check(!NavMenu.IsVisible && NavDriversGroup.IsChecked == false && Equals(NavDriversGroup.Tag, "here"), "elegir una pagina lo cierra");

        _srAll = BuildSearchIndex(); SearchText.Text = Loc.T("look.motion"); RenderSearch();
        Check(_srShown.Count > 0 && _srShown[0].Page == NavLook, "buscar animaciones: " + string.Join(", ", _srShown.Select(f => f.Text)));
        if (_srShown.Count > 0) OpenFound(_srShown[0]);
        await Task.Delay(900);
        Check(PageLook.IsVisible && !SearchLayer.IsVisible, "el buscador lleva a su pagina");

        DemoUpdate(); await Task.Delay(400);
        Check(UpdateBanner.IsVisible && _updNotes.Count == 6 && UpdateSub.Text.Contains("Cleanup profiles"), "aviso de actualizacion: " + UpdateTitle.Text + " / " + UpdateSub.Text);
        UpdateOpen_Click(this, new RoutedEventArgs()); await Task.Delay(1500);
        var texts = UpdNotesHost.Children.OfType<Grid>().Select(g => new System.Windows.Documents.TextRange(((TextBlock)g.Children[1]).ContentStart, ((TextBlock)g.Children[1]).ContentEnd).Text).ToList();
        Check(UpdateLayer.IsVisible && !UpdateBanner.IsVisible && texts.Count == 6 && texts[4].StartsWith("The total") && texts[5].StartsWith("Long names"), "panel de novedades: " + string.Join(" | ", texts.Select(t => t[..Math.Min(18, t.Length)])));
        ToggleSearch(); Check(!SearchLayer.IsVisible, "con el panel abierto no se abre el buscador");
        var upd = RunUpdateAsync(async p => { p.Report(0.5); await Task.Delay(400); throw new InvalidOperationException("prueba"); }, () => { });
        await Task.Delay(250); UpdateLater_Click(this, new RoutedEventArgs());
        Check(UpdateLayer.IsVisible && Motion.GetProgress(UpdateNowBtn) == 0.5, "descargando no se cierra: " + UpdateNowBtn.Content);
        await upd;
        Check(!_updBusy && UpdateNowBtn.IsHitTestVisible && Motion.GetProgress(UpdateNowBtn) == 0 && UpdState.Text.Contains("prueba"), "si falla se puede reintentar: " + UpdateNowBtn.Content);
        bool exited = false; await RunUpdateAsync(p => { p.Report(1); return Task.CompletedTask; }, () => exited = true);
        Check(exited, "al terminar se reinicia"); UpdateLater_Click(this, new RoutedEventArgs());
        Check(!UpdateLayer.IsVisible && !UpdateBanner.IsVisible, "ahora no"); _update = null;

        NavHome.IsChecked = true;
        for (int w = 0; w < 40 && _homeRows.Any(r => r.Bytes < 0); w++) await Task.Delay(300);
        var ids = _homeRows.Take(3).Select(r => r.Id).ToList();
        var fake = new RunPlan { Key = "quick", Interactive = false, Cleanup = [.. ids.Select(id => new CleanupItem(id, "", "", true, true, false, async ct => await Task.Delay(500, ct)))] };
        var skip = _settings.HomeSkip.ToList();
        // Sin permisos de administrador el punto de restauracion seria un aviso: esta limpieza de mentira no lo pide
        bool rp = _settings.RestorePoint; _settings.RestorePoint = false;
        var run = RunAsync(fake);
        await Task.Delay(700);
        Check(_running && PageRun.IsVisible && !PageHome.IsVisible && !Nav.IsEnabled && !Tabs.IsEnabled && CancelBtn.IsVisible && !DoneBtn.IsVisible, "limpiar abre la pantalla de progreso: " + RunPercent.Text);
        for (int w = 0; w < 40 && _running; w++) await Task.Delay(100);
        await Task.Delay(300);
        _settings.RestorePoint = rp;
        Check(PageRun.IsVisible && Nav.IsEnabled && DoneBtn.IsVisible && _steps.All(x => x.Status == StepStatus.Ok) && RunPercent.Text == "100%", "fin: " + RunState.Text);
        Check(Dialog.IsVisible, "ofrece reiniciar"); CloseDialog(false);
        await run;
        Done_Click(this, new RoutedEventArgs());
        Check(PageHome.IsVisible && !_running && _homeRows.Any(r => r.Bytes < 0), "volver analiza otra vez: " + HomeSay.Text);
        await Task.Delay(1500);

        run = RunAsync(fake); await Task.Delay(200); Cancel_Click(this, new RoutedEventArgs()); await run;
        Check(PageRun.IsVisible && Nav.IsEnabled && RunState.Text == Loc.T("run.state.cancelled"), "cancelar: " + RunState.Text);
        Nav_Click(NavHome, new RoutedEventArgs());
        Check(PageHome.IsVisible, "la pestana marcada vuelve a Limpieza");

        // Los avisos de la subida llegan a su paso
        var said = new Views.StepVM(new RunStep("x", "", (_, _) => Task.FromResult(StepStatus.Ok)));
        said.Step.Say = t => Dispatcher.BeginInvoke(() => said.Detail = t);
        await Task.Run(() => said.Step.Say("a")); await Task.Delay(100);
        Check(said.Detail == "a", "detalle de un paso en marcha");
        Check(skip.SequenceEqual(_settings.HomeSkip), "no cambia los ajustes");
        return log;
    }
}
