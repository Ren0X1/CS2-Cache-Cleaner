using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QRCoder;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Windows → RNX Drop: recibir archivos del movil por Wi-Fi escaneando un QR.</summary>
public partial class MainWindow
{
    private bool _dropHooked, _dropBusy, _dropDirty;
    private StackPanel? _dropList;
    private TextBlock? _dropPhone;
    private DispatcherTimer? _dropTimer;
    private byte[]? _dropPage;

    private void LoadDrop()
    {
        if (!_dropHooked)
        {
            _dropHooked = true;
            // El progreso llega desde los hilos del servidor: se agrupa y se pinta como mucho 4 veces por segundo
            PhoneDrop.Changed += () => { if (_dropDirty) return; _dropDirty = true; Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _dropDirty = false; RenderDropList(); }); };
            ThemeManager.Changed += () => { if (PhoneDrop.Running) BuildDropPage(); if (PageDrop.Visibility == Visibility.Visible) RenderDrop(); };
            Loc.Changed += () => { if (PhoneDrop.Running) BuildDropPage(); };
            _dropTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _dropTimer.Tick += (_, _) => RenderDropPhone();
            // Una regla que quedara de una sesion anterior (cierre inesperado) se quita
            if (!PhoneDrop.Running) _ = PhoneDrop.CloseFirewallAsync();
        }
        _dropTimer!.Start();
        RenderDrop();
    }

    private string DropFolder()
    {
        var f = _settings.DropFolder;
        try { if (f.Length > 0 && Directory.Exists(Path.GetPathRoot(f))) return f; } catch { }
        return PhoneDrop.DefaultFolder;
    }

    /// <summary>La pagina del movil con el color de la app, el nombre del PC y el idioma de RNX por si el movil no tiene uno conocido.</summary>
    private void BuildDropPage()
    {
        var ac = AppIcon.Accent();
        double lum = (0.2126 * ac.R + 0.7152 * ac.G + 0.0722 * ac.B) / 255;
        using var rs = typeof(MainWindow).Assembly.GetManifestResourceStream("drop.html")!;
        using var sr = new StreamReader(rs);
        var html = sr.ReadToEnd()
            .Replace("__AC__", ThemeManager.Hex(ac))
            .Replace("__ON__", lum > 0.55 ? "#141414" : "#FFFFFF")
            .Replace("__PC__", WebUtility.HtmlEncode(Environment.MachineName))
            .Replace("__LANG__", Loc.Lang);
        _dropPage = Encoding.UTF8.GetBytes(html);
        PhoneDrop.Page = () => _dropPage;
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(AppIcon.Render(ac, 180)));
        using var ms = new MemoryStream();
        enc.Save(ms);
        PhoneDrop.Icon = ms.ToArray();
    }

    private async Task DropToggleAsync()
    {
        if (_dropBusy) return;
        _dropBusy = true;
        RenderDrop();
        try
        {
            if (PhoneDrop.Running)
            {
                await PhoneDrop.StopAsync();
                Logger.Info(T("lg.drop.off"));
            }
            else
            {
                BuildDropPage();
                await PhoneDrop.StartAsync(DropFolder(), _settings.DropPort);
                Logger.Info(T("lg.drop.on", PhoneDrop.Port, PhoneDrop.Folder));
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(T("lg.drop.fail", ex.Message));
            ShowToast(T("lg.drop.fail", ex.Message));
        }
        finally { _dropBusy = false; }
        RenderDrop();
    }

    private static ImageSource QrImage(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var m = data.ModuleMatrix;
        int n = m.Count;
        var geo = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                if (m[y][x]) geo.Children.Add(new RectangleGeometry(new Rect(x, y, 1.02, 1.02)));
        var dg = new DrawingGroup();
        dg.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, n, n))));
        dg.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x16)), null, geo));
        var img = new DrawingImage(dg);
        img.Freeze();
        return img;
    }

    private Border DropCard(UIElement child, double top = 0) =>
        new() { Style = (Style)FindResource("Card"), Margin = new Thickness(0, top, 0, 0), Child = child };

    private TextBlock DropText(string text, double size = 13.5, string brush = "Ink", bool bold = false, double top = 0)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private Button DropBtn(string text, bool primary, Action act, double left = 8)
    {
        var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        b.Click += (_, _) => act();
        return b;
    }

    private void RenderDrop()
    {
        if (DropHost is null) return;
        DropHost.Children.Clear();
        bool on = PhoneDrop.Running;

        // ---- Estado + boton
        var head = new DockPanel();
        var toggle = DropBtn(_dropBusy ? T("drop.wait") : on ? T("drop.stop") : T("drop.start"), !on, () => _ = DropToggleAsync(), 18);
        toggle.IsEnabled = !_dropBusy;
        DockPanel.SetDock(toggle, Dock.Right);
        head.Children.Add(toggle);
        var hs = new StackPanel();
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 1, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        if (on) dot.Fill = new SolidColorBrush(Color.FromRgb(0x46, 0xD3, 0x7A)); else dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Muted");
        title.Children.Add(dot);
        title.Children.Add(DropText(on ? T("drop.on") : T("drop.off"), 15, "Ink", true));
        hs.Children.Add(title);
        hs.Children.Add(DropText(on ? T("drop.on.sub") : T("drop.off.sub"), 12.5, "Muted", false, 4));
        head.Children.Add(hs);
        var top = new StackPanel();
        top.Children.Add(head);

        if (on)
        {
            top.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 18, 0, 18), Background = (Brush)FindResource("Line2") });
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var qr = new Border { Width = 236, Height = 236, CornerRadius = new CornerRadius(14), Background = Brushes.White, Padding = new Thickness(8), Child = new Image { Source = QrImage(PhoneDrop.Url), Stretch = Stretch.Uniform } };
            RenderOptions.SetEdgeMode(qr, EdgeMode.Aliased);
            g.Children.Add(qr);
            var right = new StackPanel { Margin = new Thickness(26, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(right, 1);
            int i = 1;
            foreach (var k in new[] { "drop.step1", "drop.step2", "drop.step3" })
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                var num = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Top };
                num.SetResourceReference(Border.BackgroundProperty, "Tint");
                var nt = new TextBlock { Text = (i++).ToString(), FontWeight = FontWeights.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                nt.SetResourceReference(TextBlock.ForegroundProperty, "TintInk");
                num.Child = nt;
                row.Children.Add(num);
                row.Children.Add(DropText(T(k), 13.5, "Ink", false, 2));
                right.Children.Add(row);
            }
            var urlRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var copy = DropBtn(T("drop.copy"), false, () => { try { Clipboard.SetText(PhoneDrop.Url); ShowToast(T("drop.copied")); } catch { } });
            DockPanel.SetDock(copy, Dock.Right);
            urlRow.Children.Add(copy);
            var url = new TextBox { Text = PhoneDrop.Url, IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 6, 8, 6), BorderThickness = new Thickness(1) };
            url.SetResourceReference(BackgroundProperty, "Scope");
            url.SetResourceReference(ForegroundProperty, "Ink");
            url.SetResourceReference(BorderBrushProperty, "Line2");
            urlRow.Children.Add(url);
            right.Children.Add(urlRow);
            _dropPhone = DropText("", 12.5, "Muted", true, 12);
            right.Children.Add(_dropPhone);
            right.Children.Add(DropText(T("drop.wifi"), 12, "Muted", false, 6));
            g.Children.Add(right);
            top.Children.Add(g);
            RenderDropPhone();
        }
        DropHost.Children.Add(DropCard(top));

        // ---- Carpeta
        var fd = new DockPanel();
        var fbtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        fbtns.Children.Add(DropBtn(T("drop.change"), false, () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = T("drop.folder"), InitialDirectory = DropFolder() };
            if (dlg.ShowDialog(this) != true) return;
            _settings.DropFolder = string.Equals(dlg.FolderName, PhoneDrop.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? "" : dlg.FolderName;
            _settings.Save();
            if (PhoneDrop.Running) ShowToast(T("drop.folder.restart"));
            RenderDrop();
        }));
        fbtns.Children.Add(DropBtn(T("drop.open"), false, () =>
        {
            var f = PhoneDrop.Running ? PhoneDrop.Folder : DropFolder();
            Directory.CreateDirectory(f);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{f}\"") { UseShellExecute = true });
        }));
        DockPanel.SetDock(fbtns, Dock.Right);
        fd.Children.Add(fbtns);
        var fs = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
        fs.Children.Add(DropText(T("drop.folder"), 14, "Ink", true));
        fs.Children.Add(DropText(PhoneDrop.Running ? PhoneDrop.Folder : DropFolder(), 12.5, "Muted", false, 4));
        fd.Children.Add(fs);
        DropHost.Children.Add(DropCard(fd, 12));

        // ---- Recibidos
        var lh = new DockPanel { Margin = new Thickness(0, 22, 0, 8) };
        var clear = new Button { Style = (Style)FindResource("GhostButton"), Content = T("drop.clear"), Padding = new Thickness(10, 4, 10, 4), FontSize = 12 };
        clear.Click += (_, _) => PhoneDrop.ClearList();
        DockPanel.SetDock(clear, Dock.Right);
        lh.Children.Add(clear);
        lh.Children.Add(new TextBlock { Text = T("drop.received"), Style = (Style)FindResource("Overline"), VerticalAlignment = VerticalAlignment.Center });
        DropHost.Children.Add(lh);
        _dropList = new StackPanel();
        DropHost.Children.Add(_dropList);
        RenderDropList();
    }

    private void RenderDropPhone()
    {
        if (PageDrop.Visibility != Visibility.Visible) { _dropTimer?.Stop(); return; }
        if (_dropPhone is null || !PhoneDrop.Running) return;
        bool near = (DateTime.Now - PhoneDrop.LastPhone).TotalSeconds < 10;
        _dropPhone.Text = near ? "● " + T("drop.phone.on") : T("drop.phone.wait");
        if (near) _dropPhone.Foreground = new SolidColorBrush(Color.FromRgb(0x46, 0xD3, 0x7A)); else _dropPhone.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
    }

    private static string DropSize(long b) => b < 1 << 20 ? $"{b / 1024.0:0} KB" : b < 1L << 30 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1073741824.0:0.00} GB";

    private void RenderDropList()
    {
        if (_dropList is null) return;
        _dropList.Children.Clear();
        var items = PhoneDrop.Items;
        if (items.Count == 0)
        {
            _dropList.Children.Add(DropCard(DropText(T("drop.empty"), 13, "Muted")));
            return;
        }
        foreach (var it in Enumerable.Reverse(items).Take(200))
        {
            var row = new DockPanel();
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (it.Finished)
            {
                var show = new Button { Style = (Style)FindResource("GhostButton"), Content = T("drop.show"), Padding = new Thickness(10, 4, 10, 4), FontSize = 12, Margin = new Thickness(12, 0, 0, 0) };
                var p = it.Path;
                show.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{p}\"") { UseShellExecute = true }); } catch { } };
                right.Children.Add(show);
            }
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            var sp = new StackPanel();
            sp.Children.Add(DropText(it.Name, 13.5, it.Failed ? "Warn" : "Ink", true));
            string info = it.Failed ? T("drop.failed") : it.Finished ? $"{DropSize(it.Size)} · {it.When:HH:mm}" : $"{DropSize(it.Done)} / {DropSize(it.Size)}";
            sp.Children.Add(DropText(info, 12, "Muted", false, 2));
            if (!it.Finished && !it.Failed)
            {
                var pb = new ProgressBar { Height = 4, Minimum = 0, Maximum = Math.Max(1, it.Size), Value = it.Done, Margin = new Thickness(0, 7, 0, 0), BorderThickness = new Thickness(0) };
                pb.SetResourceReference(ProgressBar.ForegroundProperty, "Accent");
                pb.SetResourceReference(BackgroundProperty, "Line2");
                sp.Children.Add(pb);
            }
            row.Children.Add(sp);
            var card = DropCard(row, 0);
            card.Padding = new Thickness(16, 11, 16, 11);
            card.Margin = new Thickness(0, 0, 0, 6);
            _dropList.Children.Add(card);
        }
    }
}
