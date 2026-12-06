using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BuildLedger.App.Infrastructure;

/// <summary>
/// Remembers the text box on the page that was typed in last, so a prompt snippet can be put into it at the
/// cursor with one click (the box keeps its cursor and selection while the Scrambles are clicked).
/// Only boxes inside the page area count; search boxes and anything marked <c>Exclude</c> never do.
/// </summary>
public static class SnippetTarget
{
    static WeakReference<TextBox>? _target;
    static FrameworkElement? _area;

    /// <summary>The target appeared, went away or changed.</summary>
    public static event EventHandler? Changed;

    /// <summary>Text boxes inside an element marked with this (inherited) are never a target.</summary>
    public static readonly DependencyProperty ExcludeProperty =
        DependencyProperty.RegisterAttached("Exclude", typeof(bool), typeof(SnippetTarget),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetExclude(DependencyObject d) => (bool)d.GetValue(ExcludeProperty);
    public static void SetExclude(DependencyObject d, bool v) => d.SetValue(ExcludeProperty, v);

    /// <summary>Starts watching keyboard focus in <paramref name="window"/>; text boxes inside <paramref name="area"/> count.</summary>
    public static void Track(Window window, FrameworkElement area)
    {
        _area = area;
        window.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocus), handledEventsToo: true);
    }

    /// <summary>The text box a snippet would go into, or null when there is none (it is gone, hidden or read-only).</summary>
    public static TextBox? Current =>
        _target != null && _target.TryGetTarget(out var tb) && Usable(tb) ? tb : null;

    public static bool HasTarget => Current != null;

    static bool Usable(TextBox tb) => tb.IsLoaded && tb.IsVisible && tb.IsEnabled && !tb.IsReadOnly;

    static void OnFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is not TextBox tb || !Usable(tb) || GetExclude(tb) || IsSearchBox(tb)) return;
        if (_area == null || !Visuals.IsInside(tb, _area)) return;
        if (_target != null && _target.TryGetTarget(out var old))
        {
            if (ReferenceEquals(old, tb)) return;
            Unhook(old);
        }
        _target = new WeakReference<TextBox>(tb);
        tb.Unloaded += OnGone;
        tb.IsVisibleChanged += OnVisibleChanged;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    static bool IsSearchBox(TextBox tb) =>
        tb.Style != null && ReferenceEquals(tb.Style, Application.Current?.TryFindResource("SearchBox"));

    static void Unhook(TextBox tb)
    {
        tb.Unloaded -= OnGone;
        tb.IsVisibleChanged -= OnVisibleChanged;
    }

    static void OnGone(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb) Unhook(tb);
        _target = null;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => Changed?.Invoke(null, EventArgs.Empty);

    /// <summary>
    /// Puts <paramref name="snippet"/> into the target at its cursor (replacing what is selected there) and gives it
    /// the keyboard back. Commas go in between when it lands next to other words, as prompts are usually written.
    /// Returns false when there is no target.
    /// </summary>
    public static bool Insert(string snippet)
    {
        var tb = Current;
        if (tb == null) return false;
        var text = (snippet ?? "").Replace("\r\n", "\n").Trim().TrimEnd(',', ' ');
        if (text.Length == 0) return false;
        int start = Math.Clamp(tb.SelectionStart, 0, tb.Text.Length);
        int end = Math.Clamp(start + tb.SelectionLength, start, tb.Text.Length);
        var insert = Joined(tb.Text[..start], text, tb.Text[end..]);
        tb.SelectedText = insert; // one undo step in the box
        tb.Select(start + insert.Length, 0);
        tb.Focus();
        return true;
    }

    /// <summary>The snippet with the separators it needs between <paramref name="before"/> and <paramref name="after"/>.</summary>
    public static string Joined(string before, string text, string after)
    {
        string prefix = "", suffix = "";
        if (before.Length > 0)
        {
            char p = before[^1];
            if (char.IsLetterOrDigit(p) || p is ')' or ']' or '}' or '"' or '\'' or '>') prefix = ", ";
            else if (p is ',' or ';' or ':' or '.' or '!' or '?') prefix = " ";
        }
        if (after.Length > 0)
        {
            char n = after[0];
            if (char.IsLetterOrDigit(n) || n is '(' or '[' or '{' or '<' or '"') suffix = ", ";
        }
        return prefix + text + suffix;
    }
}
