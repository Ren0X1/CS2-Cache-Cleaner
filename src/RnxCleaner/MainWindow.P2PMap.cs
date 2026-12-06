using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Mapa de la sala P2P: este PC en el centro y los demas alrededor, unidos por donde va de verdad su conexion.</summary>
public partial class MainWindow
{
    /// <summary>Con mas miembros las tarjetas se taparian: se usa la lista.</summary>
    private const int P2PMapMax = 8;
    private Canvas? _p2pMap;
    private Border? _p2pMapFrame;

    private void CopyP2PIp(string ip)
    {
        try { Clipboard.SetText(ip); ShowToast(T("p2p.copied") + ": " + ip); } catch { }
    }

    private Border BuildP2PMap()
    {
        _p2pMap = new Canvas { ClipToBounds = true };
        _p2pMap.SizeChanged += (_, _) => DrawP2PMap();
        _p2pMapFrame = new Border { Height = 400, CornerRadius = new CornerRadius(14), Child = _p2pMap };
        _p2pMapFrame.SetResourceReference(Border.BackgroundProperty, "Scope");
        return _p2pMapFrame;
    }

    private static Line P2PLine(Point a, Point b, bool linked, bool direct)
    {
        var l = new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, StrokeThickness = 2, StrokeDashCap = PenLineCap.Round };
        if (linked) l.Stroke = new SolidColorBrush(P2PGreen); else l.SetResourceReference(Shape.StrokeProperty, "Warn");
        if (!linked) l.StrokeDashArray = [0.5, 4]; else if (!direct) l.StrokeDashArray = [4, 3.5];
        return l;
    }

    private Button P2PNode(P2P.Member m)
    {
        var sp = new StackPanel();
        var top = new DockPanel();
        if (!m.Me)
        {
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            if (m.Linked) dot.Fill = new SolidColorBrush(P2PGreen); else dot.SetResourceReference(Shape.FillProperty, m.Online ? "Warn" : "Faint");
            top.Children.Add(dot);
        }
        var n = DropText(m.Me ? T("p2p.you") : m.Name, 13.5, m.Me ? "OnAccent" : "Ink", true);
        n.TextWrapping = TextWrapping.NoWrap;
        n.TextTrimming = TextTrimming.CharacterEllipsis;
        top.Children.Add(n);
        sp.Children.Add(top);
        var ip = DropText(m.Ip, m.Me ? 17 : 12, m.Me ? "OnAccent" : "Muted", m.Me, 2);
        ip.TextWrapping = TextWrapping.NoWrap;
        ip.FontFamily = (FontFamily)FindResource("Mono");
        sp.Children.Add(ip);

        string state = m.Me ? T("p2p.you") : m.Linked ? (m.Ms is { } ms ? $"{ms:0} ms, " : "") + P2PRoute(m) : T(m.Online ? "p2p.linking" : "p2p.offline");
        var b = new Button
        {
            Style = (Style)FindResource("NodeButton"), Content = sp, MinWidth = m.Me ? 0 : 136, MaxWidth = m.Me ? 220 : 160,
            Opacity = m.Me || m.Online || m.Linked ? 1 : 0.6, ToolTip = $"{(m.Owner ? T("p2p.owner", m.Name) : m.Name)}\n{state}",
        };
        System.Windows.Automation.AutomationProperties.SetName(b, $"{m.Name}, {m.Ip}, {state}");
        b.SetResourceReference(BackgroundProperty, m.Me ? "Accent" : "Sheet");
        b.SetResourceReference(BorderBrushProperty, m.Me ? "Accent" : "Line");
        b.Click += (_, _) => CopyP2PIp(m.Ip);
        return b;
    }

    /// <summary>Texto de por donde va la conexion con un miembro.</summary>
    private static string P2PRoute(P2P.Member m)
    {
        if (m.Direct) return T("p2p.direct");
        return P2P.Members.FirstOrDefault(x => x.Ip == m.Via) is { } v ? T("p2p.via", v.Name) : T("p2p.relay");
    }

    /// <summary>Quien pasa por otro miembro se coloca a su lado, para que su linea no cruce por este PC.</summary>
    private static List<P2P.Member> P2POrder(List<P2P.Member> others)
    {
        var res = new List<P2P.Member>();
        void Add(P2P.Member m)
        {
            if (res.Contains(m)) return;
            res.Add(m);
            foreach (var c in others.Where(x => x.Linked && !x.Direct && x.Via == m.Ip)) Add(c);
        }
        foreach (var m in others.Where(x => !x.Linked || x.Direct)) Add(m);
        foreach (var m in others) Add(m);
        return res;
    }

    private void DrawP2PMap()
    {
        if (_p2pMap is null) return;
        double w = _p2pMap.ActualWidth, h = _p2pMap.ActualHeight;
        if (w < 50 || h < 50) return;
        // Se rehace cada 3 s: el foco del teclado se conserva
        var focus = _p2pMap.Children.OfType<Button>().FirstOrDefault(b => b.IsKeyboardFocused)?.Tag;
        _p2pMap.Children.Clear();
        var me = P2P.Members.FirstOrDefault(m => m.Me);
        if (me is null) return;
        var others = P2POrder([.. P2P.Members.Where(m => !m.Me)]);
        int n = others.Count;
        var c = new Point(w / 2, h / 2);
        double rx = Math.Min(w / 2 - 98, 360), ry = h / 2 - 48;
        double start = n switch { 2 => 180, 4 => 225, _ => n % 2 == 0 ? 180 : -90 };
        if (n == 1) start = 0;
        var at = new Dictionary<string, Point> { [me.Ip] = c };
        for (int i = 0; i < n; i++)
        {
            // En sentido contrario al reloj: con 4, los que van seguidos quedan uno encima del otro
            double a = (start - 360.0 * i / n) * Math.PI / 180;
            at[others[i].Ip] = new Point(c.X + rx * Math.Cos(a), c.Y + ry * Math.Sin(a));
        }

        var labels = new List<(Point P, string Text)>();
        foreach (var m in others)
        {
            if (!m.Linked && !m.Online) continue;
            bool via = m.Linked && !m.Direct && m.Via is not null && m.Via != m.Ip && at.ContainsKey(m.Via);
            Point a = via ? at[m.Via!] : c, b = at[m.Ip];
            _p2pMap.Children.Add(P2PLine(a, b, m.Linked, m.Direct));
            // Entre vecinos muy juntos el ping no cabe: queda en el texto al pasar el raton
            if (m.Linked && m.Ms is { } ms && (!via || n <= 5)) labels.Add((new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), $"{ms:0} ms"));
        }
        void Place(FrameworkElement e, Point p)
        {
            e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(e, Math.Round(p.X - e.DesiredSize.Width / 2));
            Canvas.SetTop(e, Math.Round(p.Y - e.DesiredSize.Height / 2));
            _p2pMap.Children.Add(e);
        }
        foreach (var (p, text) in labels)
        {
            var t = DropText(text, 12.5, "Ink", true);
            t.FontFamily = (FontFamily)FindResource("Mono");
            var tag = new Border { Padding = new Thickness(7, 2, 7, 2), Child = t, IsHitTestVisible = false };
            tag.SetResourceReference(Border.BackgroundProperty, "Scope");
            Place(tag, p);
        }
        foreach (var m in (P2P.Member[])[me, .. others])
        {
            var b = P2PNode(m);
            b.Tag = m.Ip;
            Place(b, at[m.Ip]);
            if (Equals(focus, m.Ip)) b.Focus();
        }
        if (n == 0)
        {
            var t = DropText(T("p2p.alone", P2P.RoomName), 13, "Muted");
            t.MaxWidth = 420;
            t.TextAlignment = TextAlignment.Center;
            Place(t, new Point(c.X, c.Y + 84));
        }
    }

    private WrapPanel P2PLegend()
    {
        var p = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (key, linked, direct) in new[] { ("p2p.key.direct", true, true), ("p2p.key.relay", true, false), ("p2p.key.linking", false, false) })
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 24, 0) };
            var l = P2PLine(new Point(1, 1), new Point(27, 1), linked, direct);
            l.VerticalAlignment = VerticalAlignment.Center;
            l.Margin = new Thickness(0, 1, 9, 0);
            s.Children.Add(l);
            s.Children.Add(DropText(T(key), 12.5, "Muted"));
            p.Children.Add(s);
        }
        return p;
    }
}
