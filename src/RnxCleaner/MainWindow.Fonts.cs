using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Pestana "Fuentes CS2": Font Manager que mete la fuente donde CS2 la lee de verdad.</summary>
public partial class MainWindow
{
    private List<Cs2Fonts.FontFile>? _installedFonts;
    private int _fontPage;
    private const int FontPageSize = 80;
    private const string FontSample = "Counter-Strike 2  ·  AK-47  $4700  100 HP  0123456789";

    private async void LoadFonts()
    {
        RenderFonts();
        if (_installedFonts is null)
        {
            FontEmpty.Text = T("font.loading");
            try { _installedFonts = await Task.Run(Cs2Fonts.Installed); }
            catch (Exception ex) { Logger.Warn("FONTS: " + ex.Message); _installedFonts = []; }
            RenderFontList();
        }
    }

    private void RenderFonts()
    {
        var dir = Cs2Fonts.GameFontsDir();
        bool has = dir is not null;
        FontNoCs2.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        FontBody.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        FontCs2Warn.Visibility = has && SystemInfo.IsRunning("cs2") ? Visibility.Visible : Visibility.Collapsed;
        if (!has) return;

        var st = Cs2Fonts.Read(dir!);
        FontLostText.Visibility = FontReapplyBtn.Visibility = st.Missing ? Visibility.Visible : Visibility.Collapsed;
        FontAuto.IsChecked = _settings.FontAuto;
        FontState.Text = st.Missing ? T("font.state.missing", st.Family)
                       : st.Custom ? T("font.state.custom", st.Family, (int)Math.Round(st.Size * 100)) : T("font.state.original");
        FontState.SetResourceReference(TextBlock.ForegroundProperty, st.Missing ? "Warn" : st.Custom ? "Accent" : "Ink");
        if (st.Custom && !st.Missing && st.Family is not null)
        {
            var file = st.FontFiles.Select(f => System.IO.Path.Combine(dir!, f)).FirstOrDefault();
            FontState.FontFamily = file is not null ? Cs2Fonts.Preview(new(file, st.Family)) ?? FontFamily : FontFamily;
        }
        else FontState.FontFamily = FontFamily;
        FontRestoreBtn.IsEnabled = st.Custom;

        // Fuente de RNX
        var rnx = Cs2Fonts.RnxFont();
        if (rnx is not null)
        {
            FontRnxPreview.FontFamily = Cs2Fonts.Preview(rnx) ?? FontFamily;
            FontRnxPreview.Text = FontSample;
        }

        // Tamano
        FontSizes.Children.Clear();
        foreach (var pct in new[] { 85, 90, 95, 100, 105, 110 })
        {
            var rb = new RadioButton { Style = (Style)FindResource("SegItem"), Content = pct + " %", IsChecked = (int)Math.Round(_settings.FontSize * 100) == pct, GroupName = "fontsize" };
            var p = pct;
            rb.Click += (_, _) => { _settings.FontSize = p / 100.0; _settings.Save(); };
            FontSizes.Children.Add(rb);
        }
        RenderFontList();
    }

    private void RenderFontList()
    {
        FontList.Children.Clear();
        if (_installedFonts is null) { FontEmpty.Visibility = Visibility.Visible; return; }
        var q = FontSearch.Text.Trim();
        var matches = _installedFonts.Where(f => q.Length == 0 || f.Family.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        int pages = Math.Max(1, (matches.Count + FontPageSize - 1) / FontPageSize);
        _fontPage = Math.Clamp(_fontPage, 0, pages - 1);
        var shown = matches.Skip(_fontPage * FontPageSize).Take(FontPageSize).ToList();
        FontPageText.Text = T("font.page", _fontPage + 1, pages, matches.Count);
        FontPrevBtn.IsEnabled = _fontPage > 0;
        FontNextBtn.IsEnabled = _fontPage < pages - 1;
        FontPager.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
        FontScroll.ScrollToTop();
        FontEmpty.Text = T("font.noresults");
        FontEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var f in shown)
        {
            var row = new DockPanel { Margin = new Thickness(14, 8, 14, 8) };
            var b = new Button { Style = (Style)FindResource("GhostButton"), Content = T("font.apply"), VerticalAlignment = VerticalAlignment.Center };
            var font = f;
            b.Click += async (_, _) => await ApplyFontAsync(font);
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
            var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            left.Children.Add(new TextBlock { Text = f.Family, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            var prev = new TextBlock { Text = FontSample, FontSize = 18, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            if (Cs2Fonts.Preview(f) is { } ff) prev.FontFamily = ff;
            left.Children.Add(prev);
            row.Children.Add(left);
            var wrap = new Border { Child = row, BorderThickness = new Thickness(0, 1, 0, 0) };
            wrap.SetResourceReference(Border.BorderBrushProperty, "Line2");
            FontList.Children.Add(wrap);
        }
    }

    // ---- CS2 ha perdido la fuente (una actualizacion o "verificar archivos" la quita)

    private System.Windows.Threading.DispatcherTimer? _fontLostTimer;
    private bool _fontLostHidden;
    private DateTime _fontLostChecked;

    /// <summary>Comprueba al abrir, al volver a la ventana (como mucho cada minuto) y cada 10 minutos.</summary>
    private void HookFontLost()
    {
        if (SnapMode) return;
        Loaded += (_, _) => _ = CheckFontLostAsync();
        Activated += (_, _) => { if (DateTime.UtcNow - _fontLostChecked > TimeSpan.FromMinutes(1)) _ = CheckFontLostAsync(); };
        _fontLostTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        _fontLostTimer.Tick += (_, _) => _ = CheckFontLostAsync();
        _fontLostTimer.Start();
    }

    /// <summary>La fuente que habia puesta: la guardada, la de RNX o una instalada con ese nombre.</summary>
    private Cs2Fonts.FontFile? LostFont(string? family)
    {
        if (_settings.FontApplied is { Length: > 0 } p && System.IO.File.Exists(p) && Cs2Fonts.FamilyOf(p) is { } fam) return new(p, fam);
        if (family is null) return null;
        if (Cs2Fonts.RnxFont() is { } rnx && rnx.Family.Equals(family, StringComparison.OrdinalIgnoreCase)) return rnx;
        return (_installedFonts ?? Cs2Fonts.Installed()).FirstOrDefault(f => f.Family.Equals(family, StringComparison.OrdinalIgnoreCase));
    }

    private async Task CheckFontLostAsync()
    {
        _fontLostChecked = DateTime.UtcNow;
        try
        {
            var dir = Cs2Fonts.GameFontsDir();
            var st = dir is null ? null : await Task.Run(() => Cs2Fonts.Read(dir));
            if (st is not { Missing: true }) { FontLostBar.Visibility = Visibility.Collapsed; _fontLostHidden = false; return; }
            if (_settings.FontAuto && await Task.Run(() => LostFont(st.Family)) is { } f)
            {
                // Sin cerrar CS2: si esta abierto, la vera la proxima vez que lo abras
                await Task.Run(() => Cs2Fonts.Apply(dir!, f, st.Size));
                Logger.Ok(T("lg.font.auto", f.Family));
                ShowToast(T("font.auto.done", f.Family));
                FontLostBar.Visibility = Visibility.Collapsed;
                if (PageFonts.IsVisible) RenderFonts();
                return;
            }
            if (_fontLostHidden) return;
            FontLostBarText.Text = T("font.lost.bar", st.Family);
            if (FontLostBar.Visibility != Visibility.Visible) { FontLostBar.Visibility = Visibility.Visible; Motion.SlideIn(FontLostBar, 0, -10, 260); }
        }
        catch (Exception ex) { Logger.Detail("FONTS: comprobar: " + ex.Message); }
    }

    private void FontLostClose_Click(object s, RoutedEventArgs e) { _fontLostHidden = true; FontLostBar.Visibility = Visibility.Collapsed; }

    private async void FontReapply_Click(object s, RoutedEventArgs e)
    {
        var dir = Cs2Fonts.GameFontsDir();
        if (dir is null) return;
        var st = Cs2Fonts.Read(dir);
        if (LostFont(st.Family) is not { } f) { NavFonts.IsChecked = true; ShowToast(T("font.lost.pick")); return; }
        try
        {
            await Task.Run(() => Cs2Fonts.Apply(dir, f, st.Size));
            _settings.FontApplied = f.Path; _settings.Save();
            FontLostBar.Visibility = Visibility.Collapsed;
            ShowToast(T(SystemInfo.IsRunning("cs2") ? "font.lost.done.open" : "font.lost.done", f.Family));
        }
        catch (Exception ex) { Logger.Error(T("lg.font.fail", ex.Message)); ShowToast(T("lg.font.fail", ex.Message)); }
        if (PageFonts.IsVisible) RenderFonts();
    }

    private void FontAuto_Click(object s, RoutedEventArgs e)
    {
        _settings.FontAuto = FontAuto.IsChecked == true;
        _settings.Save();
        if (_settings.FontAuto) _ = CheckFontLostAsync();
    }

    /// <summary>Quita de la ventana las fuentes cargadas desde archivo (las de vista previa) y deja la normal.</summary>
    internal void ResetMissingFonts()
    {
        foreach (var tb in FindKids<TextBlock>(this))
            if (tb.FontFamily?.BaseUri is not null) tb.FontFamily = FontFamily;
        foreach (var c in FindKids<Control>(this))
            if (c.FontFamily?.BaseUri is not null) c.FontFamily = FontFamily;
    }

    private void FontSearch_TextChanged(object s, TextChangedEventArgs e) { _fontPage = 0; RenderFontList(); }
    private void FontPrev_Click(object s, RoutedEventArgs e) { _fontPage--; RenderFontList(); }
    private void FontNext_Click(object s, RoutedEventArgs e) { _fontPage++; RenderFontList(); }

    private async Task ApplyFontAsync(Cs2Fonts.FontFile font)
    {
        var dir = Cs2Fonts.GameFontsDir();
        if (dir is null) return;
        if (!await CloseCs2ForConfigAsync()) return;
        try
        {
            // Fuera del hilo de la ventana: si el archivo esta ocupado, los reintentos no la dejan pillada
            await Task.Run(() => Cs2Fonts.Apply(dir, font, _settings.FontSize));
            _settings.FontApplied = font.Path;
            _settings.Save();
            FontLostBar.Visibility = Visibility.Collapsed;
            ShowToast(T("font.toast.applied", font.Family));
        }
        catch (Exception ex) { Logger.Error(T("lg.font.fail", ex.Message)); ShowToast(T("lg.font.fail", ex.Message)); }
        RenderFonts();
    }

    private async void FontRnx_Click(object s, RoutedEventArgs e)
    {
        if (Cs2Fonts.RnxFont() is { } f) await ApplyFontAsync(f);
    }

    private async void FontFile_Click(object s, RoutedEventArgs e)
    {
        var path = PickFile(T("font.filter") + " (*.ttf;*.otf)|*.ttf;*.otf", null);
        if (path is null) return;
        var fam = Cs2Fonts.FamilyOf(path);
        if (fam is null) { ShowToast(T("font.toast.bad")); return; }
        await ApplyFontAsync(new Cs2Fonts.FontFile(path, fam));
    }

    private async void FontRestore_Click(object s, RoutedEventArgs e)
    {
        var dir = Cs2Fonts.GameFontsDir();
        if (dir is null) return;
        if (!await CloseCs2ForConfigAsync()) return;
        try
        {
            Cs2Fonts.RestoreOriginal(dir);
            _settings.FontApplied = "";
            _settings.Save();
            FontLostBar.Visibility = Visibility.Collapsed;
            ShowToast(T("font.toast.original"));
        }
        catch (Exception ex) { Logger.Error(T("lg.font.fail", ex.Message)); ShowToast(T("lg.font.fail", ex.Message)); }
        RenderFonts();
    }
}
