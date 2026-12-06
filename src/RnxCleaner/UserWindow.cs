using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Pide el nombre de usuario: tras la activacion, en PCs ya activados que no lo tienen, y al cambiarlo en Ajustes.</summary>
public sealed class UserWindow : Window
{
    private readonly TextBox _name;
    private readonly TextBlock _msg;
    private readonly Button _go;
    private bool _busy;

    public UserWindow()
    {
        Title = "RNX Cache Cleaner";
        Width = 520; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/rnx.ico")); } catch { }
        SetResourceReference(BackgroundProperty, "Sheet");
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = (FontFamily)FindResource("UiFont");

        var root = new StackPanel { Margin = new Thickness(36, 32, 36, 30) };

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 22) };
        var logo = new Path { Data = (Geometry)FindResource("LogoGeometry"), Stretch = Stretch.Uniform, Width = 30, Height = 30, Margin = new Thickness(0, 0, 12, 0) };
        logo.SetResourceReference(Shape.FillProperty, "Accent");
        head.Children.Add(logo);
        head.Children.Add(new TextBlock { Text = "RNX Cache Cleaner", FontWeight = FontWeights.Bold, FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(head);

        root.Children.Add(new TextBlock { Text = T("usr.title"), Style = (Style)FindResource("H1"), FontSize = 24 });
        root.Children.Add(new TextBlock { Text = T("usr.sub"), Style = (Style)FindResource("Sub"), FontSize = 14, Margin = new Thickness(0, 6, 0, 22), TextWrapping = TextWrapping.Wrap });

        _name = new TextBox
        {
            MaxLength = 20, FontSize = 22, FontWeight = FontWeights.SemiBold, Text = UserAccount.Name ?? "",
            Padding = new Thickness(12, 9, 12, 9), BorderThickness = new Thickness(1),
        };
        _name.SetResourceReference(BackgroundProperty, "Scope");
        _name.SetResourceReference(ForegroundProperty, "Ink");
        _name.SetResourceReference(BorderBrushProperty, "Edge");
        _name.SetResourceReference(TextBox.CaretBrushProperty, "Accent");
        _name.TextChanged += (_, _) => Check();
        _name.KeyDown += (_, e) => { if (e.Key == Key.Enter && _go!.IsEnabled) Save(); };
        root.Children.Add(_name);

        root.Children.Add(new TextBlock { Text = T("usr.rules"), Style = (Style)FindResource("Sub"), FontSize = 12.5, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap });
        _msg = new TextBlock { FontSize = 13, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, MinHeight = 18 };
        root.Children.Add(_msg);

        _go = new Button { Content = T("usr.btn"), Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(0, 12, 0, 0), IsEnabled = false, Height = 42 };
        _go.Click += (_, _) => Save();
        root.Children.Add(_go);

        Content = root;
        Check();
        Loaded += (_, _) => { _name.Focus(); _name.SelectAll(); };
    }

    private void Check()
    {
        if (_go is null) return;
        _go.IsEnabled = !_busy && UserAccount.IsValid(_name.Text);
        _msg.Text = "";
    }

    private void ShowMsg(string text, string brush)
    {
        _msg.Text = text;
        _msg.SetResourceReference(TextBlock.ForegroundProperty, brush);
    }

    private async void Save()
    {
        if (_busy) return;
        _busy = true;
        _go.IsEnabled = _name.IsEnabled = false;
        ShowMsg(T("usr.checking"), "Muted");
        UserAccount.Result r;
        try { r = await UserAccount.SetAsync(_name.Text); }
        catch (Exception ex) { Logger.Error("USER: " + ex.Message); _busy = false; _name.IsEnabled = true; Check(); ShowMsg(ex.Message, "Error"); return; }
        if (r is UserAccount.Result.Ok or UserAccount.Result.Offline)
        {
            ShowMsg(T(r == UserAccount.Result.Ok ? "usr.ok" : "usr.offline"), "Accent");
            await Task.Delay(r == UserAccount.Result.Ok ? 600 : 2500);
            if (IsVisible) DialogResult = true;
            return;
        }
        _busy = false;
        _name.IsEnabled = true;
        Check();
        ShowMsg(T(r switch { UserAccount.Result.Taken => "usr.taken", UserAccount.Result.TooMany => "usr.rate", _ => "usr.rules" }), "Error");
        _name.Focus(); _name.SelectAll();
    }
}
