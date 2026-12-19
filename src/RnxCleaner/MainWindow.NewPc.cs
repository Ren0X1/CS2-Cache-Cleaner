using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Windows → Programas → PC nuevo: tu lista de programas, que se instala de una vez y viaja con los ajustes.</summary>
public partial class MainWindow
{
    private HashSet<string>? _npInstalled;
    private readonly HashSet<string> _npSel = new(StringComparer.OrdinalIgnoreCase);
    private bool _npBusy;
    private CancellationTokenSource? _npCts;

    private async void LoadNewPc()
    {
        RenderNewPc();
        if (_npInstalled is not null || _npBusy || PcDrivers.Winget() is null) { if (PcDrivers.Winget() is null) NpStatus(T("np.nowinget")); return; }
        _npBusy = true;
        NpStatus(T("np.reading"), true);
        try
        {
            var inst = await NewPc.InstalledAsync(CancellationToken.None);
            _npInstalled = inst.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _npAll = inst;
            NpStatus(null);
        }
        catch (Exception ex) { NpStatus(T("lg.wt.fail", ex.Message)); }
        finally { _npBusy = false; RenderNewPc(); }
    }

    private List<NewPc.App>? _npAll;

    private void NpStatus(string? text, bool busy = false, double? progress = null)
    {
        NpState.Text = text ?? "";
        NpState.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        NpState.SetResourceReference(TextBlock.ForegroundProperty, busy ? "Accent" : "Ink");
        NpBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        NpBar.IsIndeterminate = busy && progress is null;
        if (progress is { } p) NpBar.Value = p;
    }

    private bool NpHas(string id) => _npInstalled?.Contains(id) == true;

    private void RenderNewPc()
    {
        var apps = _settings.NewPcApps.Select(NewPc.FromKey).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        NpTitle.Text = T("np.list") + (apps.Count > 0 ? $" ({apps.Count})" : "");
        NpList.Children.Clear();
        if (apps.Count == 0)
            NpList.Children.Add(new TextBlock { Text = T("np.empty"), Style = (Style)FindResource("Sub"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) });
        foreach (var a in apps)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var rm = new Button { Style = (Style)FindResource("LinkButton"), Content = T("np.remove"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var key = NewPc.Key(a);
            rm.Click += (_, _) => { _settings.NewPcApps.Remove(key); _npSel.Remove(a.Id); _settings.Save(); RenderNewPc(); };
            DockPanel.SetDock(rm, Dock.Right); dp.Children.Add(rm);
            var state = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            if (_npInstalled is not null)
            {
                state.Text = T(NpHas(a.Id) ? "np.has" : "np.missing.one");
                state.SetResourceReference(TextBlock.ForegroundProperty, NpHas(a.Id) ? "Muted" : "Accent");
            }
            DockPanel.SetDock(state, Dock.Right); dp.Children.Add(state);
            var cb = new CheckBox { IsChecked = _npSel.Contains(a.Id), VerticalAlignment = VerticalAlignment.Center };
            var txt = new StackPanel();
            txt.Children.Add(new TextBlock { Text = a.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock { Text = a.Id, Style = (Style)FindResource("Sub"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });
            cb.Content = txt;
            cb.Click += (_, _) => { if (cb.IsChecked == true) _npSel.Add(a.Id); else _npSel.Remove(a.Id); NpCount(); };
            dp.Children.Add(cb);
            NpList.Children.Add(dp);
        }
        NpSuggest.Children.Clear();
        foreach (var (cat, list) in NewPc.Suggested)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var label = new TextBlock { Text = T(cat), Style = (Style)FindResource("Sub"), FontSize = 12.5, Width = 130, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(label, Dock.Left); row.Children.Add(label);
            var wrap = new WrapPanel();
            foreach (var a in list)
            {
                bool inList = _settings.NewPcApps.Any(k => NewPc.FromKey(k).Id.Equals(a.Id, StringComparison.OrdinalIgnoreCase));
                var b = new Button { Style = (Style)FindResource(inList ? "PrimaryButton" : "GhostButton"), Height = 30, Padding = new Thickness(12, 0, 12, 0), FontSize = 12.5, Margin = new Thickness(0, 2, 6, 2), Content = (inList ? "✓  " : "+  ") + a.Name, ToolTip = a.Id };
                b.Click += (_, _) =>
                {
                    if (inList) _settings.NewPcApps.RemoveAll(k => NewPc.FromKey(k).Id.Equals(a.Id, StringComparison.OrdinalIgnoreCase));
                    else { _settings.NewPcApps.Add(NewPc.Key(a)); if (!NpHas(a.Id)) _npSel.Add(a.Id); }
                    _settings.Save(); RenderNewPc();
                };
                wrap.Children.Add(b);
            }
            row.Children.Add(wrap);
            NpSuggest.Children.Add(row);
        }
        NpFromPcBtn.IsEnabled = _npAll is not null && !_npBusy;
        NpCount();
    }

    private void NpCount()
    {
        _npSel.IntersectWith(_settings.NewPcApps.Select(k => NewPc.FromKey(k).Id));
        NpInstallBtn.Content = T("np.install", _npSel.Count);
        NpInstallBtn.IsEnabled = _npSel.Count > 0 && !_npBusy;
    }

    private void NpAdd(NewPc.App a)
    {
        if (_settings.NewPcApps.Any(k => NewPc.FromKey(k).Id.Equals(a.Id, StringComparison.OrdinalIgnoreCase))) return;
        _settings.NewPcApps.Add(NewPc.Key(a));
        _settings.Save();
    }

    /// <summary>Lista de lo instalado en este PC; el usuario elige que pasa a su lista.</summary>
    private void NpFromPc_Click(object s, RoutedEventArgs e)
    {
        if (_npAll is null) return;
        NpShowResults(_npAll, T("np.frompc.head", _npAll.Count));
    }

    private void NpShowResults(List<NewPc.App> found, string head)
    {
        NpResults.Children.Clear();
        var top = new DockPanel { Margin = new Thickness(0, 4, 0, 6) };
        var close = new Button { Style = (Style)FindResource("LinkButton"), Content = T("np.close") };
        close.Click += (_, _) => NpResults.Children.Clear();
        DockPanel.SetDock(close, Dock.Right); top.Children.Add(close);
        top.Children.Add(new TextBlock { Text = head, Style = (Style)FindResource("Overline"), VerticalAlignment = VerticalAlignment.Center });
        NpResults.Children.Add(top);
        var list = new StackPanel();
        foreach (var a in found)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            bool inList = _settings.NewPcApps.Any(k => NewPc.FromKey(k).Id.Equals(a.Id, StringComparison.OrdinalIgnoreCase));
            var add = new Button { Style = (Style)FindResource("GhostButton"), Height = 30, Padding = new Thickness(12, 0, 12, 0), FontSize = 12.5, Content = T(inList ? "np.added" : "np.add"), IsEnabled = !inList };
            add.Click += (_, _) => { NpAdd(a); add.Content = T("np.added"); add.IsEnabled = false; RenderNewPc(); };
            DockPanel.SetDock(add, Dock.Right); dp.Children.Add(add);
            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            txt.Children.Add(new TextBlock { Text = a.Name + (a.Version.Length > 0 ? "  " + a.Version : ""), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock { Text = a.Id, Style = (Style)FindResource("Sub"), FontSize = 11.5 });
            dp.Children.Add(txt);
            list.Children.Add(dp);
        }
        if (found.Count == 0) list.Children.Add(new TextBlock { Text = T("np.noresults"), Style = (Style)FindResource("Sub"), FontSize = 12.5 });
        var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6), Child = new ScrollViewer { MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } };
        box.SetResourceReference(Border.BorderBrushProperty, "Line"); box.BorderThickness = new Thickness(1);
        NpResults.Children.Add(box);
    }

    private void NpSearch_KeyDown(object s, KeyEventArgs e) { if (e.Key == Key.Enter) _ = NpSearchAsync(); }
    private void NpSearch_Click(object s, RoutedEventArgs e) => _ = NpSearchAsync();

    private async Task NpSearchAsync()
    {
        var q = NpSearch.Text.Trim();
        if (q.Length < 2 || _npBusy || PcDrivers.Winget() is null) return;
        _npBusy = true; NpSearchBtn.IsEnabled = false;
        NpStatus(T("np.searching", q), true);
        try { var r = await NewPc.SearchAsync(q, CancellationToken.None); NpStatus(null); NpShowResults(r, T("np.results", q)); }
        catch (Exception ex) { NpStatus(T("lg.wt.fail", ex.Message)); }
        finally { _npBusy = false; NpSearchBtn.IsEnabled = true; RenderNewPc(); }
    }

    private void NpMissing_Click(object s, RoutedEventArgs e)
    {
        _npSel.Clear();
        foreach (var a in _settings.NewPcApps.Select(NewPc.FromKey)) if (!NpHas(a.Id)) _npSel.Add(a.Id);
        RenderNewPc();
    }

    private void NpNone_Click(object s, RoutedEventArgs e) { _npSel.Clear(); RenderNewPc(); }

    private async void NpInstall_Click(object s, RoutedEventArgs e)
    {
        var apps = _settings.NewPcApps.Select(NewPc.FromKey).Where(a => _npSel.Contains(a.Id)).ToList();
        if (apps.Count == 0 || _npBusy) return;
        if (!await Confirm(T("nav.newpc").ToUpper(Culture), T("np.confirm.t", apps.Count), T("np.confirm.x"), T("np.install", apps.Count), T("dlg.cancel"), string.Join("\n", apps.Select(a => "· " + a.Name)))) return;
        _npBusy = true; RenderNewPc();
        int ok = 0, i = 0;
        var failed = new List<string>();
        try
        {
            foreach (var a in apps)
            {
                NpStatus(T("np.installing", ++i, apps.Count, a.Name), true, (i - 1.0) / apps.Count);
                if (await NewPc.InstallAsync(a, CancellationToken.None)) { ok++; _npInstalled?.Add(a.Id); _npSel.Remove(a.Id); }
                else failed.Add(a.Name);
            }
            NpStatus(T("np.done", ok, apps.Count) + (failed.Count > 0 ? " · " + T("np.failed", string.Join(", ", failed)) : ""));
        }
        catch (Exception ex) { NpStatus(T("lg.wt.fail", ex.Message)); }
        finally { _npBusy = false; RenderNewPc(); }
    }
}
