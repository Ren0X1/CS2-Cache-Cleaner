using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Mantenimiento → Discos: salud, que ocupa cada carpeta, duplicados y carpetas vacias.</summary>
public partial class MainWindow
{
    private void LoadDisks()
    {
        RenderDisks();
        if (_eiCts is null) EiStatus(EiState.Text.Length > 0 ? EiState.Text : null);
        RenderDiskMapBar();
        RenderDupBar();
    }

    // ==================================================================
    //  Que ocupa el disco
    // ==================================================================
    private string? _dmDrive;
    private DiskMap.Node? _dmRoot, _dmNode;
    private CancellationTokenSource? _dmCts;

    private void RenderDiskMapBar()
    {
        var drives = DiskMap.Drives();
        if (_dmDrive is null || !drives.Any(d => d.Root == _dmDrive)) _dmDrive = drives.FirstOrDefault().Root ?? "C:\\";
        Seg(DmDrives, "dmdrive", [.. drives.Select(d => (d.Root, d.Label))], _dmDrive, v => { _dmDrive = v; });
        foreach (UIElement c in DmDrives.Children) c.IsEnabled = _dmCts is null;
    }

    private void DmStatus(string? text, bool busy = false)
    {
        DmState.Text = text ?? "";
        DmState.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        DmState.SetResourceReference(TextBlock.ForegroundProperty, busy ? "Accent" : "Ink");
        DmBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        DmScanBtn.Content = T(busy ? "dlg.cancel" : _dmRoot is null ? "pcd.scan" : "pcd.rescan");
        foreach (UIElement c in DmDrives.Children) c.IsEnabled = !busy;
    }

    private async void DmScan_Click(object s, RoutedEventArgs e)
    {
        if (_dmCts is not null) { _dmCts.Cancel(); return; }
        var root = _dmDrive ?? "C:\\";
        _dmCts = new CancellationTokenSource();
        var ct = _dmCts.Token;
        DmStatus(T("dm.scanning", root), true);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string? end = null;
        try
        {
            var p = new Progress<int>(n => { if (_dmCts is not null) DmStatus(T("dm.progress", root, n.ToString("N0", Culture)), true); });
            _dmRoot = _dmNode = await Task.Run(() => DiskMap.Scan(root, p, ct), ct);
            end = T("dm.done", Sys.FormatBytes(_dmRoot.Size), sw.Elapsed.TotalSeconds.ToString("0", Culture));
            Logger.Info("DISCOS: " + root + " " + end);
        }
        catch (OperationCanceledException) { end = T("dm.cancelled"); }
        catch (Exception ex) { end = T("lg.wt.fail", ex.Message); Logger.Error(end); }
        finally { _dmCts.Dispose(); _dmCts = null; DmStatus(end); RenderDiskMap(); }
    }

    private void DmUp_Click(object s, RoutedEventArgs e) { if (_dmNode?.Parent is { } p) { _dmNode = p; RenderDiskMap(); } }

    private void DmOpen_Click(object s, RoutedEventArgs e)
    {
        if (_dmNode is null) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + _dmNode.Path + "\"") { UseShellExecute = true }); }
        catch (Exception ex) { ShowToast(ex.Message); }
    }

    private void DmMap_SizeChanged(object s, SizeChangedEventArgs e) { if (e.WidthChanged && _dmNode is not null) DrawDiskMap(false); }

    private void RenderDiskMap()
    {
        DmResults.Visibility = _dmNode is null ? Visibility.Collapsed : Visibility.Visible;
        if (_dmNode is null) return;
        DmUpBtn.IsEnabled = _dmNode.Parent is not null;

        // Ruta: cada carpeta se puede pulsar para volver a ella
        DmPath.Children.Clear();
        var chain = new List<DiskMap.Node>();
        for (var n = _dmNode; n is not null; n = n.Parent) chain.Insert(0, n);
        for (int i = 0; i < chain.Count; i++)
        {
            var n = chain[i];
            if (i > 0) DmPath.Children.Add(new TextBlock { Text = "›", Style = (Style)FindResource("Sub"), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = (Style)FindResource("LinkButton"), Content = i == 0 ? n.Path.TrimEnd('\\') : n.Name, VerticalAlignment = VerticalAlignment.Center, IsEnabled = n != _dmNode };
            b.Click += (_, _) => { _dmNode = n; RenderDiskMap(); };
            DmPath.Children.Add(b);
        }
        DmPath.Children.Add(new TextBlock { Text = "  ·  " + Sys.FormatBytes(_dmNode.Size), Style = (Style)FindResource("Sub"), VerticalAlignment = VerticalAlignment.Center });

        // Lista: las mismas carpetas, de mayor a menor
        DmList.Children.Clear();
        foreach (var (node, label, size) in DmItems().Take(40))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 6, 0), Background = Brushes.Transparent, Cursor = node is { Children.Count: > 0 } ? Cursors.Hand : null };
            row.RowDefinitions.Add(new RowDefinition()); row.RowDefinitions.Add(new RowDefinition());
            var name = new TextBlock { Text = label, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 70, 2) };
            var sz = new TextBlock { Text = Sys.FormatBytes(size), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 5, 0, 2) };
            sz.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var track = new Border { Height = 4, Margin = new Thickness(0, 0, 0, 5) };
            track.SetResourceReference(Border.BackgroundProperty, "Track");
            var fill = new Border { Height = 4, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            var share = _dmNode.Size > 0 ? (double)size / _dmNode.Size : 0;
            track.SizeChanged += (_, a) => fill.Width = Math.Max(2, a.NewSize.Width * share);
            var bar = new Grid { Children = { track, fill } };
            Grid.SetRow(bar, 1);
            row.Children.Add(name); row.Children.Add(sz); row.Children.Add(bar);
            if (node is not null)
            {
                row.ToolTip = node.Path;
                row.MouseLeftButtonUp += (_, _) => { if (node.Children.Count > 0 || node.FileCount > 0) { _dmNode = node; RenderDiskMap(); } };
            }
            DmList.Children.Add(row);
        }
        DrawDiskMap(true);
    }

    /// <summary>Lo que se ve dentro de la carpeta actual: subcarpetas y, aparte, sus archivos sueltos.</summary>
    private IEnumerable<(DiskMap.Node? Node, string Label, long Size)> DmItems()
    {
        if (_dmNode is null) yield break;
        var items = _dmNode.Children.Where(c => c.Size > 0).Select(c => ((DiskMap.Node?)c, c.Name, c.Size)).ToList();
        if (_dmNode.FilesSize > 0) items.Add((null, T("dm.files", _dmNode.FileCount.ToString("N0", Culture)), _dmNode.FilesSize));
        foreach (var i in items.OrderByDescending(i => i.Item3)) yield return i;
    }

    private void DrawDiskMap(bool animate)
    {
        DmMap.Children.Clear();
        double w = DmMap.ActualWidth, h = DmMap.ActualHeight;
        if (_dmNode is null || w < 10) return;
        var all = DmItems().ToList();
        // Mas de 60 bloques no se leen: el resto va junto
        var shown = all.Take(60).ToList();
        long rest = all.Skip(60).Sum(i => i.Size);
        if (rest > 0) shown.Add((null, T("dm.others", all.Count - 60), rest));
        var tiles = DiskMap.Squarify([.. shown.Select(i => (double)i.Size)], 0, 0, w, h);
        var accent = ((SolidColorBrush)FindResource("Accent")).Color;
        foreach (var t in tiles)
        {
            var (node, label, size) = shown[t.Index];
            // De mas a menos color segun lo que ocupa; los archivos sueltos y "otras" en gris
            double k = node is null ? 0 : 1 - Math.Min(0.8, t.Index * 0.14);
            var fill = node is null ? (Brush)FindResource("Cell") : new SolidColorBrush(Color.FromArgb((byte)(45 + 210 * k), accent.R, accent.G, accent.B));
            var tile = new Border
            {
                Width = Math.Max(0, t.W - 2), Height = Math.Max(0, t.H - 2), Background = fill, CornerRadius = new CornerRadius(3),
                ToolTip = (node?.Path ?? label) + "\n" + Sys.FormatBytes(size), Cursor = node is { } nn && (nn.Children.Count > 0 || nn.FileCount > 0) ? Cursors.Hand : null,
            };
            if (t.W > 64 && t.H > 34)
            {
                var sp = new StackPanel { Margin = new Thickness(8, 6, 6, 0) };
                var ink = node is null ? (Brush)FindResource("Ink") : k > 0.55 ? (Brush)FindResource("OnAccent") : (Brush)FindResource("Ink");
                sp.Children.Add(new TextBlock { Text = label, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis });
                if (t.H > 50) sp.Children.Add(new TextBlock { Text = Sys.FormatBytes(size), FontSize = 11.5, Foreground = ink, Opacity = 0.8 });
                tile.Child = sp;
            }
            if (node is not null) tile.MouseLeftButtonUp += (_, _) => { if (node.Children.Count > 0 || node.FileCount > 0) { _dmNode = node; RenderDiskMap(); } };
            Canvas.SetLeft(tile, t.X + 1); Canvas.SetTop(tile, t.Y + 1);
            DmMap.Children.Add(tile);
            if (animate) Motion.From(tile, OpacityProperty, 0, 260, Math.Min(t.Index, 20) * 12);
        }
    }

    // ==================================================================
    //  Duplicados
    // ==================================================================
    private List<string>? _dupFolders;
    private long _dupMin = 1 << 20;
    private List<Duplicates.Group>? _dup;
    private readonly HashSet<string> _dupSel = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _dupCts;
    private const int DupShown = 300;

    private void RenderDupBar()
    {
        _dupFolders ??= Duplicates.DefaultFolders();
        DupFolders.Text = T("dup.in", string.Join(", ", _dupFolders.Select(f => Path.GetFileName(f.TrimEnd('\\')) is { Length: > 0 } n ? n : f)));
        DupFolders.ToolTip = string.Join("\n", _dupFolders);
        Seg(DupMin, "dupmin", [((1L << 20).ToString(), "> 1 MB"), ((10L << 20).ToString(), "> 10 MB"), ((100L << 20).ToString(), "> 100 MB")], _dupMin.ToString(), v => _dupMin = long.Parse(v));
    }

    private void DupStatus(string? text, bool busy = false, double? progress = null)
    {
        DupState.Text = text ?? "";
        DupState.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        DupState.SetResourceReference(TextBlock.ForegroundProperty, busy ? "Accent" : "Ink");
        DupBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        DupBar.IsIndeterminate = busy && progress is null;
        if (progress is { } p) DupBar.Value = p;
        DupScanBtn.Content = T(busy ? "dlg.cancel" : _dup is null ? "pcd.scan" : "pcd.rescan");
    }

    private void DupFolders_Click(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = T("dup.folders.change") };
        if (dlg.ShowDialog(this) != true || dlg.FolderNames.Length == 0) return;
        _dupFolders = [.. dlg.FolderNames];
        RenderDupBar();
    }

    private async void DupScan_Click(object s, RoutedEventArgs e)
    {
        if (_dupCts is not null) { _dupCts.Cancel(); return; }
        var folders = _dupFolders ?? Duplicates.DefaultFolders();
        _dupCts = new CancellationTokenSource();
        var ct = _dupCts.Token;
        DupStatus(T("dup.listing", 0), true);
        string? end = null;
        try
        {
            var p = new Progress<(int Phase, double Value)>(v =>
            {
                if (_dupCts is null) return;
                if (v.Phase == 0) DupStatus(T("dup.listing", ((int)v.Value).ToString("N0", Culture)), true);
                else DupStatus(T("dup.comparing", (int)(v.Value * 100)), true, v.Value);
            });
            long min = _dupMin;
            _dup = await Task.Run(() => Duplicates.Find(folders, min, p, ct), ct);
            _dupSel.Clear();
            end = _dup.Count == 0 ? T("dup.none") : T("dup.found", _dup.Count.ToString("N0", Culture), Sys.FormatBytes(_dup.Sum(g => g.Wasted)));
            Logger.Info("DUPLICADOS: " + end);
        }
        catch (OperationCanceledException) { end = T("dm.cancelled"); }
        catch (Exception ex) { end = T("lg.wt.fail", ex.Message); Logger.Error(end); }
        finally { _dupCts.Dispose(); _dupCts = null; DupStatus(end); RenderDup(); }
    }

    private void RenderDup()
    {
        DupResults.Visibility = _dup is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        DupList.Children.Clear();
        if (_dup is not { Count: > 0 }) return;
        foreach (var g in _dup.Take(DupShown))
        {
            var head = new TextBlock { Text = T("dup.group", g.Files.Count, Sys.FormatBytes(g.Size)), Style = (Style)FindResource("Overline"), Margin = new Thickness(0, DupList.Children.Count == 0 ? 6 : 16, 0, 4) };
            DupList.Children.Add(head);
            foreach (var f in g.Files)
            {
                var dp = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var show = new Button { Style = (Style)FindResource("LinkButton"), Content = T("dup.show"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                var path = f.Path;
                show.Click += (_, _) => { try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { } };
                DockPanel.SetDock(show, Dock.Right);
                dp.Children.Add(show);
                var date = new TextBlock { Text = f.Modified.ToString("g", Culture), Style = (Style)FindResource("Sub"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                DockPanel.SetDock(date, Dock.Right);
                dp.Children.Add(date);
                var cb = new CheckBox { IsChecked = _dupSel.Contains(path), VerticalAlignment = VerticalAlignment.Center, ToolTip = path };
                var txt = new StackPanel();
                txt.Children.Add(new TextBlock { Text = Path.GetFileName(path), FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                txt.Children.Add(new TextBlock { Text = Path.GetDirectoryName(path), Style = (Style)FindResource("Sub"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });
                cb.Content = txt;
                cb.Click += (_, _) => { if (cb.IsChecked == true) _dupSel.Add(path); else _dupSel.Remove(path); DupCount(); };
                dp.Children.Add(cb);
                DupList.Children.Add(dp);
            }
        }
        if (_dup.Count > DupShown)
            DupList.Children.Add(new TextBlock { Text = T("dup.more", (_dup.Count - DupShown).ToString("N0", Culture)), Style = (Style)FindResource("Sub"), FontSize = 12, Margin = new Thickness(0, 14, 0, 6) });
        DupCount();
    }

    private void DupCount()
    {
        long bytes = _dup?.SelectMany(g => g.Files).Where(f => _dupSel.Contains(f.Path)).Sum(f => f.Size) ?? 0;
        DupDeleteBtn.Content = T("dup.delete", _dupSel.Count.ToString("N0", Culture), Sys.FormatBytes(bytes));
        DupDeleteBtn.IsEnabled = _dupSel.Count > 0 && _dupCts is null;
    }

    /// <summary>Lo pide el usuario: en cada grupo marca todas las copias menos la mas antigua.</summary>
    private void DupMark_Click(object s, RoutedEventArgs e)
    {
        if (_dup is null) return;
        _dupSel.Clear();
        foreach (var g in _dup.Take(DupShown)) foreach (var f in g.Files.Skip(1)) _dupSel.Add(f.Path);
        RenderDup();
    }

    private void DupNone_Click(object s, RoutedEventArgs e) { _dupSel.Clear(); RenderDup(); }

    private async void DupDelete_Click(object s, RoutedEventArgs e)
    {
        if (_dup is null || _dupSel.Count == 0) return;
        var files = _dup.SelectMany(g => g.Files).Where(f => _dupSel.Contains(f.Path)).ToList();
        int whole = _dup.Count(g => g.Files.All(f => _dupSel.Contains(f.Path)));
        var x = T("dup.confirm.x") + (whole > 0 ? "\n\n" + T("dup.confirm.all", whole) : "");
        var list = string.Join("\n", files.Take(30).Select(f => "· " + f.Path)) + (files.Count > 30 ? "\n…" : "");
        if (!await Confirm(T("dup.title").ToUpper(Culture), T("dup.confirm.t", files.Count, Sys.FormatBytes(files.Sum(f => f.Size))), x, T("dup.confirm.yes"), T("dlg.cancel"), list)) return;
        DupStatus(T("dup.deleting", files.Count), true);
        var (ok, failed) = await Task.Run(() => Duplicates.Recycle(files.Select(f => f.Path)));
        var gone = files.Where(f => !File.Exists(f.Path)).Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Fuera de la lista lo que ya no esta; un grupo con una sola copia deja de ser duplicado
        _dup = [.. _dup.Select(g => g with { Files = [.. g.Files.Where(f => !gone.Contains(f.Path))] }).Where(g => g.Files.Count > 1)];
        _dupSel.Clear();
        var t = T("dup.deleted", ok, Sys.FormatBytes(files.Where(f => gone.Contains(f.Path)).Sum(f => f.Size))) + (failed > 0 ? " · " + T("dup.failed", failed) : "");
        Logger.Info("DUPLICADOS: " + t);
        DupStatus(t);
        RenderDup();
    }
}
