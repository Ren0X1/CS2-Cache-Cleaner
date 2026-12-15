using System.Windows;
using System.Windows.Controls;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Mods y arreglos → Carpetas vacias y archivos de 0 bytes: buscar, revisar, borrar con confirmacion y volver a crear.</summary>
public partial class MainWindow
{
    private List<EmptyItems.Item>? _ei;
    private CancellationTokenSource? _eiCts;
    private bool _eiCaution;   // pestana: false = tus carpetas, true = programas y proyectos

    private void EiStatus(string? text, bool busy = false)
    {
        EiState.Text = text ?? "";
        EiState.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        EiState.SetResourceReference(TextBlock.ForegroundProperty, busy ? "Accent" : "Ink");
        EiBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        EiScanBtn.Content = T(busy ? "dlg.cancel" : "pcd.scan");
        int n = EmptyItems.UndoCount;
        EiUndoBtn.Visibility = !busy && n > 0 ? Visibility.Visible : Visibility.Collapsed;
        EiUndoBtn.ToolTip = T("ei.undo.tip", n);
    }

    private void RenderEmpty()
    {
        EiResults.Visibility = _ei is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        if (_ei is null) return;
        EiTabs.Children.Clear();
        foreach (var caution in new[] { false, true })
        {
            var items = _ei.Where(i => i.Caution == caution).ToList();
            var b = new Button { Style = (Style)FindResource(caution == _eiCaution ? "PrimaryButton" : "GhostButton"), Margin = new Thickness(0, 0, 8, 8),
                                 Content = T(caution ? "ei.t.caution" : "ei.t.own", items.Count.ToString("N0", Culture)) };
            b.Click += (_, _) => { _eiCaution = caution; RenderEmpty(); };
            EiTabs.Children.Add(b);
        }
        EiNote.Text = T(_eiCaution ? "ei.n.caution" : "ei.n.own");
        EiList.ItemsSource = _ei.Where(i => i.Caution == _eiCaution).ToList();
        EiCount();
    }

    private void EiCount()
    {
        int n = _ei?.Count(i => i.Selected) ?? 0;
        EiDeleteBtn.Content = T("ei.delete", n.ToString("N0", Culture));
        EiDeleteBtn.IsEnabled = n > 0 && _eiCts is null;
    }

    private void EiItem_Click(object s, RoutedEventArgs e) => EiCount();
    private void EiAll_Click(object s, RoutedEventArgs e) { foreach (var i in _ei ?? []) if (i.Caution == _eiCaution) i.Selected = true; EiCount(); }
    private void EiNone_Click(object s, RoutedEventArgs e) { foreach (var i in _ei ?? []) if (i.Caution == _eiCaution) i.Selected = false; EiCount(); }

    private async void EiScan_Click(object s, RoutedEventArgs e)
    {
        if (_eiCts is not null) { _eiCts.Cancel(); return; }
        _eiCts = new CancellationTokenSource();
        var ct = _eiCts.Token;
        _ei = null; _eiCaution = false; RenderEmpty();
        EiStatus(T("ei.scanning"), true);
        string? end = null;
        try
        {
            var p = new Progress<(int Dirs, int Found, string Path)>(v => { if (_eiCts is not null) EiStatus(T("ei.progress", v.Dirs.ToString("N0", Culture), v.Found.ToString("N0", Culture), v.Path), true); });
            _ei = await Task.Run(() => EmptyItems.Find(EmptyItems.Drives(), p, ct));
            end = _ei.Count == 0 ? T("ei.clean") : T("ei.found", _ei.Count(i => i.IsDir).ToString("N0", Culture), _ei.Count(i => !i.IsDir).ToString("N0", Culture));
            Logger.Info(T("ei.title") + ": " + end);
        }
        catch (OperationCanceledException) { end = T("ei.cancelled"); }
        catch (Exception ex) { Logger.Error(T("lg.wt.fail", ex.Message)); end = T("lg.wt.fail", ex.Message); }
        finally { _eiCts.Dispose(); _eiCts = null; EiStatus(end); RenderEmpty(); }
    }

    private async void EiDelete_Click(object s, RoutedEventArgs e)
    {
        if (_eiCts is not null || _ei is null) return;
        var sel = _ei.Where(i => i.Selected).ToList();
        if (sel.Count == 0) return;
        int caution = sel.Count(i => i.Caution);
        var list = string.Join("\n", sel.GroupBy(i => System.IO.Path.GetPathRoot(i.Path)).Select(g => T("ei.c.drive", g.Key ?? "", g.Count(i => i.IsDir).ToString("N0", Culture), g.Count(i => !i.IsDir).ToString("N0", Culture))));
        if (caution > 0) list += "\n" + T("ei.c.caution", caution.ToString("N0", Culture));
        if (!await Confirm(T("ei.title").ToUpper(Culture), T("ei.c.t", sel.Count.ToString("N0", Culture)), T("ei.c.x"), T("ei.c.btn"), T("dlg.cancel"), list)) return;
        _eiCts = new CancellationTokenSource();
        var ct = _eiCts.Token;
        EiStatus(T("ei.deleting", 0, sel.Count.ToString("N0", Culture)), true); EiCount();
        string? end = null;
        try
        {
            var p = new Progress<int>(n => { if (_eiCts is not null) EiStatus(T("ei.deleting", n.ToString("N0", Culture), sel.Count.ToString("N0", Culture)), true); });
            var r = await Task.Run(() => EmptyItems.Delete(sel, p, ct));
            end = T("ei.done", r.Dirs.ToString("N0", Culture), r.Files.ToString("N0", Culture)) + (r.Skipped + r.Failed > 0 ? " " + T("ei.skipped", (r.Skipped + r.Failed).ToString("N0", Culture)) : "");
            Logger.Ok(end); ShowToast(end);
            _ei = await Task.Run(() => _ei!.Where(i => i.IsDir ? System.IO.Directory.Exists(i.Path) : System.IO.File.Exists(i.Path)).ToList());
            foreach (var i in _ei) i.Selected = false;
        }
        catch (Exception ex) { Logger.Error(T("lg.wt.fail", ex.Message)); end = T("lg.wt.fail", ex.Message); }
        finally { _eiCts.Dispose(); _eiCts = null; EiStatus(end); RenderEmpty(); }
    }

    private async void EiUndo_Click(object s, RoutedEventArgs e)
    {
        if (_eiCts is not null) return;
        EiUndoBtn.IsEnabled = false;
        try
        {
            var (ok, bad) = await Task.Run(EmptyItems.Undo);
            var t = T("ei.undone", ok.ToString("N0", Culture)) + (bad > 0 ? " " + T("ei.skipped", bad.ToString("N0", Culture)) : "");
            Logger.Info(t); _ei = null; RenderEmpty(); EiStatus(t);
        }
        catch (Exception ex) { Logger.Error(T("lg.wt.fail", ex.Message)); EiStatus(T("lg.wt.fail", ex.Message)); }
        finally { EiUndoBtn.IsEnabled = true; }
    }
}
