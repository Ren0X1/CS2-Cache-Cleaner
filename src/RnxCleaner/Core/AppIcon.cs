using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RnxCleaner.Core;

/// <summary>
/// Icono de la ventana, de la barra de tareas y de la bandeja con el color de la app: el logo de RNX se dibuja
/// al vuelo sobre el fondo oscuro del icono original. El icono del exe no se toca.
/// </summary>
public static class AppIcon
{
    private static readonly Color Back = Color.FromRgb(0x15, 0x18, 0x1D);
    private static string _for = "";
    private static System.Drawing.Icon? _tray;

    public static ImageSource? Window { get; private set; }
    public static System.Drawing.Icon? Tray => _tray;

    /// <summary>El color del logo: el acento de la paleta en su version para fondo oscuro.</summary>
    public static Color Accent() => ThemeManager.Swatch(ThemeManager.Palette, dark: true);

    /// <summary>Regenera los iconos si ha cambiado el color. Devuelve true si hay iconos nuevos.</summary>
    public static bool Update()
    {
        var c = Accent();
        var key = ThemeManager.Hex(c);
        if (key == _for && Window is not null) return false;
        _for = key;
        var big = Render(c, 256);
        Window = big;
        var old = _tray;
        try { _tray = BuildIcon(c, [16, 20, 24, 32, 48, 64]); } catch { _tray = null; }
        old?.Dispose();
        return true;
    }

    public static BitmapSource Render(Color accent, int size)
    {
        var geo = (Geometry)Application.Current.FindResource("LogoGeometry");
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            double r = size * 0.19;
            dc.DrawRoundedRectangle(new SolidColorBrush(Back), null, new Rect(0, 0, size, size), r, r);
            var b = geo.Bounds;
            double box = size * (size <= 24 ? 0.74 : 0.64);
            double k = box / Math.Max(b.Width, b.Height);
            var g = geo.Clone();
            var t = new TransformGroup();
            t.Children.Add(new TranslateTransform(-b.X - b.Width / 2, -b.Y - b.Height / 2));
            t.Children.Add(new ScaleTransform(k, k));
            t.Children.Add(new TranslateTransform(size / 2.0, size / 2.0));
            g.Transform = t;
            dc.DrawGeometry(new SolidColorBrush(accent), null, g);
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Un .ico en memoria con varias medidas (cada una en PNG).</summary>
    private static System.Drawing.Icon BuildIcon(Color c, int[] sizes)
    {
        var pngs = sizes.Select(s =>
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(Render(c, s)));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }).ToArray();
        var ico = new MemoryStream();
        var w = new BinaryWriter(ico);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length); w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
        w.Flush();
        ico.Position = 0;
        return new System.Drawing.Icon(ico, System.Windows.Forms.SystemInformation.SmallIconSize);
    }
}
