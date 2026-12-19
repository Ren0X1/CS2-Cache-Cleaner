using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>CS2 → Prueba de rendimiento: media, 1 % y 0,1 % bajos medidos por RNX, con historial para comparar.</summary>
public partial class MainWindow
{
    private int _benchSecs = 60;
    private BenchRecorder? _bench;
    private DispatcherTimer? _benchTimer;

    private void LoadBench()
    {
        BenchMaps.Children.Clear();
        for (int i = 0; i < BenchRecorder.Maps.Length; i++)
        {
            var (name, id) = BenchRecorder.Maps[i];
            var b = new Button { Style = (Style)FindResource(i == 0 ? "PrimaryButton" : "GhostButton"), Margin = new Thickness(0, 0, 8, 6), Content = i == 0 ? T("bench.map.rec", name) : name, ToolTip = T("bench.map.tip") };
            b.Click += (_, _) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("steam://url/CommunityFilePage/" + id) { UseShellExecute = true }); } catch (Exception ex) { ShowToast(ex.Message); } };
            BenchMaps.Children.Add(b);
        }
        Seg(BenchDur, "benchdur", [("30", "30 s"), ("60", "60 s"), ("120", "120 s")], _benchSecs.ToString(), v => _benchSecs = int.Parse(v));
        RenderBenchList();
    }

    private void BenchStatus(string? text, bool busy = false, double? progress = null)
    {
        BenchState.Text = text ?? "";
        BenchState.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        BenchState.SetResourceReference(TextBlock.ForegroundProperty, busy ? "Accent" : "Ink");
        BenchBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BenchBar.IsIndeterminate = busy && progress is null;
        if (progress is { } p) BenchBar.Value = p;
        BenchBtn.Content = T(busy ? "dlg.cancel" : "bench.start");
        foreach (UIElement c in BenchDur.Children) c.IsEnabled = !busy;
    }

    private void Bench_Click(object s, RoutedEventArgs e)
    {
        if (_bench is not null) { StopBench(cancelled: true); return; }
        // Los eventos de fotogramas de Windows solo se pueden leer como administrador
        if (!Unelevated.IsElevated)
        {
            BenchStatus(T("bench.admin"));
            BenchState.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            BenchAdminBtn.Visibility = Visibility.Visible;
            return;
        }
        BenchAdminBtn.Visibility = Visibility.Collapsed;
        try { _bench = new BenchRecorder(); }
        catch (Exception ex) { BenchStatus(T("bench.fail", ex.Message)); return; }
        BenchResult.Visibility = Visibility.Collapsed;
        BenchStatus(T("bench.waiting"), true);
        int secs = _benchSecs;
        _benchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _benchTimer.Tick += (_, _) =>
        {
            if (_bench is null) return;
            int cs2 = BenchRecorder.Cs2Pid();
            bool front = cs2 != 0 && BenchRecorder.ForegroundPid() == cs2;
            _bench.SetActive(cs2, front);
            double done = _bench.RecordedMs / 1000.0;
            if (done >= secs) { StopBench(cancelled: false); return; }
            if (cs2 == 0 && done > 0) { StopBench(cancelled: false); return; }   // CS2 se ha cerrado: se guarda lo medido
            BenchStatus(cs2 == 0 ? T("bench.nocs2") : !front ? (done > 0 ? T("bench.paused", (int)done, secs) : T("bench.waiting")) : T("bench.recording", (int)done, secs), true, done / secs);
        };
        _benchTimer.Start();
        Logger.Info("BENCHMARK: " + T("bench.waiting"));
    }

    /// <summary>Reabre RNX como administrador (Windows pide permiso) en esta misma pagina.</summary>
    private void BenchAdmin_Click(object s, RoutedEventArgs e)
    {
        try
        {
            var exe = Environment.ProcessPath!;
            var args = string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Select(a => a.Contains(' ') ? "\"" + a + "\"" : a));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception) { BenchStatus(T("bench.admin.no")); }
        catch (Exception ex) { BenchStatus(T("bench.fail", ex.Message)); }
    }

    private void StopBench(bool cancelled)
    {
        _benchTimer?.Stop(); _benchTimer = null;
        var rec = _bench; _bench = null;
        if (rec is null) return;
        var frames = rec.Frames();
        rec.Dispose();
        if (cancelled || frames.Count < 100) { BenchStatus(cancelled ? T("dm.cancelled") : T("bench.toofew")); return; }
        var (avg, l1, l01, n, sec) = BenchRecorder.Stats(frames);
        var run = new BenchRun { Date = DateTime.Now, Note = BenchNote.Text.Trim(), Avg = avg, Low1 = l1, Low01 = l01, Frames = n, Seconds = sec };
        _settings.BenchRuns.Add(run);
        if (_settings.BenchRuns.Count > 30) _settings.BenchRuns.RemoveRange(0, _settings.BenchRuns.Count - 30);
        if (!App.SnapMode) _settings.Save();
        Logger.Info($"BENCHMARK: avg {avg:0} · 1% {l1:0} · 0.1% {l01:0} · {n} frames · {sec:0} s");
        BenchStatus(T("bench.done", n.ToString("N0", Culture), sec.ToString("0", Culture)));
        ShowBenchResult(run);
        RenderBenchList();
        // Vuelve a RNX para ver el resultado
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void ShowBenchResult(BenchRun r)
    {
        BenchResult.Children.Clear();
        BenchRun? prev = _settings.BenchRuns.Count > 1 && _settings.BenchRuns[^1] == r ? _settings.BenchRuns[^2] : null;
        void Cell(string label, double v, double? before)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Overline") });
            sp.Children.Add(new TextBlock { Text = v.ToString("0", Culture), FontSize = 34, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 0, 0) });
            var unit = new TextBlock { Text = "FPS" + (before is { } b && b > 0 ? $"   {(v - b) / b * 100:+0.0;-0.0;0} %" : ""), FontSize = 12.5 };
            unit.SetResourceReference(TextBlock.ForegroundProperty, before is { } bb && bb > 0 ? (v >= bb ? "Good" : "Warn") : "Muted");
            sp.Children.Add(unit);
            BenchResult.Children.Add(sp);
        }
        Cell(T("bench.avg"), r.Avg, prev?.Avg);
        Cell(T("bench.low1"), r.Low1, prev?.Low1);
        Cell(T("bench.low01"), r.Low01, prev?.Low01);
        BenchResult.Visibility = Visibility.Visible;
    }

    private void RenderBenchList()
    {
        BenchList.Children.Clear();
        if (_settings.BenchRuns.Count == 0) { BenchList.Children.Add(new TextBlock { Text = T("bench.empty"), Style = (Style)FindResource("Sub"), FontSize = 12.5 }); return; }
        var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var w in new[] { 2.2, 3.0, 1, 1, 1, 0.6 }) head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        string[] hs = [T("bench.date"), T("bench.note"), T("bench.avg"), T("bench.low1"), T("bench.low01"), ""];
        for (int i = 0; i < 5; i++) { var t = new TextBlock { Text = hs[i], Style = (Style)FindResource("Overline") }; Grid.SetColumn(t, i); head.Children.Add(t); }
        BenchList.Children.Add(head);
        foreach (var r in Enumerable.Reverse(_settings.BenchRuns))
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            foreach (var w in new[] { 2.2, 3.0, 1, 1, 1, 0.6 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
            string[] vals = [r.Date.ToString("g", Culture), r.Note.Length > 0 ? r.Note : "-", r.Avg.ToString("0", Culture), r.Low1.ToString("0", Culture), r.Low01.ToString("0", Culture)];
            for (int i = 0; i < 5; i++) { var t = new TextBlock { Text = vals[i], FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(t, i); g.Children.Add(t); }
            var del = new Button { Style = (Style)FindResource("LinkButton"), Content = T("np.remove"), HorizontalAlignment = HorizontalAlignment.Right };
            var run = r;
            del.Click += (_, _) => { _settings.BenchRuns.Remove(run); if (!App.SnapMode) _settings.Save(); RenderBenchList(); };
            Grid.SetColumn(del, 5); g.Children.Add(del);
            BenchList.Children.Add(g);
        }
    }
}
