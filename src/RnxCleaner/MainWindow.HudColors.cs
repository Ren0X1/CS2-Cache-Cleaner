using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>HUD → colores (todos los disenos), umbrales de temperatura y frecuencia de actualizacion.</summary>
public partial class MainWindow
{
    private void RenderHudExtra()
    {
        var s = _settings;
        HudExtraHost.Children.Clear();

        // ---------- Colores ----------
        HudExtraHost.Children.Add(new TextBlock { Text = T("hud.colors"), Style = (Style)FindResource("Overline"), Margin = new Thickness(0, 22, 0, 8) });
        var card = new Border { Style = (Style)FindResource("Card") };
        var sp = new StackPanel();
        var head = new DockPanel();
        var reset = new Button { Style = (Style)FindResource("LinkButton"), Content = T("hud.colors.reset"), IsEnabled = s.HudColors.Count > 0 || s.HudTempWarm != 70 || s.HudTempHot != 85 };
        reset.Click += (_, _) => { s.HudColors = []; s.HudTempWarm = 70; s.HudTempHot = 85; SaveHud(); };
        DockPanel.SetDock(reset, Dock.Right);
        head.Children.Add(reset);
        head.Children.Add(new TextBlock { Text = T("hud.colors.sub"), Style = (Style)FindResource("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 16, 0) });
        sp.Children.Add(head);

        // Combinaciones listas
        var presets = new WrapPanel { Margin = new Thickness(0, 12, 0, 4) };
        foreach (var (id, cols) in HudView.ColorPresets)
        {
            bool on = cols.Count == s.HudColors.Count && cols.All(kv => s.HudColors.TryGetValue(kv.Key, out var v) && v.Equals(kv.Value, StringComparison.OrdinalIgnoreCase));
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = T("hud.preset." + id), GroupName = "hudpreset", IsChecked = on };
            var pick = cols;
            rb.Click += (_, _) => { s.HudColors = new Dictionary<string, string>(pick); SaveHud(); };
            presets.Children.Add(rb);
        }
        sp.Children.Add(presets);

        // Cada color
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (key, def) in HudView.ColorKeys)
        {
            var hex = HudView.ColorOf(s, key);
            var col = (Color)ColorConverter.ConvertFromString(hex);
            var btn = new Button { Style = (Style)FindResource("GhostButton"), HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10, 7, 10, 7), ToolTip = hex };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(col), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0) };
            dot.SetResourceReference(Border.BorderBrushProperty, "Line");
            row.Children.Add(dot);
            var label = new TextBlock { Text = T("hud.color." + key), VerticalAlignment = VerticalAlignment.Center };
            if (s.HudColors.ContainsKey(key)) label.FontWeight = FontWeights.SemiBold;
            row.Children.Add(label);
            btn.Content = row;
            var k = key;
            btn.Click += (_, _) =>
            {
                var prev = s.HudColors.TryGetValue(k, out var pv) ? pv : null;
                void Set(string? v) { if (v is null || v.Equals(def, StringComparison.OrdinalIgnoreCase)) s.HudColors.Remove(k); else s.HudColors[k] = v; }
                var w = new ColorPickerWindow(col, h => { Set(h); RenderHudPreview(); }) { Owner = this };
                if (w.ShowDialog() == true && w.Result is { } r) Set(r); else Set(prev);
                SaveHud();
            };
            grid.Children.Add(btn);
        }
        sp.Children.Add(grid);

        // Umbrales de temperatura
        sp.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 6, 0, 12), Background = (Brush)FindResource("Line2") });
        var temps = new StackPanel();
        var segs = new WrapPanel { Margin = new Thickness(-14, 8, 0, 0) };
        StackPanel TempSeg(string label, int[] values, int current, Action<int> set)
        {
            var box = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0) };
            box.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("Sub") });
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            Seg(p, "hudt" + label, values.Select(v => (v.ToString(), v + " °C")).ToArray(), current.ToString(), v => { set(int.Parse(v)); SaveHud(); });
            box.Children.Add(new Border { Style = (Style)FindResource("SegBox"), Child = p });
            return box;
        }
        segs.Children.Add(TempSeg(T("hud.temp.warm"), [60, 65, 70, 75, 80], s.HudTempWarm, v => { s.HudTempWarm = v; if (s.HudTempHot <= v) s.HudTempHot = v + 5; }));
        segs.Children.Add(TempSeg(T("hud.temp.hot"), [80, 85, 90, 95], s.HudTempHot, v => { s.HudTempHot = v; if (s.HudTempWarm >= v) s.HudTempWarm = v - 5; }));
        temps.Children.Add(new TextBlock { Text = T("hud.temps"), FontWeight = FontWeights.SemiBold, FontSize = 14 });
        temps.Children.Add(segs);
        sp.Children.Add(temps);
        card.Child = sp;
        HudExtraHost.Children.Add(card);

        // ---------- Frecuencia de actualizacion ----------
        var rc = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 14, 0, 0) };
        var rs = new StackPanel();
        var steps = App.HudRefreshSteps;
        var top = new DockPanel();
        var value = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(value, Dock.Right);
        top.Children.Add(value);
        top.Children.Add(new TextBlock { Text = T("hud.refresh"), FontWeight = FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        rs.Children.Add(top);
        var slider = new Slider { Style = (Style)FindResource("RnxSlider"), Minimum = 0, Maximum = steps.Length - 1, IsSnapToTickEnabled = true, TickFrequency = 1, SmallChange = 1, LargeChange = 1,
                                  Value = Array.IndexOf(steps, App.HudRefreshMs), Margin = new Thickness(0, 10, 0, 2) };
        rs.Children.Add(slider);
        var ticks = new Grid();
        for (int i = 0; i < steps.Length; i++)
        {
            ticks.ColumnDefinitions.Add(new ColumnDefinition());
            var t = new TextBlock { Text = steps[i] + " ms", FontSize = 11.5, HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : i == steps.Length - 1 ? HorizontalAlignment.Right : HorizontalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, steps[i] == 250 ? "Accent" : "Muted");
            Grid.SetColumn(t, i);
            ticks.Children.Add(t);
        }
        rs.Children.Add(ticks);
        var warn = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 12, 0, 0), BorderThickness = new Thickness(1) };
        warn.SetResourceReference(Border.BackgroundProperty, "Tint");
        warn.SetResourceReference(Border.BorderBrushProperty, "Warn");
        var wt = new TextBlock { Text = "⚠  " + T("hud.refresh.warn"), TextWrapping = TextWrapping.Wrap };
        wt.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        warn.Child = wt;
        rs.Children.Add(warn);
        void Show()
        {
            int ms = steps[(int)slider.Value];
            value.Text = ms == 250 ? T("hud.refresh.rec", ms, 1000 / ms) : T("hud.refresh.val", ms, (1000.0 / ms).ToString("0.#"));
            value.SetResourceReference(TextBlock.ForegroundProperty, ms < 250 ? "Warn" : "Accent");
            warn.Visibility = ms < 250 ? Visibility.Visible : Visibility.Collapsed;
        }
        slider.ValueChanged += (_, _) => { s.HudRefreshMs = steps[(int)slider.Value]; s.Save(); Show(); };
        Show();
        rc.Child = rs;
        HudExtraHost.Children.Add(rc);
    }
}
