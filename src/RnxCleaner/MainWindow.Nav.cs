using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RnxCleaner;

/// <summary>
/// Menu lateral en grupos desplegables (acordeon): Juegos (con CS2 dentro), Pantalla, Windows, Personalizacion y Ajustes.
/// Al abrir un grupo se cierran los demas, salvo el que contiene la pagina abierta.
/// </summary>
public partial class MainWindow
{
    private sealed record NavGroupDef(ToggleButton Toggle, Panel Items, ToggleButton? Parent);

    private NavGroupDef[]? _groups;

    private NavGroupDef[] Groups => _groups ??=
    [
        new(NavGamesGroup, NavGamesItems, null),
        new(NavCs2Group, NavCs2Items, NavGamesGroup),
        new(NavSteamGroup, NavSteamItems, NavGamesGroup),
        new(NavDisplayGroup, NavDisplayItems, null),
        new(NavWinGroup, NavWinItems, null),
        new(NavPersonalGroup, NavPersonalItems, null),
        new(NavSettingsGroup, NavSettingsItems, null),
    ];

    private void NavGroup_Click(object s, RoutedEventArgs e)
    {
        if (s is ToggleButton t && Groups.FirstOrDefault(g => g.Toggle == t) is { } g) SetGroup(g, t.IsChecked == true);
    }

    private void SetGroup(NavGroupDef g, bool open)
    {
        if (open)
        {
            // Se abren tambien los grupos de arriba (CS2 esta dentro de Juegos)
            if (g.Parent is { } p) SetGroup(Groups.First(x => x.Toggle == p), true);
            // Acordeon: se cierran los grupos del mismo nivel que no tienen la pagina abierta
            foreach (var o in Groups)
                if (o != g && o.Parent == g.Parent && o.Toggle.IsChecked == true && !HasCheckedItem(o.Items))
                { o.Toggle.IsChecked = false; o.Items.Visibility = Visibility.Collapsed; }
        }
        g.Toggle.IsChecked = open;
        g.Items.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        UpdateGroupBadges();
    }

    /// <summary>Al entrar en una pagina (desde el menu o desde un boton) se abre su grupo.</summary>
    private void OpenGroupsFor(object sender)
    {
        // Durante InitializeComponent "Limpieza" se marca antes de que existan los grupos
        if (sender is not RadioButton r || NavSettingsItems is null) return;
        foreach (var g in Groups)
            if (g.Items.Children.Contains(r)) SetGroup(g, true);
    }

    private static bool HasCheckedItem(Panel p) =>
        p.Children.OfType<FrameworkElement>().Any(c => c is RadioButton { IsChecked: true } || c is Panel sub && HasCheckedItem(sub));

    /// <summary>Con Windows cerrado, sus avisos (driver NVIDIA nuevo, problema en un disco) se ven en la cabecera.</summary>
    private void UpdateGroupBadges()
    {
        if (WinGroupBadge is null) return;
        bool closed = NavWinItems.Visibility != Visibility.Visible;
        WinGroupBadge.Visibility = closed && NvBadge.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        WinGroupWarn.Visibility = closed && DiskBadge.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }
}
