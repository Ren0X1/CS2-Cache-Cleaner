using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Herramientas → Conexion → Dispositivos de tu red.</summary>
public partial class MainWindow
{
    private List<LanScan.Device>? _lan;
    private HashSet<string> _lanNew = [];
    private CancellationTokenSource? _lanCts;

    private void LoadLan()
    {
        var n = LanScan.Current();
        LanNet.Text = n is null ? T("lan.nonet") : T("lan.net", n.Adapter, n.Ip, n.Gateway);
        LanScanBtn.IsEnabled = n is not null;
        RenderLan();
    }

    private void LanStatus(string? text, bool busy = false, double? progress = null)
    {
        LanState.Text = text ?? "";
        LanState.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        LanState.SetResourceReference(TextBlock.ForegroundProperty, busy ? "Accent" : "Ink");
        LanBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (progress is { } p) LanBar.Value = p;
        LanScanBtn.Content = T(busy ? "dlg.cancel" : _lan is null ? "pcd.scan" : "pcd.rescan");
    }

    private async void LanScan_Click(object s, RoutedEventArgs e)
    {
        if (_lanCts is not null) { _lanCts.Cancel(); return; }
        _lanCts = new CancellationTokenSource();
        var ct = _lanCts.Token;
        LanStatus(T("lan.scanning"), true, 0);
        string? end = null;
        try
        {
            var p = new Progress<double>(v => { if (_lanCts is not null) LanStatus(T("lan.scanning"), true, v); });
            _lan = await LanScan.ScanAsync(p, ct);
            // Nuevos: los que no se habian visto nunca (la primera vez no se marca ninguno)
            bool first = _settings.LanKnown.Count == 0;
            var known = _settings.LanKnown.ToHashSet(StringComparer.OrdinalIgnoreCase);
            _lanNew = first ? [] : _lan.Where(d => d.Mac.Length > 0 && !known.Contains(d.Mac)).Select(d => d.Mac).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var d in _lan) if (d.Mac.Length > 0 && known.Add(d.Mac)) _settings.LanKnown.Add(d.Mac);
            if (!App.SnapMode) _settings.Save();
            end = T("lan.found", _lan.Count) + (_lanNew.Count > 0 ? " · " + T("lan.new.n", _lanNew.Count) : "");
            Logger.Info("RED: " + end);
        }
        catch (OperationCanceledException) { end = T("dm.cancelled"); }
        catch (Exception ex) { end = T("lg.wt.fail", ex.Message); Logger.Error(end); }
        finally { _lanCts.Dispose(); _lanCts = null; LanStatus(end); RenderLan(); }
    }

    private string LanName(LanScan.Device d) =>
        d.Mac.Length > 0 && _settings.LanNames.TryGetValue(d.Mac, out var n) ? n
        : d.Self ? T("lan.self") + (d.Host is { } h0 ? " · " + h0.Split('.')[0] : "")
        : d.Gateway ? T("lan.router")
        : d.Host?.Split('.')[0] ?? T("lan.unknown");

    private void RenderLan()
    {
        LanList.Children.Clear();
        LanTitle.Text = T("lan.title") + (_lan is { Count: > 0 } ? $" ({_lan.Count})" : "");
        if (_lan is null) return;
        foreach (var d in _lan)
        {
            var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 6) };
            row.SetResourceReference(Border.BackgroundProperty, "Track");
            var dp = new DockPanel();
            var rename = new Button { Style = (Style)FindResource("LinkButton"), Content = T("lan.rename"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), IsEnabled = d.Mac.Length > 0 };
            DockPanel.SetDock(rename, Dock.Right); dp.Children.Add(rename);
            var ping = new TextBlock { Text = d.Ping is { } ms ? (ms < 1 ? "<1 ms" : ms + " ms") : T("lan.noping"), FontSize = 12.5, Width = 90, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            ping.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            DockPanel.SetDock(ping, Dock.Right); dp.Children.Add(ping);

            var left = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            var name = new TextBlock { Text = LanName(d), FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            top.Children.Add(name);
            void Tag(string text, string brush)
            {
                var b = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                b.SetResourceReference(Border.BackgroundProperty, brush);
                b.Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White };
                top.Children.Add(b);
            }
            if (_lanNew.Contains(d.Mac)) Tag(T("lan.new"), "Warn");
            left.Children.Add(top);
            var info = string.Join("  ·  ", new[] { d.Ip, d.Mac.Length > 0 ? d.Mac.ToUpperInvariant() : null, d.PrivateMac && !d.Self ? T("lan.privmac") : null, d.Host is { } h && !LanName(d).Contains(h.Split('.')[0]) ? h : null }.Where(x => x is not null));
            left.Children.Add(new TextBlock { Text = info, Style = (Style)FindResource("Sub"), FontSize = 12, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            dp.Children.Add(left);

            // Renombrar en la misma fila: Enter guarda, Esc cancela, vacio quita el nombre
            rename.Click += (_, _) =>
            {
                var box = new TextBox { Text = _settings.LanNames.GetValueOrDefault(d.Mac, ""), MinWidth = 220, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
                int i = top.Children.IndexOf(name);
                if (i < 0) return;   // ya se esta renombrando (doble clic)
                top.Children.RemoveAt(i); top.Children.Insert(i, box);
                box.Focus(); box.SelectAll();
                bool done = false;
                void Save(bool keep)
                {
                    if (done) return; done = true;
                    if (keep) { var t = box.Text.Trim(); if (t.Length > 0) _settings.LanNames[d.Mac] = t; else _settings.LanNames.Remove(d.Mac); _settings.Save(); }
                    RenderLan();
                }
                box.KeyDown += (_, k) => { if (k.Key == Key.Enter) Save(true); else if (k.Key == Key.Escape) Save(false); };
                box.LostFocus += (_, _) => Save(true);
            };
            row.Child = dp;
            LanList.Children.Add(row);
        }
    }
}
