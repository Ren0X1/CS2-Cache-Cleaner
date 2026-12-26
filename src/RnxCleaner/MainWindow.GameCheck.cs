using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Juegos → PC para jugar: cada ajuste con su explicacion; el usuario decide cada uno.</summary>
public partial class MainWindow
{
    private bool _gcBusy;

    private void GcRefresh_Click(object s, RoutedEventArgs e) => _ = LoadGameCheckAsync();

    private async Task LoadGameCheckAsync()
    {
        if (_gcBusy) return;
        _gcBusy = true;
        GcSummary.Text = T("gc.reading");
        try
        {
            var items = await Task.Run(() => GameCheck.Read(_settings.Cs2NoFso));
            items = [.. items.Select(i => i.State == GameCheck.State.Warn && _settings.GcAccepted.Contains(i.Id + "=" + i.Value) ? i with { State = GameCheck.State.Good } : i)];
            int warn = items.Count(i => i.State == GameCheck.State.Warn);
            GcSummary.Text = warn == 0 ? T("gc.allgood") : warn == 1 ? T("gc.warn1") : T("gc.warn", warn);
            GcSummary.SetResourceReference(TextBlock.ForegroundProperty, warn == 0 ? "Good" : "Warn");
            RenderGameCheck(items);
        }
        catch (Exception ex) { GcSummary.Text = T("lg.wt.fail", ex.Message); }
        finally { _gcBusy = false; }
    }

    private void RenderGameCheck(List<GameCheck.Item> items)
    {
        GcList.Children.Clear();
        foreach (var it in items.OrderBy(i => i.State switch { GameCheck.State.Warn => 0, GameCheck.State.Info => 1, _ => 2 }))
        {
            var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 10) };
            var dp = new DockPanel();
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            DockPanel.SetDock(btns, Dock.Right);
            void Btn(string text, bool primary, Action a)
            {
                var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(8, 0, 0, 0) };
                b.Click += async (_, _) =>
                {
                    try { a(); } catch (Exception ex) { ShowToast(T("lg.wt.fail", ex.Message)); }
                    Logger.Info("PC PARA JUGAR: " + it.Id + " → " + text);
                    await Task.Delay(400); await LoadGameCheckAsync();
                };
                btns.Children.Add(b);
            }
            bool warn = it.State == GameCheck.State.Warn;
            var acceptKey = it.Id + "=" + it.Value;
            bool accepted = _settings.GcAccepted.Contains(acceptKey);
            if ((warn || accepted) && it.Id != "fso")   // el de CS2 ya tiene su interruptor
            {
                var keep = new Button { Style = (Style)FindResource("LinkButton"), Content = T(accepted ? "gc.unkeep" : "gc.keep"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 6, 0) };
                keep.Click += async (_, _) =>
                {
                    _settings.GcAccepted.RemoveAll(k => k.StartsWith(it.Id + "="));
                    if (!accepted) _settings.GcAccepted.Add(acceptKey);
                    if (!App.SnapMode) _settings.Save();
                    await LoadGameCheckAsync();
                };
                btns.Children.Add(keep);
            }
            switch (it.Id)
            {
                case "gamemode": Btn(T(it.Value == "on" ? "gc.turnoff" : "gc.turnon"), warn, () => GameCheck.SetGameMode(it.Value != "on")); break;
                case "dvr": Btn(T(it.Value == "on" ? "gc.turnoff" : "gc.turnon"), warn, () => GameCheck.SetBackgroundRecording(it.Value != "on")); break;
                case "mouse": Btn(T(it.Value == "on" ? "gc.turnoff" : "gc.turnon"), warn, () => GameCheck.SetMouseAccel(it.Value != "on")); break;
                case "power":
                    if (warn) btns.Children.Add(PowerBtn());
                    break;
                case "startup": Btn(T("gc.see"), warn, () => NavWinStartup.IsChecked = true); break;
                case "fso":
                {
                    // Interruptor: encendido, RNX la desactiva y la mantiene asi (cada 2 min); apagado, la deja como estaba Windows
                    var lbl = new TextBlock { Text = T("gc.fso.keep"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                    lbl.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                    var tg = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = _settings.Cs2NoFso, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                    tg.Click += async (_, _) =>
                    {
                        bool on = tg.IsChecked == true;
                        _settings.Cs2NoFso = on;
                        if (!App.SnapMode) _settings.Save();
                        try
                        {
                            if (on) App.ApplyCs2Fso();
                            else { App.ApplyCs2Fso(); foreach (var exe in GameCheck.Cs2Exes()) GameCheck.SetFsoDisabled(exe, false); }
                            Logger.Info(T(on ? "lg.fso.on" : "lg.fso.off"));
                        }
                        catch (Exception ex) { ShowToast(T("lg.wt.fail", ex.Message)); }
                        await Task.Delay(400); await LoadGameCheckAsync();
                    };
                    btns.Children.Add(lbl); btns.Children.Add(tg);
                    break;
                }
                default: Btn(T("gc.open"), warn, () => GameCheck.OpenPage(it.Id)); break;
            }
            dp.Children.Add(btns);

            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 14, 0) };
            dot.SetResourceReference(Border.BackgroundProperty, it.State switch { GameCheck.State.Warn => "Warn", GameCheck.State.Good => "Good", _ => "Muted" });
            DockPanel.SetDock(dot, Dock.Left); dp.Children.Add(dot);

            var sp = new StackPanel();
            var head = new TextBlock { FontSize = 14.5, TextWrapping = TextWrapping.Wrap };
            head.Inlines.Add(new System.Windows.Documents.Run(T("gc." + it.Id)) { FontWeight = FontWeights.SemiBold });
            var val = it.Id switch
            {
                "hz" => T("gc.hz.v", it.Value.Split('|')[0], it.Value.Split('|')[1]),
                "power" => it.Value,
                "startup" => T("gc.startup.v", it.Value),
                "fso" => T(it.Value == "rnx" ? "gc.v.rnx" : it.Value == "on" ? "gc.v.fso.on" : "gc.v.fso.off"),
                _ => T("gc.v." + it.Value),
            };
            var run = new System.Windows.Documents.Run("   " + val);
            run.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, warn ? "Warn" : "Muted");
            head.Inlines.Add(run);
            if (accepted) { var mine = new System.Windows.Documents.Run("  ·  " + T("gc.kept")); mine.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Good"); head.Inlines.Add(mine); }
            sp.Children.Add(head);
            sp.Children.Add(new TextBlock { Text = T("gc." + it.Id + ".x"), Style = (Style)FindResource("Sub"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
            dp.Children.Add(sp);
            card.Child = dp;
            GcList.Children.Add(card);
        }
    }

    private Button PowerBtn()
    {
        var b = new Button { Style = (Style)FindResource("PrimaryButton"), Content = T("gc.power.apply"), Margin = new Thickness(8, 0, 0, 0) };
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            bool ok = false;
            try { ok = await PowerPlan.ApplyAsync(_settings); } catch (Exception ex) { Logger.Error(ex.Message); }
            Logger.Info("PC PARA JUGAR: power → " + (ok ? "OK" : "FAIL"));
            if (!ok) ShowToast(T("gc.power.fail"));
            await LoadGameCheckAsync();
        };
        return b;
    }
}
