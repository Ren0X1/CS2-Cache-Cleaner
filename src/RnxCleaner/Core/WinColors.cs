using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media;
using Microsoft.Win32;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner.Core;

/// <summary>
/// Lleva el color de la app a Windows: seleccion de archivos y de texto, recuadro de seleccion del raton, menus,
/// enlaces y el color de enfasis (Inicio, ajustes, casillas, foco...). Se aplica al momento, sin reiniciar el
/// Explorador. La primera vez se guardan los colores que habia para poder restaurarlos tal cual.
/// </summary>
public static class WinColors
{
    private const string ColorsKey = @"Control Panel\Colors";
    private const string AccentKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    private const string DwmKey = @"Software\Microsoft\Windows\DWM";
    private const string DesktopKey = @"Control Panel\Desktop";

    // Colores clasicos que Windows usa para seleccionar (indices de GetSysColor)
    private static readonly (string Name, int Index)[] Classic = [("Hilight", 13), ("HotTrackingColor", 26), ("MenuHilight", 29)];

    /// <summary>Copia de lo que habia antes (null = el valor no existia).</summary>
    private sealed class Backup
    {
        public string Applied { get; set; } = "";
        public Dictionary<string, string?> Colors { get; set; } = [];
        public string? AccentPalette { get; set; }
        public int? AccentColorMenu { get; set; }
        public int? StartColorMenu { get; set; }
        public int? DwmAccentColor { get; set; }
        public int? DwmColorizationColor { get; set; }
        public int? DwmColorizationAfterglow { get; set; }
        public string? AutoColorization { get; set; }
        public bool AutoColorizationDword { get; set; }
    }

    internal static string? TestRoot;
    private static string UndoFile => Path.Combine(TestRoot ?? Path.Combine(AppPaths.Root, "undo"), "wincolors.json");
    private static readonly object Gate = new();

    /// <summary>Paleta aplicada ahora mismo en Windows (null si no se ha aplicado nada).</summary>
    public static string? Applied => Load()?.Applied;

    /// <summary>Colores que se ponen en Windows para una paleta de la app.</summary>
    public static (Color Accent, Color Highlight, Color HotTrack, Color[] Shades) For(string palette)
    {
        var (accent, vivid) = ThemeManager.SystemColors(palette);
        // La seleccion lleva texto blanco encima: oscurecer lo justo para que se lea
        var hi = accent;
        for (int i = 0; i < 20 && ThemeManager.Contrast(hi, Colors.White) < 3; i++) hi = ThemeManager.Mix(hi, Colors.Black, 0.1);
        // Tonos de enfasis como los genera Windows: tres mas claros, el color, tres mas oscuros
        Color[] shades =
        [
            ThemeManager.Mix(accent, Colors.White, 0.5), ThemeManager.Mix(accent, Colors.White, 0.32), ThemeManager.Mix(accent, Colors.White, 0.15), accent,
            ThemeManager.Mix(accent, Colors.Black, 0.12), ThemeManager.Mix(accent, Colors.Black, 0.38), ThemeManager.Mix(accent, Colors.Black, 0.62), ThemeManager.Mix(accent, Colors.Black, 0.8),
        ];
        return (accent, hi, vivid, shades);
    }

    public static void Apply(string palette)
    {
        lock (Gate)
        {
            var (accent, hi, hot, shades) = For(palette);
            var bk = Load() ?? Snapshot();
            bk.Applied = palette;
            Save(bk);

            using (var k = Registry.CurrentUser.CreateSubKey(ColorsKey))
            {
                k.SetValue("Hilight", Rgb(hi));
                k.SetValue("HotTrackingColor", Rgb(hot));
                k.SetValue("MenuHilight", Rgb(hi));
            }
            SetSysColors(Classic.Length, Classic.Select(c => c.Index).ToArray(), [Ref(hi), Ref(hot), Ref(hi)]);

            var pal = new byte[32];
            for (int i = 0; i < 8; i++) { pal[i * 4] = shades[i].R; pal[i * 4 + 1] = shades[i].G; pal[i * 4 + 2] = shades[i].B; }
            using (var k = Registry.CurrentUser.CreateSubKey(AccentKey))
            {
                k.SetValue("AccentPalette", pal, RegistryValueKind.Binary);
                k.SetValue("AccentColorMenu", Abgr(accent), RegistryValueKind.DWord);
                k.SetValue("StartColorMenu", Abgr(shades[4]), RegistryValueKind.DWord);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(DwmKey))
            {
                k.SetValue("AccentColor", Abgr(accent), RegistryValueKind.DWord);
                k.SetValue("ColorizationColor", Argb(accent), RegistryValueKind.DWord);
                k.SetValue("ColorizationAfterglow", Argb(accent), RegistryValueKind.DWord);
            }
            // Que Windows no vuelva a sacar el enfasis del fondo de pantalla
            using (var k = Registry.CurrentUser.CreateSubKey(DesktopKey))
                k.SetValue("AutoColorization", bk.AutoColorizationDword ? 0 : "0", bk.AutoColorizationDword ? RegistryValueKind.DWord : RegistryValueKind.String);
            Broadcast();
            Logger.Ok(T("lg.wc.applied", ThemeManager.Hex(accent)));
        }
    }

    /// <summary>Deja los colores de Windows como estaban antes de activar la opcion.</summary>
    public static void Restore()
    {
        lock (Gate)
        {
            var bk = Load();
            if (bk is null) return;
            using (var k = Registry.CurrentUser.CreateSubKey(ColorsKey))
                foreach (var (name, _) in Classic) Put(k, name, bk.Colors.GetValueOrDefault(name), RegistryValueKind.String);
            var idx = new List<int>(); var cols = new List<int>();
            foreach (var (name, index) in Classic)
                if (bk.Colors.GetValueOrDefault(name) is { } v && ParseRgb(v) is { } c) { idx.Add(index); cols.Add(c); }
            if (idx.Count > 0) SetSysColors(idx.Count, idx.ToArray(), cols.ToArray());

            using (var k = Registry.CurrentUser.CreateSubKey(AccentKey))
            {
                Put(k, "AccentPalette", bk.AccentPalette is { } p ? Convert.FromBase64String(p) : null, RegistryValueKind.Binary);
                Put(k, "AccentColorMenu", bk.AccentColorMenu, RegistryValueKind.DWord);
                Put(k, "StartColorMenu", bk.StartColorMenu, RegistryValueKind.DWord);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(DwmKey))
            {
                Put(k, "AccentColor", bk.DwmAccentColor, RegistryValueKind.DWord);
                Put(k, "ColorizationColor", bk.DwmColorizationColor, RegistryValueKind.DWord);
                Put(k, "ColorizationAfterglow", bk.DwmColorizationAfterglow, RegistryValueKind.DWord);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(DesktopKey))
                Put(k, "AutoColorization", bk.AutoColorization is { } ac && bk.AutoColorizationDword ? int.Parse(ac) : bk.AutoColorization,
                    bk.AutoColorizationDword ? RegistryValueKind.DWord : RegistryValueKind.String);
            Broadcast();
            try { File.Delete(UndoFile); } catch { }
            Logger.Ok(T("lg.wc.restored"));
        }
    }

    private static Backup Snapshot()
    {
        var bk = new Backup();
        using (var k = Registry.CurrentUser.OpenSubKey(ColorsKey))
            foreach (var (name, _) in Classic) bk.Colors[name] = k?.GetValue(name) as string;
        using (var k = Registry.CurrentUser.OpenSubKey(AccentKey))
        {
            bk.AccentPalette = k?.GetValue("AccentPalette") is byte[] b ? Convert.ToBase64String(b) : null;
            bk.AccentColorMenu = k?.GetValue("AccentColorMenu") as int?;
            bk.StartColorMenu = k?.GetValue("StartColorMenu") as int?;
        }
        using (var k = Registry.CurrentUser.OpenSubKey(DwmKey))
        {
            bk.DwmAccentColor = k?.GetValue("AccentColor") as int?;
            bk.DwmColorizationColor = k?.GetValue("ColorizationColor") as int?;
            bk.DwmColorizationAfterglow = k?.GetValue("ColorizationAfterglow") as int?;
        }
        using (var k = Registry.CurrentUser.OpenSubKey(DesktopKey))
        {
            var v = k?.GetValue("AutoColorization");
            bk.AutoColorization = v?.ToString();
            bk.AutoColorizationDword = v is int;
        }
        return bk;
    }

    private static void Put(RegistryKey k, string name, object? value, RegistryValueKind kind)
    {
        if (value is null) k.DeleteValue(name, false);
        else k.SetValue(name, value, kind);
    }

    private static Backup? Load()
    {
        try { return File.Exists(UndoFile) ? JsonSerializer.Deserialize<Backup>(File.ReadAllText(UndoFile)) : null; } catch { return null; }
    }

    private static void Save(Backup bk)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(UndoFile)!);
        File.WriteAllText(UndoFile, JsonSerializer.Serialize(bk));
    }

    private static string Rgb(Color c) => $"{c.R} {c.G} {c.B}";
    private static int Ref(Color c) => c.R | c.G << 8 | c.B << 16;
    private static int Abgr(Color c) => unchecked((int)(0xFF000000u | (uint)c.B << 16 | (uint)c.G << 8 | c.R));
    private static int Argb(Color c) => unchecked((int)(0xC4000000u | (uint)c.R << 16 | (uint)c.G << 8 | c.B));

    private static int? ParseRgb(string s)
    {
        var p = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return p.Length == 3 && byte.TryParse(p[0], out var r) && byte.TryParse(p[1], out var g) && byte.TryParse(p[2], out var b) ? r | g << 8 | b << 16 : null;
    }

    /// <summary>Avisa a Windows y a las apps de que el color ha cambiado (se aplica al momento).</summary>
    private static void Broadcast()
    {
        SendMessageTimeout((IntPtr)0xFFFF, 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, "ImmersiveColorSet", 0x0002, 3000, out _);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetSysColors(int cElements, int[] lpaElements, int[] lpaRgbValues);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
