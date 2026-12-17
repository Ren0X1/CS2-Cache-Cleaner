using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace RnxCleaner.Core;

/// <summary>
/// Paleta (ambar, cobalto...) x modo (claro/oscuro). "system" sigue el modo de
/// aplicaciones de Windows en directo. Los colores se ponen como pinceles en
/// Application.Resources y la interfaz los usa con DynamicResource.
/// </summary>
public static class ThemeManager
{
    public static readonly string[] Palettes = ["ambar", "cobalto", "naranja", "frambuesa", "oceano", "lavanda", "grafito"];
    public static readonly string[] Modes = ["system", "light", "dark"];

    // acento claro, acento oscuro, texto sobre acento (claro/oscuro), tinte (claro), tinte texto (claro), tinte (oscuro), tinte texto (oscuro)
    private static readonly Dictionary<string, string[]> Pal = new()
    {
        ["ambar"]     = ["#B86E00", "#FFB224", "#FFFFFF", "#2A1A00", "#FBEFD6", "#5E3700", "#3A2C10", "#FFE2A8"],
        ["cobalto"]   = ["#2453E0", "#6D8FFF", "#FFFFFF", "#0B1636", "#E3EAFE", "#16307F", "#1C2A52", "#C5D3FF"],
        ["naranja"]   = ["#E2560B", "#FF8A47", "#FFFFFF", "#2A1003", "#FDE7DA", "#7A2A03", "#3B2014", "#FFD2B8"],
        ["frambuesa"] = ["#C30052", "#FF5C9A", "#FFFFFF", "#33000F", "#FBE0EA", "#6E0030", "#3D1424", "#FFC4DA"],
        ["oceano"]    = ["#0A6F94", "#4CC0E8", "#FFFFFF", "#022130", "#DBF0F8", "#06384C", "#123444", "#BFE9F8"],
        ["lavanda"]   = ["#7A3FD1", "#B174F7", "#FFFFFF", "#1E0B3A", "#EFE6FD", "#4B1C8F", "#2D2140", "#E3CCFF"],
        ["grafito"]   = ["#14171C", "#E8EBF0", "#FFFFFF", "#14171C", "#E9EBEE", "#14171C", "#2B3039", "#E8EBF0"],
    };

    private static readonly Dictionary<string, string> Light = new()
    {
        ["Frame"] = "#F0F0ED", ["Sheet"] = "#FFFFFF", ["Edge"] = "#DEDED9", ["Line"] = "#DEDED9", ["Line2"] = "#E8E8E4",
        ["Ink"] = "#191917", ["Muted"] = "#5F5E57", ["Faint"] = "#74736B", ["Nav"] = "#5F5E57", ["Active"] = "#E6E6E1",
        ["Scope"] = "#FFFFFF", ["Seg"] = "#E8E8E4", ["SegOn"] = "#FFFFFF", ["SegRing"] = "#D3D3CD", ["Track"] = "#D9D9D3",
        ["Bar"] = "#C6C6BF", ["PillG"] = "#E8E8E4", ["PillGInk"] = "#4F4E48", ["Warn"] = "#B4410C", ["Error"] = "#B92F20",
        ["Cell"] = "#D6D6D0", ["Menu"] = "#FFFFFF", ["Good"] = "#1D7A40", ["Shade"] = "#8C0E0E0C",
    };
    private static readonly Dictionary<string, string> Dark = new()
    {
        ["Frame"] = "#121211", ["Sheet"] = "#1A1A18", ["Edge"] = "#34342F", ["Line"] = "#34342F", ["Line2"] = "#2B2B28",
        ["Ink"] = "#F3F2EE", ["Muted"] = "#ABA99F", ["Faint"] = "#8D8B82", ["Nav"] = "#ABA99F", ["Active"] = "#262624",
        ["Scope"] = "#1A1A18", ["Seg"] = "#262624", ["SegOn"] = "#3A3A35", ["SegRing"] = "#3A3A35", ["Track"] = "#34342F",
        ["Bar"] = "#44443E", ["PillG"] = "#262624", ["PillGInk"] = "#C2C0B7", ["Warn"] = "#FB923C", ["Error"] = "#FF7466",
        ["Cell"] = "#3A3A35", ["Menu"] = "#20201E", ["Good"] = "#62C584", ["Shade"] = "#B3000000",
    };

    public static string Palette { get; private set; } = "ambar";
    public static string Mode { get; private set; } = "system";
    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    private static bool _hooked;

    public static void Apply(string palette, string mode)
    {
        Palette = Pal.ContainsKey(palette) || TryCustom(palette, out _) ? palette : "ambar";
        Mode = Modes.Contains(mode) ? mode : "system";
        IsDark = Mode == "dark" || (Mode == "system" && SystemIsDark());

        var res = Application.Current.Resources;
        foreach (var (k, v) in IsDark ? Dark : Light) res[k] = Brush(v);
        var p = TryCustom(Palette, out var cc) ? Derive(cc) : Pal[Palette];
        res["Accent"] = Brush(IsDark ? p[1] : p[0]);
        // Tono de los cuadros de los botones: sale del acento, tambien con un color personalizado
        var acc = (Color)ColorConverter.ConvertFromString(IsDark ? p[1] : p[0]);
        var onAcc = (Color)ColorConverter.ConvertFromString(IsDark ? p[3] : p[2]);
        // Se aleja del color del texto para que el boton se siga leyendo igual o mejor
        res["Accent2"] = Brush(Hex(Mix(acc, Lum(onAcc) > 0.5 ? Colors.Black : White, Lum(onAcc) > 0.5 ? 0.18 : 0.32)));
        res["OnAccent"] = Brush(IsDark ? p[3] : p[2]);
        res["Tint"] = Brush(IsDark ? p[6] : p[4]);
        res["TintInk"] = Brush(IsDark ? p[7] : p[5]);

        if (!_hooked)
        {
            _hooked = true;
            // Windows cambia de claro a oscuro: si estamos en "Sistema", seguirlo al momento
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (Mode == "system" && e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                    Application.Current?.Dispatcher.BeginInvoke(() => Apply(Palette, Mode));
            };
        }
        Changed?.Invoke();
    }

    /// <summary>Color de muestra de una paleta (para los circulos de seleccion).</summary>
    public static Color Swatch(string palette, bool dark) =>
        (Color)ColorConverter.ConvertFromString((TryCustom(palette, out var c) ? Derive(c) : Pal[palette])[dark ? 1 : 0]);

    /// <summary>
    /// Colores para llevar la paleta a Windows: el de enfasis (tono medio de la paleta, o el elegido si es personalizado)
    /// y uno vivo para enlaces y el borde del recuadro de seleccion.
    /// </summary>
    public static (Color Accent, Color Vivid) SystemColors(string palette)
    {
        if (TryCustom(palette, out var c)) return (c, c);
        var p = Pal.TryGetValue(palette, out var v) ? v : Pal["ambar"];
        Color light = (Color)ColorConverter.ConvertFromString(p[0]), dark = (Color)ColorConverter.ConvertFromString(p[1]);
        var mid = Mix(light, dark, 0.5);
        return (mid, palette == "grafito" ? mid : dark);
    }

    // ------------------------------------------------------------------
    //  Color personalizado: la "paleta" es el codigo del color (#RRGGBB)
    // ------------------------------------------------------------------
    public static bool IsCustom => TryCustom(Palette, out _);

    public static bool TryCustom(string palette, out Color c)
    {
        c = default;
        if (palette.Length != 7 || palette[0] != '#') return false;
        try { c = (Color)ColorConverter.ConvertFromString(palette); return true; } catch { return false; }
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static readonly Color SheetDark = Color.FromRgb(0x1A, 0x1A, 0x18), White = Colors.White, InkLight = Color.FromRgb(0x19, 0x19, 0x17);

    /// <summary>
    /// Genera la paleta completa a partir de un color, con el mismo formato que las fijas.
    /// El acento se aclara u oscurece lo justo para tener buen contraste en cada modo.
    /// </summary>
    public static string[] Derive(Color c)
    {
        // Modo oscuro: el acento tiene que destacar sobre el fondo oscuro
        var dark = c;
        for (int i = 0; i < 20 && Contrast(dark, SheetDark) < 4.5; i++) dark = Mix(dark, White, 0.12);
        // Modo claro: el acento tiene que leerse sobre blanco
        var light = c;
        for (int i = 0; i < 20 && Contrast(light, White) < 4.5; i++) light = Mix(light, Colors.Black, 0.12);
        var onLight = Contrast(White, light) >= 3 ? White : InkLight;
        var onDark = Contrast(Mix(dark, Colors.Black, 0.85), dark) >= 4.5 ? Mix(dark, Colors.Black, 0.85) : (Contrast(White, dark) > Contrast(InkLight, dark) ? White : InkLight);
        return
        [
            Hex(light), Hex(dark), Hex(onLight), Hex(onDark),
            Hex(Mix(c, White, 0.88)), Hex(Mix(light, Colors.Black, 0.45)),
            Hex(Mix(dark, SheetDark, 0.8)), Hex(Mix(dark, White, 0.6)),
        ];
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    private static double Lum(Color c)
    {
        static double Ch(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }

    public static double Contrast(Color a, Color b)
    {
        double la = Lum(a), lb = Lum(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    public static bool SystemIsDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    private static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public static Brush Res(string key) => (Brush)Application.Current.Resources[key];
}
