using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Mantenimiento > DNS y Bateria (5.9.0).</summary>
public partial class MainWindow
{
    // ===================================================================
    //  DNS
    // ===================================================================
    private List<DnsBench.Result>? _dnsResults;
    private bool _dnsBusy;
    internal List<string>? _dnsDemoCurrent;   // capturas

    private string DnsCurrentText(out List<string> cur)
    {
        cur = _dnsDemoCurrent ?? DnsBench.CurrentServers();
        if (cur.Count == 0) return T("dns.cur.none");
        var known = DnsBench.Match(cur);
        return known is not null ? T("dns.cur.known", known.Name, string.Join(", ", cur)) : T("dns.cur.isp", string.Join(", ", cur));
    }

    private void RenderDns()
    {
        DnsBody.Children.Clear();
        var head = new StackPanel();
        head.Children.Add(Txt(DnsCurrentText(out _), 18, bold: true, wrap: true));
        head.Children.Add(Mar(Txt(T("dns.note"), 12.5, "Muted", wrap: true), 0, 6, 0, 14));
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var measure = Btn(_dnsBusy ? T("dns.measuring") : T(_dnsResults is null ? "dns.measure" : "dns.again"), true, async (_, _) => await MeasureDnsAsync());
        measure.IsEnabled = !_dnsBusy;
        row.Children.Add(measure);
        if (Undo.HasDns)
            row.Children.Add(Btn(T("dns.back"), false, async (_, _) =>
            {
                if (!await Confirm(T("nav.dns").ToUpper(Culture), T("dns.back.t"), T("dns.back.x"), T("dns.back"), T("dlg.cancel"))) return;
                bool ok = await Undo.RestoreDnsAsync();
                ShowToast(T(ok ? "dns.back.done" : "dns.back.fail"));
                RenderDns();
            }));
        head.Children.Add(row);
        DnsBody.Children.Add(Card(head, 0));

        if (_dnsResults is not { Count: > 0 } res) return;
        var table = new StackPanel();
        table.Children.Add(Txt(T("dns.results"), 15, bold: true));
        table.Children.Add(Mar(Txt(T("dns.results.x"), 12.5, "Muted", wrap: true), 0, 2, 0, 10));
        double best = res.Where(r => r.MedianMs is not null).Select(r => r.MedianMs!.Value).DefaultIfEmpty(0).Min();
        double worst = res.Where(r => r.MedianMs is not null).Select(r => r.MedianMs!.Value).DefaultIfEmpty(1).Max();
        var current = res.FirstOrDefault(r => r.Current);
        foreach (var r in res)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);
            var ms = new TextBlock { Text = r.MedianMs is { } m ? T("dns.ms", m.ToString("0.0", Culture)) : T("dns.noanswer"), Width = 110, TextAlignment = TextAlignment.Right, FontFamily = (FontFamily)FindResource("Mono"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            if (r.MedianMs is null) ms.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            right.Children.Add(ms);
            if (r.Current)
                right.Children.Add(Mar(Txt(T("dns.inuse"), 12.5, "Muted"), 16, 0, 0, 0));
            else if (r.MedianMs is not null && r.Provider.Name != T("dns.isp"))
            {
                var p = r.Provider;
                var use = new Button { Style = (Style)FindResource("GhostButton"), Content = T("dns.use"), Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(16, 0, 0, 0) };
                use.Click += async (_, _) => await ApplyDnsAsync(p);
                right.Children.Add(use);
            }
            dp.Children.Add(right);
            var left = new StackPanel();
            var name = new StackPanel { Orientation = Orientation.Horizontal };
            name.Children.Add(Txt(r.Provider.Name, 14, bold: true));
            if (r.MedianMs is { } mm && mm == best)
            {
                var tag = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                tag.SetResourceReference(Border.BackgroundProperty, "Accent");
                var tt = new TextBlock { Text = T("dns.fastest"), FontSize = 10.5, FontWeight = FontWeights.SemiBold };
                tt.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
                tag.Child = tt;
                name.Children.Add(tag);
            }
            left.Children.Add(name);
            left.Children.Add(new TextBlock { Text = string.Join(", ", r.Provider.Servers), FontFamily = (FontFamily)FindResource("Mono"), FontSize = 11.5, Foreground = (Brush)FindResource("Faint") });
            var bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0),
                                   Width = r.MedianMs is { } v ? Math.Max(8, 240 * v / Math.Max(worst, 1)) : 240 };
            bar.SetResourceReference(Border.BackgroundProperty, r.MedianMs is null ? "Warn" : r.MedianMs == best ? "Accent" : "Line2");
            left.Children.Add(bar);
            dp.Children.Add(left);
            table.Children.Add(dp);
        }
        // Consejo: si lo actual ya esta casi igual que el mas rapido no merece la pena cambiar
        string advice = current?.MedianMs is { } c
            ? (c - best < 3 ? T("dns.adv.keep") : T("dns.adv.change", res.First(r => r.MedianMs == best).Provider.Name, (c - best).ToString("0", Culture)))
            : T("dns.adv.none");
        table.Children.Add(Mar(Txt(advice, 13, "Muted", wrap: true), 0, 10, 0, 0));
        DnsBody.Children.Add(Card(table, 14));
    }

    private async Task MeasureDnsAsync()
    {
        if (_dnsBusy) return;
        _dnsBusy = true;
        RenderDns();
        try { _dnsResults = await DnsBench.RunAsync(T("dns.isp")); }
        catch (Exception ex) { Logger.Error(T("lg.dns.fail", ex.Message)); ShowToast(T("lg.dns.fail", ex.Message)); }
        _dnsBusy = false;
        if (_dnsResults is not null)
            Logger.Info(T("lg.dns.measured", string.Join(", ", _dnsResults.Select(r => $"{r.Provider.Name} {(r.MedianMs is { } m ? m.ToString("0.0", Culture) + " ms" : "-")}"))));
        RenderDns();
    }

    private async Task ApplyDnsAsync(DnsBench.Provider p)
    {
        if (!await Confirm(T("nav.dns").ToUpper(Culture), T("dns.use.t", p.Name), T("dns.use.x", string.Join(", ", p.Servers)), T("dns.use"), T("dlg.cancel"))) return;
        try
        {
            var (ok, total) = await DnsBench.ApplyAsync(p);
            ShowToast(total == 0 ? T("lg.net.none") : ok == total ? T("dns.use.done", p.Name) : T("dns.use.partial", ok, total));
        }
        catch (Exception ex) { Logger.Error(T("lg.dns.fail", ex.Message)); ShowToast(T("lg.dns.fail", ex.Message)); }
        _dnsResults = _dnsResults?.Select(r => r with { Current = r.Provider == p }).ToList();
        RenderDns();
    }

    // ===================================================================
    //  Bateria (solo portatiles)
    // ===================================================================
    internal List<Battery.Info>? _batDemo;

    /// <summary>Al abrir RNX: la pestana Bateria solo aparece si el PC tiene bateria.</summary>
    private async Task BatteryStartupAsync()
    {
        bool has = _batDemo is not null || await Task.Run(Battery.Present);
        NavBattery.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadBatteryAsync()
    {
        BatteryBody.Children.Clear();
        BatteryBody.Children.Add(Txt(T("bat.reading"), 13.5, "Muted"));
        List<Battery.Info> list;
        try { list = _batDemo ?? await Battery.ReadAsync(); }
        catch (Exception ex) { list = []; Logger.Error(T("lg.bat.fail", ex.Message)); }
        BatteryBody.Children.Clear();
        if (list.Count == 0) { BatteryBody.Children.Add(Card(Txt(T("bat.none"), 13.5, "Muted", wrap: true), 0)); return; }
        bool first = true;
        foreach (var b in list)
        {
            var sp = new StackPanel();
            var top = new DockPanel();
            var big = new TextBlock { Text = b.HealthPct > 0 ? b.HealthPct + "%" : "?", FontSize = 44, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
            big.SetResourceReference(TextBlock.ForegroundProperty, b.HealthPct >= 80 ? "Good" : b.HealthPct >= 60 ? "Accent" : "Warn");
            DockPanel.SetDock(big, Dock.Left);
            top.Children.Add(big);
            var verdict = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            string level = b.HealthPct == 0 ? "unknown" : b.HealthPct >= 80 ? "good" : b.HealthPct >= 60 ? "worn" : "bad";
            verdict.Children.Add(Txt(T("bat.h." + level), 17, bold: true, wrap: true));
            verdict.Children.Add(Mar(Txt(T("bat.h." + level + ".x"), 13, "Muted", wrap: true), 0, 3, 0, 0));
            top.Children.Add(verdict);
            sp.Children.Add(top);
            if (b.HealthPct > 0)
            {
                var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 16, 0, 4) };
                track.SetResourceReference(Border.BackgroundProperty, "Active");
                var fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left };
                fill.SetResourceReference(Border.BackgroundProperty, b.HealthPct >= 80 ? "Good" : b.HealthPct >= 60 ? "Accent" : "Warn");
                track.Child = fill;
                track.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * b.HealthPct / 100.0;
                sp.Children.Add(track);
            }
            BatteryBody.Children.Add(Card(sp, first ? 0 : 14));

            // Datos
            var data = new StackPanel();
            data.Children.Add(Txt(T("bat.data"), 15, bold: true));
            void Row(string label, string value)
            {
                var dp = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                var v = Txt(value, 13.5, bold: true);
                DockPanel.SetDock(v, Dock.Right);
                dp.Children.Add(v);
                dp.Children.Add(Txt(label, 13.5, "Muted"));
                data.Children.Add(dp);
            }
            if (b.DesignMWh > 0) Row(T("bat.design"), T("bat.mwh", b.DesignMWh.ToString("N0", Culture)));
            if (b.FullMWh > 0) Row(T("bat.full"), T("bat.mwh", b.FullMWh.ToString("N0", Culture)));
            if (b.WearPct > 0) Row(T("bat.wear"), b.WearPct + "%");
            Row(T("bat.cycles"), b.Cycles is { } cy ? cy.ToString("N0", Culture) : T("bat.unknown"));
            if (b.ChargePct is { } ch) Row(T("bat.charge"), ch + "%" + (b.Charging == true ? " · " + T("bat.charging") : b.Plugged == true ? " · " + T("bat.plugged") : " · " + T("bat.onbattery")));
            if (b.RateMW is { } rate && rate != 0) Row(T(rate < 0 ? "bat.drain" : "bat.rate"), T("bat.w", (Math.Abs(rate) / 1000.0).ToString("0.0", Culture)));
            var who = string.Join(" · ", new[] { b.Maker, b.Name, b.Chemistry }.Where(x => x.Length > 0));
            if (who.Length > 0) Row(T("bat.model"), who);
            data.Children.Add(Mar(Txt(T("bat.data.x"), 12, "Faint", wrap: true), 0, 12, 0, 0));
            BatteryBody.Children.Add(Card(data, 14));
            first = false;
        }
        var rep = new StackPanel();
        rep.Children.Add(Txt(T("bat.report"), 15, bold: true));
        rep.Children.Add(Mar(Txt(T("bat.report.x"), 12.5, "Muted", wrap: true), 0, 2, 0, 12));
        rep.Children.Add(Btn(T("bat.report.btn"), false, async (s, _) =>
        {
            var btn = (Button)s;
            btn.IsEnabled = false;
            var file = await Battery.FullReportAsync();
            btn.IsEnabled = true;
            if (file is null) ShowToast(T("lg.bat.fail", "powercfg"));
            else OpenUnelevated(file);
        }));
        BatteryBody.Children.Add(Card(rep, 14));
    }
}
