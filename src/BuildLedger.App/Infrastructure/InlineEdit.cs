using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BuildLedger.App.Infrastructure;

/// <summary>
/// A text box that edits something in place (a file name on its card): it takes the keyboard and selects its
/// text when it shows up; Enter or leaving it runs <c>Commit</c>, Esc runs <c>Cancel</c>.
/// </summary>
public static class InlineEdit
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(InlineEdit), new PropertyMetadata(false, OnChanged));
    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool v) => d.SetValue(IsEnabledProperty, v);

    public static readonly DependencyProperty CommitProperty =
        DependencyProperty.RegisterAttached("Commit", typeof(ICommand), typeof(InlineEdit));
    public static ICommand? GetCommit(DependencyObject d) => (ICommand?)d.GetValue(CommitProperty);
    public static void SetCommit(DependencyObject d, ICommand? v) => d.SetValue(CommitProperty, v);

    public static readonly DependencyProperty CancelProperty =
        DependencyProperty.RegisterAttached("Cancel", typeof(ICommand), typeof(InlineEdit));
    public static ICommand? GetCancel(DependencyObject d) => (ICommand?)d.GetValue(CancelProperty);
    public static void SetCancel(DependencyObject d, ICommand? v) => d.SetValue(CancelProperty, v);

    public static readonly DependencyProperty ParameterProperty =
        DependencyProperty.RegisterAttached("Parameter", typeof(object), typeof(InlineEdit));
    public static object? GetParameter(DependencyObject d) => d.GetValue(ParameterProperty);
    public static void SetParameter(DependencyObject d, object? v) => d.SetValue(ParameterProperty, v);

    /// <summary>True for a text box that handles Esc itself (the window must not take Esc from it).</summary>
    public static bool IsInlineEditor(object? focused) => focused is TextBox tb && GetIsEnabled(tb);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb || e.OldValue is true) return;
        tb.IsVisibleChanged += (_, _) => { if (tb.IsVisible) Activate(tb); };
        tb.Loaded += (_, _) => { if (tb.IsVisible) Activate(tb); };
        tb.PreviewKeyDown += OnKey;
        tb.LostKeyboardFocus += (_, _) => Run(tb, GetCommit(tb), refocus: false);
    }

    static void Activate(TextBox tb) =>
        tb.Dispatcher.BeginInvoke(() =>
        {
            if (!tb.IsVisible) return;
            tb.Focus();
            Keyboard.Focus(tb);
            tb.SelectAll();
        }, DispatcherPriority.Input);

    static void OnKey(object sender, KeyEventArgs e)
    {
        var tb = (TextBox)sender;
        switch (e.Key)
        {
            case Key.Enter:
                Run(tb, GetCommit(tb), refocus: true);
                e.Handled = true;
                break;
            case Key.Escape:
                Run(tb, GetCancel(tb), refocus: true);
                e.Handled = true;
                break;
        }
    }

    static void Run(TextBox tb, ICommand? command, bool refocus)
    {
        // The command first: Esc must cancel before the box loses the keyboard (losing it commits).
        var p = GetParameter(tb);
        if (command?.CanExecute(p) == true) command.Execute(p);
        if (refocus) FocusHost(tb);
    }

    /// <summary>Hands the keyboard back to the closest focusable panel around it (the gallery, so its keys keep working).</summary>
    static void FocusHost(DependencyObject from)
    {
        var d = VisualTreeHelper.GetParent(from);
        while (d != null)
        {
            if (d is UIElement { Focusable: true, IsVisible: true } el && el is not Button && el is not TextBox)
            {
                el.Focus();
                return;
            }
            d = VisualTreeHelper.GetParent(d);
        }
        Keyboard.ClearFocus();
    }
}
