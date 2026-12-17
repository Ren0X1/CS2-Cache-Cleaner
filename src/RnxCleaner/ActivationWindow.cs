using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Pantalla de activacion de primer uso: pide el codigo de 6 digitos que da el administrador.</summary>
public sealed class ActivationWindow : GateWindow
{
    private readonly TextBox _code;
    private readonly Button _go;
    private readonly Grid _cells = new() { Height = 68 };
    private readonly Border[] _cell = new Border[6];
    private readonly TextBlock[] _digit = new TextBlock[6];
    private string _shown = "";
    private bool _busy;

    public ActivationWindow() : base(1, T("act.title"), T("act.sub"))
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

        Form.Children.Add(Msg);
        _go = new Button { Content = T("act.btn"), Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(0, 8, 0, 0), IsEnabled = false, Height = 44 };
        _go.Click += (_, _) => TryActivate();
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
        Loaded += (_, _) => _code.Focus();
    }

    private string Digits => new(_code.Text.Where(char.IsDigit).ToArray());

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
        _go.IsEnabled = !_busy && d.Length == 6 && (Demo || Activation.LockSeconds == 0);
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
        var r = Demo ? Digits == "123456" ? Activation.Result.Ok : Activation.Result.Wrong : Activation.TryActivate(Digits);
        if (r == Activation.Result.Ok)
        {
            _code.IsReadOnly = true;
            Draw("Good");
            ShowMsg(T("act.ok"), "Good");
            await Task.Delay(900);
            if (IsVisible) DialogResult = true;
            return;
        }
        Draw("Error");
        Shake(_cells);
        if (r == Activation.Result.Unavailable) { ShowMsg(T("act.unavailable"), "Error"); return; }
        bool locked = !Demo && Activation.LockSeconds > 0;
        var msg = locked ? T("act.locked", Activation.LockSeconds) : T("act.wrong");
        ShowMsg(msg, "Error");
        // Breve pausa entre intentos; luego se vacian las casillas y el aviso se queda
        _code.IsReadOnly = true;
        await Task.Delay(1500);
        _code.IsReadOnly = false;
        _busy = false;
        _code.Text = "";
        Msg.Text = msg;
        Msg.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        _code.Focus();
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
