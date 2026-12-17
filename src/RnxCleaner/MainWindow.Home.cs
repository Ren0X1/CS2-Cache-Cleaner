using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Limpieza: que se va a borrar, cuanto ocupa cada cosa y, al limpiar, como se va vaciando. Lo que se desmarca aqui
/// solo afecta a este boton: las limpiezas programadas y las de linea de comandos siguen haciendo su modo entero.
/// </summary>
public partial class MainWindow
{
    private sealed class HomeRow
    {
        public required string Id;
        public required CheckBox Box;
        public required TextBlock Size;
        public required ScaleTransform Bar;
        public long Bytes = -1;   // -1 = aun sin medir
    }

    private readonly List<HomeRow> _homeRows = [];
    private readonly Dictionary<string, TextBlock> _homeExtras = [];
    private readonly Dictionary<string, long> _sizes = [];
    private DateTime _sizedAt;
    private CancellationTokenSource? _sizeCts;
    /// <summary>Limpieza en marcha desde esta pagina, y resultado de la ultima en pantalla hasta que se vuelve a analizar.</summary>
    private bool _homeRun, _homeDone;

    private void UpdateHome()
    {
        if (_homeRun) return;
        _homeDone = false;
        HomeDetailBtn.Visibility = Visibility.Collapsed;
        long free = SystemInfo.FreeBytesC(), total = SystemInfo.TotalBytesC();
        HomeDiskFree.Text = $"{Sys.FormatBytes(free, 0)} {T("home.free")} / {Sys.FormatBytes(total, 0)}";
        HomeDiskBar.Value = total > 0 ? (double)(total - free) / total : 0;

        _history = History.Load();
        var last = _history.LastOrDefault(h => !h.Cancelled);
        HomeLast.Text = last is null ? T("home.sub.none") : T("home.sub.last", Ago(last.When), ModeName(last.Mode), Sys.FormatBytes(Math.Max(0, last.FreedBytes)));
        HomeLast.ToolTip = HomeLast.Text;
        CleanBtn.Content = T("home.clean");
        DrawHomeChart();
        BuildHomeRows();
        _ = MeasureHomeAsync(false);
    }

    // ------------------------------------------------------------------
    //  Lista
    // ------------------------------------------------------------------
    private void BuildHomeRows()
    {
        var plan = RunPlan.For(_mode, _settings, _sys, true);
        var items = plan.Cleanup.Where(c => CleanupSize.HasSize(c.Id)).Select(c => (c.Id, Name: c.Title, Tip: c.Description)).ToList();
        if (plan.Shader) items.Add((CleanupSize.Shader, T("mod.shader"), T("mod.shader.d")));
        // Lo que mas ocupa, arriba (cuando ya se sabe)
        if (items.All(i => _sizes.ContainsKey(i.Id))) items = items.OrderByDescending(i => _sizes[i.Id]).ToList();

        HomeList.Children.Clear();
        _homeRows.Clear();
        foreach (var (id, name, tip) in items)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.Children.Add(new TextBlock { Text = name, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
            var track = new Border { Height = 9, CornerRadius = new CornerRadius(2), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
            track.SetResourceReference(Border.BackgroundProperty, "Track");
            var scale = new ScaleTransform(0, 1);
            var fill = new Border { CornerRadius = new CornerRadius(2), RenderTransform = scale };
            fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            track.Child = fill;
            Grid.SetColumn(track, 1);
            g.Children.Add(track);
            var size = new TextBlock { FontFamily = (FontFamily)FindResource("Figures"), FontSize = 18, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(size, 2);
            g.Children.Add(size);
            var cb = new CheckBox { Style = (Style)FindResource("CheckRow"), Content = g, IsChecked = !_settings.HomeSkip.Contains(id), ToolTip = tip };
            System.Windows.Automation.AutomationProperties.SetName(cb, name);
            var row = new HomeRow { Id = id, Box = cb, Size = size, Bar = scale, Bytes = _sizes.GetValueOrDefault(id, -1) };
            cb.Click += (_, _) => HomeRow_Click(row);
            _homeRows.Add(row);
            HomeList.Children.Add(cb);
        }

        HomeExtra.Children.Clear();
        _homeExtras.Clear();
        void Extra(string id, string name)
        {
            var sp = new DockPanel { Margin = new Thickness(12, 6, 12, 6) };
            var tick = new TextBlock { Text = "\uE73E", Style = (Style)FindResource("Icon"), FontSize = 12, Margin = new Thickness(0, 0, 11, 0) };
            tick.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            sp.Children.Add(tick);
            sp.Children.Add(new TextBlock { Text = name, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
            _homeExtras[id] = tick;
            HomeExtra.Children.Add(sp);
        }
        foreach (var c in plan.Cleanup.Where(c => !CleanupSize.HasSize(c.Id))) Extra(c.Id, c.Title);
        if (plan.Nvidia) Extra("mod:nvidia", T("mod.nvidia"));
        if (plan.Power) Extra("mod:power", T("mod.power"));
        if (plan.Network) Extra("mod:network", T("mod.network"));
        if (plan.Oem) Extra("mod:oem", T("mod.oem"));
        if (plan.Mouse) Extra("mod:mouse", T("mod.mouse"));
        PaintHomeSizes();
    }

    private void HomeRow_Click(HomeRow r)
    {
        if (_homeRun || _homeDone) { r.Box.IsChecked = r.Box.IsChecked != true; return; }
        if (r.Box.IsChecked == true) _settings.HomeSkip.Remove(r.Id);
        else if (!_settings.HomeSkip.Contains(r.Id)) _settings.HomeSkip.Add(r.Id);
        _settings.Save();
        PaintHomeTotal();
    }

    private void PaintHomeSizes()
    {
        double max = Math.Max(1, _homeRows.Max(r => (double?)r.Bytes) ?? 1);
        int n = 0;
        foreach (var r in _homeRows)
        {
            r.Size.Text = r.Bytes < 0 ? "…" : Sys.FormatBytes(r.Bytes);
            double to = r.Bytes <= 0 ? 0 : Math.Max(0.012, r.Bytes / max);
            if (Math.Abs(r.Bar.ScaleX - to) > 0.001) Motion.To(r.Bar, ScaleTransform.ScaleXProperty, to, 420 + n * 18);
            n++;
        }
        PaintHomeTotal();
    }

    private void PaintHomeTotal()
    {
        bool measuring = _homeRows.Any(r => r.Bytes < 0);
        int off = _homeRows.Count(r => r.Box.IsChecked != true);
        ShowTotal(_homeRows.Where(r => r.Box.IsChecked == true).Sum(r => Math.Max(0, r.Bytes)), true);
        HomeSay.Text = measuring ? T("home.measuring") : T("home.can") + (off > 0 ? " · " + T("home.off", off) : "");
    }

    // ------------------------------------------------------------------
    //  Cifra grande: cuenta hasta el valor nuevo
    // ------------------------------------------------------------------
    private static readonly DependencyProperty ShownBytesProperty = DependencyProperty.Register(
        "ShownBytes", typeof(double), typeof(MainWindow), new PropertyMetadata(0.0, (d, e) => ((MainWindow)d).WriteTotal((double)e.NewValue)));

    private void ShowTotal(long bytes, bool animate)
    {
        if (animate && Motion.On && IsVisible) BeginAnimation(ShownBytesProperty, new DoubleAnimation(bytes, Motion.Ms(450)) { EasingFunction = Motion.Out });
        else { BeginAnimation(ShownBytesProperty, null); SetValue(ShownBytesProperty, (double)bytes); WriteTotal(bytes); }
    }

    private void WriteTotal(double bytes)
    {
        if (HomeTotal is null) return;
        bool gb = bytes >= 1L << 30;
        HomeTotal.Text = gb ? (bytes / (1L << 30)).ToString("0.00", Culture) : (bytes / (1 << 20)).ToString("0", Culture);
        HomeUnit.Text = T(gb ? "u.gb" : "u.mb");
    }

    // ------------------------------------------------------------------
    //  Medir (solo lectura, en segundo plano)
    // ------------------------------------------------------------------
    private async Task MeasureHomeAsync(bool force)
    {
        // En la bandeja no se mide nada: se hace al abrir la ventana
        if (!IsVisible || _homeRun || _autoMode is not null) return;
        bool fresh = !force && DateTime.Now - _sizedAt < TimeSpan.FromMinutes(5);
        var ids = _homeRows.Where(r => !fresh || !_sizes.ContainsKey(r.Id)).Select(r => r.Id).ToList();
        if (ids.Count == 0) return;
        _sizeCts?.Cancel();
        var cts = _sizeCts = new CancellationTokenSource();
        try
        {
            foreach (var id in ids)
            {
                long b = await Task.Run(() => CleanupSize.Measure(id, _settings, cts.Token), cts.Token);
                if (cts.IsCancellationRequested || _homeRun) return;
                _sizes[id] = b;
                if (_homeRows.FirstOrDefault(r => r.Id == id) is { } row) { row.Bytes = b; PaintHomeSizes(); }
            }
            _sizedAt = DateTime.Now;
            if (_homeDone || _homeRun) return;
            // Ya se sabe todo: de mayor a menor
            var order = _homeRows.Select(r => r.Id).ToList();
            if (!order.SequenceEqual(_homeRows.OrderByDescending(r => r.Bytes).Select(r => r.Id))) BuildHomeRows();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Logger.Detail("Medir limpieza: " + ex.Message); }
    }

    // ------------------------------------------------------------------
    //  Limpiar desde esta pagina
    // ------------------------------------------------------------------
    private async void CleanNow_Click(object s, RoutedEventArgs e)
    {
        if (_running) return;
        if (_homeDone) { _sizes.Clear(); UpdateHome(); return; }
        var plan = RunPlan.For(_mode, _settings, _sys, true);
        var skip = _homeRows.Where(r => r.Box.IsChecked != true).Select(r => r.Id).ToHashSet();
        plan.Cleanup.RemoveAll(c => skip.Contains(c.Id));
        if (skip.Contains(CleanupSize.Shader)) plan.Shader = false;
        await RunAsync(plan, home: true);
    }

    private void HomeDetail_Click(object s, RoutedEventArgs e) => ShowPage(PageRun);

    private void HomeRunStart()
    {
        _sizeCts?.Cancel();
        _homeRun = true;
        HomeModes.Visibility = Visibility.Collapsed;
        HomeDetailBtn.Visibility = HomeCancelBtn.Visibility = Visibility.Visible;
        CleanBtn.IsHitTestVisible = false;
        CleanBtn.Focusable = false;
        foreach (var r in _homeRows) r.Box.IsHitTestVisible = r.Box.Focusable = false;
        ShowTotal(0, true);
        HomeProgress(0);
    }

    private void HomeProgress(double v)
    {
        if (!_homeRun) return;
        CleanBtn.Content = T("home.running", (int)Math.Round(v * 100));
        Motion.To(CleanBtn, Motion.ProgressProperty, v, 300);
    }

    private void HomeStep(string? id, string title, StepStatus status, long freed)
    {
        if (!_homeRun) return;
        if (status == StepStatus.Running) HomeSay.Text = T("home.freeing") + " · " + title;
        else ShowTotal(freed, true);
        if (id is null) return;
        if (_homeExtras.TryGetValue(id, out var tick) && status != StepStatus.Running)
        {
            tick.Text = status is StepStatus.Ok or StepStatus.Skipped ? "\uE73E" : "\uE7BA";
            tick.SetResourceReference(TextBlock.ForegroundProperty, status == StepStatus.Ok ? "Good" : status == StepStatus.Skipped ? "Faint" : status == StepStatus.Error ? "Error" : "Warn");
            return;
        }
        if (_homeRows.FirstOrDefault(r => r.Id == id) is not { } row) return;
        if (status == StepStatus.Running) { row.Box.Tag = "now"; row.Box.BringIntoView(); return; }
        bool ok = status == StepStatus.Ok || (status == StepStatus.Skipped && _runCts?.IsCancellationRequested != true);
        row.Box.Tag = ok ? "done" : null;
        if (ok) Motion.To(row.Bar, ScaleTransform.ScaleXProperty, 0, 420);
        row.Size.FontFamily = (FontFamily)FindResource("UiFont");
        row.Size.FontSize = 12.5;
        row.Size.Text = T(ok ? "home.deleted" : status == StepStatus.Skipped ? "run.state.cancelled" : "home.partial");
        row.Size.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Good" : "Warn");
    }

    private void HomeRunEnd(long freed, bool cancelled, int errors)
    {
        if (!_homeRun) return;
        _homeRun = false;
        _homeDone = true;
        _sizes.Clear();
        HomeModes.Visibility = Visibility.Visible;
        HomeCancelBtn.Visibility = Visibility.Collapsed;
        CleanBtn.IsHitTestVisible = CleanBtn.Focusable = true;
        CleanBtn.BeginAnimation(Motion.ProgressProperty, null);
        CleanBtn.Content = T("home.again");
        ShowTotal(freed, true);
        HomeSay.Text = cancelled ? T("home.done.cancelled") : errors > 0 ? T("home.done.errors", errors) : T("home.done");
        long free = SystemInfo.FreeBytesC(), total = SystemInfo.TotalBytesC();
        HomeDiskFree.Text = $"{Sys.FormatBytes(free, 0)} {T("home.free")} / {Sys.FormatBytes(total, 0)}";
        if (total > 0) Motion.To(HomeDiskBar, System.Windows.Controls.Primitives.RangeBase.ValueProperty, (double)(total - free) / total, 600);
        _history = History.Load();
        DrawHomeChart();
    }

    // ------------------------------------------------------------------
    //  Ultimas limpiezas
    // ------------------------------------------------------------------
    private void DrawHomeChart()
    {
        if (HomeChart is null) return;
        var data = _history.Where(h => !h.Cancelled).TakeLast(10).ToList();
        HomeFreedMeta.Text = data.Count == 0 ? "" : Sys.FormatBytes(data.Sum(d => Math.Max(0, d.FreedBytes)));
        HomeChart.Children.Clear();
        double max = Math.Max(1, data.Count == 0 ? 1 : data.Max(d => Math.Max(0, d.FreedBytes)));
        for (int i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var s = new ScaleTransform(1, 1);
            var bar = new Border { Height = Math.Max(3, Math.Max(0, d.FreedBytes) / max * 44), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(2), RenderTransformOrigin = new Point(0.5, 1), RenderTransform = s };
            bar.SetResourceReference(Border.BackgroundProperty, i == data.Count - 1 ? "Accent" : "Cell");
            HomeChart.Children.Add(new Border
            {
                Background = Brushes.Transparent, Padding = new Thickness(i == 0 ? 0 : 2.5, 0, i == data.Count - 1 ? 0 : 2.5, 0), Child = bar,
                ToolTip = $"{d.When.ToString("g", Culture)}\n{ModeName(d.Mode)}\n{T("hist.tt.freed", Sys.FormatBytes(Math.Max(0, d.FreedBytes)))}"
            });
            Motion.From(s, ScaleTransform.ScaleYProperty, 0, 420, i * 30, Motion.Spring);
        }
    }
}
