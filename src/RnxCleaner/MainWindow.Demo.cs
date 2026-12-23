using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RnxCleaner.Core;

namespace RnxCleaner;

/// <summary>
/// --snap demo: recorre todas las paginas y guarda cada una entera (sin la barra de desplazamiento) mas la estructura
/// de la navegacion en demo.json, para montar una demo navegable en HTML. No cambia ningun ajuste.
/// </summary>
public partial class MainWindow
{
    private async Task DemoExportAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        Motion.Level = "off";
        string Hex(string key) => TryFindResource(key) is SolidColorBrush b ? $"#{b.Color.R:x2}{b.Color.G:x2}{b.Color.B:x2}" : "";
        static string Label(object? c) => c switch
        {
            string s => s,
            TextBlock t => t.Text,
            Panel p => p.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "",
            _ => c?.ToString() ?? "",
        };

        var sections = new List<object>();
        foreach (var sec in Sections)
        {
            var tabs = new List<object>();
            foreach (UIElement c in sec.Tabs.Children)
            {
                if (c.Visibility != Visibility.Visible) continue;
                if (c is RadioButton r) { await Grab(r); tabs.Add(new { kind = "page", id = r.Name, label = Label(r.Content) }); }
                else if (Groups.FirstOrDefault(g => g.Toggle == c) is { } g)
                {
                    var items = new List<object>();
                    foreach (var it in g.Items.Children.OfType<RadioButton>().Where(x => x.Visibility == Visibility.Visible))
                    { await Grab(it); items.Add(new { id = it.Name, label = Label(it.Content), glyph = it.Tag as string ?? "" }); }
                    tabs.Add(new { kind = "group", id = g.Toggle.Name, label = Label(g.Toggle.Content), items });
                }
            }
            sections.Add(new { id = sec.Rail.Name, label = Label(sec.Rail.Content), icon = sec.Rail.Tag as string ?? "", tabs });
        }

        var meta = new
        {
            version = CheckUpdatesBtn.Content?.ToString() ?? "",
            colors = new { frame = Hex("Frame"), ink = Hex("Ink"), muted = Hex("Muted"), faint = Hex("Faint"), accent = Hex("Accent"), onAccent = Hex("OnAccent"),
                           sheet = Hex("Sheet"), edge = Hex("Edge"), menu = Hex("Menu"), seg = Hex("Seg"), line = Hex("Line"), tint = Hex("Tint") },
            search = Label(((StackPanel)SearchBtn.Content).Children[1]),
            sections,
        };
        File.WriteAllText(Path.Combine(dir, "demo.json"), JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));

        async Task Grab(RadioButton page)
        {
            page.IsChecked = true;
            await Task.Delay(2200);
            UpdateLayout();
            var host = PageFor(page);
            // Las que son ScrollViewer se pintan enteras: su contenido mide todo lo alto, no solo lo que se ve
            FrameworkElement el = host is ScrollViewer sv && sv.Content is FrameworkElement inner ? inner : host;
            // El pincel cuenta desde el hueco del margen: se suma para que no se corte por la derecha ni por abajo
            double w = el.ActualWidth + el.Margin.Left + el.Margin.Right, h = el.ActualHeight + el.Margin.Top + el.Margin.Bottom;
            if (w < 1 || h < 1) return;
            h = Math.Min(h, 9000);
            var dpi = VisualTreeHelper.GetDpi(this);
            // Fondo y luego la pagina tal cual (un VisualBrush rebaja la resolucion en las muy largas)
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawRectangle((Brush)FindResource("Frame"), null, new Rect(0, 0, w, h));
            var rtb = new RenderTargetBitmap((int)(w * dpi.DpiScaleX), (int)(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Render(el);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(Path.Combine(dir, page.Name + ".png"));
            enc.Save(fs);
        }
    }
}
