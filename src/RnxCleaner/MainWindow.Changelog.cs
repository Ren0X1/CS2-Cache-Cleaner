using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Ajustes → Novedades: el changelog de todas las versiones.</summary>
public partial class MainWindow
{
    private const int ChangelogPage = 8;
    private List<Changelog.Entry> _chEntries = [];
    private int _chShown;
    private bool _chLoading, _chScrollHooked;
    private Button? _chMore;

    private async Task LoadChangelogAsync()
    {
        if (_chLoading) return;
        _chLoading = true;
        if (!_chScrollHooked)
        {
            _chScrollHooked = true;
            PageChangelog.ScrollChanged += (_, e) =>
            {
                if (_chMore?.Visibility == Visibility.Visible && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 500) MoreChangelog();
            };
        }
        _chMore = null;   // el boton viejo sale de la lista: que el scroll no intente cargar mas junto a el
        ChangelogHost.Children.Clear();
        ChangelogHost.Children.Add(new TextBlock { Text = T("ch.loading"), Style = (Style)FindResource("Sub") });
        try
        {
            var (entries, online) = await Changelog.LoadAsync(Online.Beta(_settings), CancellationToken.None);
            _chEntries = entries;
            _chShown = 0;
            ChangelogHost.Children.Clear();

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16), LastChildFill = true };
            var gh = new Button { Style = (Style)FindResource("GhostButton"), Content = T("ch.github") };
            gh.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(Changelog.Page) { UseShellExecute = true }); } catch { } };
            DockPanel.SetDock(gh, Dock.Right);
            top.Children.Add(gh);
            var newer = entries.Count(e => e.Version > Updater.Current.Number);
            var state = newer > 0 ? T("ch.newer", newer) : T("ch.uptodate", Updater.Current);
            if (!online) state += "  ·  " + T("ch.offline");
            var st = new TextBlock { Text = state, Style = (Style)FindResource("Sub"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            if (newer > 0) st.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            top.Children.Add(st);
            ChangelogHost.Children.Add(top);

            if (entries.Count == 0)
            {
                ChangelogHost.Children.Add(new TextBlock { Text = T("ch.none"), Style = (Style)FindResource("Sub") });
                return;
            }
            _chMore = new Button { Style = (Style)FindResource("GhostButton"), Content = T("walls.more"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            _chMore.Click += (_, _) => MoreChangelog();
            ChangelogHost.Children.Add(_chMore);
            MoreChangelog();
        }
        catch (Exception ex)
        {
            ChangelogHost.Children.Clear();
            ChangelogHost.Children.Add(new TextBlock { Text = T("walls.error", ex.Message), Style = (Style)FindResource("Sub"), TextWrapping = TextWrapping.Wrap });
        }
        finally { _chLoading = false; }
    }

    private void MoreChangelog()
    {
        if (_chMore is null) return;
        int at = ChangelogHost.Children.IndexOf(_chMore);
        if (at < 0) return;
        foreach (var e in _chEntries.Skip(_chShown).Take(ChangelogPage))
            ChangelogHost.Children.Insert(at++, ChangelogCard(e));
        _chShown = Math.Min(_chEntries.Count, _chShown + ChangelogPage);
        _chMore.Visibility = _chShown < _chEntries.Count ? Visibility.Visible : Visibility.Collapsed;
    }

    private Border ChangelogCard(Changelog.Entry e)
    {
        var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 12) };
        var sp = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(new TextBlock { Text = e.Title, Style = (Style)FindResource("H2"), FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
        string? badge = e.Version == Updater.Current.Number ? T("ch.installed") : e.Version > Updater.Current.Number ? T("ch.new") : null;
        if (badge is not null)
        {
            var b = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            b.SetResourceReference(Border.BackgroundProperty, e.Version > Updater.Current.Number ? "Accent" : "Line2");
            var bt = new TextBlock { Text = badge, FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            if (e.Version > Updater.Current.Number) bt.Foreground = Brushes.Black; else bt.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            b.Child = bt;
            head.Children.Add(b);
        }
        sp.Children.Add(head);
        foreach (var line in e.Lines)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var dot = new TextBlock { Text = "•", FontSize = 13.5 };
            dot.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            g.Children.Add(dot);
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 20 };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            AddMarkdown(tb.Inlines, line);
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);
            sp.Children.Add(g);
        }
        card.Child = sp;
        return card;
    }

    /// <summary>Markdown en linea: **negrita**, *cursiva*, `codigo` y [enlace](url) (se muestra solo el texto).</summary>
    internal static void AddMarkdown(InlineCollection into, string text)
    {
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]+\)", "$1");
        foreach (Match m in Regex.Matches(text, @"\*\*(.+?)\*\*|`([^`]+)`|(?<![*\w])\*(?!\s)(.+?)(?<!\s)\*(?![*\w])|[^*`]+|[*`]"))
        {
            if (m.Groups[1].Success) into.Add(new Run(m.Groups[1].Value) { FontWeight = FontWeights.SemiBold });
            else if (m.Groups[2].Success) into.Add(new Run(m.Groups[2].Value) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5 });
            else if (m.Groups[3].Success) into.Add(new Run(m.Groups[3].Value) { FontStyle = FontStyles.Italic });
            else into.Add(new Run(m.Value));
        }
    }
}
