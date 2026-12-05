using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;

namespace BuildLedger.App.Infrastructure;

/// <summary>
/// Obsidian-style [[link]] completion for any TextBox: typing <c>[[</c> opens a suggestion list of entries;
/// Enter / Tab inserts the link. Ctrl+Click on a link opens it.
/// Usage: <c>i:WikiAutocomplete.ProjectId="{Binding ProjectId}"</c> (set to "" for global context).
/// </summary>
public static class WikiAutocomplete
{
    public static readonly DependencyProperty ProjectIdProperty =
        DependencyProperty.RegisterAttached("ProjectId", typeof(string), typeof(WikiAutocomplete), new PropertyMetadata(null, OnAttach));
    public static string? GetProjectId(DependencyObject d) => (string?)d.GetValue(ProjectIdProperty);
    public static void SetProjectId(DependencyObject d, string? v) => d.SetValue(ProjectIdProperty, v);

    public static readonly DependencyProperty ExcludeIdProperty =
        DependencyProperty.RegisterAttached("ExcludeId", typeof(string), typeof(WikiAutocomplete), new PropertyMetadata(null));
    public static string? GetExcludeId(DependencyObject d) => (string?)d.GetValue(ExcludeIdProperty);
    public static void SetExcludeId(DependencyObject d, string? v) => d.SetValue(ExcludeIdProperty, v);

    sealed class State
    {
        public required TextBox Box;
        public Popup? Popup;
        public ListBox? List;
        public int Start;
    }

    static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("State", typeof(State), typeof(WikiAutocomplete));

    static void OnAttach(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb || tb.GetValue(StateProperty) != null) return;
        var st = new State { Box = tb };
        tb.SetValue(StateProperty, st);
        tb.TextChanged += (_, _) => Update(st);
        tb.PreviewKeyDown += (_, ev) => OnKey(st, ev);
        tb.LostKeyboardFocus += (_, ev) =>
        {
            if (st.Popup != null && ev.NewFocus is DependencyObject nf && IsInside(st.Popup.Child, nf)) return;
            Close(st);
        };
        tb.PreviewMouseLeftButtonDown += (_, ev) => OnClick(st, ev);
    }

    static bool IsInside(DependencyObject? root, DependencyObject d)
    {
        while (d != null)
        {
            if (d == root) return true;
            d = System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    static void OnClick(State st, MouseButtonEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        var tb = st.Box;
        int idx = tb.GetCharacterIndexFromPoint(e.GetPosition(tb), true);
        if (idx < 0) return;
        if (WikiLinks.LinkAt(tb.Text, idx) is not { } link) return;
        e.Handled = true;
        _ = AppServices.Main.OpenLinkAsync(link.Target, NullIfEmpty(GetProjectId(tb)));
    }

    static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    static void Update(State st)
    {
        var tb = st.Box;
        if (!tb.IsKeyboardFocused) { Close(st); return; }
        var partial = WikiLinks.PartialAtCaret(tb.Text, tb.CaretIndex);
        if (partial == null) { Close(st); return; }
        st.Start = partial.Value.Start;
        var hits = AppServices.Ledger.SuggestEntries(partial.Value.Partial, NullIfEmpty(GetProjectId(tb)), 8, GetExcludeId(tb));
        EnsurePopup(st);
        var cards = EntryCard.Build(hits, withProject: true);
        st.List!.ItemsSource = cards;
        st.List.SelectedIndex = cards.Count > 0 ? 0 : -1;
        st.Popup!.Tag = partial.Value.Partial;
        PositionPopup(st);
        st.Popup.IsOpen = cards.Count > 0;
    }

    static void EnsurePopup(State st)
    {
        if (st.Popup != null) return;
        st.List = new ListBox
        {
            MaxHeight = 300,
            MinWidth = 280,
            ItemTemplate = (DataTemplate)Application.Current.FindResource("Tmpl.LinkSuggestion"),
            Focusable = false,
        };
        st.List.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(st.List, (DependencyObject)e.OriginalSource) is ListBoxItem item)
            {
                st.List.SelectedItem = item.DataContext;
                Accept(st);
                e.Handled = true;
            }
        };
        var border = new Border { Style = (Style)Application.Current.FindResource("Popup.Panel") };
        var header = new TextBlock { Text = "LINK TO", Margin = new Thickness(8, 4, 0, 4), Style = (Style)Application.Current.FindResource("T.Caption") };
        var stack = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        stack.Children.Add(header);
        stack.Children.Add(st.List);
        border.Child = stack;
        st.Popup = new Popup
        {
            Child = border,
            AllowsTransparency = true,
            PlacementTarget = st.Box,
            Placement = PlacementMode.Relative,
            StaysOpen = true,
            Focusable = false,
        };
        border.SetResourceReference(TextElement.FontFamilyProperty, "F.UI");
    }

    static void PositionPopup(State st)
    {
        var rect = st.Box.GetRectFromCharacterIndex(Math.Clamp(st.Box.CaretIndex, 0, st.Box.Text.Length));
        if (rect.IsEmpty) return;
        st.Popup!.HorizontalOffset = Math.Max(0, rect.Left - 14);
        st.Popup.VerticalOffset = rect.Bottom + 2;
    }

    static void OnKey(State st, KeyEventArgs e)
    {
        if (st.Popup is not { IsOpen: true } || st.List == null) return;
        int count = st.List.Items.Count;
        switch (e.Key)
        {
            case Key.Down:
                st.List.SelectedIndex = (st.List.SelectedIndex + 1) % Math.Max(1, count);
                st.List.ScrollIntoView(st.List.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up:
                st.List.SelectedIndex = (st.List.SelectedIndex - 1 + count) % Math.Max(1, count);
                st.List.ScrollIntoView(st.List.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter or Key.Tab:
                if (st.List.SelectedItem != null)
                {
                    Accept(st);
                    e.Handled = true;
                }
                break;
            case Key.Escape:
                Close(st);
                e.Handled = true;
                break;
        }
    }

    static void Accept(State st)
    {
        if (st.List?.SelectedItem is not EntryCard card) return;
        var tb = st.Box;
        int caret = tb.CaretIndex;
        string text = tb.Text;
        // Replace "[[partial" (and a trailing "]]" if the user already typed it).
        int end = caret;
        if (end + 1 < text.Length + 1 && text.Length >= end + 2 && text.Substring(end, 2) == "]]") end += 2;
        var insert = $"[[{card.Title}]]";
        tb.Text = text[..st.Start] + insert + text[end..];
        tb.CaretIndex = st.Start + insert.Length;
        tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        Close(st);
        tb.Focus();
    }

    static void Close(State st)
    {
        if (st.Popup != null) st.Popup.IsOpen = false;
    }
}
