using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RnxCleaner.Core;

/// <summary>
/// Animaciones de la interfaz. Dependen solo del ajuste de RNX (completas, suaves o ninguna): no se mira el de
/// Windows, asi que se ven aunque alli esten desactivadas. WPF tampoco lo mira.
/// </summary>
public static class Motion
{
    public static readonly string[] Levels = ["full", "soft", "off"];
    public static string Level { get; set; } = "full";
    public static bool On => Level != "off";
    public static bool Full => Level == "full";

    /// <summary>Curva de llegada: con rebote en "completas", sin el en "suaves".</summary>
    public static IEasingFunction Spring => Full
        ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.55 }
        : new CubicEase { EasingMode = EasingMode.EaseOut };
    public static IEasingFunction Out => new CubicEase { EasingMode = EasingMode.EaseOut };

    public static Duration Ms(double ms) => new(TimeSpan.FromMilliseconds(Full ? ms : ms * 0.7));

    /// <summary>Lleva una propiedad a un valor (al instante si las animaciones estan apagadas).</summary>
    public static void To(IAnimatable o, DependencyProperty p, double to, double ms, IEasingFunction? ease = null)
    {
        if (!On)
        {
            o.BeginAnimation(p, null);
            ((DependencyObject)o).SetValue(p, to);
            return;
        }
        o.BeginAnimation(p, new DoubleAnimation(to, Ms(ms)) { EasingFunction = ease ?? Out });
    }

    /// <summary>Parte de un valor y vuelve al que tenga la propiedad; al acabar la animacion se suelta.</summary>
    public static void From(IAnimatable o, DependencyProperty p, double from, double ms, double delay = 0, IEasingFunction? ease = null)
    {
        if (!On) return;
        double to = (double)o.GetAnimationBaseValue(p);
        var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        if (!Full) { ms *= 0.7; delay *= 0.5; }
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay + ms)), ease ?? Out));
        o.BeginAnimation(p, a);
    }

    /// <summary>El desplazamiento propio de un elemento (si ya tiene otra transformacion, no se toca).</summary>
    private static TranslateTransform? Shift(UIElement e)
    {
        if (e.RenderTransform is TranslateTransform { IsFrozen: false } t) return t;
        if (e.RenderTransform is { } r && r != Transform.Identity && !r.Value.IsIdentity) return null;
        var n = new TranslateTransform();
        e.RenderTransform = n;
        return n;
    }

    public static void SlideIn(UIElement e, double dx, double dy, double ms = 300, double delay = 0)
    {
        if (!On) return;
        From(e, UIElement.OpacityProperty, 0, ms * 0.8, delay);
        if (Shift(e) is not { } t) return;
        if (dx != 0) From(t, TranslateTransform.XProperty, dx, ms, delay);
        if (dy != 0) From(t, TranslateTransform.YProperty, dy, ms, delay);
    }

    /// <summary>Aparecer con un pequeno golpe de tamano (cuadros de dialogo).</summary>
    public static void Pop(FrameworkElement e)
    {
        if (!On) return;
        var s = new ScaleTransform(1, 1);
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        e.RenderTransform = s;
        From(s, ScaleTransform.ScaleXProperty, 0.94, 300, 0, Spring);
        From(s, ScaleTransform.ScaleYProperty, 0.94, 300, 0, Spring);
    }

    /// <summary>Subir hasta su sitio sin tocar la opacidad (la lleva otro).</summary>
    public static void Rise(UIElement e, double dy, double ms)
    {
        if (On && Shift(e) is { } t) From(t, TranslateTransform.YProperty, dy, ms, 0, Spring);
    }

    /// <summary>Entrada de una pagina: los primeros bloques llegan uno detras de otro.</summary>
    public static void EnterPage(FrameworkElement page, int dir)
    {
        if (!On) return;
        var panel = page as Panel ?? (page as ScrollViewer)?.Content as Panel;
        if (panel is null) { SlideIn(page, 18 * dir, 0); return; }
        int n = 0;
        foreach (UIElement c in panel.Children)
        {
            if (c.Visibility != Visibility.Visible) continue;
            SlideIn(c, 18 * dir, 0, 300, Math.Min(n++, 9) * 26);
        }
    }

    // ---------------- Pulsar: el control se hunde y vuelve ----------------
    public static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached(
        "Press", typeof(double), typeof(Motion), new PropertyMetadata(0.0, OnPress));
    public static void SetPress(DependencyObject o, double v) => o.SetValue(PressProperty, v);
    public static double GetPress(DependencyObject o) => (double)o.GetValue(PressProperty);

    private static void OnPress(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not FrameworkElement f || (double)e.OldValue != 0) return;
        f.RenderTransformOrigin = new Point(0.5, 0.5);
        ScaleTransform? Scale()
        {
            if (f.RenderTransform is ScaleTransform { IsFrozen: false } s) return s;
            if (f.RenderTransform is { } r && !r.Value.IsIdentity) return null;
            var n = new ScaleTransform(1, 1);
            f.RenderTransform = n;
            return n;
        }
        bool down = false;
        void Go(double to, double ms, IEasingFunction ease)
        {
            if (Scale() is not { } s) return;
            To(s, ScaleTransform.ScaleXProperty, to, ms, ease);
            To(s, ScaleTransform.ScaleYProperty, to, ms, ease);
        }
        void Up() { if (down) { down = false; Go(1, 380, Spring); } }
        f.PreviewMouseLeftButtonDown += (_, _) => { if (!On) return; down = true; Go(GetPress(f), 80, Out); };
        f.PreviewMouseLeftButtonUp += (_, _) => Up();
        f.MouseLeave += (_, _) => Up();
        f.LostMouseCapture += (_, _) => Up();
    }

    // ---------------- Crecer al pasar por encima o arrastrar (tirador) ----------------
    public static readonly DependencyProperty GrowProperty = DependencyProperty.RegisterAttached(
        "Grow", typeof(double), typeof(Motion), new PropertyMetadata(0.0, OnGrow));
    public static void SetGrow(DependencyObject o, double v) => o.SetValue(GrowProperty, v);
    public static double GetGrow(DependencyObject o) => (double)o.GetValue(GrowProperty);

    private static void OnGrow(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not FrameworkElement f || (double)e.OldValue != 0) return;
        var s = new ScaleTransform(1, 1);
        f.RenderTransformOrigin = new Point(0.5, 0.5);
        f.RenderTransform = s;
        void Go(double to) { To(s, ScaleTransform.ScaleXProperty, to, 260, Spring); To(s, ScaleTransform.ScaleYProperty, to, 260, Spring); }
        f.MouseEnter += (_, _) => { if (On) Go(GetGrow(f)); };
        f.MouseLeave += (_, _) => { if (!f.IsMouseCaptured) Go(1); };
        f.LostMouseCapture += (_, _) => { if (!f.IsMouseOver) Go(1); };
    }

    // ---------------- Selector: el fondo viaja hasta la opcion elegida ----------------
    private sealed class LastSpot { public Rect Rect; public bool Has; }
    private static readonly ConditionalWeakTable<DependencyObject, LastSpot> Spots = [];

    public static readonly DependencyProperty SlideProperty = DependencyProperty.RegisterAttached(
        "Slide", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnSlide));
    public static void SetSlide(DependencyObject o, bool v) => o.SetValue(SlideProperty, v);
    public static bool GetSlide(DependencyObject o) => (bool)o.GetValue(SlideProperty);

    /// <summary>Se pone en el fondo de la plantilla. Funciona aunque la pagina rehaga los botones al elegir, porque recuerda el sitio por panel.</summary>
    private static void OnSlide(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not FrameworkElement ind || !(bool)e.NewValue) return;
        bool hooked = false;
        ind.Loaded += (_, _) =>
        {
            if (ind.TemplatedParent is not RadioButton rb) return;
            if (!hooked) { hooked = true; rb.Checked += (_, _) => Move(rb, ind); }
            if (rb.IsChecked == true) Move(rb, ind);
        };
    }

    private static void Move(RadioButton rb, FrameworkElement ind)
    {
        if (VisualTreeHelper.GetParent(rb) is not UIElement panel || rb.ActualWidth <= 0) return;
        var now = new Rect(rb.TranslatePoint(new Point(), panel), new Size(rb.ActualWidth, rb.ActualHeight));
        var spot = Spots.GetOrCreateValue(panel);
        var old = spot.Rect;
        bool had = spot.Has;
        spot.Rect = now; spot.Has = true;
        if (!On || !had || old == now) return;
        var t = new TranslateTransform();
        var s = new ScaleTransform(1, 1);
        ind.RenderTransformOrigin = new Point(0, 0);
        ind.RenderTransform = new TransformGroup { Children = { s, t } };
        From(t, TranslateTransform.XProperty, old.X - now.X, 360, 0, Spring);
        if (Math.Abs(old.Y - now.Y) > 1) From(t, TranslateTransform.YProperty, old.Y - now.Y, 360, 0, Spring);
        From(s, ScaleTransform.ScaleXProperty, old.Width / now.Width, 300);
    }

    // ---------------- Marca que aparece con un golpe (casillas) ----------------
    public static readonly DependencyProperty PopProperty = DependencyProperty.RegisterAttached(
        "Pop", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPop));
    public static void SetPop(DependencyObject o, bool v) => o.SetValue(PopProperty, v);
    public static bool GetPop(DependencyObject o) => (bool)o.GetValue(PopProperty);

    private static void OnPop(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not FrameworkElement f) return;
        bool hooked = false;
        f.Loaded += (_, _) =>
        {
            if (hooked || f.TemplatedParent is not ToggleButton t) return;
            hooked = true;
            var s = new ScaleTransform(1, 1);
            f.RenderTransformOrigin = new Point(0.5, 0.5);
            f.RenderTransform = s;
            t.Checked += (_, _) => { From(s, ScaleTransform.ScaleXProperty, 0.2, 280, 0, Spring); From(s, ScaleTransform.ScaleYProperty, 0.2, 280, 0, Spring); };
        };
    }

    // ---------------- Progreso dentro del boton ----------------
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.RegisterAttached(
        "Progress", typeof(double), typeof(Motion), new PropertyMetadata(0.0));
    public static void SetProgress(DependencyObject o, double v) => o.SetValue(ProgressProperty, v);
    public static double GetProgress(DependencyObject o) => (double)o.GetValue(ProgressProperty);

    /// <summary>
    /// Boton que se confirma manteniendolo pulsado un segundo. Con el teclado o con un clic corto se llama a
    /// <paramref name="brief"/> (el cuadro de confirmacion de siempre): no hace falta poder mantener el raton.
    /// </summary>
    public static void Hold(Button b, Action done, Action brief)
    {
        System.Windows.Threading.DispatcherTimer? timer = null;
        bool fired = false;
        void Stop()
        {
            timer?.Stop(); timer = null;
            b.BeginAnimation(ProgressProperty, null);
        }
        b.PreviewMouseLeftButtonDown += (_, _) =>
        {
            Stop();
            fired = false;
            if (On) b.BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1)));
            timer = new() { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) => { Stop(); fired = true; done(); };
            timer.Start();
        };
        b.PreviewMouseLeftButtonUp += (_, _) => Stop();
        b.MouseLeave += (_, _) => Stop();
        b.Unloaded += (_, _) => Stop();
        b.Click += (_, _) => { if (!fired) brief(); fired = false; };
    }

    /// <summary>El contorno del logo se traza y despues se rellena. El relleno es el color del trazo.</summary>
    public static void DrawLogo(System.Windows.Shapes.Path logo)
    {
        var fill = ((SolidColorBrush)logo.Stroke).Clone();
        logo.Fill = fill;
        if (!On) { logo.StrokeDashArray = null; return; }
        const double len = 900;   // de sobra para todo el contorno, en grosores de trazo
        logo.StrokeDashArray = [len, len];
        From(logo, System.Windows.Shapes.Shape.StrokeDashOffsetProperty, len, 1700, 0, new SineEase { EasingMode = EasingMode.EaseInOut });
        fill.BeginAnimation(Brush.OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            Duration = Ms(1600),
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)),
                new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0.6)),
                new LinearDoubleKeyFrame(1, KeyTime.FromPercent(1)),
            },
        });
    }

    // ---------------- Confirmacion en el propio boton ----------------
    /// <summary>Cambia el texto del boton un momento (copiado, hecho...) con el visto y lo repone.</summary>
    public static async void Flash(Button b, string text)
    {
        if (b.Content is not string was || b.Tag as string == "flash") return;
        var tag = b.Tag;
        b.Tag = "flash";
        b.MinWidth = b.ActualWidth;
        Swap(b, text, true);
        await Task.Delay(1400);
        // Si la pagina ya ha cambiado el texto por su cuenta, se respeta
        if (b.Content is StackPanel { Tag: "flash" }) Swap(b, was, false);
        b.Tag = tag;
    }

    private static void Swap(Button b, string text, bool tick)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Tag = "flash" };
        if (tick) sp.Children.Add(new TextBlock { Text = "\uE73E", FontFamily = (FontFamily)b.FindResource("Icons"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        sp.Children.Add(new TextBlock { Text = text });
        b.Content = tick ? sp : text;
        if (tick) SlideIn(sp, 0, 12, 260);
    }
}

/// <summary>
/// Relleno de cuadros de los botones: al pasar por encima aparecen en diagonal, y mientras el boton trabaja
/// (pulsado y desactivado) recorren el boton de lado a lado.
/// </summary>
public sealed class CellFill : FrameworkElement
{
    private const int Cols = 10, Rows = 3;

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(CellFill), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public static readonly DependencyProperty AmountProperty = DependencyProperty.Register(
        nameof(Amount), typeof(double), typeof(CellFill), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Amount { get => (double)GetValue(AmountProperty); set => SetValue(AmountProperty, value); }

    public static readonly DependencyProperty WaveProperty = DependencyProperty.Register(
        nameof(Wave), typeof(double), typeof(CellFill), new FrameworkPropertyMetadata(-1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Wave { get => (double)GetValue(WaveProperty); set => SetValue(WaveProperty, value); }

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(CellFill), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }

    public double Radius { get; set; } = 6;

    private DateTime _clicked;
    private ButtonBase? _host;

    public CellFill()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) =>
        {
            if (_host is not null || TemplatedParent is not ButtonBase b) return;
            _host = b;
            b.MouseEnter += (_, _) => { if (b.IsEnabled) Motion.To(this, AmountProperty, 1, 340); };
            b.MouseLeave += (_, _) => Motion.To(this, AmountProperty, 0, 260);
            // Los manejadores del boton van antes que este; por eso tambien se mira si ya esta desactivado
            b.PreviewMouseLeftButtonUp += (_, _) => _clicked = DateTime.UtcNow;
            b.IsEnabledChanged += (_, _) =>
            {
                if (!b.IsEnabled && (DateTime.UtcNow - _clicked).TotalMilliseconds < 400) StartWave();
                else if (b.IsEnabled) StopWave();
                if (!b.IsEnabled) Motion.To(this, AmountProperty, 0, 120);
            };
        };
    }

    private void StartWave()
    {
        if (!Motion.On) return;
        // Con limite: un boton que se queda desactivado para siempre no debe parecer ocupado
        BeginAnimation(WaveProperty, new DoubleAnimation(-0.35, 1.35, TimeSpan.FromMilliseconds(1100)) { RepeatBehavior = new RepeatBehavior(TimeSpan.FromMinutes(3)), FillBehavior = FillBehavior.Stop });
    }

    private void StopWave() => BeginAnimation(WaveProperty, null);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, a = Amount, wave = Wave;
        if (Fill is null || w <= 0 || h <= 0 || (a <= 0 && wave < -0.5 && Progress <= 0)) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), Radius, Radius));
        if (Progress > 0) { dc.DrawRectangle(Fill, null, new Rect(0, 0, w * Math.Min(1, Progress), h)); dc.Pop(); return; }
        if (a >= 1 && wave < -0.5) { dc.DrawRectangle(Fill, null, new Rect(0, 0, w, h)); dc.Pop(); return; }
        double cw = w / Cols, ch = h / Rows;
        for (int y = 0; y < Rows; y++)
            for (int x = 0; x < Cols; x++)
            {
                // Cada cuadro empieza un poco despues que el anterior (en diagonal, con algo de desorden)
                double start = (x * 0.055) + (y * 0.07) + ((y * Cols + x) * 5 % 7 * 0.012);
                double k = Math.Clamp((a - start * 0.75) / 0.42, 0, 1);
                if (wave > -0.5) k = Math.Max(k, Math.Clamp(1 - Math.Abs((x + 0.5) / Cols + y * 0.04 - wave) * 3.6, 0, 1));
                if (k <= 0) continue;
                double kw = (cw + 1) * k, kh = (ch + 1) * k;
                dc.DrawRectangle(Fill, null, new Rect(x * cw + (cw - kw) / 2, y * ch + (ch - kh) / 2, kw, kh));
            }
        dc.Pop();
    }
}

/// <summary>Interruptor: el tirador se estira al apretar y rebota al llegar.</summary>
public sealed class SwitchView : FrameworkElement
{
    private static DependencyProperty Dp(string n, Type t, object? v) => DependencyProperty.Register(n, t, typeof(SwitchView), new FrameworkPropertyMetadata(v, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty OffTrackProperty = Dp(nameof(OffTrack), typeof(Brush), null);
    public static readonly DependencyProperty OnTrackProperty = Dp(nameof(OnTrack), typeof(Brush), null);
    public static readonly DependencyProperty OffKnobProperty = Dp(nameof(OffKnob), typeof(Brush), null);
    public static readonly DependencyProperty OnKnobProperty = Dp(nameof(OnKnob), typeof(Brush), null);
    public static readonly DependencyProperty PosProperty = Dp(nameof(Pos), typeof(double), 0.0);
    public static readonly DependencyProperty StretchProperty = Dp(nameof(Stretch), typeof(double), 0.0);
    public Brush? OffTrack { get => (Brush?)GetValue(OffTrackProperty); set => SetValue(OffTrackProperty, value); }
    public Brush? OnTrack { get => (Brush?)GetValue(OnTrackProperty); set => SetValue(OnTrackProperty, value); }
    public Brush? OffKnob { get => (Brush?)GetValue(OffKnobProperty); set => SetValue(OffKnobProperty, value); }
    public Brush? OnKnob { get => (Brush?)GetValue(OnKnobProperty); set => SetValue(OnKnobProperty, value); }
    public double Pos { get => (double)GetValue(PosProperty); set => SetValue(PosProperty, value); }
    public double Stretch { get => (double)GetValue(StretchProperty); set => SetValue(StretchProperty, value); }

    private ToggleButton? _host;

    public SwitchView()
    {
        Width = 46; Height = 26;
        Loaded += (_, _) =>
        {
            if (TemplatedParent is not ToggleButton t) return;
            if (_host is null)
            {
                _host = t;
                t.Checked += (_, _) => Sync(true);
                t.Unchecked += (_, _) => Sync(true);
                t.PreviewMouseLeftButtonDown += (_, _) => Motion.To(this, StretchProperty, Motion.On ? 1 : 0, 120);
                t.PreviewMouseLeftButtonUp += (_, _) => Motion.To(this, StretchProperty, 0, 240);
                t.MouseLeave += (_, _) => Motion.To(this, StretchProperty, 0, 240);
            }
            Sync(false);
        };
    }

    private void Sync(bool animate)
    {
        double to = _host?.IsChecked == true ? 1 : 0;
        if (animate && IsVisible) Motion.To(this, PosProperty, to, 340, Motion.Spring);
        else { BeginAnimation(PosProperty, null); Pos = to; }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double p = Math.Clamp(Pos, 0, 1), w = ActualWidth, h = ActualHeight;
        var r = new Rect(0, 0, w, h);
        dc.DrawRoundedRectangle(OffTrack, null, r, 7, 7);
        if (p > 0) { dc.PushOpacity(p); dc.DrawRoundedRectangle(OnTrack, null, r, 7, 7); dc.Pop(); }
        double size = h - 8, kw = size + 6 * Stretch;
        // El rebote puede pasarse un poco, pero sin salirse del carril
        double x = Math.Clamp(4 + Pos * (w - 8 - kw), 2, w - kw - 2);
        var k = new Rect(x, 4, kw, size);
        dc.DrawRoundedRectangle(OffKnob, null, k, 4, 4);
        if (p > 0) { dc.PushOpacity(p); dc.DrawRoundedRectangle(OnKnob, null, k, 4, 4); dc.Pop(); }
    }
}

/// <summary>Barra "trabajando": un tramo que recorre el carril mientras no se sabe cuanto falta.</summary>
public sealed class BusyBar : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(BusyBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public static readonly DependencyProperty AtProperty = DependencyProperty.Register(
        nameof(At), typeof(double), typeof(BusyBar), new FrameworkPropertyMetadata(0.35, FrameworkPropertyMetadataOptions.AffectsRender));
    public double At { get => (double)GetValue(AtProperty); set => SetValue(AtProperty, value); }

    public BusyBar() => IsVisibleChanged += (_, _) =>
    {
        if (IsVisible && Motion.On)
            BeginAnimation(AtProperty, new DoubleAnimation(-0.35, 1, TimeSpan.FromMilliseconds(1200)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        else BeginAnimation(AtProperty, null);
    };

    protected override void OnRender(DrawingContext dc)
    {
        double x0 = Math.Max(0, At) * ActualWidth, x1 = Math.Min(1, At + 0.35) * ActualWidth;
        if (x1 > x0) dc.DrawRoundedRectangle(Fill, null, new Rect(x0, 0, x1 - x0, ActualHeight), ActualHeight / 2, ActualHeight / 2);
    }
}

/// <summary>
/// Icono de trazo que se dibuja solo. <see cref="Data"/> son trazados en un cuadro de 20x20; lo que va despues de "|"
/// es el detalle, que empieza cuando el contorno ya va por la mitad.
/// </summary>
public sealed class StrokeIcon : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(string), typeof(StrokeIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((StrokeIcon)d).Parse()));
    public string? Data { get => (string?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(StrokeIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    /// <summary>Cuanto hay dibujado, de 0 a 1.</summary>
    public static readonly DependencyProperty BuiltProperty = DependencyProperty.Register(
        nameof(Built), typeof(double), typeof(StrokeIcon), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Built { get => (double)GetValue(BuiltProperty); set => SetValue(BuiltProperty, value); }

    private readonly List<Geometry> _whole = [];
    private readonly List<(Point[] Points, double Length, bool Detail)> _lines = [];

    public void Build(double delay = 0) => Motion.From(this, BuiltProperty, 0, 650, delay, new SineEase { EasingMode = EasingMode.EaseInOut });

    private void Parse()
    {
        _whole.Clear();
        _lines.Clear();
        var parts = (Data ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            var g = Geometry.Parse(parts[i]);
            _whole.Add(g);
            foreach (var f in g.GetFlattenedPathGeometry(0.01, ToleranceType.Absolute).Figures)
            {
                var pts = new List<Point> { f.StartPoint };
                foreach (var s in f.Segments)
                {
                    if (s is LineSegment l) pts.Add(l.Point);
                    else if (s is PolyLineSegment p) pts.AddRange(p.Points);
                }
                if (f.IsClosed) pts.Add(f.StartPoint);
                double len = 0;
                for (int k = 1; k < pts.Count; k++) len += (pts[k] - pts[k - 1]).Length;
                _lines.Add(([.. pts], len, i > 0));
            }
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Stroke is null || ActualWidth <= 0) return;
        var pen = new Pen(Stroke, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.PushTransform(new ScaleTransform(ActualWidth / 20, ActualHeight / 20));
        if (Built >= 1) foreach (var g in _whole) dc.DrawGeometry(null, pen, g);
        else
            foreach (var (pts, len, detail) in _lines)
            {
                double left = len * Math.Clamp(detail ? (Built - 0.5) / 0.5 : Built / 0.8, 0, 1);
                if (left <= 0) continue;
                var part = new StreamGeometry();
                using (var c = part.Open())
                {
                    c.BeginFigure(pts[0], false, false);
                    for (int k = 1; k < pts.Length && left > 0; k++)
                    {
                        var v = pts[k] - pts[k - 1];
                        double d = v.Length;
                        c.LineTo(d <= left || d == 0 ? pts[k] : pts[k - 1] + v * (left / d), true, true);
                        left -= d;
                    }
                }
                dc.DrawGeometry(null, pen, part);
            }
        dc.Pop();
    }
}
