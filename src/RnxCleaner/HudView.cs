using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using RnxCleaner.Core;

namespace RnxCleaner;

/// <summary>
/// El HUD dibujado: estilos "a1" (clasico tipo RivaTuner), "c1" (panel RNX), "m" (mezcla), "d" (linea), "f" (esports) y "g" (esferas).
/// Lo usan la ventana superpuesta y la vista previa de la pestana HUD.
/// </summary>
public sealed class HudView : Border
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");
    private static readonly FontFamily Sans = new("Segoe UI Variable, Segoe UI");
    /// <summary>Colores que el usuario puede cambiar (clave, color por defecto). El principal es siempre el de la app.</summary>
    public static readonly (string Key, string Default)[] ColorKeys =
    [
        ("cpu", "#6FB3FF"), ("gpu", "#5FE07A"), ("val", "#FFD38A"), ("num", "#FFFFFF"),
        ("unit", "#C9CFD8"), ("sec", "#949CA8"), ("ok", "#5FE07A"), ("warm", "#FFB347"), ("hot", "#FF5E5E"),
    ];

    /// <summary>Combinaciones listas.</summary>
    public static readonly (string Id, Dictionary<string, string> Colors)[] ColorPresets =
    [
        ("rnx", []),
        ("riva", new() { ["cpu"] = "#3FA9F5", ["gpu"] = "#7CFC00", ["val"] = "#FFA500", ["num"] = "#FFFFFF", ["unit"] = "#FFFFFF", ["sec"] = "#C0C0C0" }),
        ("mono", new() { ["cpu"] = "#FFFFFF", ["gpu"] = "#FFFFFF", ["val"] = "#E6E6E6", ["num"] = "#FFFFFF", ["unit"] = "#A8A8A8", ["sec"] = "#A8A8A8", ["ok"] = "#E6E6E6", ["warm"] = "#E6E6E6", ["hot"] = "#FF5E5E" }),
        ("contrast", new() { ["cpu"] = "#00E5FF", ["gpu"] = "#00FF66", ["val"] = "#FFFF00", ["num"] = "#FFFFFF", ["unit"] = "#FFFFFF", ["sec"] = "#DDDDDD", ["ok"] = "#00FF66", ["warm"] = "#FFAA00", ["hot"] = "#FF3333" }),
        ("pastel", new() { ["cpu"] = "#A5C8FF", ["gpu"] = "#B5EAC0", ["val"] = "#FFE1A8", ["num"] = "#FDFDFD", ["unit"] = "#D6D9E0", ["sec"] = "#A9B0BC", ["ok"] = "#B5EAC0", ["warm"] = "#FFCB91", ["hot"] = "#FF9AA2" }),
    ];

    private static Brush Blue = B("#6FB3FF"), Green = B("#5FE07A"), Gold = B("#FFD38A"),
                         White = Brushes.White, Unit = B("#C9CFD8"), Grey = B("#949CA8"), Ok = B("#5FE07A"),
                         Warm = B("#FFB347"), Hot = B("#FF5E5E");
    private static int _warmAt = 70, _hotAt = 85;

    public static string ColorOf(Settings s, string key) =>
        s.HudColors.TryGetValue(key, out var v) && TryHex(v, out _) ? v.ToUpperInvariant() : ColorKeys.First(k => k.Key == key).Default;

    private static bool TryHex(string v, out Color c)
    {
        c = default;
        if (v is not { Length: 7 } || v[0] != '#') return false;
        try { c = (Color)ColorConverter.ConvertFromString(v); return true; } catch { return false; }
    }

    /// <summary>Carga los colores y umbrales de los ajustes (el HUD y su vista previa van en el mismo hilo).</summary>
    private static void ApplyColors(Settings s)
    {
        Blue = B(ColorOf(s, "cpu")); Green = B(ColorOf(s, "gpu")); Gold = B(ColorOf(s, "val")); White = B(ColorOf(s, "num"));
        Unit = B(ColorOf(s, "unit")); Grey = B(ColorOf(s, "sec")); Ok = B(ColorOf(s, "ok")); Warm = B(ColorOf(s, "warm")); Hot = B(ColorOf(s, "hot"));
        _warmAt = Math.Clamp(s.HudTempWarm, 40, 105);
        _hotAt = Math.Clamp(Math.Max(s.HudTempHot, _warmAt + 1), 41, 110);
    }
    private const double TargetMs = 1000.0 / 144;

    private static readonly DropShadowEffect BoxShadow = new() { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.5, Color = Colors.Black };
    private static readonly DropShadowEffect TextEdge = new() { BlurRadius = 2, ShadowDepth = 0, Opacity = 1, Color = Colors.Black };
    private static readonly DropShadowEffect TextShadow = new() { BlurRadius = 4, ShadowDepth = 1, Direction = 270, Opacity = 1, Color = Colors.Black };

    public HudView()
    {
        Effect = BoxShadow;
        SnapsToDevicePixels = true;
        Typography.SetNumeralAlignment(this, FontNumeralAlignment.Tabular);   // las cifras no bailan al cambiar
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
    }

    private static SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    private static Brush Temp(float? t) => t is null ? Grey : t < _warmAt ? Ok : t < _hotAt ? Warm : Hot;
    private static string N(float? v, string fmt = "0") => v is null ? "—" : v.Value.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture);
    private static string N(double v, string fmt = "0") => v <= 0 ? "—" : v.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture);

    /// <param name="style">Otro diseno distinto del elegido (las miniaturas del selector); van siempre a tamano normal.</param>
    public void Render(HudData d, Settings s, string? style = null)
    {
        double scale = style is null ? s.HudScale : 1;
        style ??= s.HudStyle;
        LayoutTransform = new ScaleTransform(scale, scale);
        ApplyColors(s);
        Effect = style == "f" ? TextShadow : BoxShadow;
        // Paleta fija o color personalizado (#RRGGBB): el mismo acento que la app, en su version para fondo oscuro
        var pal = ThemeManager.Palettes.Contains(s.Palette) || ThemeManager.TryCustom(s.Palette, out _) ? s.Palette : "ambar";
        var accent = new SolidColorBrush(ThemeManager.Swatch(pal, dark: true));
        Child = style switch
        {
            "c1" => RenderC1(d, s, accent),
            "a1" => RenderA1(d, s, accent),
            "m" => RenderM(d, s, accent),
            "d" => RenderD(d, s, accent),
            "f" => RenderF(d, s, accent),
            "g" => RenderG(d, s, accent),
            _ => RenderA1(d, s, accent),
        };
    }

    private void Box(double alpha, Brush border, double radius, Thickness pad)
    {
        Background = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(alpha, 0, 1) * 255), 0, 0, 0));
        BorderBrush = border;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(radius);
        Padding = pad;
    }

    // ------------------------------------------------------------------
    //  A1 · Clasico pulido
    // ------------------------------------------------------------------
    /// <summary>Clasico (estilo RivaTuner): FPS y grafica con el color de la app; CPU, GPU y RAM con sus colores fijos.</summary>
    private UIElement RenderA1(HudData d, Settings s, Brush accent)
    {
        var ac = ((SolidColorBrush)accent).Color;
        Box(s.HudOpacity, B("#14FFFFFF"), 8, new Thickness(14, 10, 14, 8));
        var root = new StackPanel();
        var g = new Grid();
        for (int i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int row = 0;
        void Row(string label, Brush color, params (string V, string U, Brush C)[] cells)
        {
            g.RowDefinitions.Add(new RowDefinition());
            Add(g, Txt(label, color, 14.5), row, 0, new Thickness(0, 2.5, 20, 2.5), HorizontalAlignment.Left);
            for (int i = 0; i < cells.Length; i++)
                if (cells[i].V.Length > 0) AddVal(g, row, i, cells[i].V, cells[i].U, cells[i].C, 14.5);
            row++;
        }
        if (s.HudCpu) Row(d.CpuName, Blue, (N(d.CpuLoad), "%", Gold), (N(d.CpuClock), "MHz", Gold), (N(d.CpuTemp), "°C", Temp(d.CpuTemp)));
        if (s.HudRam) Row(d.RamName, Blue, (N(d.RamUsedMb), "MB", Gold));
        if (s.HudGpu) Row(d.GpuName, Green, (N(d.GpuLoad), "%", Gold), (N(d.GpuClock), "MHz", Gold), (N(d.GpuTemp), "°C", Temp(d.GpuTemp)));
        if (s.HudFps)
        {
            Row("FPS", accent, (N(d.Fps), "", White), (N(d.AvgFps), "AVG", White), (N(d.Low1), "1%", White));
            int at = g.Children.Count;
            Row(d.FrameMs > 0 ? N(d.FrameMs, "0.0") + " ms" : "— ms", accent, ("", "", White), ("", "", White), (N(d.Low01), "0.1%", White));
            ((TextBlock)g.Children[at]).FontSize = 11.5;
        }
        root.Children.Add(g);
        if (s.HudGraph)
        {
            root.Children.Add(Graph(d.FrameTimes, 318, 34, accent, new SolidColorBrush(Color.FromArgb(115, ac.R, ac.G, ac.B))));
            var leg = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var r = Txt("— 144 fps (6.9 ms)", Grey, 9.5, FontWeights.SemiBold); DockPanel.SetDock(r, Dock.Right); leg.Children.Add(r);
            leg.Children.Add(Txt("frametime", Grey, 9.5, FontWeights.SemiBold));
            root.Children.Add(leg);
        }
        return root;
    }

    // ------------------------------------------------------------------
    //  C1 · Panel RNX
    // ------------------------------------------------------------------
    private UIElement RenderC1(HudData d, Settings s, Brush accent)
    {
        var ac = ((SolidColorBrush)accent).Color;
        Box(Math.Min(1, s.HudOpacity + 0.16), new SolidColorBrush(Color.FromArgb(82, ac.R, ac.G, ac.B)), 12, new Thickness(14, 12, 14, 12));
        Background = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(s.HudOpacity + 0.16, 0, 1) * 255), 13, 15, 19));
        var root = new StackPanel { Width = 234 };
        if (s.HudFps)
        {
            var top = new DockPanel();
            var lows = new Grid { VerticalAlignment = VerticalAlignment.Bottom };
            lows.ColumnDefinitions.Add(new ColumnDefinition()); lows.ColumnDefinitions.Add(new ColumnDefinition());
            int r = 0;
            foreach (var (k, v) in new[] { ("AVG", d.AvgFps), ("1%", d.Low1), ("0.1%", d.Low01) })
            {
                lows.RowDefinitions.Add(new RowDefinition());
                Add(lows, Txt(k, Grey, 11, FontWeights.Normal, Sans), r, 0, new Thickness(0, 0, 8, 0), HorizontalAlignment.Right);
                Add(lows, Txt(N(v), White, 11, FontWeights.Bold, Sans), r++, 1, new Thickness(0), HorizontalAlignment.Right);
            }
            DockPanel.SetDock(lows, Dock.Right);
            top.Children.Add(lows);
            var big = new TextBlock { FontFamily = Sans, VerticalAlignment = VerticalAlignment.Bottom, LineHeight = 42, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            big.Inlines.Add(new Run(N(d.Fps)) { FontSize = 40, FontWeight = FontWeights.ExtraBold, Foreground = accent });
            big.Inlines.Add(new Run(" FPS") { FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Unit });
            top.Children.Add(big);
            root.Children.Add(top);
        }
        if (s.HudGraph)
        {
            var gr = Graph(d.FrameTimes, 234, 30, accent, new SolidColorBrush(Color.FromArgb(115, ac.R, ac.G, ac.B)));
            gr.Margin = new Thickness(0, 8, 0, 0);
            root.Children.Add(gr);
            var ms = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var v = Txt(d.FrameMs > 0 ? N(d.FrameMs, "0.0") + " ms" : "—", White, 11, FontWeights.Normal, Sans); DockPanel.SetDock(v, Dock.Right); ms.Children.Add(v);
            ms.Children.Add(Txt("frametime", Unit, 11, FontWeights.Normal, Sans));
            root.Children.Add(ms);
        }
        void Comp(string tag, string main, string sub, float? temp, double pct)
        {
            var g = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition());
            Add(g, Txt(tag, Grey, 10.5, FontWeights.ExtraBold, Sans), 0, 0, new Thickness(0), HorizontalAlignment.Left);
            var line = new DockPanel();
            if (temp is not null)
            {
                var chip = new Border { CornerRadius = new CornerRadius(999), Background = B("#14FFFFFF"), Padding = new Thickness(6, 0, 6, 0), Child = Txt($"{temp:0}°", Temp(temp), 10.5, FontWeights.Bold, Sans) };
                DockPanel.SetDock(chip, Dock.Right); line.Children.Add(chip);
            }
            var t = new TextBlock { FontFamily = Sans };
            t.Inlines.Add(new Run(main) { Foreground = White, FontWeight = FontWeights.Bold, FontSize = 12 });
            t.Inlines.Add(new Run("  " + sub) { Foreground = Grey, FontWeight = FontWeights.SemiBold, FontSize = 11 });
            line.Children.Add(t);
            Add(g, line, 0, 1, new Thickness(0), HorizontalAlignment.Stretch);
            var bar = new Grid { Height = 5, Margin = new Thickness(0, 4, 0, 0) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = B("#1AFFFFFF") });
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = tag == "CPU" && pct >= 0.97 ? Hot : accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 190 * Math.Clamp(pct, 0, 1) });
            Add(g, bar, 1, 1, new Thickness(0), HorizontalAlignment.Stretch);
            root.Children.Add(g);
        }
        if (s.HudCpu) Comp("CPU", d.CpuLoad is null ? "—" : $"{d.CpuLoad:0}%", d.CpuClock is null ? "" : $"{d.CpuClock:0} MHz", d.CpuTemp, (d.CpuLoad ?? 0) / 100.0);
        if (s.HudGpu) Comp("GPU", d.GpuLoad is null ? "—" : $"{d.GpuLoad:0}%", d.GpuClock is null ? "" : $"{d.GpuClock:0} MHz", d.GpuTemp, (d.GpuLoad ?? 0) / 100.0);
        if (s.HudGpu && d.VramUsedMb is not null)
            Comp("VRAM", N(d.VramUsedMb / 1024, "0.0"), d.VramTotalMb is > 0 ? $"/ {d.VramTotalMb / 1024:0} GB" : "GB", null, d.VramTotalMb is > 0 ? (d.VramUsedMb ?? 0) / d.VramTotalMb!.Value : 0);
        if (s.HudRam)
            Comp("RAM", d.RamUsedMb is null ? "—" : N(d.RamUsedMb / 1024, "0.0"), d.RamTotalMb > 0 ? $"/ {d.RamTotalMb / 1024:0} GB" : "GB", null, d.RamTotalMb > 0 ? (d.RamUsedMb ?? 0) / d.RamTotalMb : 0);
        return root;
    }

    // ------------------------------------------------------------------
    //  M · Mezcla (FPS grande + tabla clasica)
    // ------------------------------------------------------------------
    private UIElement RenderM(HudData d, Settings s, Brush accent)
    {
        var ac = ((SolidColorBrush)accent).Color;
        Box(s.HudOpacity, B("#14FFFFFF"), 10, new Thickness(0));
        var root = new StackPanel { Orientation = Orientation.Horizontal };
        if (s.HudFps || s.HudGraph)
        {
            var left = new StackPanel { Margin = new Thickness(0), MinWidth = 180 };
            var lb = new Border { Background = new SolidColorBrush(Color.FromArgb(15, ac.R, ac.G, ac.B)), Padding = new Thickness(14, 10, 14, 10), Child = left,
                                  BorderBrush = B("#14FFFFFF"), BorderThickness = new Thickness(0, 0, s.HudCpu || s.HudGpu || s.HudRam ? 1 : 0, 0) };
            if (s.HudFps)
            {
                var big = new TextBlock { FontFamily = Sans, LineHeight = 42, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
                big.Inlines.Add(new Run(N(d.Fps)) { FontSize = 40, FontWeight = FontWeights.ExtraBold, Foreground = accent });
                big.Inlines.Add(new Run(" FPS") { FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Unit });
                left.Children.Add(big);
                var lows = new TextBlock { FontFamily = Sans, FontSize = 11, Foreground = Grey, Margin = new Thickness(0, 4, 0, 0) };
                lows.Inlines.Add(new Run("AVG ")); lows.Inlines.Add(new Run(N(d.AvgFps)) { Foreground = White, FontWeight = FontWeights.Bold });
                lows.Inlines.Add(new Run(" · 1% ")); lows.Inlines.Add(new Run(N(d.Low1)) { Foreground = White, FontWeight = FontWeights.Bold });
                lows.Inlines.Add(new Run(" · 0.1% ")); lows.Inlines.Add(new Run(N(d.Low01)) { Foreground = White, FontWeight = FontWeights.Bold });
                left.Children.Add(lows);
            }
            if (s.HudGraph)
            {
                var gr = Graph(d.FrameTimes, 180, 26, accent, new SolidColorBrush(Color.FromArgb(115, ac.R, ac.G, ac.B)));
                gr.Margin = new Thickness(0, 6, 0, 0);
                left.Children.Add(gr);
                var ft = new TextBlock { FontFamily = Sans, FontSize = 11, Foreground = Grey, Margin = new Thickness(0, 3, 0, 0) };
                ft.Inlines.Add(new Run("frametime ")); ft.Inlines.Add(new Run(d.FrameMs > 0 ? N(d.FrameMs, "0.0") + " ms" : "—") { Foreground = White, FontWeight = FontWeights.Bold });
                left.Children.Add(ft);
            }
            root.Children.Add(lb);
        }
        if (s.HudCpu || s.HudGpu || s.HudRam)
        {
            var g = new Grid { Margin = new Thickness(14, 9, 14, 9), VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            int row = 0;
            void Row(string label, Brush color, params (string V, string U, Brush C)[] cells)
            {
                g.RowDefinitions.Add(new RowDefinition());
                Add(g, Txt(label, color, 13.5), row, 0, new Thickness(0, 2.5, 6, 2.5), HorizontalAlignment.Left);
                for (int i = 0; i < cells.Length; i++)
                    AddVal(g, row, i, cells[i].V, cells[i].U, cells[i].C, 13.5);
                row++;
            }
            if (s.HudCpu) Row(d.CpuName, Blue, (N(d.CpuLoad), "%", Gold), (N(d.CpuClock), "MHz", Gold), (N(d.CpuTemp), "°C", Temp(d.CpuTemp)));
            if (s.HudGpu)
            {
                Row(d.GpuName, Green, (N(d.GpuLoad), "%", Gold), (N(d.GpuClock), "MHz", Gold), (N(d.GpuTemp), "°C", Temp(d.GpuTemp)));
                if (d.VramUsedMb is not null) Row("VRAM", Green, ((d.VramUsedMb.Value / 1024).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), "GB", Gold));
            }
            if (s.HudRam) Row(d.RamName, Blue, (d.RamUsedMb is null ? "—" : (d.RamUsedMb.Value / 1024).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), "GB", Gold));
            root.Children.Add(g);
        }
        return root;
    }

    // ------------------------------------------------------------------
    //  D · Linea: una sola fila fina, para competitivo
    // ------------------------------------------------------------------
    private UIElement RenderD(HudData d, Settings s, Brush accent)
    {
        Box(s.HudOpacity, B("#14FFFFFF"), 7, new Thickness(12, 4, 12, 5));
        var t = new TextBlock { FontFamily = Mono, FontSize = 13, FontWeight = FontWeights.Bold };
        bool first = true;
        void Sep() { if (!first) t.Inlines.Add(new Run(" │  ") { Foreground = B("#40FFFFFF"), FontWeight = FontWeights.Normal }); first = false; }
        void L(string label, Brush c) => t.Inlines.Add(new Run(label + " ") { Foreground = c });
        void V(string v, string unit, Brush c)
        {
            t.Inlines.Add(new Run(v) { Foreground = c });
            if (unit.Length > 0) t.Inlines.Add(new Run(unit) { Foreground = Unit, FontSize = 9.5, FontWeight = FontWeights.SemiBold });
            t.Inlines.Add(new Run(" "));
        }
        if (s.HudFps)
        {
            Sep(); L("FPS", accent); V(N(d.Fps), "", White);
            t.Inlines.Add(new Run("1% ") { Foreground = Grey, FontSize = 10.5 }); V(N(d.Low1), "", White);
        }
        if (s.HudCpu) { Sep(); L("CPU", Blue); V(N(d.CpuLoad), "%", Gold); V(N(d.CpuTemp), "°", Temp(d.CpuTemp)); }
        if (s.HudGpu)
        {
            Sep(); L("GPU", Green); V(N(d.GpuLoad), "%", Gold); V(N(d.GpuTemp), "°", Temp(d.GpuTemp));
            if (d.VramUsedMb is not null) V((d.VramUsedMb.Value / 1024).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), "GB", Gold);
        }
        if (s.HudRam) { Sep(); L("RAM", Blue); V(d.RamUsedMb is null ? "—" : (d.RamUsedMb.Value / 1024).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), "GB", Gold); }
        if (s.HudGraph || s.HudFps) { Sep(); V(d.FrameMs > 0 ? d.FrameMs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "—", "ms", White); }
        if (first) t.Inlines.Add(new Run("RNX HUD") { Foreground = Grey });
        return t;
    }

    // ------------------------------------------------------------------
    //  F · Esports: sin caja, numeros grandes con sombra sobre el juego
    // ------------------------------------------------------------------
    private UIElement RenderF(HudData d, Settings s, Brush accent)
    {
        Background = Brushes.Transparent; BorderBrush = Brushes.Transparent; BorderThickness = new Thickness(0);
        CornerRadius = new CornerRadius(0); Padding = new Thickness(4);
        var root = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Effect = TextEdge };
        var right = s.HudCorner.Length == 2 && s.HudCorner[1] == 'r';
        var align = right ? TextAlignment.Right : s.HudCorner.Length == 2 && s.HudCorner[1] == 'c' ? TextAlignment.Center : TextAlignment.Left;
        if (s.HudFps)
        {
            var big = new TextBlock { FontFamily = Sans, TextAlignment = align, LineHeight = 50, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            big.Inlines.Add(new Run(N(d.Fps)) { FontSize = 52, FontWeight = FontWeights.ExtraBold, Foreground = White });
            big.Inlines.Add(new Run(" FPS") { FontSize = 15, FontWeight = FontWeights.Bold, Foreground = accent });
            root.Children.Add(big);
            var lows = new TextBlock { FontFamily = Sans, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Unit, TextAlignment = align, Margin = new Thickness(0, 2, 0, 0) };
            lows.Inlines.Add(new Run("1% ")); lows.Inlines.Add(new Run(N(d.Low1)) { Foreground = White, FontWeight = FontWeights.Bold });
            lows.Inlines.Add(new Run("  ·  0.1% ")); lows.Inlines.Add(new Run(N(d.Low01)) { Foreground = White, FontWeight = FontWeights.Bold });
            if (d.FrameMs > 0) { lows.Inlines.Add(new Run("  ·  ")); lows.Inlines.Add(new Run($"{d.FrameMs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} ms") { Foreground = White, FontWeight = FontWeights.Bold }); }
            root.Children.Add(lows);
        }
        if (s.HudGraph)
        {
            var gr = Graph(d.FrameTimes, 200, 20, accent, null);
            gr.Margin = new Thickness(0, 5, 0, 0);
            gr.HorizontalAlignment = right ? HorizontalAlignment.Right : align == TextAlignment.Center ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            root.Children.Add(gr);
        }
        if (s.HudCpu || s.HudGpu || s.HudRam)
        {
            var line = new TextBlock { FontFamily = Sans, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Unit, TextAlignment = align, Margin = new Thickness(0, 4, 0, 0) };
            bool first = true;
            void Item(string label, Brush labelC, string value, float? temp)
            {
                if (!first) line.Inlines.Add(new Run("   "));
                first = false;
                if (temp is not null) line.Inlines.Add(new Run("● ") { Foreground = Temp(temp), FontSize = 10 });
                line.Inlines.Add(new Run(label + " ") { Foreground = labelC, FontWeight = FontWeights.Bold });
                line.Inlines.Add(new Run(value) { Foreground = White, FontWeight = FontWeights.Bold });
            }
            if (s.HudCpu) Item("CPU", Blue, d.CpuTemp is null ? N(d.CpuLoad) + "%" : $"{d.CpuTemp:0}°", d.CpuTemp);
            if (s.HudGpu) Item("GPU", Green, d.GpuTemp is null ? N(d.GpuLoad) + "%" : $"{d.GpuTemp:0}°", d.GpuTemp);
            if (s.HudRam) Item("RAM", Blue, d.RamUsedMb is null ? "—" : (d.RamUsedMb.Value / 1024).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB", null);
            root.Children.Add(line);
        }
        return root;
    }

    // ------------------------------------------------------------------
    //  G · Esferas: FPS grande, barras de frametime y una esfera por componente
    // ------------------------------------------------------------------
    private UIElement RenderG(HudData d, Settings s, Brush accent)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Box(s.HudOpacity, B("#1FFFFFFF"), 8, new Thickness(16, 12, 16, 14));
        Background = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(s.HudOpacity + 0.1, 0, 1) * 255), 18, 18, 17));

        var dials = new List<UIElement>();
        if (s.HudCpu) dials.Add(Dial("CPU", d.CpuLoad, Blue, d.CpuTemp is null ? N(d.CpuLoad) : N(d.CpuTemp) + "°", d.CpuTemp is null ? White : Temp(d.CpuTemp), d.CpuTemp is null ? "%" : N(d.CpuLoad) + "%"));
        if (s.HudGpu)
        {
            dials.Add(Dial("GPU", d.GpuLoad, Green, d.GpuTemp is null ? N(d.GpuLoad) : N(d.GpuTemp) + "°", d.GpuTemp is null ? White : Temp(d.GpuTemp), d.GpuTemp is null ? "%" : N(d.GpuLoad) + "%"));
            if (d.VramUsedMb is { } vr) dials.Add(Dial("VRAM", d.VramTotalMb is > 0 ? vr / d.VramTotalMb * 100 : 0, Green, (vr / 1024).ToString("0.0", inv), White, "GB"));
        }
        if (s.HudRam) dials.Add(Dial("RAM", d.RamTotalMb > 0 ? d.RamUsedMb / d.RamTotalMb * 100 : 0, Blue, d.RamUsedMb is { } ru ? (ru / 1024).ToString("0.0", inv) : "—", White, "GB"));
        double width = Math.Max(236, dials.Count * 64 - 10);

        var root = new StackPanel { Width = s.HudFps || s.HudGraph ? width : double.NaN };
        if (s.HudFps)
        {
            var top = new DockPanel();
            var ms = new TextBlock { FontFamily = Sans, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7) };
            ms.Inlines.Add(new Run(d.FrameMs > 0 ? d.FrameMs.ToString("0.0", inv) : "—") { FontSize = 15, FontWeight = FontWeights.Bold, Foreground = White });
            ms.Inlines.Add(new Run(" ms") { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Unit });
            DockPanel.SetDock(ms, Dock.Right);
            top.Children.Add(ms);
            var big = new TextBlock { FontFamily = Sans, LineHeight = 46, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            big.Inlines.Add(new Run(N(d.Fps)) { FontSize = 46, FontWeight = FontWeights.Bold, Foreground = accent });
            big.Inlines.Add(new Run(" FPS") { FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Unit });
            top.Children.Add(big);
            root.Children.Add(top);
        }
        if (s.HudGraph) root.Children.Add(Bars(d.FrameTimes, width, 26, accent));
        if (s.HudFps)
        {
            var lows = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            int c = 0;
            foreach (var (k, v) in new[] { ("AVG", d.AvgFps), ("1%", d.Low1), ("0.1%", d.Low01) })
            {
                lows.ColumnDefinitions.Add(new ColumnDefinition());
                var t = new TextBlock { FontFamily = Sans, FontSize = 12 };
                t.Inlines.Add(new Run(k + " ") { Foreground = Grey, FontWeight = FontWeights.SemiBold });
                t.Inlines.Add(new Run(N(v)) { Foreground = White, FontWeight = FontWeights.Bold });
                Add(lows, t, 0, c, new Thickness(0), c == 0 ? HorizontalAlignment.Left : c == 1 ? HorizontalAlignment.Center : HorizontalAlignment.Right);
                c++;
            }
            root.Children.Add(lows);
        }
        if (dials.Count > 0)
        {
            var g = new Grid { Margin = new Thickness(0, root.Children.Count > 0 ? 12 : 0, 0, 0) };
            for (int i = 0; i < dials.Count; i++)
            {
                // Repartidas a lo ancho, con la primera y la ultima pegadas a los bordes
                if (i > 0) g.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 10 });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(dials[i], i * 2);
                g.Children.Add(dials[i]);
            }
            root.Children.Add(g);
        }
        if (root.Children.Count == 0) root.Children.Add(Txt("RNX HUD", Grey, 13));
        return root;
    }

    /// <summary>Esfera abierta por abajo: el arco es la carga (0-100) y dentro va el dato principal.</summary>
    private static UIElement Dial(string label, float? pct, Brush color, string main, Brush mainC, string sub)
    {
        const double size = 54, r = 24, sweep = 270;
        Path Arc(double deg, Brush b)
        {
            Point P(double a) { a = (a + 135) * Math.PI / 180; return new Point(size / 2 + r * Math.Cos(a), size / 2 + r * Math.Sin(a)); }
            var geo = new StreamGeometry();
            using (var c = geo.Open()) { c.BeginFigure(P(0), false, false); c.ArcTo(P(deg), new Size(r, r), 0, deg > 180, SweepDirection.Clockwise, true, false); }
            geo.Freeze();
            return new Path { Data = geo, Stroke = b, StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        }
        var g = new Grid { Width = size, Height = size + 8 };
        var canvas = new Canvas { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        canvas.Children.Add(Arc(sweep, B("#26FFFFFF")));
        double part = Math.Clamp((pct ?? 0) / 100.0, 0, 1) * sweep;
        if (part >= 1) canvas.Children.Add(Arc(part, color));
        g.Children.Add(canvas);
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0) };
        var m = Txt(main, mainC, 15, FontWeights.Bold, Sans); m.HorizontalAlignment = HorizontalAlignment.Center; mid.Children.Add(m);
        var u = Txt(sub, Unit, 10, FontWeights.SemiBold, Sans); u.HorizontalAlignment = HorizontalAlignment.Center; u.Margin = new Thickness(0, -2, 0, 0); mid.Children.Add(u);
        g.Children.Add(mid);
        var l = Txt(label, color, 11, FontWeights.Bold, Sans); l.HorizontalAlignment = HorizontalAlignment.Center; l.VerticalAlignment = VerticalAlignment.Bottom;
        g.Children.Add(l);
        return g;
    }

    /// <summary>Frametime en barras: cada una es el peor fotograma de su tramo; los tirones salen en rojo (el color de temperatura critica).</summary>
    private static UIElement Bars(float[] ft, double w, double h, Brush color)
    {
        const double step = 5, bar = 3;
        var c = new Canvas { Width = w, Height = h, Margin = new Thickness(0, 6, 0, 0) };
        if (ft.Length == 0) return c;
        int n = (int)((w + step - bar) / step);
        double avg = ft.Average(), top = Math.Max(avg * 2.5, 1);
        for (int i = 0; i < n; i++)
        {
            int a = i * ft.Length / n, b = Math.Max(a + 1, (i + 1) * ft.Length / n);
            double worst = ft.Skip(a).Take(b - a).Max(), y = Math.Max(2, Math.Min(worst / top, 1) * h);
            var x = new Rectangle { Width = bar, Height = y, RadiusX = 1, RadiusY = 1, Fill = worst > avg * 1.8 ? Hot : color };
            Canvas.SetLeft(x, i * step); Canvas.SetTop(x, h - y);
            c.Children.Add(x);
        }
        return c;
    }

    // ------------------------------------------------------------------
    //  Piezas
    // ------------------------------------------------------------------
    private static TextBlock Txt(string text, Brush color, double size, FontWeight? weight = null, FontFamily? font = null) =>
        new() { Text = text, Foreground = color, FontSize = size, FontWeight = weight ?? FontWeights.Bold, FontFamily = font ?? Mono };

    /// <summary>Cifra a la derecha y su unidad, pequena y arriba, en la columna de al lado.</summary>
    private static void AddVal(Grid g, int row, int cell, string value, string unit, Brush color, double size)
    {
        Add(g, Txt(value, color, size), row, cell * 2 + 1, new Thickness(14, 2.5, 0, 2.5), HorizontalAlignment.Right);
        if (unit.Length == 0) return;
        var u = Txt(unit, Unit, size * 0.6, FontWeights.SemiBold);
        Add(g, u, row, cell * 2 + 2, new Thickness(2, 3, 0, 0), HorizontalAlignment.Left);
        u.VerticalAlignment = VerticalAlignment.Top;
    }

    private static void Add(Grid g, UIElement e, int row, int col, Thickness margin, HorizontalAlignment h)
    {
        if (e is FrameworkElement fe) { fe.Margin = margin; fe.HorizontalAlignment = h; fe.VerticalAlignment = VerticalAlignment.Center; }
        Grid.SetRow(e, row); Grid.SetColumn(e, col);
        g.Children.Add(e);
    }

    /// <summary>Grafica de frametime (ms) con linea discontinua del objetivo de 144 FPS.</summary>
    private static FrameworkElement Graph(float[] ft, double w, double h, Brush line, Brush? fill)
    {
        var c = new Canvas { Width = w, Height = h, ClipToBounds = true };
        double max = Math.Max(TargetMs * 2.2, ft.Length > 0 ? Math.Min(ft.Max() * 1.1, 60) : 0);
        double Y(double ms) => h - 2 - Math.Min(ms, max) / max * (h - 4);
        c.Children.Add(new Line { X1 = 0, X2 = w, Y1 = Y(TargetMs), Y2 = Y(TargetMs), Stroke = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)), StrokeDashArray = [3, 3] });
        if (ft.Length > 1)
        {
            var pts = new PointCollection();
            for (int i = 0; i < ft.Length; i++) pts.Add(new Point(i * w / (ft.Length - 1), Y(ft[i])));
            if (fill is SolidColorBrush fb)
            {
                var poly = new PointCollection(pts) { new Point(w, h), new Point(0, h) };
                var col = fb.Color;
                c.Children.Add(new Polygon
                {
                    Points = poly,
                    Fill = new LinearGradientBrush(col, Color.FromArgb(0, col.R, col.G, col.B), 90),
                });
            }
            c.Children.Add(new Polyline { Points = pts, Stroke = line, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round });
        }
        return c;
    }

    /// <summary>Datos de ejemplo para la vista previa cuando el HUD esta apagado. Con otro <paramref name="t"/> avanzan, como en una partida.</summary>
    public static HudData Demo(int t = 0)
    {
        static double Noise(int k) { unchecked { uint h = (uint)k * 2654435761u; h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; return (h & 0xFFFF) / 65535.0; } }
        var ft = Enumerable.Range(t * 6, 200).Select(i => (float)(3.4 + Noise(i) * 0.6 + (i % 63 == 0 ? 6 : 0))).ToArray();
        int W(int mid, int amp, int seed) => t == 0 ? mid : mid + (int)Math.Round(Math.Sin(t / 5.0 + seed) * amp * 0.6 + (Noise(t * 7 + seed) - 0.5) * amp);
        int fps = W(287, 26, 1);
        return new HudData("i5-11600K", W(45, 9, 2), W(4600, 60, 3), W(62, 3, 4), "16GB DDR4", W(11562, 90, 5), 16384, "RTX 3060", Math.Min(99, W(96, 5, 6)), W(1890, 30, 7), W(74, 2, 8), W(5222, 60, 9), 12288,
                           "cs2", fps, 264, 181, 142, 1000.0 / fps, ft);
    }
}

/// <summary>Ventana superpuesta: siempre encima, transparente y que deja pasar los clics.</summary>
public sealed class HudWindow : Window
{
    public HudView View { get; } = new();
    private string _corner = "tl";
    private bool _locked = true;
    private readonly Border _frame;
    private IntPtr _hwnd;

    /// <summary>El usuario ha soltado el HUD en otra posicion (modo libre): monitor y desplazamiento en pixeles dentro de el.</summary>
    public event Action<string, double, double>? Moved;

    /// <summary>Posiciones fijas: tl, tc, tr, bl, bc, br. "free" = donde lo deje el raton.</summary>
    public static readonly string[] Corners = ["tl", "tc", "tr", "bl", "bc", "br"];
    public double FreeX { get; set; } = 40;
    public double FreeY { get; set; } = 40;
    /// <summary>Monitor del HUD (nombre de dispositivo, p. ej. \\.\DISPLAY2). Vacio = principal.</summary>
    public string Monitor { get; private set; } = "";

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

    public static System.Windows.Forms.Screen ScreenFor(string device) =>
        System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName.Equals(device, StringComparison.OrdinalIgnoreCase))
        ?? System.Windows.Forms.Screen.PrimaryScreen!;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);

    public HudWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        _frame = new Border { Padding = new Thickness(12), Child = View, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12) };   // margen para la sombra
        Content = _frame;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyLock();
        };
        Loaded += (_, _) => Place();
        // Despues de que Windows aplique el tamano nuevo (si no, se recoloca con el tamano anterior)
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(Place, System.Windows.Threading.DispatcherPriority.Background);
        // El juego cambia la resolucion (p. ej. 1352x1080 estirado): recolocar en la pantalla nueva
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        // Candado abierto: se arrastra con el raton y se guarda la posicion al soltar
        MouseLeftButtonDown += (_, e) =>
        {
            if (_locked) return;
            try { DragMove(); } catch { }
            if (_hwnd == IntPtr.Zero || !GetWindowRect(_hwnd, out var r)) return;
            // Se guarda en que monitor ha quedado y donde dentro de el (pixeles), no en coordenadas del principal
            var scr = System.Windows.Forms.Screen.FromRectangle(System.Drawing.Rectangle.FromLTRB(r.L, r.T, r.R, r.B));
            _corner = "free";
            Monitor = scr.Primary ? "" : scr.DeviceName;
            FreeX = r.L - scr.Bounds.Left; FreeY = r.T - scr.Bounds.Top;
            Moved?.Invoke(Monitor, FreeX, FreeY);
        };
    }

    public void SetCorner(string corner, double x, double y, string monitor)
    {
        if (corner == _corner && monitor == Monitor && (corner != "free" || (x == FreeX && y == FreeY))) return;
        _corner = corner; FreeX = x; FreeY = y; Monitor = monitor;
        Place();
    }

    /// <summary>Candado cerrado: deja pasar los clics al juego. Abierto: se puede mover.</summary>
    public void SetLocked(bool locked)
    {
        if (locked == _locked) return;
        _locked = locked;
        ApplyLock();
    }

    private void ApplyLock()
    {
        const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;
        if (_hwnd != IntPtr.Zero)
        {
            int ex = GetWindowLong(_hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE;
            ex = _locked ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
            SetWindowLong(_hwnd, GWL_EXSTYLE, ex);
        }
        // Sin candado se ve un marco discontinuo para saber que se puede mover
        _frame.BorderBrush = _locked ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(200, 255, 178, 36));
        _frame.Background = _locked ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Cursor = _locked ? null : System.Windows.Input.Cursors.SizeAll;
    }

    private void OnDisplayChanged(object? s, EventArgs e) => Dispatcher.BeginInvoke(() => { Place(); KeepOnTop(); });

    /// <summary>
    /// Coloca el HUD en su monitor (pixeles fisicos, valido con escalas distintas por pantalla). Al cambiar de tamano
    /// se conserva la esquina o la posicion libre: no se resetea ni cambia de monitor.
    /// </summary>
    private void Place()
    {
        if (_hwnd == IntPtr.Zero || !GetWindowRect(_hwnd, out var r)) return;
        int w = r.R - r.L, h = r.B - r.T;
        var b = ScreenFor(Monitor).Bounds;
        int x, y;
        if (_corner == "free")
        {
            x = b.Left + (int)Math.Clamp(FreeX, 0, Math.Max(0, b.Width - w));
            y = b.Top + (int)Math.Clamp(FreeY, 0, Math.Max(0, b.Height - h));
        }
        else
        {
            x = b.Left + (_corner[1] switch { 'r' => b.Width - w, 'c' => (b.Width - w) / 2, _ => 0 });
            y = b.Top + (_corner[0] == 'b' ? b.Height - h : 0);
        }
        if (x != r.L || y != r.T) SetWindowPos(_hwnd, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0010);   // NOSIZE | NOACTIVATE
    }

    /// <summary>Los juegos a veces se ponen encima: se reafirma cada poco.</summary>
    public void KeepOnTop()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero) SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // TOPMOST, NOSIZE|NOMOVE|NOACTIVATE
    }
}
