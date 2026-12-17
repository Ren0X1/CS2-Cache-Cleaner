using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Ventana de primer uso: a la izquierda el logo, que se dibuja al abrir, y los dos pasos; a la derecha el formulario.
/// La usan la activacion y el nombre de usuario.
/// </summary>
public abstract class GateWindow : Window
{
    /// <summary>Solo para ensenar las ventanas en desarrollo: no activan ni guardan nada.</summary>
    internal static bool Demo;

    protected readonly StackPanel Form = new() { VerticalAlignment = VerticalAlignment.Center };
    protected readonly TextBlock Msg = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, MinHeight = 36, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Path _logo;

    /// <param name="step">Paso actual (1 o 2); 0 si no es el primer uso.</param>
    protected GateWindow(int step, string title, string sub)
    {
        if (Motion.Levels.Contains(App.Shared.UiMotion)) Motion.Level = App.Shared.UiMotion;
        Title = "RNX Cache Cleaner";
        Width = 860; Height = 540;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 48, ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/rnx.ico")); } catch { }
        SetResourceReference(BackgroundProperty, "Sheet");
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = (FontFamily)FindResource("UiFont");

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        // Lado del logo
        var side = new Grid { ClipToBounds = true };
        side.SetResourceReference(Panel.BackgroundProperty, "Accent");
        _logo = new Path { Data = (Geometry)FindResource("LogoGeometry"), Stretch = Stretch.Uniform, Width = 190, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 62, 0, 0) };
        _logo.SetResourceReference(Shape.StrokeProperty, "OnAccent");
        _logo.Fill = ((SolidColorBrush)FindResource("OnAccent")).Clone();
        side.Children.Add(_logo);

        var foot = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(32, 0, 24, 32) };
        foot.Children.Add(OnSide("RNX Cache Cleaner", 20, FontWeights.Bold));
        foot.Children.Add(step == 0 ? OnSide(T("gate.version", Updater.Current), 13.5, FontWeights.Normal) : Steps(step));
        side.Children.Add(foot);
        root.Children.Add(side);

        // Formulario
        var right = new Grid();
        Grid.SetColumn(right, 1);
        var close = new Button { Content = "\uE8BB", Style = (Style)FindResource("CloseButton"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(close, T("gate.close"));
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        close.Click += (_, _) => Close();
        Form.Margin = new Thickness(48, 24, 48, 24);
        Form.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("H1"), FontSize = 30, TextWrapping = TextWrapping.Wrap });
        Form.Children.Add(new TextBlock { Text = sub, Style = (Style)FindResource("Sub"), FontSize = 14, Margin = new Thickness(0, 8, 0, 24), TextWrapping = TextWrapping.Wrap });
        right.Children.Add(Form);
        right.Children.Add(close);
        root.Children.Add(right);

        var edge = new Border { BorderThickness = new Thickness(1), Child = root };
        edge.SetResourceReference(Border.BorderBrushProperty, "Edge");
        Content = edge;
        Loaded += (_, _) =>
        {
            DrawLogo();
            double d = 60;
            foreach (UIElement c in Form.Children) { Motion.SlideIn(c, 0, 14, 320, d); d += 45; }
        };
    }

    private static TextBlock OnSide(string text, double size, FontWeight w)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = w, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
        return t;
    }

    private static UIElement Steps(int step)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        string[] names = [T("act.title"), T("usr.title")];
        for (int i = 1; i <= 2; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
            var box = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.5), Margin = new Thickness(0, 0, 10, 0) };
            box.SetResourceReference(Border.BorderBrushProperty, "OnAccent");
            if (i < step)
            {
                var tick = new StrokeIcon { Data = "M4 10.5l4 4 8-9", Width = 16, Height = 16 };
                tick.SetResourceReference(StrokeIcon.StrokeProperty, "OnAccent");
                tick.Loaded += (_, _) => tick.Build();
                box.Child = tick;
            }
            else
            {
                var n = new TextBlock { Text = i.ToString(), FontSize = 12, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                n.SetResourceReference(TextBlock.ForegroundProperty, i == step ? "Accent" : "OnAccent");
                if (i == step) box.SetResourceReference(Border.BackgroundProperty, "OnAccent");
                box.Child = n;
            }
            row.Children.Add(box);
            var t = OnSide(names[i - 1], 14, i == step ? FontWeights.Bold : FontWeights.Normal);
            t.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(t);
            sp.Children.Add(row);
        }
        return sp;
    }

    /// <summary>El contorno del logo se traza y despues se rellena.</summary>
    private void DrawLogo()
    {
        if (!Motion.On) return;
        const double len = 900;   // de sobra para todo el contorno, en grosores de trazo
        _logo.StrokeDashArray = [len, len];
        Motion.From(_logo, Shape.StrokeDashOffsetProperty, len, 1700, 0, new SineEase { EasingMode = EasingMode.EaseInOut });
        _logo.Fill.BeginAnimation(Brush.OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            Duration = Motion.Ms(1600),
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)),
                new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0.6)),
                new LinearDoubleKeyFrame(1, KeyTime.FromPercent(1)),
            },
        });
    }

    protected void ShowMsg(string text, string brush)
    {
        Msg.Text = text;
        Msg.SetResourceReference(TextBlock.ForegroundProperty, brush);
        if (text.Length > 0) Motion.SlideIn(Msg, 0, 6, 200);
    }

    /// <summary>Sacudida corta: lo escrito no vale.</summary>
    protected static void Shake(UIElement e)
    {
        if (!Motion.On) return;
        var t = new TranslateTransform();
        e.RenderTransform = t;
        Motion.From(t, TranslateTransform.XProperty, -12, 480, 0, new ElasticEase { Oscillations = 3, Springiness = 4, EasingMode = EasingMode.EaseOut });
    }
}
