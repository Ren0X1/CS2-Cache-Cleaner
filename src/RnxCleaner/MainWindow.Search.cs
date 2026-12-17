using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Buscador (Ctrl+K): va a una pagina o a un ajuste. Los ajustes salen de los titulos que ya hay en las paginas, asi que no hay lista que mantener.</summary>
public partial class MainWindow
{
    private sealed record Found(string Text, string Where, RadioButton Page, TextBlock? Target, string? Find);

    private List<Found> _srAll = [];
    private List<Found> _srShown = [];
    private int _srAt;

    private void Search_Click(object s, RoutedEventArgs e) => ToggleSearch();
    private void SearchLayer_Down(object s, MouseButtonEventArgs e) => CloseSearch();
    private void SearchPanel_Down(object s, MouseButtonEventArgs e) => e.Handled = true;

    private void ToggleSearch()
    {
        if (SearchLayer.Visibility == Visibility.Visible) { CloseSearch(); return; }
        if (_running || Dialog.Visibility == Visibility.Visible || FirstRun.Visibility == Visibility.Visible || UpdateLayer.Visibility == Visibility.Visible) return;
        CloseNavMenu();
        _srAll = BuildSearchIndex();
        SearchText.Text = "";
        RenderSearch();
        SearchLayer.Visibility = Visibility.Visible;
        Motion.From(SearchLayer, OpacityProperty, 0, 130);
        Motion.SlideIn(SearchPanel, 0, -14, 260);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => SearchText.Focus());
    }

    private void CloseSearch() => SearchLayer.Visibility = Visibility.Collapsed;

    private static string Plain(string s)
    {
        var d = s.Normalize(System.Text.NormalizationForm.FormD);
        return new string(d.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
    }

    private static string NavText(object? content) => content switch
    {
        string s => s,
        Panel p => p.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "",
        _ => ""
    };

    private List<Found> BuildSearchIndex()
    {
        var list = new List<Found>();
        var h2 = (Style)FindResource("H2");
        foreach (var sec in Sections)
            foreach (var p in sec.Pages)
            {
                if (p.Visibility != Visibility.Visible) continue;
                var name = NavText(p.Content);
                var group = Groups.FirstOrDefault(g => g.Items.Children.Contains(p))?.Toggle.Content as string ?? sec.Rail.Content as string ?? "";
                list.Add(new(name, group, p, null, null));
                // Optimizacion: las cuatro pestanas comparten pagina y se rellenan al entrar
                if (p == NavWinTweaks)
                {
                    foreach (var t in Core.WinTweaks.All) list.Add(new(T("wt." + t.Id), name, p, null, T("wt." + t.Id)));
                    continue;
                }
                if (PageFor(p) is not { } page || page == PageWin || page == PageHome) continue;
                foreach (var tb in Texts(page).Where(t => t.Style == h2 && t.Text.Length is > 1 and < 70 && t.Text != name))
                    if (!list.Any(f => f.Page == p && f.Text == tb.Text)) list.Add(new(tb.Text, name, p, tb, null));
            }
        return list;
    }

    private static IEnumerable<TextBlock> Texts(DependencyObject root)
    {
        foreach (var c in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (c is UIElement { Visibility: Visibility.Collapsed }) continue;
            if (c is TextBlock t) yield return t;
            else foreach (var x in Texts(c)) yield return x;
        }
    }

    private void Search_Changed(object s, TextChangedEventArgs e) { _srAt = 0; RenderSearch(); }

    private void RenderSearch()
    {
        if (SearchList is null) return;
        var q = Plain(SearchText.Text.Trim());
        SearchHint.Visibility = SearchText.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _srShown = (q.Length == 0 ? _srAll.Where(f => f.Target is null && f.Find is null)
            : _srAll.Select(f => (f, t: Plain(f.Text))).Where(x => x.t.Contains(q))
                    .OrderBy(x => x.t.StartsWith(q) ? 0 : x.t.Contains(" " + q) ? 1 : 2).ThenBy(x => x.f.Target is null && x.f.Find is null ? 0 : 1).Select(x => x.f)).Take(9).ToList();
        _srAt = Math.Clamp(_srAt, 0, Math.Max(0, _srShown.Count - 1));
        SearchList.Children.Clear();
        if (_srShown.Count == 0)
        {
            SearchList.Children.Add(new TextBlock { Text = T("sr.none"), Style = (Style)FindResource("Sub"), Margin = new Thickness(12, 8, 12, 12) });
            return;
        }
        for (int i = 0; i < _srShown.Count; i++)
        {
            var f = _srShown[i];
            var dp = new DockPanel();
            var where = new TextBlock { Text = f.Where, Style = (Style)FindResource("Meta"), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            DockPanel.SetDock(where, Dock.Right);
            dp.Children.Add(where);
            dp.Children.Add(new TextBlock { Text = f.Text, FontSize = 14.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var row = new Border { Height = 40, CornerRadius = new CornerRadius(5), Padding = new Thickness(12, 0, 12, 0), Child = dp, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            int at = i;
            row.MouseEnter += (_, _) => { _srAt = at; PaintSearch(); };
            row.MouseLeftButtonUp += (_, _) => OpenFound(f);
            SearchList.Children.Add(row);
        }
        PaintSearch();
    }

    private void PaintSearch()
    {
        for (int i = 0; i < SearchList.Children.Count; i++)
            if (SearchList.Children[i] is Border b)
            {
                if (i == _srAt) b.SetResourceReference(Border.BackgroundProperty, "Active"); else b.Background = Brushes.Transparent;
            }
    }

    private void Search_KeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) CloseSearch();
        else if (e.Key == Key.Enter) { if (_srShown.Count > 0) OpenFound(_srShown[_srAt]); }
        else if (e.Key is Key.Down or Key.Up && _srShown.Count > 0) { _srAt = (_srAt + (e.Key == Key.Down ? 1 : -1) + _srShown.Count) % _srShown.Count; PaintSearch(); }
        else return;
        e.Handled = true;
    }

    private async void OpenFound(Found f)
    {
        CloseSearch();
        f.Page.IsChecked = true;
        if (f.Target is null && f.Find is null) return;
        // Las paginas que se rellenan al entrar tardan un poco en tener el ajuste
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(150);
            if (f.Page.IsChecked != true || PageFor(f.Page) is not { } page) return;
            var tb = f.Target is { IsVisible: true } t ? t : Texts(page).FirstOrDefault(x => x.IsVisible && x.Text == (f.Find ?? f.Text));
            if (tb is null) continue;
            // Con margen por arriba, para que el ajuste no quede pegado al borde
            tb.BringIntoView(new Rect(0, -60, Math.Max(1, tb.ActualWidth), tb.ActualHeight + 220));
            Motion.From(tb, OpacityProperty, 0.1, 320, 0);
            await Task.Delay(340);
            Motion.From(tb, OpacityProperty, 0.1, 420, 0);
            return;
        }
    }
}
