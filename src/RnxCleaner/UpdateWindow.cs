using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Aviso de version nueva al encender el PC (RNX arranca en la bandeja): la misma ventana de novedades que dentro de la
/// app, pero sola, para actualizar sin abrir el programa.
/// </summary>
public sealed class UpdateWindow : Window
{
    private readonly UpdateInfo _u;
    private readonly Button _now, _later, _open;
    private readonly TextBlock _state = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxHeight = 70, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 16, 0, 14) };
    private readonly StackPanel _notes = new();
    private readonly Path _logo;
    private bool _busy;
    /// <summary>Solo para la demo --bootupdate (en Release nadie lo activa).</summary>
    internal static bool Demo { get; set; }

    public UpdateWindow(UpdateInfo u, List<string> notes)
    {
        _u = u;
        if (Motion.Levels.Contains(App.Shared.UiMotion)) Motion.Level = App.Shared.UiMotion;
        Title = "RNX Cache Cleaner";
        Width = 900; Height = 580;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 48, ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/rnx.ico")); } catch { }
        SetResourceReference(BackgroundProperty, "Sheet");
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = (FontFamily)FindResource("UiFont");

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        var side = new Grid { ClipToBounds = true };
        side.SetResourceReference(Panel.BackgroundProperty, "Accent");
        _logo = new Path { Data = (Geometry)FindResource("LogoGeometry"), Stretch = Stretch.Uniform, Width = 176, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 58, 0, 0) };
        _logo.SetResourceReference(Shape.StrokeProperty, "OnAccent");
        side.Children.Add(_logo);
        var foot = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(32, 0, 20, 30) };
        var ver = new TextBlock { Text = u.Version.Number.ToString(3), FontFamily = (FontFamily)FindResource("Display"), FontSize = 64, FontWeight = FontWeights.Bold };
        ver.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
        var from = new TextBlock { Text = T("upd.have", Updater.Current) + (u.Beta ? "\n" + T("set.upd.beta") : ""), FontSize = 14, TextWrapping = TextWrapping.Wrap };
        from.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
        foot.Children.Add(ver); foot.Children.Add(from);
        side.Children.Add(foot);
        root.Children.Add(side);

        var right = new DockPanel { Margin = new Thickness(40, 34, 40, 28) };
        Grid.SetColumn(right, 1);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var close = new Button { Style = (Style)FindResource("LinkButton"), Content = "✕", FontSize = 16, VerticalAlignment = VerticalAlignment.Top, ToolTip = T("upd.later") };
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        close.Click += (_, _) => Later();
        DockPanel.SetDock(close, Dock.Right); head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = T("upd.boot.title"), Style = (Style)FindResource("H1"), FontSize = 28 });
        DockPanel.SetDock(head, Dock.Top); right.Children.Add(head);

        var bar = new DockPanel { LastChildFill = false };
        Button Ghost(string text) { var b = new Button { Style = (Style)FindResource("GhostButton"), Height = 40, Content = text, Margin = new Thickness(0, 0, 8, 0) }; WindowChrome.SetIsHitTestVisibleInChrome(b, true); bar.Children.Add(b); return b; }
        var gh = Ghost(T("ch.github"));
        gh.Click += (_, _) => { if (u.PageUrl.Length > 0) try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.PageUrl) { UseShellExecute = true }); } catch { } };
        _later = Ghost(T("upd.later")); _later.Click += (_, _) => Later();
        _open = Ghost(T("upd.boot.open")); _open.Click += (_, _) => { if (_busy) return; Close(); App.ShowMain(); };
        _now = new Button { Style = (Style)FindResource("PrimaryButton"), MinWidth = 170, Content = T("upd.now") };
        WindowChrome.SetIsHitTestVisibleInChrome(_now, true);
        _now.Click += async (_, _) => await UpdateNowAsync();
        DockPanel.SetDock(_now, Dock.Right); bar.Children.Add(_now);
        DockPanel.SetDock(bar, Dock.Bottom); right.Children.Add(bar);
        DockPanel.SetDock(_state, Dock.Bottom); right.Children.Add(_state);
        _state.Text = T("upd.keep"); _state.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        right.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, -14, 0), Padding = new Thickness(0, 0, 14, 0), Content = _notes });
        root.Children.Add(right);

        var frame = new Border { BorderThickness = new Thickness(1), Child = root };
        frame.SetResourceReference(Border.BorderBrushProperty, "Edge");
        Content = frame;
        RenderNotes(notes);
        Loaded += (_, _) => { Motion.DrawLogo(_logo); Activate(); Topmost = true; Topmost = false; _now.Focus(); };
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Later(); };
    }

    private void Later() { if (!_busy) Close(); }

    private void RenderNotes(List<string> lines)
    {
        if (lines.Count == 0) { _notes.Children.Add(new TextBlock { Text = T("upd.nonotes"), Style = (Style)FindResource("Sub"), FontSize = 14 }); return; }
        bool Fix(string l) => Regex.IsMatch(l, @"^(\*\*)?Fixed\b", RegexOptions.IgnoreCase);
        int n = 0;
        void Group(string title, List<string> list)
        {
            if (list.Count == 0) return;
            _notes.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("H2"), Margin = new Thickness(0, n == 0 ? 0 : 14, 0, 10) });
            foreach (var line in list)
            {
                var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var tick = new StrokeIcon { Data = "M4 10.5l4 4 8-9", Width = 17, Height = 17, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
                tick.SetResourceReference(StrokeIcon.StrokeProperty, "Accent");
                g.Children.Add(tick);
                var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 20 };
                tb.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                MainWindow.AddMarkdown(tb.Inlines, line);
                Grid.SetColumn(tb, 1);
                g.Children.Add(tb);
                _notes.Children.Add(g);
                double delay = 140 + Math.Min(n++, 10) * 55;
                Motion.SlideIn(g, 0, 10, 300, delay);
                tick.Build(delay + 120);
            }
        }
        Group(T("upd.g.new"), lines.Where(l => !Fix(l)).ToList());
        Group(T("upd.g.fix"), lines.Where(Fix).Select(l =>
        {
            var t = Regex.Replace(l, @"^(\*\*)?Fixed\s*:\s*(\*\*)?\s*", m => m.Groups[1].Success && !m.Groups[2].Success ? "**" : "", RegexOptions.IgnoreCase);
            return t.Length > 0 && char.IsLower(t[0]) ? char.ToUpperInvariant(t[0]) + t[1..] : t;
        }).ToList());
    }

    private async Task UpdateNowAsync()
    {
        if (_busy) return;
        _busy = true;
        _later.IsEnabled = _open.IsEnabled = false;
        _now.IsHitTestVisible = false;
        void Show(double p) { Motion.SetProgress(_now, p); _now.Content = T("upd.downloading", (int)(p * 100)); }
        Show(0);
        try
        {
            if (Demo) { for (int i = 0; i <= 50; i++) { Show(i / 50.0); await Task.Delay(60); } }
            else await Updater.ApplyAsync(_u, new Progress<double>(Show), CancellationToken.None);
            _state.Text = T("upd.installing"); _state.SetResourceReference(TextBlock.ForegroundProperty, "Good");
            await Task.Delay(800);
            if (Demo) { Close(); return; }
            App.ExitApp();
        }
        catch (Exception ex)
        {
            Logger.Error(T("lg.upd.fail", ex.Message));
            _state.Text = T("upd.fail", ex.Message); _state.SetResourceReference(TextBlock.ForegroundProperty, "Error");
            Motion.SetProgress(_now, 0); _now.Content = T("upd.now");
            _busy = false; _later.IsEnabled = _open.IsEnabled = true; _now.IsHitTestVisible = true;
        }
    }

    /// <summary>Al encender el PC: espera a que haya red, mira si hay version nueva y, si la hay, abre esta ventana.</summary>
    public static async Task CheckAtBootAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(25));
            UpdateInfo? u = null;
            for (int i = 0; i < 4 && u is null; i++)
            {
                try { using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)); u = await Updater.CheckAsync(Online.Beta(App.Shared), cts.Token); break; }
                catch { await Task.Delay(TimeSpan.FromSeconds(30)); }   // aun sin red
            }
            if (u is null) return;
            var notes = Updater.NoteLines(u.Notes);
            if (notes.Count == 0)
                try { notes = (await Changelog.LoadAsync(u.Beta, CancellationToken.None)).Entries.FirstOrDefault(e => e.Version == u.Version.Number)?.Lines ?? []; } catch { }
            // Si mientras tanto se abrio la ventana principal, alli ya sale el aviso de siempre
            if (Application.Current.MainWindow is { IsVisible: true }) return;
            Logger.Detail(T("lg.upd.available", u.Tag, Updater.Current));
            new UpdateWindow(u, notes).Show();
        }
        catch (Exception ex) { Logger.Detail("UPDATE BOOT: " + ex.Message); }
    }
}
