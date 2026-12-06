using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Pestana P2P: salas con contrasena y red local virtual entre sus miembros.</summary>
public partial class MainWindow
{
    private bool _p2pHooked, _p2pDirty, _p2pLoading;
    private P2P.Phase? _p2pShown;
    private string _p2pShownStep = "";
    private TextBox? _p2pName;
    private PasswordBox? _p2pPass;
    private TextBlock? _p2pMsg, _p2pReach;
    private WrapPanel? _p2pLegend;
    private Button? _p2pFix;
    private ProgressBar? _p2pBar;
    private StackPanel? _p2pList;
    private List<P2P.Room>? _p2pRooms;
    private string _p2pRoomsError = "", _p2pLastName = "", _p2pLastMsg = "";

    private static readonly Color P2PGreen = Color.FromRgb(0x46, 0xD3, 0x7A);

    private void LoadP2P()
    {
        if (!_p2pHooked)
        {
            _p2pHooked = true;
            // Los cambios llegan desde otros hilos: se agrupan
            P2P.Changed += () =>
            {
                if (_p2pDirty) return;
                _p2pDirty = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _p2pDirty = false; if (PageP2P.Visibility == Visibility.Visible) UpdateP2P(); });
            };
            P2P.Ended += reason => Dispatcher.BeginInvoke(() =>
            {
                _p2pLastMsg = T(reason);
                ShowToast(T(reason));
                if (PageP2P.Visibility == Visibility.Visible) { RenderP2P(); _ = LoadP2PRoomsAsync(); }
            });
            Loc.Changed += () => { if (PageP2P.Visibility == Visibility.Visible) RenderP2P(); };
        }
        RenderP2P();
        if (P2P.State == P2P.Phase.Off) _ = LoadP2PRoomsAsync();
    }

    private async Task LoadP2PRoomsAsync()
    {
        if (_p2pLoading || SnapMode) return;
        _p2pLoading = true;
        try { _p2pRooms = await P2P.RoomsAsync(CancellationToken.None); _p2pRoomsError = ""; }
        catch (P2P.Failure f) { _p2pRooms = null; _p2pRoomsError = P2PError(f.Code); }
        catch (Exception ex) { _p2pRooms = null; _p2pRoomsError = ex.Message; }
        finally { _p2pLoading = false; }
        if (P2P.State == P2P.Phase.Off) RenderP2PRooms();
    }

    private static string P2PError(string code)
    {
        var k = "p2p.err." + code;
        var t = T(k);
        return t == k ? T("p2p.err.server") : t;
    }

    private async Task P2PEnterAsync(bool create)
    {
        if (P2P.State != P2P.Phase.Off || _p2pName is null || _p2pPass is null) return;
        string name = _p2pName.Text.Trim(), pass = _p2pPass.Password;
        if (name.Length is < 3 or > 32) { P2PMsg(T("p2p.err.bad_room")); return; }
        if (pass.Length < 6) { P2PMsg(T("p2p.err.short")); return; }
        _p2pLastName = name;
        _p2pLastMsg = "";
        try { await P2P.EnterAsync(name, pass, create); }
        catch (P2P.Failure f)
        {
            _p2pLastMsg = P2PError(f.Code);
            RenderP2P();
            _ = LoadP2PRoomsAsync();
        }
    }

    private async Task P2PLeaveAsync(bool close)
    {
        await P2P.LeaveAsync(close);
        RenderP2P();
        await LoadP2PRoomsAsync();
    }

    private void P2PMsg(string text) 
    {
        if (_p2pMsg is null) return;
        _p2pMsg.Text = text;
        _p2pMsg.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Si solo cambian los datos, no se rehace la pagina entera.</summary>
    private void UpdateP2P()
    {
        if (_p2pShown != P2P.State || _p2pShownStep != P2P.Step) { RenderP2P(); return; }
        if (_p2pBar is not null) _p2pBar.Value = P2P.Progress;
        if (P2P.State == P2P.Phase.On) RenderP2PRoom();
    }

    private FrameworkElement P2PField(string label, Control box)
    {
        // Mismo marco para el texto y la contrasena (sus estilos de serie son distintos)
        box.Style = null;
        box.FontSize = 14;
        box.Background = Brushes.Transparent;
        box.BorderThickness = new Thickness(0);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.SetResourceReference(ForegroundProperty, "Ink");
        var frame = new Border { Height = 42, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 5, 0, 0), Child = box };
        frame.SetResourceReference(Border.BackgroundProperty, "Scope");
        frame.SetResourceReference(Border.BorderBrushProperty, "Edge");
        box.GotKeyboardFocus += (_, _) => frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
        box.LostKeyboardFocus += (_, _) => frame.SetResourceReference(Border.BorderBrushProperty, "Edge");
        var sp = new StackPanel();
        sp.Children.Add(DropText(label, 12.5, "Muted"));
        sp.Children.Add(frame);
        return sp;
    }

    private void RenderP2P()
    {
        _p2pShown = P2P.State;
        _p2pShownStep = P2P.Step;
        P2PHost.Children.Clear();
        _p2pBar = null; _p2pName = null; _p2pPass = null; _p2pMsg = _p2pReach = null;
        _p2pList = null; _p2pMap = null; _p2pMapFrame = null; _p2pLegend = null;
        P2PActions.Children.Clear();
        P2PTitle.Text = "P2P";
        P2PSub.Text = T("p2p.sub");

        if (P2P.State == P2P.Phase.Busy)
        {
            var d = new DockPanel();
            if (P2P.Step != "p2p.step.leave")
            {
                var cancel = DropBtn(T("p2p.cancel"), false, () => _ = P2PLeaveAsync(false), 18);
                DockPanel.SetDock(cancel, Dock.Right);
                d.Children.Add(cancel);
            }
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(DropText(T(P2P.Step), 15, "Ink", true));
            _p2pBar = new ProgressBar { Height = 4, Maximum = 1, Value = P2P.Progress, IsIndeterminate = P2P.Step != "p2p.step.engine", Margin = new Thickness(0, 12, 0, 0), BorderThickness = new Thickness(0) };
            _p2pBar.SetResourceReference(ForegroundProperty, "Accent");
            _p2pBar.SetResourceReference(BackgroundProperty, "Line2");
            sp.Children.Add(_p2pBar);
            d.Children.Add(sp);
            P2PHost.Children.Add(DropCard(d));
            return;
        }

        if (P2P.State == P2P.Phase.On) { RenderP2POn(); return; }

        // ---- Crear o entrar
        var form = new StackPanel();
        form.Children.Add(DropText(T("p2p.form"), 15, "Ink", true));
        form.Children.Add(DropText(T("p2p.form.sub"), 12.5, "Muted", false, 4));
        _p2pName = new TextBox { MaxLength = 32, Text = _p2pLastName };
        _p2pName.SetResourceReference(TextBox.CaretBrushProperty, "Accent");
        _p2pPass = new PasswordBox { MaxLength = 64 };
        _p2pPass.SetResourceReference(PasswordBox.CaretBrushProperty, "Accent");
        _p2pPass.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = P2PEnterAsync(false); };
        _p2pName.TextChanged += (_, _) => P2PMsg("");
        _p2pPass.PasswordChanged += (_, _) => P2PMsg("");
        var nf = P2PField(T("p2p.name"), _p2pName);
        nf.Margin = new Thickness(0, 16, 0, 0);
        form.Children.Add(nf);
        var pf = P2PField(T("p2p.pass"), _p2pPass);
        pf.Margin = new Thickness(0, 14, 0, 0);
        form.Children.Add(pf);
        var btns = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 18, 0, 0) };
        var join = DropBtn(T("p2p.join"), true, () => _ = P2PEnterAsync(false), 0);
        join.Margin = new Thickness(0, 0, 5, 0);
        var create = DropBtn(T("p2p.create"), false, () => _ = P2PEnterAsync(true), 5);
        btns.Children.Add(join);
        btns.Children.Add(create);
        form.Children.Add(btns);
        _p2pMsg = DropText("", 13, "Warn", false, 12);
        form.Children.Add(_p2pMsg);
        P2PMsg(_p2pLastMsg);

        // ---- Salas abiertas
        var open = new StackPanel();
        var lh = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var rf = new Button { Style = (Style)FindResource("GhostButton"), Content = T("p2p.refresh"), Padding = new Thickness(10, 4, 10, 4), FontSize = 12 };
        rf.Click += (_, _) => _ = LoadP2PRoomsAsync();
        DockPanel.SetDock(rf, Dock.Right);
        lh.Children.Add(rf);
        var lt = DropText(T("p2p.rooms"), 15, "Ink", true);
        lt.VerticalAlignment = VerticalAlignment.Center;
        lh.Children.Add(lt);
        open.Children.Add(lh);
        _p2pList = new StackPanel();
        open.Children.Add(_p2pList);

        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var card = DropCard(form);
        card.VerticalAlignment = VerticalAlignment.Top;
        g.Children.Add(card);
        Grid.SetColumn(open, 2);
        g.Children.Add(open);
        P2PHost.Children.Add(g);
        RenderP2PRooms();
        P2PHost.Children.Add(DropText(T("p2p.note"), 12.5, "Muted", false, 20));
    }

    private Border P2PRow(UIElement child)
    {
        var card = DropCard(child);
        card.Padding = new Thickness(16, 11, 16, 11);
        card.Margin = new Thickness(0, 0, 0, 6);
        return card;
    }

    private static string P2PTime(TimeSpan t) => t.TotalSeconds <= 0 ? "0 min" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{Math.Max(1, t.Minutes)} min";

    private void RenderP2PRooms()
    {
        if (_p2pList is null || P2P.State != P2P.Phase.Off) return;
        _p2pList.Children.Clear();
        if (_p2pRooms is null || _p2pRooms.Count == 0)
        {
            _p2pList.Children.Add(P2PRow(DropText(_p2pRoomsError.Length > 0 ? _p2pRoomsError : T(_p2pRooms is null ? "p2p.loading" : "p2p.empty"), 13, "Muted")));
            return;
        }
        foreach (var r in _p2pRooms)
        {
            var d = new DockPanel();
            var name = r.Name;
            var pick = DropBtn(T("p2p.pick"), false, () => { if (_p2pName is null) return; _p2pName.Text = name; _p2pPass?.Focus(); }, 12);
            DockPanel.SetDock(pick, Dock.Right);
            d.Children.Add(pick);
            var sp = new StackPanel();
            sp.Children.Add(DropText(r.Name, 13.5, "Ink", true));
            sp.Children.Add(DropText(T("p2p.room.sub", r.Owner, r.Online, P2PTime(TimeSpan.FromSeconds(r.Left))), 12, "Muted", false, 2));
            d.Children.Add(sp);
            _p2pList.Children.Add(P2PRow(d));
        }
    }

    private void RenderP2POn()
    {
        P2PTitle.Text = P2P.RoomName;
        if (P2P.IsOwner) P2PActions.Children.Add(DropBtn(T("p2p.close"), false, () => _ = P2PLeaveAsync(true), 18));
        P2PActions.Children.Add(DropBtn(T("p2p.leave"), true, () => _ = P2PLeaveAsync(false)));

        P2PHost.Children.Add(BuildP2PMap());
        _p2pLegend = P2PLegend();
        P2PHost.Children.Add(_p2pLegend);
        _p2pList = new StackPanel();
        P2PHost.Children.Add(_p2pList);
        var rr = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        _p2pFix = DropBtn(T("p2p.fix"), false, P2P.FixRouter, 18);
        DockPanel.SetDock(_p2pFix, Dock.Right);
        rr.Children.Add(_p2pFix);
        _p2pReach = DropText("", 12.5, "Muted");
        _p2pReach.VerticalAlignment = VerticalAlignment.Center;
        rr.Children.Add(_p2pReach);
        P2PHost.Children.Add(rr);
        P2PHost.Children.Add(DropText(T("p2p.use"), 12.5, "Muted", false, 6));
        RenderP2PRoom();
    }

    private void RenderP2PRoom()
    {
        if (_p2pList is null || _p2pLegend is null || _p2pMapFrame is null || _p2pReach is null || _p2pFix is null) return;
        P2PSub.Text = T("p2p.left", P2PTime(P2P.Expires - DateTime.Now)) + ". " + T("p2p.clickcopy");
        // Si ya hay alguien conectado, no poder recibir conexiones no es un problema: se dice sin alarmar
        bool linked = P2P.Members.Any(m => m.Linked), closed = P2P.Reachable == false;
        _p2pReach.Text = P2P.ServerDown ? T("p2p.serverdown") : P2P.Fixing ? T("p2p.fix.wait")
            : closed && P2P.FixFailed is { } why ? T(why, Upnp.Lan()?.Gateway.ToString() ?? "192.168.1.1")
            : T(closed ? (linked ? "p2p.reach.linked" : "p2p.reach.no") : P2P.Reachable == true ? "p2p.reach.yes" : "p2p.reach.wait");
        _p2pReach.SetResourceReference(TextBlock.ForegroundProperty, P2P.ServerDown || closed && !linked && !P2P.Fixing ? "Warn" : "Muted");
        _p2pFix.Visibility = closed && !P2P.ServerDown ? Visibility.Visible : Visibility.Collapsed;
        _p2pFix.IsEnabled = !P2P.Fixing;

        _p2pList.Children.Clear();
        bool map = P2P.Members.Count <= P2PMapMax + 1;
        _p2pMapFrame.Visibility = _p2pLegend.Visibility = map ? Visibility.Visible : Visibility.Collapsed;
        if (map) { DrawP2PMap(); return; }
        foreach (var m in P2P.Members)
        {
            var d = new DockPanel();
            string state = m.Me ? T("p2p.you") : m.Linked ? (m.Ms is { } ms ? $"{ms:0} ms · " : "") + P2PRoute(m) : T(m.Online ? "p2p.linking" : "p2p.offline");
            var st = DropText(state, 12.5, "Muted");
            st.VerticalAlignment = VerticalAlignment.Center;
            st.Margin = new Thickness(14, 0, 0, 0);
            var mip = m.Ip;
            var copy = DropBtn(T("p2p.copy"), false, () => CopyP2PIp(mip), 14);
            DockPanel.SetDock(copy, Dock.Right);
            d.Children.Add(copy);
            DockPanel.SetDock(st, Dock.Right);
            d.Children.Add(st);
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center };
            if (m.Me || m.Linked) dot.Fill = new SolidColorBrush(P2PGreen); else dot.SetResourceReference(Shape.FillProperty, m.Online ? "Warn" : "Faint");
            DockPanel.SetDock(dot, Dock.Left);
            d.Children.Add(dot);
            var sp = new StackPanel();
            sp.Children.Add(DropText(m.Owner ? T("p2p.owner", m.Name) : m.Name, 13.5, "Ink", true));
            var ip = DropText(m.Ip, 12, "Muted", false, 2);
            ip.FontFamily = (FontFamily)FindResource("Mono");
            sp.Children.Add(ip);
            d.Children.Add(sp);
            _p2pList.Children.Add(P2PRow(d));
        }
    }
}
