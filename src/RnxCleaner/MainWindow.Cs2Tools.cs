using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>CS2 > Mira, Teclas y Autoexec (5.9.0).</summary>
public partial class MainWindow
{
    // ===================================================================
    //  Comun: cuenta elegida (la misma que en Video CS2)
    // ===================================================================
    private bool EnsureCs2Account()
    {
        if (_vidAccounts.Count == 0)
            try { _vidAccounts = Cs2Video.Accounts(); }
            catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); }
        if (_vidAcc is null || !_vidAccounts.Any(a => a.Id == _vidAcc.Id))
            _vidAcc = _vidAccounts.FirstOrDefault(a => a.Id == _settings.VideoAccount) ?? _vidAccounts.FirstOrDefault();
        return _vidAcc is not null;
    }

    /// <summary>Selector de cuenta (solo si hay mas de una). Cambia la misma cuenta que Video CS2.</summary>
    private UIElement? Cs2AccountPicker(Action reload)
    {
        if (_vidAccounts.Count < 2) return null;
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var a in _vidAccounts)
        {
            var rb = new RadioButton { Style = (Style)FindResource("SegItem"), Content = a.Name, IsChecked = a.Id == _vidAcc?.Id, GroupName = "cs2tools" + reload.Method.Name };
            var acc = a;
            rb.Click += (_, _) => { _vidAcc = acc; _settings.VideoAccount = acc.Id; _settings.Save(); reload(); };
            sp.Children.Add(rb);
        }
        return new Border { Style = (Style)FindResource("SegBox"), Child = sp, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) };
    }

    private Button Btn(string text, bool primary, RoutedEventHandler click, double right = 8)
    {
        var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(0, 0, right, 0), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += click;
        return b;
    }

    private Button Chip(string text, string? tip, RoutedEventHandler click, string? brush = null)
    {
        var chip = new Button { Style = (Style)FindResource("GhostButton"), Height = 30, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10, 0, 10, 0), Content = text, ToolTip = tip };
        if (brush is not null) chip.SetResourceReference(Control.BorderBrushProperty, brush);
        chip.Click += click;
        return chip;
    }

    private static T2 Mar<T2>(T2 e, double l = 0, double t = 0, double r = 0, double b = 0) where T2 : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }

    private UIElement NoCs2(string text)
    {
        var sp = new StackPanel();
        sp.Children.Add(Txt(T("xh.none.t"), 15, bold: true));
        sp.Children.Add(Mar(Txt(text, 13, "Muted", wrap: true), 0, 4));
        return Card(sp, 0);
    }

    /// <summary>Pone algo en la cuenta elegida o en todas (cerrando CS2 antes si esta abierto, porque al salir lo pisaria).</summary>
    private async Task<bool> ApplyToAccountsAsync(bool all, string what, Action<Cs2Video.Account> act)
    {
        if (_vidAcc is null) return false;
        var targets = all ? _vidAccounts : [_vidAcc];
        if (!await CloseCs2ForConfigAsync()) return false;
        int ok = 0;
        var fails = new List<string>();
        foreach (var a in targets)
        {
            try { act(a); ok++; }
            catch (Exception ex) { fails.Add(a.Name); Logger.Warn(T("lg.vid.fail", a.Name + ": " + ex.Message)); }
        }
        if (ok > 0) Logger.Ok(T("lg.cs2tools.saved", what, string.Join(", ", targets.Where(t => !fails.Contains(t.Name)).Select(t => t.Name))));
        // Si alguna cuenta fallo se dice, no se da por bueno
        ShowToast(fails.Count == 0 ? T(all ? "cs2tools.done.all" : "cs2tools.done", what, _vidAcc.Name)
                                   : T("cs2tools.partial", ok, targets.Count, string.Join(", ", fails)));
        return fails.Count == 0;
    }

    // ===================================================================
    //  Mira
    // ===================================================================
    private Crosshair _xhSaved = new();
    private Crosshair _xhEdit = new();
    internal Crosshair? _xhDemo;   // capturas

    private void LoadCross()
    {
        CrossBody.Children.Clear();
        if (!EnsureCs2Account() && _xhDemo is null) { CrossBody.Children.Add(NoCs2(T("xh.none.x"))); return; }
        try { _xhSaved = _xhDemo ?? Crosshair.Read(Cs2Video.Folder730(_vidAcc!)); }
        catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); _xhSaved = new Crosshair(); }
        _xhEdit = _xhSaved;
        RenderCross();
    }

    private Canvas? _xhCanvas;
    private TextBox? _xhCodeBox;
    private TextBlock? _xhState;
    private StackPanel? _xhButtons, _xhManual;

    private void RenderCross()
    {
        CrossBody.Children.Clear();
        if (Cs2AccountPicker(LoadCross) is { } picker) CrossBody.Children.Add(picker);

        // Vista previa + codigo
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var frame = new Border { Width = XhW, Height = XhH, CornerRadius = new CornerRadius(8), ClipToBounds = true, Margin = new Thickness(0, 0, 22, 0) };
        frame.Background = new LinearGradientBrush(Color.FromRgb(0x7D, 0x8C, 0x99), Color.FromRgb(0x4B, 0x44, 0x3B), 90);
        _ = CrossBackgroundAsync(frame);
        _xhCanvas = new Canvas { Width = XhW, Height = XhH };
        frame.Child = _xhCanvas;
        grid.Children.Add(frame);
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(right, 1);
        right.Children.Add(Txt(T("xh.code"), 15, bold: true));
        right.Children.Add(Mar(Txt(T("xh.code.x"), 12.5, "Muted", wrap: true), 0, 2, 0, 10));
        _xhCodeBox = new TextBox { Height = 36, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, FontFamily = (FontFamily)FindResource("Mono"), FontSize = 12.5 };
        System.Windows.Automation.AutomationProperties.SetName(_xhCodeBox, T("xh.code"));
        _xhCodeBox.TextChanged += (_, _) => CrossCodeTyped();
        right.Children.Add(_xhCodeBox);
        _xhState = Mar(Txt("", 12.5, "Muted", wrap: true), 0, 8, 0, 0);
        right.Children.Add(_xhState);
        var copyRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        copyRow.Children.Add(Btn(T("xh.copy"), false, (_, _) =>
        {
            try { Clipboard.SetText(_xhEdit.Encode()); ShowToast(T("xh.copied")); } catch { }
        }));
        copyRow.Children.Add(Btn(T("xh.paste"), false, (_, _) =>
        {
            try { if (Clipboard.ContainsText()) _xhCodeBox.Text = Clipboard.GetText().Trim(); } catch { }
        }));
        right.Children.Add(copyRow);
        grid.Children.Add(right);
        CrossBody.Children.Add(Card(grid, 10));

        // A mano
        _xhManual = new StackPanel();
        CrossBody.Children.Add(Card(_xhManual, 14));

        // Guardar
        _xhButtons = new StackPanel { Orientation = Orientation.Horizontal };
        CrossBody.Children.Add(Card(_xhButtons, 14));

        _xhCodeBox.Text = _xhEdit.Encode();
        RenderCrossManual();
        RefreshCross();
    }

    private bool _xhTyping;

    private void CrossCodeTyped()
    {
        if (_xhTyping || _xhCodeBox is null || _xhState is null) return;
        var text = _xhCodeBox.Text.Trim();
        if (text.Length == 0) return;
        try
        {
            var x = Crosshair.Decode(text);
            _xhEdit = x;
            RenderCrossManual();
            RefreshCross(fromCode: true);
        }
        catch (FormatException)
        {
            _xhState.Text = T("xh.bad");
            _xhState.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        }
    }

    /// <summary>Dibuja la mira y actualiza el codigo, el estado y los botones.</summary>
    private void RefreshCross(bool fromCode = false)
    {
        if (_xhCanvas is null || _xhCodeBox is null || _xhState is null || _xhButtons is null) return;
        DrawCrosshair(_xhCanvas, _xhEdit);
        if (!fromCode)
        {
            _xhTyping = true;
            _xhCodeBox.Text = _xhEdit.Encode();
            _xhTyping = false;
        }
        bool changed = _xhEdit != _xhSaved;
        _xhState.Text = changed ? T("xh.changed", _vidAcc?.Name ?? "") : T("xh.same", _vidAcc?.Name ?? "");
        _xhState.SetResourceReference(TextBlock.ForegroundProperty, changed ? "Accent" : "Muted");
        _xhButtons.Children.Clear();
        var name = _vidAcc?.Name ?? "";
        var put = Btn(T("xh.apply", name), true, async (_, _) => await ApplyCrossAsync(false));
        put.IsEnabled = changed;
        _xhButtons.Children.Add(put);
        if (_vidAccounts.Count > 1) _xhButtons.Children.Add(Btn(T("cs2tools.all", _vidAccounts.Count), false, async (_, _) => await ApplyCrossAsync(true)));
        var undo = Btn(T("xh.reset"), false, (_, _) => { _xhEdit = _xhSaved; RenderCrossManual(); RefreshCross(); });
        undo.IsEnabled = changed;
        _xhButtons.Children.Add(undo);
    }

    private async Task ApplyCrossAsync(bool all)
    {
        if (_vidAcc is null) return;
        var x = _xhEdit;
        if (await ApplyToAccountsAsync(all, T("xh.what"), a => x.Apply(a)))
        {
            _xhSaved = x;
            RefreshCross();
        }
    }

    private static readonly int[] XhStyles = [4, 5, 2, 0, 1, 3];
    private static readonly Color[] XhColors =
        [Color.FromRgb(255, 0, 0), Color.FromRgb(0, 255, 0), Color.FromRgb(255, 255, 0), Color.FromRgb(0, 255, 255), Color.FromRgb(255, 0, 255), Color.FromRgb(255, 255, 255)];

    private void RenderCrossManual()
    {
        if (_xhManual is null) return;
        _xhManual.Children.Clear();
        _xhManual.Children.Add(Txt(T("xh.manual"), 15, bold: true));

        // Estilo
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var st in XhStyles)
        {
            var rb = new RadioButton { Style = (Style)FindResource("SegItem"), Content = T("xh.style." + st), IsChecked = _xhEdit.Style == st, GroupName = "xhstyle" };
            var v = st;
            rb.Click += (_, _) => { _xhEdit = _xhEdit with { Style = v }; RefreshCross(); };
            seg.Children.Add(rb);
        }
        if (!XhStyles.Contains(_xhEdit.Style))
            seg.Children.Add(new RadioButton { Style = (Style)FindResource("SegItem"), Content = T("xh.style.other", _xhEdit.Style), IsChecked = true, GroupName = "xhstyle" });
        _xhManual.Children.Add(Mar(new Border { Style = (Style)FindResource("SegBox"), Child = seg, HorizontalAlignment = HorizontalAlignment.Left }, 0, 12, 0, 6));

        void Slide(string key, double min, double max, int value, Func<int, Crosshair> set)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var val = new TextBlock { Text = value.ToString(), Width = 44, TextAlignment = TextAlignment.Right, FontFamily = (FontFamily)FindResource("Mono"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(val, Dock.Right);
            var label = Txt(T(key), 13.5);
            label.Width = 150;
            DockPanel.SetDock(label, Dock.Left);
            var sl = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            System.Windows.Automation.AutomationProperties.SetName(sl, T(key));
            sl.ValueChanged += (_, e) => { int v = (int)e.NewValue; val.Text = v.ToString(); _xhEdit = set(v); RefreshCross(); };
            dp.Children.Add(val);
            dp.Children.Add(label);
            dp.Children.Add(sl);
            _xhManual.Children.Add(dp);
        }
        Slide("xh.length", 0, 30, _xhEdit.Length, v => _xhEdit with { Length = v });
        Slide("xh.thick", 0, 12, _xhEdit.Thickness, v => _xhEdit with { Thickness = v });
        Slide("xh.gap", -10, 20, _xhEdit.Gap, v => _xhEdit with { Gap = v });

        // Color
        var colors = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        var cl = Txt(T("xh.color"), 13.5);
        cl.Width = 150;
        colors.Children.Add(cl);
        foreach (var c in XhColors)
        {
            bool sel = _xhEdit.R == c.R && _xhEdit.G == c.G && _xhEdit.B == c.B;
            var b = new Button { Width = 34, Height = 30, Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("GhostButton"), Padding = new Thickness(0),
                                 Content = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(c) } };
            if (sel) { b.SetResourceReference(Control.BorderBrushProperty, "Ink"); b.BorderThickness = new Thickness(2); }
            System.Windows.Automation.AutomationProperties.SetName(b, $"RGB {c.R} {c.G} {c.B}");
            var cc = c;
            b.Click += (_, _) => { _xhEdit = _xhEdit with { R = cc.R, G = cc.G, B = cc.B }; RenderCrossManual(); RefreshCross(); };
            colors.Children.Add(b);
        }
        _xhManual.Children.Add(colors);

        // Opciones
        var opts = new WrapPanel { Margin = new Thickness(150, 14, 0, 0) };
        CheckBox Opt(string key, bool value, Func<bool, Crosshair> set)
        {
            var cb = new CheckBox { Content = T(key), IsChecked = value, Margin = new Thickness(0, 0, 18, 6) };
            cb.Click += (_, _) => { _xhEdit = set(cb.IsChecked == true); RefreshCross(); };
            return cb;
        }
        opts.Children.Add(Opt("xh.dot", _xhEdit.Dot, v => _xhEdit with { Dot = v }));
        opts.Children.Add(Opt("xh.outline", _xhEdit.Outline > 0, v => _xhEdit with { Outline = v ? 1 : 0 }));
        opts.Children.Add(Opt("xh.t", _xhEdit.TStyle, v => _xhEdit with { TStyle = v }));
        opts.Children.Add(Opt("xh.recoil", _xhEdit.Recoil, v => _xhEdit with { Recoil = v }));
        _xhManual.Children.Add(opts);
    }

    private const double XhW = 420, XhH = 260, XhScale = 1.5;

    /// <summary>
    /// Fondo real de CS2 (la misma captura de Steam que usa la vista previa del HUD): el centro de la pantalla a
    /// 1920x1080, ampliado igual que la mira (x1,5) para que se vea a escala. Sin internet se queda el degradado.
    /// </summary>
    private static async Task CrossBackgroundAsync(Border frame)
    {
        try
        {
            // Mirage: apuntando a un enemigo delante del humo (870, 542: a la cabeza; foto de 1920x1080)
            if (await HudScenes.LoadAsync("mirage") is not ImageBrush img) return;
            var b = img.Clone();
            double w = XhW / XhScale / 1920, h = XhH / XhScale / 1080;
            b.Viewbox = new Rect(870 / 1920.0 - w / 2, 542 / 1080.0 - h / 2, w, h);
            b.ViewboxUnits = BrushMappingMode.RelativeToBoundingBox;
            b.Stretch = Stretch.Fill;
            b.Freeze();
            frame.Background = b;
        }
        catch { }
    }

    /// <summary>Vista previa (a 1080 de alto, ampliada x1,5 como el fondo para que se vea en la tarjeta).</summary>
    internal static void DrawCrosshair(Canvas cv, Crosshair x)
    {
        cv.Children.Clear();
        double s = XhScale, c = cv.Width / 2, cy = cv.Height / 2;
        var col = new SolidColorBrush(Color.FromArgb((byte)x.A, (byte)x.R, (byte)x.G, (byte)x.B));
        var ol = new SolidColorBrush(Color.FromArgb((byte)x.OA, (byte)x.OR, (byte)x.OG, (byte)x.OB));
        double t = Math.Max(1, x.Thickness) * s, len = x.Length * s, gap = (x.Gap + x.Thickness / 2.0 + 1) * s;
        void R(double left, double top, double w, double h)
        {
            if (w <= 0 || h <= 0) return;
            if (x.Outline > 0)
            {
                double o = (x.Outline == 2 ? 0.5 : 1) * s;
                var bo = new Rectangle { Width = w + 2 * o, Height = h + 2 * o, Fill = ol };
                Canvas.SetLeft(bo, left - o); Canvas.SetTop(bo, top - o);
                cv.Children.Insert(0, bo);
            }
            var r = new Rectangle { Width = w, Height = h, Fill = col };
            Canvas.SetLeft(r, left); Canvas.SetTop(r, top);
            cv.Children.Add(r);
        }
        if (x.Style != 6 && len > 0)
        {
            R(c + gap, cy - t / 2, len, t);              // derecha
            R(c - gap - len, cy - t / 2, len, t);        // izquierda
            R(c - t / 2, cy + gap, t, len);              // abajo
            if (!x.TStyle) R(c - t / 2, cy - gap - len, t, len);   // arriba
        }
        if (x.Dot || x.Style == 6) R(c - t / 2, cy - t / 2, t, t);
    }

    // ===================================================================
    //  Teclas
    // ===================================================================
    private Dictionary<string, string> _bindDefaults = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _bindSaved = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _bindEdit = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _bindUser = new(StringComparer.OrdinalIgnoreCase);
    private string _bindFilter = "";

    private void LoadBinds()
    {
        BindsBody.Children.Clear();
        if (!EnsureCs2Account()) { BindsBody.Children.Add(NoCs2(T("bind.none.x"))); return; }
        try
        {
            _bindDefaults = Cs2Binds.Defaults();
            if (_bindDefaults.Count == 0) { BindsBody.Children.Add(NoCs2(T("bind.nodefaults"))); return; }
            _bindUser = Cs2Binds.UserChanges(Cs2Video.Folder730(_vidAcc!));
            _bindSaved = Cs2Binds.Effective(_bindDefaults, _bindUser);
            _bindEdit = new Dictionary<string, string>(_bindSaved, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) { BindsBody.Children.Add(Txt(T("lg.vid.fail", ex.Message), 13.5, "Warn", wrap: true)); return; }
        RenderBinds();
    }

    private StackPanel? _bindList, _bindSave;
    private TextBlock? _bindCaptureText;

    private void RenderBinds()
    {
        BindsBody.Children.Clear();
        if (Cs2AccountPicker(LoadBinds) is { } picker) BindsBody.Children.Add(picker);

        // Tipicos
        var typ = new StackPanel();
        typ.Children.Add(Txt(T("bind.typical"), 15, bold: true));
        typ.Children.Add(Mar(Txt(T("bind.typical.x"), 12.5, "Muted", wrap: true), 0, 2, 0, 12));
        var chips = new WrapPanel();
        foreach (var (key, cmd) in Cs2Binds.Typical)
        {
            var bound = _bindEdit.FirstOrDefault(p => p.Value.Equals(cmd, StringComparison.OrdinalIgnoreCase)).Key;
            var c = cmd;
            var k = key;
            chips.Children.Add(Chip(bound is null ? T(key) : $"{T(key)} · {KeyLabel(bound)}", cmd, (_, _) => StartBindCapture(T(k), name => { SetBind(name, c); }), bound is null ? null : "Accent"));
        }
        typ.Children.Add(chips);
        BindsBody.Children.Add(Card(typ, 10));

        // Lista
        var list = new StackPanel();
        var head = new DockPanel();
        var search = new TextBox { Width = 220, Height = 34, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, Text = _bindFilter, ToolTip = T("bind.search") };
        System.Windows.Automation.AutomationProperties.SetName(search, T("bind.search"));
        var hint = new TextBlock { Text = T("bind.search"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                                   Visibility = _bindFilter.Length == 0 ? Visibility.Visible : Visibility.Collapsed };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        search.TextChanged += (_, _) => { _bindFilter = search.Text; hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; RenderBindList(); };
        var sgrid = new Grid { VerticalAlignment = VerticalAlignment.Top };
        sgrid.Children.Add(search);
        sgrid.Children.Add(hint);
        DockPanel.SetDock(sgrid, Dock.Right);
        head.Children.Add(sgrid);
        var hs = new StackPanel();
        hs.Children.Add(Txt(T("bind.all"), 15, bold: true));
        hs.Children.Add(Mar(Txt(T("bind.all.x"), 12.5, "Muted", wrap: true), 0, 2, 12, 0));
        head.Children.Add(hs);
        list.Children.Add(head);
        _bindCaptureText = Mar(Txt("", 13.5, "Accent", bold: true, wrap: true), 0, 10, 0, 0);
        _bindCaptureText.Visibility = Visibility.Collapsed;
        list.Children.Add(_bindCaptureText);
        _bindList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        list.Children.Add(_bindList);
        BindsBody.Children.Add(Card(list, 14));

        _bindSave = new StackPanel { Orientation = Orientation.Horizontal };
        BindsBody.Children.Add(Card(_bindSave, 14));
        RenderBindList();
    }

    private static readonly string[] BindGroups = ["move", "weapon", "buy", "comm", "ui"];

    private void RenderBindList()
    {
        if (_bindList is null || _bindSave is null) return;
        _bindList.Children.Clear();
        var f = _bindFilter.Trim();
        var rows = _bindEdit
            .Where(p => f.Length == 0 || p.Key.Contains(f, StringComparison.OrdinalIgnoreCase) || p.Value.Contains(f, StringComparison.OrdinalIgnoreCase)
                        || ActionName(p.Value).Contains(f, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var g in BindGroups)
        {
            var inGroup = rows.Where(p => Cs2Binds.Group(p.Value) == g).OrderBy(p => p.Value.StartsWith("slot") ? 0 : 1).ThenBy(p => ActionName(p.Value), StringComparer.CurrentCulture).ToList();
            if (inGroup.Count == 0) continue;
            _bindList.Children.Add(Mar(new TextBlock { Text = T("bind.g." + g).ToUpper(Culture), Style = (Style)FindResource("Overline") }, 0, 14, 0, 4));
            foreach (var (key, cmd) in inGroup) _bindList.Children.Add(BindRow(key, cmd));
        }
        if (rows.Count == 0) _bindList.Children.Add(Mar(Txt(T("bind.nothing"), 13, "Muted"), 0, 10));

        // Guardar
        _bindSave.Children.Clear();
        bool dirty = !Same(_bindEdit, _bindSaved);
        var name = _vidAcc?.Name ?? "";
        var save = Btn(T("bind.save", name), true, async (_, _) => await SaveBindsAsync(false));
        save.IsEnabled = dirty;
        _bindSave.Children.Add(save);
        if (_vidAccounts.Count > 1) _bindSave.Children.Add(Btn(T("cs2tools.all", _vidAccounts.Count), false, async (_, _) => await SaveBindsAsync(true)));
        var discard = Btn(T("bind.discard"), false, (_, _) => { _bindEdit = new(_bindSaved, StringComparer.OrdinalIgnoreCase); RenderBinds(); });
        discard.IsEnabled = dirty;
        _bindSave.Children.Add(discard);
        if (Cs2Video.HasConfigBackup(_vidAcc!))
            _bindSave.Children.Add(Btn(T("bind.undo"), false, async (_, _) =>
            {
                if (!await Confirm(T("nav.sub.binds").ToUpper(Culture), T("bind.undo.t"), T("bind.undo.x"), T("bind.undo"), T("dlg.cancel"))) return;
                if (!await CloseCs2ForConfigAsync()) return;
                try { Cs2Video.RestoreConfig(_vidAcc!); ShowToast(T("bind.undone")); }
                catch (Exception ex) { ShowToast(T("lg.vid.fail", ex.Message)); }
                LoadBinds();
            }));
    }

    private static bool Same(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

    private UIElement BindRow(string key, string cmd)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var pill = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 3, 6, 3), Width = 104, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        pill.SetResourceReference(Border.BackgroundProperty, "Active");
        pill.Child = new TextBlock { Text = KeyLabel(key), FontFamily = (FontFamily)FindResource("Mono"), FontSize = 12.5, TextAlignment = TextAlignment.Center };
        DockPanel.SetDock(pill, Dock.Left);
        dp.Children.Add(pill);

        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(btns, Dock.Right);
        var change = new Button { Style = (Style)FindResource("GhostButton"), Content = T("bind.change"), Height = 30, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(8, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(change, T("bind.change") + ": " + ActionName(cmd));
        change.Click += (_, _) => StartBindCapture(ActionName(cmd), newKey => { _bindEdit.Remove(key); SetBind(newKey, cmd); });
        btns.Children.Add(change);
        var remove = new Button { Style = (Style)FindResource("GhostButton"), Content = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Width = 30, Height = 30, Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0), ToolTip = T("bind.remove") };
        System.Windows.Automation.AutomationProperties.SetName(remove, T("bind.remove") + ": " + KeyLabel(key));
        remove.Click += (_, _) => { _bindEdit.Remove(key); RenderBindList(); };
        btns.Children.Add(remove);
        dp.Children.Add(btns);

        var info = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var name = ActionName(cmd);
        info.Children.Add(Txt(name, 13.5));
        if (name != cmd) info.Children.Add(Mar(new TextBlock { Text = cmd, FontFamily = (FontFamily)FindResource("Mono"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Faint"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 340 }, 10));
        bool mine = !_bindDefaults.TryGetValue(key, out var d) || d != cmd;
        bool pending = !_bindSaved.TryGetValue(key, out var sv) || sv != cmd;
        if (mine || pending)
        {
            var tag = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            tag.SetResourceReference(Border.BackgroundProperty, pending ? "Accent" : "Active");
            var tt = new TextBlock { Text = T(pending ? "bind.pending" : "bind.mine"), FontSize = 10.5, FontWeight = FontWeights.SemiBold };
            tt.SetResourceReference(TextBlock.ForegroundProperty, pending ? "OnAccent" : "Muted");
            tag.Child = tt;
            info.Children.Add(tag);
        }
        dp.Children.Add(info);
        return dp;
    }

    private void SetBind(string key, string cmd)
    {
        if (_bindEdit.TryGetValue(key, out var old) && old != cmd) ShowToast(T("bind.replaced", KeyLabel(key), ActionName(old)));
        _bindEdit[key] = cmd;
        RenderBinds();
    }

    private async Task SaveBindsAsync(bool all)
    {
        var want = new Dictionary<string, string>(_bindEdit, StringComparer.OrdinalIgnoreCase);
        // En las otras cuentas solo se cambian las teclas que se han tocado aqui; el resto de sus binds se respeta
        var changed = _bindSaved.Keys.Concat(want.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(k => !(_bindSaved.TryGetValue(k, out var a) && want.TryGetValue(k, out var b) && a == b)).ToList();
        var acc = _vidAcc!;
        if (await ApplyToAccountsAsync(all, T("bind.what"), a =>
            {
                if (a.Id == acc.Id) { Cs2Binds.Save(a, want); return; }
                var root = Cs2Video.Folder730(a);
                var theirs = Cs2Binds.Effective(_bindDefaults, Cs2Binds.UserChanges(root));
                foreach (var k in changed) { if (want.TryGetValue(k, out var v)) theirs[k] = v; else theirs.Remove(k); }
                Cs2Binds.Save(a, theirs);
            }))
            LoadBinds();
    }

    // ---------------- Capturar tecla ----------------
    private Action<string>? _bindCapture;

    private void StartBindCapture(string what, Action<string> done)
    {
        if (_bindCaptureText is null) return;
        _bindCapture = done;
        _bindCaptureText.Text = T("bind.press", what);
        _bindCaptureText.Visibility = Visibility.Visible;
        _bindCaptureText.BringIntoView();
        PreviewKeyDown += BindCaptureKey;
        // El clic que pulso "Cambiar" no cuenta: se empieza a escuchar el raton despues
        Dispatcher.BeginInvoke(() => { if (_bindCapture is not null) { PreviewMouseDown += BindCaptureMouse; PreviewMouseWheel += BindCaptureWheel; } }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void EndBindCapture(string? key)
    {
        PreviewKeyDown -= BindCaptureKey;
        PreviewMouseDown -= BindCaptureMouse;
        PreviewMouseWheel -= BindCaptureWheel;
        var done = _bindCapture;
        _bindCapture = null;
        if (_bindCaptureText is not null) _bindCaptureText.Visibility = Visibility.Collapsed;
        if (key is not null) done?.Invoke(key);
    }

    private void BindCaptureKey(object s, KeyEventArgs e)
    {
        e.Handled = true;
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        if (k == Key.Escape) { EndBindCapture(null); return; }
        var name = Cs2KeyName(k);
        if (name is null) { ShowToast(T("bind.badkey")); return; }
        EndBindCapture(name);
    }

    private void BindCaptureMouse(object s, MouseButtonEventArgs e)
    {
        e.Handled = true;
        EndBindCapture(e.ChangedButton switch
        {
            MouseButton.Left => "MOUSE1", MouseButton.Right => "MOUSE2", MouseButton.Middle => "MOUSE3",
            MouseButton.XButton1 => "MOUSE4", MouseButton.XButton2 => "MOUSE5", _ => null,
        });
    }

    private void BindCaptureWheel(object s, MouseWheelEventArgs e)
    {
        e.Handled = true;
        EndBindCapture(e.Delta > 0 ? "MWHEELUP" : "MWHEELDOWN");
    }

    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    /// <summary>Nombre de tecla de CS2. Las de simbolos van por posicion fisica (como las nombra CS2, en teclado US).</summary>
    internal static string? Cs2KeyName(Key k)
    {
        if (k is >= Key.A and <= Key.Z) return k.ToString().ToLowerInvariant();
        if (k is >= Key.D0 and <= Key.D9) return ((char)('0' + (k - Key.D0))).ToString();
        if (k is >= Key.F1 and <= Key.F12) return k.ToString();
        var named = k switch
        {
            Key.Space => "SPACE", Key.Tab => "TAB", Key.Enter => "ENTER", Key.Back => "BACKSPACE", Key.CapsLock => "CAPSLOCK",
            Key.LeftShift => "SHIFT", Key.RightShift => "RSHIFT", Key.LeftCtrl => "CTRL", Key.RightCtrl => "RCTRL", Key.LeftAlt => "ALT", Key.RightAlt => "RALT",
            Key.Up => "UPARROW", Key.Down => "DOWNARROW", Key.Left => "LEFTARROW", Key.Right => "RIGHTARROW",
            Key.Insert => "INS", Key.Delete => "DEL", Key.Home => "HOME", Key.End => "END", Key.PageUp => "PGUP", Key.PageDown => "PGDN", Key.Pause => "PAUSE",
            Key.NumPad0 => "KP_INS", Key.NumPad1 => "KP_END", Key.NumPad2 => "KP_DOWNARROW", Key.NumPad3 => "KP_PGDN", Key.NumPad4 => "KP_LEFTARROW",
            Key.NumPad5 => "KP_5", Key.NumPad6 => "KP_RIGHTARROW", Key.NumPad7 => "KP_HOME", Key.NumPad8 => "KP_UPARROW", Key.NumPad9 => "KP_PGUP",
            Key.Decimal => "KP_DEL", Key.Divide => "KP_SLASH", Key.Multiply => "KP_MULTIPLY", Key.Subtract => "KP_MINUS", Key.Add => "KP_PLUS",
            _ => null,
        };
        if (named is not null) return named;
        uint sc = MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(k), 0);
        return sc switch
        {
            0x29 => "`", 0x0C => "-", 0x0D => "=", 0x1A => "[", 0x1B => "]", 0x2B => "\\", 0x27 => "SEMICOLON", 0x28 => "'",
            0x33 => ",", 0x34 => ".", 0x35 => "/", 0x56 => "\\",
            _ => null,
        };
    }

    private static string KeyLabel(string key) => key switch
    {
        "MOUSE1" => T("key.m1"), "MOUSE2" => T("key.m2"), "MOUSE3" => T("key.m3"), "MOUSE4" => T("key.m4"), "MOUSE5" => T("key.m5"),
        "MWHEELUP" => T("key.wup"), "MWHEELDOWN" => T("key.wdown"), "SPACE" => T("key.space"),
        _ => key.Length == 1 ? key.ToUpperInvariant() : key,
    };

    private static readonly Dictionary<string, string> ActionKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["+forward"] = "act.forward", ["+back"] = "act.back", ["+left"] = "act.left", ["+right"] = "act.right", ["+moveleft"] = "act.left", ["+moveright"] = "act.right",
        ["+jump"] = "act.jump", ["+duck"] = "act.duck", ["+sprint"] = "act.walk", ["+speed"] = "act.walk",
        ["+attack"] = "act.attack", ["+attack2"] = "act.attack2", ["+reload"] = "act.reload", ["+use"] = "act.use", ["drop"] = "act.drop",
        ["lastinv"] = "act.lastinv", ["invnext"] = "act.invnext", ["invprev"] = "act.invprev", ["+lookatweapon"] = "act.inspect", ["switchhands"] = "act.hands",
        ["buymenu"] = "act.buymenu", ["autobuy"] = "act.autobuy", ["rebuy"] = "act.rebuy", ["sellbackall"] = "act.sellback",
        ["+showscores"] = "act.scores", ["toggleconsole"] = "act.console", ["messagemode"] = "act.chat", ["messagemode2"] = "act.teamchat",
        ["+voicerecord"] = "act.voice", ["player_ping"] = "act.ping", ["+radialradio"] = "act.radio", ["+radialradio2"] = "act.radio2", ["radio"] = "act.radio",
        ["+spray_menu"] = "act.spray", ["teammenu"] = "act.team", ["cancelselect"] = "act.menu", ["show_loadout_toggle"] = "act.loadout",
        ["cs_quit_prompt"] = "act.quit", ["jpeg"] = "act.screenshot", ["r_cleardecals"] = "bind.t.decals", ["sv_rethrow_last_grenade"] = "act.rethrow",
        ["buyammo1"] = "act.ammo1", ["buyammo2"] = "act.ammo2", ["slot3"] = "act.knife", ["slot1"] = "act.primary", ["slot2"] = "act.secondary",
        ["slot4"] = "act.grenades", ["slot5"] = "act.bomb", ["slot6"] = "act.he", ["slot7"] = "act.flash", ["slot8"] = "act.smoke", ["slot9"] = "act.decoy",
        ["slot10"] = "act.molotov", ["slot11"] = "act.zeus", ["slot12"] = "act.healthshot",
    };

    internal static string ActionName(string cmd)
    {
        var c = cmd.Trim();
        if (ActionKeys.TryGetValue(c, out var key)) return T(key);
        foreach (var (k, typ) in Cs2Binds.Typical) if (typ.Equals(c, StringComparison.OrdinalIgnoreCase)) return T(k);
        if (Cs2Binds.ChatText(c) is { } chat) return T("act.say", chat);
        if (c.StartsWith("buy ", StringComparison.OrdinalIgnoreCase) && !c.Contains(';')) return T("act.buy", c[4..].Trim());
        return c;
    }

    // ===================================================================
    //  Autoexec
    // ===================================================================
    private string _axSaved = "";
    private TextBox? _axBox;
    private StackPanel? _axWarn, _axBtns;

    /// <summary>Comandos de CS:GO que CS2 ya no tiene (en el autoexec no hacen nada o dan error en consola).</summary>
    internal static readonly string[] AxObsolete =
        ["cl_interp", "cl_interp_ratio", "cl_cmdrate", "cl_updaterate", "cl_lagcompensation", "cl_bobamt_lat", "cl_bobamt_vert", "cl_bobcycle",
         "mat_monitorgamma", "cl_forcepreload", "cl_disablehtmlmotd", "cl_autohelp", "gameinstructor_enable", "cl_showhelp", "r_dynamic",
         "cl_crosshairsize", "cl_crosshairthickness", "cl_crosshairgap", "rate", "net_graph", "cl_righthand", "viewmodel_recoil"];

    internal static List<string> AxObsoleteIn(string text) =>
        [.. text.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Split("//")[0].Trim())
            .Where(l => l.Length > 0)
            .Select(l => l.Split([' ', '\t'], 2)[0].Trim('"'))
            .Where(cmd => AxObsolete.Contains(cmd, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    private void LoadAutoexec()
    {
        AutoexecBody.Children.Clear();
        var file = Cs2Autoexec.FilePath();
        if (file is null) { AutoexecBody.Children.Add(NoCs2(T("ax.none.x"))); return; }
        try { _axSaved = Cs2Autoexec.Read(file); }
        catch (Exception ex) { AutoexecBody.Children.Add(Txt(T("lg.vid.fail", ex.Message), 13.5, "Warn", wrap: true)); return; }
        EnsureCs2Account();

        // Estado: archivo y +exec en las cuentas
        var st = new StackPanel();
        st.Children.Add(Txt(File.Exists(file) ? T("ax.exists") : T("ax.missing"), 15, bold: true));
        st.Children.Add(Mar(new TextBlock { Text = file, FontFamily = (FontFamily)FindResource("Mono"), FontSize = 11.5, Foreground = (Brush)FindResource("Faint"), TextWrapping = TextWrapping.Wrap }, 0, 4, 0, 10));
        var launch = new WrapPanel();
        var missing = new List<string>();
        foreach (var a in _vidAccounts)
        {
            bool on;
            try { on = Cs2Launch.Has(Cs2Launch.Read(a), Cs2Autoexec.Launch); }
            catch { continue; }
            if (!on) missing.Add(a.Name);
            var tag = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 8, 6) };
            tag.SetResourceReference(Border.BackgroundProperty, "Active");
            var tt = new TextBlock { Text = $"{a.Name}: {(on ? T("ax.on") : T("ax.off"))}", FontSize = 12 };
            tt.SetResourceReference(TextBlock.ForegroundProperty, on ? "Good" : "Warn");
            tag.Child = tt;
            launch.Children.Add(tag);
        }
        st.Children.Add(launch);
        st.Children.Add(Mar(Txt(missing.Count == 0 ? T("ax.launch.ok") : T("ax.launch.need", string.Join(", ", missing)), 12.5, "Muted", wrap: true), 0, 2, 0, 0));
        if (missing.Count > 0)
            st.Children.Add(Mar(Btn(T("ax.launch.go"), false, (_, _) => NavVideo.IsChecked = true), 0, 10, 0, 0));
        AutoexecBody.Children.Add(Card(st, 0));

        // Editor
        var ed = new StackPanel();
        ed.Children.Add(Txt(T("ax.editor"), 15, bold: true));
        ed.Children.Add(Mar(Txt(T("ax.editor.x"), 12.5, "Muted", wrap: true), 0, 2, 0, 10));
        _axBox = new TextBox
        {
            AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.NoWrap, Height = 260, Padding = new Thickness(10, 8, 10, 8),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = (FontFamily)FindResource("Mono"), FontSize = 12.5, Text = _axSaved, VerticalContentAlignment = VerticalAlignment.Top,
        };
        System.Windows.Automation.AutomationProperties.SetName(_axBox, T("ax.editor"));
        _axBox.TextChanged += (_, _) => RefreshAutoexec();
        ed.Children.Add(_axBox);
        var snippets = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var sn in Cs2Autoexec.Snippets)
        {
            var line = sn;
            snippets.Children.Add(Chip(sn, T("ax.sn." + sn.Split(' ')[0]), (_, _) =>
            {
                var head = line.Split(' ')[0];
                var lines = _axBox.Text.Replace("\r\n", "\n").Split('\n').ToList();
                int i = lines.FindIndex(l => l.Trim().Split([' ', '\t'], 2)[0].Equals(head, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) lines[i] = line; else { if (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1); lines.Add(line); }
                _axBox.Text = string.Join("\n", lines);
            }));
        }
        ed.Children.Add(snippets);
        _axWarn = new StackPanel();
        ed.Children.Add(_axWarn);
        AutoexecBody.Children.Add(Card(ed, 14));

        _axBtns = new StackPanel { Orientation = Orientation.Horizontal };
        AutoexecBody.Children.Add(Card(_axBtns, 14));
        RefreshAutoexec();
    }

    private void RefreshAutoexec()
    {
        if (_axBox is null || _axWarn is null || _axBtns is null) return;
        _axWarn.Children.Clear();
        var old = AxObsoleteIn(_axBox.Text);
        if (old.Count > 0)
        {
            _axWarn.Children.Add(Mar(Txt(T("ax.old"), 13, "Warn", bold: true, wrap: true), 0, 14, 0, 6));
            var wp = new WrapPanel();
            foreach (var cmd in old)
            {
                var c = cmd;
                wp.Children.Add(Chip("× " + c, T("ax.old.click"), (_, _) =>
                {
                    _axBox.Text = string.Join("\n", _axBox.Text.Replace("\r\n", "\n").Split('\n')
                        .Where(l => !l.Split("//")[0].Trim().Split([' ', '\t'], 2)[0].Trim('"').Equals(c, StringComparison.OrdinalIgnoreCase)));
                }, "Warn"));
            }
            _axWarn.Children.Add(wp);
        }
        _axBtns.Children.Clear();
        bool dirty = _axBox.Text.Replace("\r\n", "\n").TrimEnd('\n') != _axSaved;
        var save = Btn(T("ax.save"), true, (_, _) =>
        {
            try
            {
                Cs2Autoexec.Save(_axBox.Text);
                Logger.Ok(T("lg.ax.saved"));
                ShowToast(T(_axBox.Text.Trim().Length == 0 ? "ax.deleted" : "ax.saved"));
            }
            catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); }
            LoadAutoexec();
        });
        save.IsEnabled = dirty;
        _axBtns.Children.Add(save);
        var discard = Btn(T("bind.discard"), false, (_, _) => _axBox.Text = _axSaved);
        discard.IsEnabled = dirty;
        _axBtns.Children.Add(discard);
        _axBtns.Children.Add(Btn(T("ax.folder"), false, (_, _) => { if (Cs2Autoexec.CfgDir() is { } d) OpenUnelevated(d); }));
    }
}
