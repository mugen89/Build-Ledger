using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.Infrastructure;

/// <summary>A context-menu item model rendered by the shared "MenuEntry.Style".</summary>
public sealed class MenuEntry
{
    public string Header { get; init; } = "";
    public string? Glyph { get; init; }
    public ICommand? Command { get; init; }
    public object? Parameter { get; init; }
    public IReadOnlyList<MenuEntry>? Children { get; init; }
    public bool IsSeparator { get; init; }
    public bool IsChecked { get; init; }
    public bool IsDanger { get; init; }
    public bool IsEnabled { get; init; } = true;
    public string? Gesture { get; init; }

    public static MenuEntry Separator => new() { IsSeparator = true, IsEnabled = false };

    public static MenuEntry Item(string header, string? glyph, Action action, string? gesture = null, bool danger = false, bool isChecked = false) =>
        new() { Header = header, Glyph = glyph, Command = new RelayCommand(action), Gesture = gesture, IsDanger = danger, IsChecked = isChecked };

    public static MenuEntry Async(string header, string? glyph, Func<Task> action, string? gesture = null, bool danger = false) =>
        new() { Header = header, Glyph = glyph, Command = new AsyncRelayCommand(action), Gesture = gesture, IsDanger = danger };

    public static MenuEntry Sub(string header, string? glyph, IEnumerable<MenuEntry> children) =>
        new() { Header = header, Glyph = glyph, Children = children.ToList() };
}

public interface IMenuProvider
{
    IEnumerable<MenuEntry> BuildMenu();
}

/// <summary>
/// Builds context menus lazily from an <see cref="IMenuProvider"/> when they open.
/// <c>OpenOnClick</c> turns a button into a drop-down menu button.
/// </summary>
public static class MenuBehavior
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.RegisterAttached("Source", typeof(object), typeof(MenuBehavior), new PropertyMetadata(null, OnSourceChanged));
    public static object? GetSource(DependencyObject d) => d.GetValue(SourceProperty);
    public static void SetSource(DependencyObject d, object? v) => d.SetValue(SourceProperty, v);

    public static readonly DependencyProperty OpenOnClickProperty =
        DependencyProperty.RegisterAttached("OpenOnClick", typeof(bool), typeof(MenuBehavior), new PropertyMetadata(false, OnOpenOnClickChanged));
    public static bool GetOpenOnClick(DependencyObject d) => (bool)d.GetValue(OpenOnClickProperty);
    public static void SetOpenOnClick(DependencyObject d, bool v) => d.SetValue(OpenOnClickProperty, v);

    static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.ContextMenuOpening -= OnOpening;
        if (e.NewValue == null) return;
        fe.ContextMenuOpening += OnOpening;
        // A placeholder menu guarantees the opening event is raised.
        if (fe.ContextMenu == null) fe.ContextMenu = new ContextMenu();
    }

    static void OnOpenOnClickChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase b) return;
        b.Click -= OnClick;
        if (e.NewValue is true) b.Click += OnClick;
    }

    static void OnOpening(object sender, ContextMenuEventArgs e)
    {
        var fe = (FrameworkElement)sender;
        var menu = Build(fe);
        if (menu == null)
        {
            e.Handled = true;
            return;
        }
        fe.ContextMenu = menu;
    }

    static void OnClick(object sender, RoutedEventArgs e)
    {
        var fe = (FrameworkElement)sender;
        var menu = Build(fe);
        if (menu == null) return;
        fe.ContextMenu = menu;
        menu.PlacementTarget = fe;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
        e.Handled = true;
    }

    static ContextMenu? Build(FrameworkElement fe)
    {
        var source = GetSource(fe);
        var items = source switch
        {
            IMenuProvider p => p.BuildMenu().ToList(),
            IEnumerable<MenuEntry> list => list.ToList(),
            _ => null,
        };
        if (items == null || items.Count == 0) return null;
        var menu = fe.ContextMenu ?? new ContextMenu();
        menu.ItemContainerStyle = (Style)Application.Current.FindResource("MenuEntry.Style");
        menu.ItemsSource = items;
        return menu;
    }
}

/// <summary>Wraps a menu-building method so XAML can bind to it (e.g. a drop-down button).</summary>
public sealed class LazyMenu(Func<IEnumerable<MenuEntry>> build) : IMenuProvider
{
    public IEnumerable<MenuEntry> BuildMenu() => build();
}
