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
    private static readonly FontFamily Figures = new(new Uri("pack://application:,,,/"), "./Assets/fonts/#Bebas Neue, Segoe UI Variable, Segoe UI");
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

    private static readonly DropShadowEffect BoxShadow = new() { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.4, Color = Colors.Black };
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

    // ------------------------------------------------------------------
    //  A1 · Clasico: tabla tipo RivaTuner con la grafica a todo lo ancho
    // ------------------------------------------------------------------
    /// <summary>Clasico: FPS y grafica con el color de la app; CPU, GPU y RAM con sus colores.</summary>
    private UIElement RenderA1(HudData d, Settings s, Brush accent)
    {
        Panel(s.HudOpacity);
        var root = new StackPanel { MinWidth = 330 };
        if (s.HudFps)
        {
            // Cabecera: los FPS mandan y los minimos van en linea a la derecha
            var top = new DockPanel { Margin = new Thickness(14, 8, 14, 8) };
            var lows = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var (k, v) in Lows(d)) lows.Children.Add(Stat(k, N(v), 16, 14));
            DockPanel.SetDock(lows, Dock.Right);
            top.Children.Add(lows);
            top.Children.Add(Big(N(d.Fps), "FPS", 34, accent));
            root.Children.Add(top);
        }
        if (s.HudCpu || s.HudRam || s.HudGpu)
        {
            if (s.HudFps) root.Children.Add(Rule());
            root.Children.Add(Table(d, s, new Thickness(14, 7, 14, 8), 14));
        }
        if (s.HudGraph) root.Children.Add(Foot(d, 330, 34, accent));
        return Or(root);
    }

    // ------------------------------------------------------------------
    //  C1 · Panel RNX: cifra grande y medidores de bloques
    // ------------------------------------------------------------------
    private UIElement RenderC1(HudData d, Settings s, Brush accent)
    {
        Panel(s.HudOpacity + 0.16);
        const double w = 252;
        var root = new StackPanel { Width = w };
        if (s.HudFps)
        {
            var top = new DockPanel { Margin = new Thickness(14, 10, 14, 8) };
            var lows = new Grid { VerticalAlignment = VerticalAlignment.Center };
            lows.ColumnDefinitions.Add(new ColumnDefinition()); lows.ColumnDefinitions.Add(new ColumnDefinition());
            int r = 0;
            foreach (var (k, v) in Lows(d))
            {
                lows.RowDefinitions.Add(new RowDefinition());
                Add(lows, Txt(k, Grey, 10.5, FontWeights.SemiBold, Sans), r, 0, new Thickness(0, 0, 10, 0), HorizontalAlignment.Left);
                Add(lows, Txt(N(v), White, 12, FontWeights.Bold, Sans), r++, 1, new Thickness(0), HorizontalAlignment.Right);
            }
            DockPanel.SetDock(lows, Dock.Right);
            top.Children.Add(lows);
            top.Children.Add(Big(N(d.Fps), "FPS", 56, accent));
            root.Children.Add(top);
        }
        if (s.HudGraph) root.Children.Add(Foot(d, w, 34, accent));
        var list = new StackPanel { Margin = new Thickness(14, 4, 14, 13) };
        void Comp(string tag, Brush color, string main, string sub, float? temp, double pct)
        {
            var line = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
            var l = Txt(tag, color, 12, FontWeights.Bold, Sans); l.Width = 46; l.VerticalAlignment = VerticalAlignment.Bottom;
            line.Children.Add(l);
            if (temp is not null)
            {
                var t = Txt($"{temp:0}°", Temp(temp), 13, FontWeights.Bold, Sans); t.VerticalAlignment = VerticalAlignment.Bottom;
                DockPanel.SetDock(t, Dock.Right); line.Children.Add(t);
            }
            var x = new TextBlock { FontFamily = Sans, VerticalAlignment = VerticalAlignment.Bottom };
            x.Inlines.Add(new Run(main) { Foreground = White, FontWeight = FontWeights.Bold, FontSize = 13 });
            x.Inlines.Add(new Run("  " + sub) { Foreground = Grey, FontWeight = FontWeights.SemiBold, FontSize = 11 });
            line.Children.Add(x);
            list.Children.Add(line);
            list.Children.Add(Blocks(pct, w - 28, color));
        }
        if (s.HudCpu) Comp("CPU", Blue, N(d.CpuLoad) + "%", d.CpuClock is null ? "" : $"{d.CpuClock:0} MHz", d.CpuTemp, (d.CpuLoad ?? 0) / 100.0);
        if (s.HudGpu) Comp("GPU", Green, N(d.GpuLoad) + "%", d.GpuClock is null ? "" : $"{d.GpuClock:0} MHz", d.GpuTemp, (d.GpuLoad ?? 0) / 100.0);
        if (s.HudGpu && d.VramUsedMb is not null)
            Comp("VRAM", Green, N(d.VramUsedMb / 1024, "0.0"), d.VramTotalMb is > 0 ? $"/ {d.VramTotalMb / 1024:0} GB" : "GB", null, d.VramTotalMb is > 0 ? d.VramUsedMb.Value / d.VramTotalMb.Value : 0);
        if (s.HudRam)
            Comp("RAM", Blue, N(d.RamUsedMb / 1024, "0.0"), d.RamTotalMb > 0 ? $"/ {d.RamTotalMb / 1024:0} GB" : "GB", null, d.RamTotalMb > 0 ? (d.RamUsedMb ?? 0) / d.RamTotalMb : 0);
        if (list.Children.Count > 0) root.Children.Add(list);
        return Or(root);
    }

    // ------------------------------------------------------------------
    //  M · Mixto: bloque de FPS en el color de la app y tabla al lado
    // ------------------------------------------------------------------
    private UIElement RenderM(HudData d, Settings s, Brush accent)
    {
        Panel(s.HudOpacity);
        var ink = On(accent);
        var root = new StackPanel { Orientation = Orientation.Horizontal };
        if (s.HudFps || s.HudGraph)
        {
            var left = new StackPanel { Width = 176, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 8) };
            if (s.HudFps)
            {
                var top = new DockPanel { Margin = new Thickness(14, 0, 14, 0) };
                if (d.FrameMs > 0)
                {
                    var ms = Txt(N(d.FrameMs, "0.0") + " ms", ink, 12, FontWeights.Bold, Sans);
                    ms.VerticalAlignment = VerticalAlignment.Bottom; ms.Margin = new Thickness(0, 0, 0, 6);
                    DockPanel.SetDock(ms, Dock.Right); top.Children.Add(ms);
                }
                top.Children.Add(Big(N(d.Fps), "FPS", 50, ink, ink));
                left.Children.Add(top);
            }
            if (s.HudGraph) { var gr = Graph(d.FrameTimes, 176, 24, ink, null, ink); left.Children.Add(gr); }
            if (s.HudFps)
            {
                var lows = new DockPanel { Margin = new Thickness(14, 4, 14, 0), LastChildFill = false };
                foreach (var (k, v) in Lows(d).Skip(1))
                {
                    var t = new TextBlock { FontFamily = Sans, FontSize = 11.5, Foreground = ink };
                    t.Inlines.Add(new Run(k + " ")); t.Inlines.Add(new Run(N(v)) { FontWeight = FontWeights.Bold });
                    DockPanel.SetDock(t, k == "1%" ? Dock.Left : Dock.Right);
                    lows.Children.Add(t);
                }
                left.Children.Add(lows);
            }
            root.Children.Add(new Border { Background = accent, Child = left });
        }
        if (s.HudCpu || s.HudGpu || s.HudRam)
        {
            var g = Table(d, s, new Thickness(16, 9, 14, 9), 13.5, vram: true);
            g.VerticalAlignment = VerticalAlignment.Center;
            root.Children.Add(g);
        }
        return Or(root);
    }

    // ------------------------------------------------------------------
    //  D · Linea: una tira fina, con los FPS en su propio bloque
    // ------------------------------------------------------------------
    private UIElement RenderD(HudData d, Settings s, Brush accent)
    {
        Panel(s.HudOpacity);
        var root = new StackPanel { Orientation = Orientation.Horizontal, Height = 28 };
        void Cell(string label, Brush color, params (string V, string U, Brush C)[] vals)
        {
            if (root.Children.Count > (s.HudFps ? 1 : 0)) root.Children.Add(new Border { Width = 1, Margin = new Thickness(0, 7, 0, 7), Background = B("#38FFFFFF") });
            var t = new TextBlock { FontFamily = Sans, FontSize = 13.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 11, 0) };
            if (label.Length > 0) t.Inlines.Add(new Run(label + " ") { Foreground = color, FontSize = 12 });
            for (int i = 0; i < vals.Length; i++)
            {
                if (i > 0) t.Inlines.Add(new Run("  "));
                t.Inlines.Add(new Run(vals[i].V) { Foreground = vals[i].C });
                if (vals[i].U.Length > 0) t.Inlines.Add(new Run(vals[i].U) { Foreground = Unit, FontSize = 10.5, FontWeight = FontWeights.SemiBold });
            }
            root.Children.Add(t);
        }
        if (s.HudFps)
        {
            var f = Big(N(d.Fps), "FPS", 22, On(accent), On(accent));
            f.Margin = new Thickness(11, 1, 11, 0); f.VerticalAlignment = VerticalAlignment.Center;
            root.Children.Add(new Border { Background = accent, Child = f });
            Cell("1%", Grey, (N(d.Low1), "", White));
        }
        if (s.HudCpu) Cell("CPU", Blue, (N(d.CpuLoad), "%", Gold), (N(d.CpuTemp) + "°", "", Temp(d.CpuTemp)));
        if (s.HudGpu)
        {
            (string, string, Brush)[] v = [(N(d.GpuLoad), "%", Gold), (N(d.GpuTemp) + "°", "", Temp(d.GpuTemp))];
            Cell("GPU", Green, d.VramUsedMb is null ? v : [.. v, (N(d.VramUsedMb / 1024, "0.0"), " GB", Gold)]);
        }
        if (s.HudRam) Cell("RAM", Blue, (N(d.RamUsedMb / 1024, "0.0"), " GB", Gold));
        if (s.HudGraph || s.HudFps) Cell("", Grey, (N(d.FrameMs, "0.0"), " ms", White));
        return Or(root);
    }

    // ------------------------------------------------------------------
    //  F · Esports: sin caja, cifras altas con contorno sobre el juego
    // ------------------------------------------------------------------
    private UIElement RenderF(HudData d, Settings s, Brush accent)
    {
        Background = Brushes.Transparent; BorderThickness = new Thickness(0);
        CornerRadius = new CornerRadius(0); Padding = new Thickness(4);
        var side = s.HudCorner.Length == 2 ? s.HudCorner[1] : 'l';
        var align = side switch { 'r' => HorizontalAlignment.Right, 'c' => HorizontalAlignment.Center, _ => HorizontalAlignment.Left };
        var root = new StackPanel { Effect = TextEdge };
        void Put(FrameworkElement e, double top) { e.HorizontalAlignment = align; e.Margin = new Thickness(0, root.Children.Count == 0 ? 0 : top, 0, 0); root.Children.Add(e); }
        if (s.HudFps)
        {
            Put(Big(N(d.Fps), "FPS", 72, White, accent), 0);
            var lows = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (k, v) in Lows(d).Skip(1)) lows.Children.Add(Stat(k, N(v), 17, lows.Children.Count == 0 ? 0 : 14, White));
            if (d.FrameMs > 0) lows.Children.Add(Stat("ms", N(d.FrameMs, "0.0"), 17, 14, White));
            Put(lows, 1);
        }
        if (s.HudGraph) Put((FrameworkElement)Bars(d.FrameTimes, 208, 18, accent), 7);
        if (s.HudCpu || s.HudGpu || s.HudRam)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            void Item(string label, Brush c, string value, Brush vc) => line.Children.Add(Stat(label, value, 18, line.Children.Count == 0 ? 0 : 16, c, vc));
            if (s.HudCpu) Item("CPU", Blue, d.CpuTemp is null ? N(d.CpuLoad) + "%" : N(d.CpuTemp) + "°", d.CpuTemp is null ? White : Temp(d.CpuTemp));
            if (s.HudGpu) Item("GPU", Green, d.GpuTemp is null ? N(d.GpuLoad) + "%" : N(d.GpuTemp) + "°", d.GpuTemp is null ? White : Temp(d.GpuTemp));
            if (s.HudRam) Item("RAM", Blue, N(d.RamUsedMb / 1024, "0.0") + " GB", White);
            Put(line, 7);
        }
        return Or(root);
    }

    // ------------------------------------------------------------------
    //  G · Esferas: FPS grande, barras de frametime y un medidor por componente
    // ------------------------------------------------------------------
    private UIElement RenderG(HudData d, Settings s, Brush accent)
    {
        Panel(s.HudOpacity + 0.1);
        var dials = new List<UIElement>();
        if (s.HudCpu) dials.Add(Dial("CPU", d.CpuLoad, Blue, d.CpuTemp is null ? N(d.CpuLoad) : N(d.CpuTemp) + "°", d.CpuTemp is null ? White : Temp(d.CpuTemp), d.CpuTemp is null ? "%" : N(d.CpuLoad) + "%"));
        if (s.HudGpu)
        {
            dials.Add(Dial("GPU", d.GpuLoad, Green, d.GpuTemp is null ? N(d.GpuLoad) : N(d.GpuTemp) + "°", d.GpuTemp is null ? White : Temp(d.GpuTemp), d.GpuTemp is null ? "%" : N(d.GpuLoad) + "%"));
            if (d.VramUsedMb is { } vr) dials.Add(Dial("VRAM", d.VramTotalMb is > 0 ? vr / d.VramTotalMb * 100 : 0, Green, N((float?)(vr / 1024), "0.0"), White, "GB"));
        }
        if (s.HudRam) dials.Add(Dial("RAM", d.RamTotalMb > 0 ? d.RamUsedMb / d.RamTotalMb * 100 : 0, Blue, N(d.RamUsedMb / 1024, "0.0"), White, "GB"));
        double width = Math.Max(242, dials.Count * 68 - 10);

        var root = new StackPanel { Width = s.HudFps || s.HudGraph ? width : double.NaN, Margin = new Thickness(15, 10, 15, 13) };
        if (s.HudFps)
        {
            var top = new DockPanel();
            if (d.FrameMs > 0)
            {
                var ms = Big(N(d.FrameMs, "0.0"), "ms", 24, White);
                ms.VerticalAlignment = VerticalAlignment.Bottom; ms.Margin = new Thickness(0, 0, 0, 1);
                DockPanel.SetDock(ms, Dock.Right); top.Children.Add(ms);
            }
            top.Children.Add(Big(N(d.Fps), "FPS", 54, accent));
            root.Children.Add(top);
        }
        if (s.HudGraph) root.Children.Add(Bars(d.FrameTimes, width, 26, accent));
        if (s.HudFps)
        {
            var lows = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            int c = 0;
            foreach (var (k, v) in Lows(d))
            {
                lows.ColumnDefinitions.Add(new ColumnDefinition());
                Add(lows, Stat(k, N(v), 13, 0), 0, c, new Thickness(0), c == 0 ? HorizontalAlignment.Left : c == 1 ? HorizontalAlignment.Center : HorizontalAlignment.Right);
                c++;
            }
            root.Children.Add(lows);
        }
        if (dials.Count > 0)
        {
            var g = new Grid { Margin = new Thickness(0, root.Children.Count > 0 ? 13 : 2, 0, 0) };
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
        return Or(root);
    }

    /// <summary>Medidor de 25 marcas, abierto por abajo: las encendidas son la carga (0-100) y dentro va el dato principal.</summary>
    private static UIElement Dial(string label, float? pct, Brush color, string main, Brush mainC, string sub)
    {
        const double size = 58, r1 = 22.5, r2 = 28.5;
        const int marks = 25;
        int on = (int)Math.Round(Math.Clamp((pct ?? 0) / 100.0, 0, 1) * marks);
        StreamGeometry Marks(int from, int to)
        {
            var geo = new StreamGeometry();
            using (var c = geo.Open())
                for (int i = from; i < to; i++)
                {
                    double a = (135 + 270.0 * i / (marks - 1)) * Math.PI / 180, x = Math.Cos(a), y = Math.Sin(a);
                    c.BeginFigure(new Point(size / 2 + r1 * x, size / 2 + r1 * y), false, false);
                    c.LineTo(new Point(size / 2 + r2 * x, size / 2 + r2 * y), true, false);
                }
            geo.Freeze();
            return geo;
        }
        var g = new Grid { Width = size, Height = size + 6 };
        var canvas = new Canvas { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        canvas.Children.Add(new Path { Data = Marks(on, marks), Stroke = B("#38FFFFFF"), StrokeThickness = 2.4 });
        canvas.Children.Add(new Path { Data = Marks(0, on), Stroke = color, StrokeThickness = 2.4 });
        g.Children.Add(canvas);
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 0, 0) };
        var m = Txt(main, mainC, 21, FontWeights.Normal, Figures); m.HorizontalAlignment = HorizontalAlignment.Center; m.LineHeight = 19; m.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; mid.Children.Add(m);
        var u = Txt(sub, Unit, 10, FontWeights.SemiBold, Sans); u.HorizontalAlignment = HorizontalAlignment.Center; mid.Children.Add(u);
        g.Children.Add(mid);
        var l = Txt(label, color, 11.5, FontWeights.Bold, Sans); l.HorizontalAlignment = HorizontalAlignment.Center; l.VerticalAlignment = VerticalAlignment.Bottom;
        g.Children.Add(l);
        return g;
    }

    /// <summary>Frametime en barras: cada una es el peor fotograma de su tramo; los tirones salen en rojo (el color de temperatura critica).</summary>
    private static UIElement Bars(float[] ft, double w, double h, Brush color)
    {
        const double step = 5, bar = 3;
        var c = new Canvas { Width = w, Height = h, Margin = new Thickness(0, 5, 0, 0) };
        if (ft.Length == 0) return c;
        int n = (int)((w + step - bar) / step);
        double avg = ft.Average(), top = Math.Max(avg * 2.5, 1);
        for (int i = 0; i < n; i++)
        {
            int a = i * ft.Length / n, b = Math.Max(a + 1, (i + 1) * ft.Length / n);
            double worst = ft.Skip(a).Take(b - a).Max(), y = Math.Max(2, Math.Min(worst / top, 1) * h);
            var x = new Rectangle { Width = bar, Height = y, Fill = worst > avg * 1.8 ? Hot : color };
            Canvas.SetLeft(x, i * step); Canvas.SetTop(x, h - y);
            c.Children.Add(x);
        }
        return c;
    }

    // ------------------------------------------------------------------
    //  Piezas
    // ------------------------------------------------------------------
    /// <summary>Fondo comun: neutro, de esquinas rectas y sin borde.</summary>
    private void Panel(double alpha)
    {
        Background = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(alpha, 0, 1) * 255), 10, 10, 9));
        BorderThickness = new Thickness(0);
        CornerRadius = new CornerRadius(0);
        Padding = new Thickness(0);
    }

    /// <summary>Sin ninguna fila elegida se ve al menos el nombre.</summary>
    private static UIElement Or(Panel root)
    {
        if (root.Children.Count > 0) return root;
        var t = Txt("RNX HUD", Grey, 13, null, Sans); t.Margin = new Thickness(12, 6, 12, 6);
        return t;
    }

    private static (string K, double V)[] Lows(HudData d) => [("AVG", d.AvgFps), ("1%", d.Low1), ("0.1%", d.Low01)];

    /// <summary>Texto que se lee encima de un color: casi negro o blanco.</summary>
    private static SolidColorBrush On(Brush bg)
    {
        static double L(byte v) { double c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        var c = ((SolidColorBrush)bg).Color;
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B) > 0.18 ? B("#15110A") : B("#FFFFFF");
    }

    /// <summary>Cifra alta (la misma letra que las cifras de la aplicacion) con su unidad.</summary>
    private static TextBlock Big(string value, string unit, double size, Brush color, Brush? unitColor = null)
    {
        var t = new TextBlock { FontFamily = Figures, LineHeight = Math.Round(size * 0.9), LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        t.Inlines.Add(new Run(value) { FontSize = size, Foreground = color });
        t.Inlines.Add(new Run(" " + unit) { FontSize = Math.Max(13, size * 0.38), Foreground = unitColor ?? Unit });
        return t;
    }

    private static TextBlock Stat(string label, string value, double size, double left, Brush? labelColor = null, Brush? valueColor = null)
    {
        var t = new TextBlock { FontFamily = Sans, FontSize = size, FontWeight = FontWeights.Bold, Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        t.Inlines.Add(new Run(label + " ") { Foreground = labelColor ?? Grey, FontSize = Math.Max(10.5, size * 0.8), FontWeight = size > 16 ? FontWeights.Bold : FontWeights.SemiBold });
        t.Inlines.Add(new Run(value) { Foreground = valueColor ?? White });
        return t;
    }

    private static Border Rule() => new() { Height = 1, Background = B("#24FFFFFF") };

    /// <summary>CPU, GPU y memoria en filas, con las cifras alineadas en columnas.</summary>
    private static Grid Table(HudData d, Settings s, Thickness margin, double size, bool vram = false)
    {
        var g = new Grid { Margin = margin };
        g.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 96 });
        for (int i = 0; i < 6; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int row = 0;
        void Row(string label, Brush color, params (string V, string U, Brush C)[] cells)
        {
            g.RowDefinitions.Add(new RowDefinition());
            Add(g, Txt(label, color, size - 0.5, FontWeights.Bold, Sans), row, 0, new Thickness(0, 2, 6, 2), HorizontalAlignment.Left);
            for (int i = 0; i < cells.Length; i++)
            {
                Add(g, Txt(cells[i].V, cells[i].C, size + 0.5, FontWeights.Bold, Sans), row, i * 2 + 1, new Thickness(14, 2, 0, 2), HorizontalAlignment.Right);
                var u = Txt(cells[i].U, Unit, 10.5, FontWeights.SemiBold, Sans);
                Add(g, u, row, i * 2 + 2, new Thickness(3, 2, 0, 3), HorizontalAlignment.Left);
                u.VerticalAlignment = VerticalAlignment.Bottom;
            }
            row++;
        }
        if (s.HudCpu) Row(d.CpuName, Blue, (N(d.CpuLoad), "%", Gold), (N(d.CpuClock), "MHz", Gold), (N(d.CpuTemp), "°C", Temp(d.CpuTemp)));
        if (s.HudGpu) Row(d.GpuName, Green, (N(d.GpuLoad), "%", Gold), (N(d.GpuClock), "MHz", Gold), (N(d.GpuTemp), "°C", Temp(d.GpuTemp)));
        if (s.HudGpu && vram && d.VramUsedMb is not null) Row("VRAM", Green, (N(d.VramUsedMb / 1024, "0.0"), "GB", Gold));
        if (s.HudRam) Row(d.RamName, Blue, vram ? (N(d.RamUsedMb / 1024, "0.0"), "GB", Gold) : (N(d.RamUsedMb), "MB", Gold));
        return g;
    }

    /// <summary>Medidor recto de 24 bloques.</summary>
    private static UIElement Blocks(double pct, double w, Brush color)
    {
        const int n = 24;
        const double gap = 2, h = 6;
        double bw = (w - gap * (n - 1)) / n;
        int on = (int)Math.Round(Math.Clamp(pct, 0, 1) * n);
        var c = new Canvas { Width = w, Height = h };
        for (int i = 0; i < n; i++)
        {
            var x = new Rectangle { Width = bw, Height = h, Fill = i < on ? color : B("#26FFFFFF") };
            Canvas.SetLeft(x, i * (bw + gap));
            c.Children.Add(x);
        }
        return c;
    }

    /// <summary>Grafica de borde a borde con el frametime escrito encima.</summary>
    private static UIElement Foot(HudData d, double w, double h, Brush accent)
    {
        var ac = ((SolidColorBrush)accent).Color;
        var g = new Grid { Width = w, HorizontalAlignment = HorizontalAlignment.Stretch, Background = B("#14FFFFFF") };
        g.Children.Add(new Viewbox { Stretch = Stretch.Fill, Height = h + 18, Child = new Border { Padding = new Thickness(0, 18, 0, 0), Child = Graph(d.FrameTimes, w, h, accent, new SolidColorBrush(Color.FromArgb(130, ac.R, ac.G, ac.B))) } });
        var l = Txt("frametime", Grey, 10.5, FontWeights.SemiBold, Sans); l.Margin = new Thickness(14, 4, 0, 0);
        var r = Txt(d.FrameMs > 0 ? N(d.FrameMs, "0.0") + " ms" : "—", White, 11.5, FontWeights.Bold, Sans); r.Margin = new Thickness(0, 3, 14, 0); r.HorizontalAlignment = HorizontalAlignment.Right;
        g.Children.Add(l); g.Children.Add(r);
        return g;
    }

    private static TextBlock Txt(string text, Brush color, double size, FontWeight? weight = null, FontFamily? font = null) =>
        new() { Text = text, Foreground = color, FontSize = size, FontWeight = weight ?? FontWeights.Bold, FontFamily = font ?? Sans };

    private static void Add(Grid g, UIElement e, int row, int col, Thickness margin, HorizontalAlignment h)
    {
        if (e is FrameworkElement fe) { fe.Margin = margin; fe.HorizontalAlignment = h; fe.VerticalAlignment = VerticalAlignment.Center; }
        Grid.SetRow(e, row); Grid.SetColumn(e, col);
        g.Children.Add(e);
    }

    /// <summary>Grafica de frametime (ms) con linea discontinua del objetivo de 144 FPS.</summary>
    private static FrameworkElement Graph(float[] ft, double w, double h, Brush line, Brush? fill, Brush? target = null)
    {
        var c = new Canvas { Width = w, Height = h, ClipToBounds = true };
        double max = Math.Max(TargetMs * 2.2, ft.Length > 0 ? Math.Min(ft.Max() * 1.1, 60) : 0);
        double Y(double ms) => h - 2 - Math.Min(ms, max) / max * (h - 4);
        c.Children.Add(new Line { X1 = 0, X2 = w, Y1 = Y(TargetMs), Y2 = Y(TargetMs), Stroke = target ?? White, Opacity = target is null ? 0.25 : 0.4, StrokeDashArray = [3, 3] });
        if (ft.Length > 1)
        {
            var pts = new PointCollection();
            for (int i = 0; i < ft.Length; i++) pts.Add(new Point(i * w / (ft.Length - 1), Y(ft[i])));
            if (fill is SolidColorBrush fb)
            {
                var poly = new PointCollection(pts) { new Point(w, h), new Point(0, h) };
                var col = fb.Color;
                c.Children.Add(new Polygon { Points = poly, Fill = new LinearGradientBrush(col, Color.FromArgb(0, col.R, col.G, col.B), 90) });
            }
            c.Children.Add(new Polyline { Points = pts, Stroke = line, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Miter });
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
