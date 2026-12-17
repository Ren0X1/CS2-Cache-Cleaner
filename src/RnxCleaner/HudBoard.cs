#if DEBUG
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Solo en desarrollo (--huds): los seis disenos del HUD a tamano real, con datos que se mueven, sobre la escena clara u oscura.</summary>
public sealed class HudBoard : Window
{
    public HudBoard()
    {
        Title = "RNX HUD";
        Width = 1500; Height = 900;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Frame");
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = (FontFamily)FindResource("UiFont");

        var root = new DockPanel { Margin = new Thickness(18) };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        var box = new Border { Style = (Style)FindResource("SegBox"), Child = bar, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        bar.Margin = new Thickness(0);
        DockPanel.SetDock(box, Dock.Top);
        root.Children.Add(box);

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Rows = 3 };
        var views = new List<(HudView View, string Id)>();
        var stages = new List<(Border Stage, string Game)>();
        var shots = HudScenes.All;
        foreach (var id in new[] { "a1", "c1", "m", "g", "f", "d" })
        {
            var cell = new DockPanel { Margin = new Thickness(6) };
            var name = new TextBlock { Text = T("hud.style." + id), FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 0, 6) };
            DockPanel.SetDock(name, Dock.Top);
            cell.Children.Add(name);
            var view = new HudView { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var stage = new Border { Background = HudScenes.Plain(true) };
            stages.Add((stage, shots[stages.Count].Id));
            _ = Paint(stage, shots[stages.Count - 1].Id);
            views.Add((view, id));
            stage.Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(8), Child = view };
            cell.Children.Add(stage);
            grid.Children.Add(cell);
        }
        root.Children.Add(grid);
        Content = root;

        foreach (var key in new[] { "hud.scene", "hud.scene.day", "hud.scene.night" })
        {
            var rb = new RadioButton { Style = (Style)FindResource("SegItem"), Content = T(key), IsChecked = key == "hud.scene", GroupName = "board" };
            rb.Click += (_, _) => stages.ForEach(x => { if (key == "hud.scene") _ = Paint(x.Stage, x.Game); else x.Stage.Background = HudScenes.Plain(key.EndsWith("night")); });
            bar.Children.Add(rb);
        }
        int t = 0;
        void Tick() { foreach (var (v, id) in views) v.Render(HudView.Demo(t), App.Shared, id); t++; }
        Tick();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Tick();
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    private static async Task Paint(Border stage, string id) => stage.Background = await HudScenes.LoadAsync(id) ?? stage.Background;
}
#endif
