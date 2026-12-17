using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Pide el nombre de usuario: tras la activacion, en PCs ya activados que no lo tienen, y al cambiarlo en Ajustes.</summary>
public sealed class UserWindow : GateWindow
{
    private readonly TextBox _name;
    private readonly Border _box;
    private readonly TextBlock _count = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly StrokeIcon _tick = new() { Data = "M4 10.5l4 4 8-9", Width = 24, Height = 24, Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Hidden };
    private readonly Button _go;
    private bool _busy;

    public UserWindow() : base(UserAccount.Exists && !Demo ? 0 : 2, T("usr.title"), T("usr.sub"))
    {
        _name = new TextBox
        {
            MaxLength = 20, FontSize = 26, FontWeight = FontWeights.SemiBold, Text = Demo ? "" : UserAccount.Name ?? "",
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0),
        };
        // Sin el marco de la plantilla normal: el marco es el de la caja de fuera
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        _name.Template = new ControlTemplate(typeof(TextBox)) { VisualTree = host };
        System.Windows.Automation.AutomationProperties.SetName(_name, T("usr.title"));
        _name.SetResourceReference(ForegroundProperty, "Ink");
        _name.SetResourceReference(TextBox.CaretBrushProperty, "Accent");
        _tick.SetResourceReference(StrokeIcon.StrokeProperty, "Good");
        _count.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var line = new DockPanel();
        DockPanel.SetDock(_tick, Dock.Right); line.Children.Add(_tick);
        DockPanel.SetDock(_count, Dock.Right); line.Children.Add(_count);
        line.Children.Add(_name);
        _box = new Border { Height = 68, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2), Padding = new Thickness(16, 0, 16, 0), Child = line, Cursor = Cursors.IBeam };
        _box.SetResourceReference(Border.BackgroundProperty, "Seg");
        _box.MouseLeftButtonDown += (_, e) => { _name.Focus(); e.Handled = true; };
        Form.Children.Add(_box);

        Form.Children.Add(new TextBlock { Text = T("usr.rules"), Style = (Style)FindResource("Sub"), FontSize = 13, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap });
        Form.Children.Add(Msg);
        _go = new Button { Content = T("usr.btn"), Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(0, 8, 0, 0), IsEnabled = false, Height = 44 };
        _go.Click += (_, _) => Save();
        Form.Children.Add(_go);

        _name.TextChanged += (_, _) => Check();
        _name.KeyDown += (_, e) => { if (e.Key == Key.Enter && _go.IsEnabled) Save(); };
        Check();
        Loaded += (_, _) => { _name.Focus(); _name.SelectAll(); };
    }

    private void Check()
    {
        bool ok = UserAccount.IsValid(_name.Text);
        _go.IsEnabled = !_busy && ok;
        _count.Text = $"{_name.Text.Length}/20";
        if (ok && _tick.Visibility != Visibility.Visible) _tick.Build();
        _tick.Visibility = ok ? Visibility.Visible : Visibility.Hidden;
        _box.SetResourceReference(Border.BorderBrushProperty, "Accent");
        Msg.Text = "";
    }

    private async void Save()
    {
        if (_busy) return;
        _busy = true;
        _go.IsEnabled = _name.IsEnabled = false;
        ShowMsg(T("usr.checking"), "Muted");
        UserAccount.Result r;
        try
        {
            if (Demo) { await Task.Delay(700); r = UserAccount.Result.Ok; }
            else r = await UserAccount.SetAsync(_name.Text);
        }
        catch (Exception ex) { Logger.Error("USER: " + ex.Message); Fail(ex.Message); return; }
        if (r is UserAccount.Result.Ok or UserAccount.Result.Offline)
        {
            _box.SetResourceReference(Border.BorderBrushProperty, "Good");
            ShowMsg(T(r == UserAccount.Result.Ok ? "usr.ok" : "usr.offline"), "Good");
            await Task.Delay(r == UserAccount.Result.Ok ? 900 : 2500);
            if (IsVisible) DialogResult = true;
            return;
        }
        Fail(T(r switch { UserAccount.Result.Taken => "usr.taken", UserAccount.Result.TooMany => "usr.rate", _ => "usr.rules" }));
    }

    private void Fail(string msg)
    {
        _busy = false;
        _name.IsEnabled = true;
        Check();
        _box.SetResourceReference(Border.BorderBrushProperty, "Error");
        Shake(_box);
        ShowMsg(msg, "Error");
        _name.Focus(); _name.SelectAll();
    }
}
