using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Pantalla de activacion: el codigo de 6 digitos (el general o el de admin) o una invitacion de un solo uso.
/// Desde la 5.8.0 lo comprueba el servidor. Tambien sale cuando un admin da de baja el PC o pasa demasiado sin conectar.
/// </summary>
public sealed class ActivationWindow : GateWindow
{
    private readonly TextBox _code;
    private readonly TextBox _invite;
    private readonly Button _mode;
    private bool _inviteMode;
    private readonly Button _go;
    private readonly Grid _cells = new() { Height = 68 };
    private readonly Border[] _cell = new Border[6];
    private readonly TextBlock[] _digit = new TextBlock[6];
    private string _shown = "";
    private bool _busy;

    /// <param name="reason">Por que vuelve a salir: "admin" (dado de baja), "idle" (dias sin conectar) o "stale" (sin poder comprobar).</param>
    public ActivationWindow(string? reason = null) : base(reason is null ? 1 : 0, T("act.title"), T("act.sub"))
    {
        // Seis casillas dibujadas; lo que recibe el teclado es una caja transparente encima
        for (int i = 0; i < 6; i++)
        {
            _cells.ColumnDefinitions.Add(new ColumnDefinition());
            _digit[i] = new TextBlock { FontSize = 32, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)FindResource("Display"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _cell[i] = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2), Margin = new Thickness(i == 0 ? 0 : 5, 0, i == 5 ? 0 : 5, 0), Child = _digit[i] };
            _cell[i].SetResourceReference(Border.BackgroundProperty, "Seg");
            Grid.SetColumn(_cell[i], i);
            _cells.Children.Add(_cell[i]);
        }
        _code = new TextBox { MaxLength = 6, Opacity = 0, Cursor = Cursors.IBeam, BorderThickness = new Thickness(0) };
        System.Windows.Automation.AutomationProperties.SetName(_code, T("act.sub"));
        Grid.SetColumnSpan(_code, 6);
        _cells.Children.Add(_code);
        Form.Children.Add(_cells);

        // Invitacion: 8 letras y numeros (XXXX-XXXX)
        _invite = new TextBox { MaxLength = 9, CharacterCasing = CharacterCasing.Upper, FontSize = 26, Height = 68, Visibility = Visibility.Collapsed,
                                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas") };
        System.Windows.Automation.AutomationProperties.SetName(_invite, T("act.invite"));
        _invite.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
        _invite.TextChanged += (_, _) => { if (!_busy) ShowMsg("", "Muted"); if (_go is not null) _go.IsEnabled = !_busy && InviteCode.Length == 8; };
        Form.Children.Add(_invite);
        _mode = new Button { Content = T("act.invite"), Style = (Style)FindResource("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), FontSize = 13 };
        _mode.Click += (_, _) => SetMode(!_inviteMode);
        Form.Children.Add(_mode);

        Form.Children.Add(Msg);
        _go = new Button { Content = T("act.btn"), Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(0, 8, 0, 0), IsEnabled = false, Height = 44 };
        _go.Click += (_, _) => TryActivate();
        _invite.KeyDown += (_, e) => { if (e.Key == Key.Enter && _go.IsEnabled) TryActivate(); };
        Form.Children.Add(_go);

        // Contacto para pedir el codigo
        Form.Children.Add(new TextBlock { Text = T("act.contact.x"), Style = (Style)FindResource("Sub"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 26, 0, 6) });
        Form.Children.Add(ContactRow("Discord", Activation.Discord));
        if (Activation.Email.Length > 0) Form.Children.Add(ContactRow(T("act.mail"), Activation.Email));

        _code.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        _code.PreviewKeyDown += (_, e) => { if (e.Key == Key.Space) e.Handled = true; };
        _code.TextChanged += (_, _) => { ShowMsg("", "Muted"); Draw(); if (_go.IsEnabled) TryActivate(); };
        _code.SelectionChanged += (_, _) => { if (_code.SelectionLength == 0 && _code.CaretIndex != _code.Text.Length) _code.CaretIndex = _code.Text.Length; };
        _code.GotKeyboardFocus += (_, _) => Draw();
        _code.LostKeyboardFocus += (_, _) => Draw();
        DataObject.AddPastingHandler(_code, (_, e) =>
        {
            e.CancelCommand();
            if (!_code.IsReadOnly && e.DataObject.GetData(DataFormats.UnicodeText) is string t) _code.Text = new string(t.Where(char.IsDigit).Take(6).ToArray());
        });

        Draw();
        if (!Activation.Available && !Demo) { _code.IsEnabled = false; ShowMsg(T("act.unavailable"), "Error"); }
        else if (Activation.LockSeconds > 0 && !Demo) _ = UnlockLaterAsync();
        else if (reason is not null)
            ShowMsg(reason switch { "admin" => T("act.why.admin"), "idle" => T("act.why.idle", Online.Last?.OfflineDays ?? 30), _ => T("act.why.stale", Online.Last?.OfflineDays ?? 30) }, "Error");
        Loaded += (_, _) => _code.Focus();
    }

    private string Digits => new(_code.Text.Where(char.IsDigit).ToArray());
    private string InviteCode => new(_invite.Text.Where(char.IsAsciiLetterOrDigit).ToArray());

    private void SetMode(bool invite)
    {
        _inviteMode = invite;
        _cells.Visibility = invite ? Visibility.Collapsed : Visibility.Visible;
        _invite.Visibility = invite ? Visibility.Visible : Visibility.Collapsed;
        _mode.Content = T(invite ? "act.usecode" : "act.invite");
        ShowMsg("", "Muted");
        _go.IsEnabled = invite ? InviteCode.Length == 8 && !_busy : Digits.Length == 6 && !_busy;
        (invite ? (Control)_invite : _code).Focus();
    }

    /// <summary>Pinta las casillas; la cifra nueva entra desde abajo.</summary>
    private void Draw(string? edge = null)
    {
        if (_busy && edge is null) return;   // el verde o el rojo del resultado se quedan
        var d = Digits;
        for (int i = 0; i < 6; i++)
        {
            var was = i < _shown.Length ? _shown[i] : ' ';
            _digit[i].Text = i < d.Length ? d[i].ToString() : "";
            if (i < d.Length && d[i] != was) Motion.SlideIn(_digit[i], 0, 14, 220);
            _cell[i].SetResourceReference(Border.BorderBrushProperty, edge ?? (i < d.Length || (i == d.Length && _code.IsKeyboardFocused) ? "Accent" : "Seg"));
        }
        _shown = d;
        if (!_inviteMode) _go.IsEnabled = !_busy && d.Length == 6 && (Demo || Activation.LockSeconds == 0);
    }

    private FrameworkElement ContactRow(string label, string value)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var copy = new Button { Content = T("gate.copy"), Style = (Style)FindResource("GhostButton"), Height = 30, Padding = new Thickness(12, 0, 12, 0), FontSize = 12.5 };
        System.Windows.Automation.AutomationProperties.SetName(copy, T("gate.copy") + " " + label);
        copy.Click += (_, _) => { try { Clipboard.SetText(value); Motion.Flash(copy, T("copied")); } catch { } };
        DockPanel.SetDock(copy, Dock.Right);
        row.Children.Add(copy);
        row.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Sub"), FontSize = 13.5, Width = 76, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = value, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        return row;
    }

    private async void TryActivate()
    {
        if (_busy) return;
        _busy = true;
        _go.IsEnabled = false;
        string code = _inviteMode ? InviteCode : Digits;
        _code.IsReadOnly = _invite.IsReadOnly = true;
        ShowMsg(T("act.checking"), "Muted");
        Online.Result r; Online.State? st = null;
        if (Demo) r = code == "123456" ? Online.Result.Ok : Online.Result.Wrong;
        else (r, st) = await Online.ActivateAsync(code);
        FrameworkElement box = _inviteMode ? _invite : _cells;
        if (r == Online.Result.Ok)
        {
            if (!_inviteMode) Draw("Good");
            ShowMsg(T(st?.Admin == true ? "act.ok.admin" : "act.ok"), "Good");
            Logger.Info("ACTIVATION: activated" + (st?.Admin == true ? " (admin)" : _inviteMode ? " (invite)" : ""));
            await Task.Delay(st?.Admin == true ? 1600 : 900);
            if (IsVisible) DialogResult = true;
            return;
        }
        if (r == Online.Result.Wrong) Activation.CountFail();
        if (!_inviteMode) Draw("Error");
        Shake(box);
        bool locked = !Demo && Activation.LockSeconds > 0;
        var msg = locked ? T("act.locked", Activation.LockSeconds) : r switch
        {
            Online.Result.Revoked => T("act.why.admin"),
            Online.Result.Offline => T("act.offline"),
            Online.Result.TooMany => T("act.rate"),
            Online.Result.NotConfigured or Online.Result.Failed => T("act.server"),
            _ => T(_inviteMode ? "act.invite.wrong" : "act.wrong"),
        };
        ShowMsg(msg, "Error");
        // Breve pausa entre intentos; luego se vacian las casillas y el aviso se queda
        await Task.Delay(1500);
        _code.IsReadOnly = _invite.IsReadOnly = false;
        _busy = false;
        if (r is Online.Result.Wrong) { _code.Text = ""; _invite.Text = ""; }
        else Draw();
        _go.IsEnabled = _inviteMode ? InviteCode.Length == 8 : Digits.Length == 6;
        Msg.Text = msg;
        Msg.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        (_inviteMode ? (Control)_invite : _code).Focus();
        if (locked) _ = UnlockLaterAsync();
    }

    private async Task UnlockLaterAsync()
    {
        _code.IsReadOnly = true;
        while (Activation.LockSeconds > 0)
        {
            Msg.Text = T("act.locked", Activation.LockSeconds);
            Msg.SetResourceReference(TextBlock.ForegroundProperty, "Error");
            await Task.Delay(1000);
        }
        _code.IsReadOnly = false;
        Msg.Text = "";
        Draw();
    }
}
