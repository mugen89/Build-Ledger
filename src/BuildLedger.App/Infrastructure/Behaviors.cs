using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace BuildLedger.App.Infrastructure;

/// <summary>Placeholder text for TextBox / ComboBox templates.</summary>
public static class Hint
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Hint), new FrameworkPropertyMetadata(""));

    public static string GetText(DependencyObject d) => (string)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string value) => d.SetValue(TextProperty, value);
}

/// <summary>Attached visual parameters used by the shared button / toggle templates.</summary>
public static class Btn
{
    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.RegisterAttached("CornerRadius", typeof(CornerRadius), typeof(Btn), new FrameworkPropertyMetadata(new CornerRadius(7)));
    public static CornerRadius GetCornerRadius(DependencyObject d) => (CornerRadius)d.GetValue(CornerRadiusProperty);
    public static void SetCornerRadius(DependencyObject d, CornerRadius v) => d.SetValue(CornerRadiusProperty, v);

    public static readonly DependencyProperty HoverBackgroundProperty =
        DependencyProperty.RegisterAttached("HoverBackground", typeof(Brush), typeof(Btn), new FrameworkPropertyMetadata(null));
    public static Brush? GetHoverBackground(DependencyObject d) => (Brush?)d.GetValue(HoverBackgroundProperty);
    public static void SetHoverBackground(DependencyObject d, Brush? v) => d.SetValue(HoverBackgroundProperty, v);

    public static readonly DependencyProperty HoverBorderBrushProperty =
        DependencyProperty.RegisterAttached("HoverBorderBrush", typeof(Brush), typeof(Btn), new FrameworkPropertyMetadata(null));
    public static Brush? GetHoverBorderBrush(DependencyObject d) => (Brush?)d.GetValue(HoverBorderBrushProperty);
    public static void SetHoverBorderBrush(DependencyObject d, Brush? v) => d.SetValue(HoverBorderBrushProperty, v);

    public static readonly DependencyProperty HoverForegroundProperty =
        DependencyProperty.RegisterAttached("HoverForeground", typeof(Brush), typeof(Btn), new FrameworkPropertyMetadata(null));
    public static Brush? GetHoverForeground(DependencyObject d) => (Brush?)d.GetValue(HoverForegroundProperty);
    public static void SetHoverForeground(DependencyObject d, Brush? v) => d.SetValue(HoverForegroundProperty, v);

    public static readonly DependencyProperty PressedBackgroundProperty =
        DependencyProperty.RegisterAttached("PressedBackground", typeof(Brush), typeof(Btn), new FrameworkPropertyMetadata(null));
    public static Brush? GetPressedBackground(DependencyObject d) => (Brush?)d.GetValue(PressedBackgroundProperty);
    public static void SetPressedBackground(DependencyObject d, Brush? v) => d.SetValue(PressedBackgroundProperty, v);

    public static readonly DependencyProperty CheckedBackgroundProperty =
        DependencyProperty.RegisterAttached("CheckedBackground", typeof(Brush), typeof(Btn), new FrameworkPropertyMetadata(null));
    public static Brush? GetCheckedBackground(DependencyObject d) => (Brush?)d.GetValue(CheckedBackgroundProperty);
    public static void SetCheckedBackground(DependencyObject d, Brush? v) => d.SetValue(CheckedBackgroundProperty, v);

    public static readonly DependencyProperty CheckedForegroundProperty =
        DependencyProperty.RegisterAttached("CheckedForeground", typeof(Brush), typeof(Btn), new FrameworkPropertyMetadata(null));
    public static Brush? GetCheckedForeground(DependencyObject d) => (Brush?)d.GetValue(CheckedForegroundProperty);
    public static void SetCheckedForeground(DependencyObject d, Brush? v) => d.SetValue(CheckedForegroundProperty, v);

    public static readonly DependencyProperty CheckedBorderBrushProperty =
        DependencyProperty.RegisterAttached("CheckedBorderBrush", typeof(Brush), typeof(Btn), new FrameworkPropertyMetadata(null));
    public static Brush? GetCheckedBorderBrush(DependencyObject d) => (Brush?)d.GetValue(CheckedBorderBrushProperty);
    public static void SetCheckedBorderBrush(DependencyObject d, Brush? v) => d.SetValue(CheckedBorderBrushProperty, v);

    /// <summary>Marks a navigation button as the current page.</summary>
    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.RegisterAttached("IsActive", typeof(bool), typeof(Btn), new FrameworkPropertyMetadata(false));
    public static bool GetIsActive(DependencyObject d) => (bool)d.GetValue(IsActiveProperty);
    public static void SetIsActive(DependencyObject d, bool v) => d.SetValue(IsActiveProperty, v);

    /// <summary>Glyph shown by templates that support an icon.</summary>
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.RegisterAttached("Glyph", typeof(string), typeof(Btn), new FrameworkPropertyMetadata(""));
    public static string GetGlyph(DependencyObject d) => (string)d.GetValue(GlyphProperty);
    public static void SetGlyph(DependencyObject d, string v) => d.SetValue(GlyphProperty, v);
}

/// <summary>Rounded clipping for any element (images inside rounded cards).</summary>
public static class Clip
{
    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.RegisterAttached("CornerRadius", typeof(double), typeof(Clip), new PropertyMetadata(0d, OnChanged));

    public static double GetCornerRadius(DependencyObject d) => (double)d.GetValue(CornerRadiusProperty);
    public static void SetCornerRadius(DependencyObject d, double v) => d.SetValue(CornerRadiusProperty, v);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.SizeChanged -= OnSizeChanged;
        if ((double)e.NewValue > 0)
        {
            fe.SizeChanged += OnSizeChanged;
            Apply(fe);
        }
        else fe.Clip = null;
    }

    static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Apply((FrameworkElement)sender);

    static void Apply(FrameworkElement fe)
    {
        var r = GetCornerRadius(fe);
        if (fe.ActualWidth <= 0 || fe.ActualHeight <= 0) return;
        var g = new RectangleGeometry(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight), r, r);
        g.Freeze();
        fe.Clip = g;
    }
}

/// <summary>Keyboard / focus helpers for text boxes.</summary>
public static class InputBehavior
{
    // Enter executes a command (Ctrl+Enter when the box accepts returns).
    public static readonly DependencyProperty EnterCommandProperty =
        DependencyProperty.RegisterAttached("EnterCommand", typeof(ICommand), typeof(InputBehavior), new PropertyMetadata(null, OnEnterChanged));
    public static ICommand? GetEnterCommand(DependencyObject d) => (ICommand?)d.GetValue(EnterCommandProperty);
    public static void SetEnterCommand(DependencyObject d, ICommand? v) => d.SetValue(EnterCommandProperty, v);

    public static readonly DependencyProperty EnterCommandParameterProperty =
        DependencyProperty.RegisterAttached("EnterCommandParameter", typeof(object), typeof(InputBehavior), new PropertyMetadata(null));
    public static object? GetEnterCommandParameter(DependencyObject d) => d.GetValue(EnterCommandParameterProperty);
    public static void SetEnterCommandParameter(DependencyObject d, object? v) => d.SetValue(EnterCommandParameterProperty, v);

    public static readonly DependencyProperty EscapeCommandProperty =
        DependencyProperty.RegisterAttached("EscapeCommand", typeof(ICommand), typeof(InputBehavior), new PropertyMetadata(null, OnEnterChanged));
    public static ICommand? GetEscapeCommand(DependencyObject d) => (ICommand?)d.GetValue(EscapeCommandProperty);
    public static void SetEscapeCommand(DependencyObject d, ICommand? v) => d.SetValue(EscapeCommandProperty, v);

    /// <summary>A double-click runs a command with the element's DataContext (single clicks keep their own meaning).</summary>
    public static readonly DependencyProperty DoubleClickCommandProperty =
        DependencyProperty.RegisterAttached("DoubleClickCommand", typeof(ICommand), typeof(InputBehavior), new PropertyMetadata(null, OnDoubleClickChanged));
    public static ICommand? GetDoubleClickCommand(DependencyObject d) => (ICommand?)d.GetValue(DoubleClickCommandProperty);
    public static void SetDoubleClickCommand(DependencyObject d, ICommand? v) => d.SetValue(DoubleClickCommandProperty, v);

    static void OnDoubleClickChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el) return;
        el.PreviewMouseLeftButtonDown -= OnDoubleClick;
        if (e.NewValue != null) el.PreviewMouseLeftButtonDown += OnDoubleClick;
    }

    static void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || sender is not FrameworkElement fe || GetDoubleClickCommand(fe) is not { } cmd) return;
        var param = fe.DataContext;
        if (!cmd.CanExecute(param)) return;
        cmd.Execute(param);
        e.Handled = true;
    }

    static void OnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el) return;
        el.PreviewKeyDown -= OnKeyDown;
        el.PreviewKeyDown += OnKeyDown;
    }

    static void OnKeyDown(object sender, KeyEventArgs e)
    {
        var d = (DependencyObject)sender;
        if (e.Key == Key.Escape && GetEscapeCommand(d) is { } esc)
        {
            if (esc.CanExecute(null)) esc.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Enter || GetEnterCommand(d) is not { } cmd) return;
        bool multiline = sender is TextBox { AcceptsReturn: true };
        if (multiline && (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (sender is TextBox tb) tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        var param = GetEnterCommandParameter(d) ?? (sender as TextBox)?.Text;
        if (cmd.CanExecute(param)) cmd.Execute(param);
        e.Handled = true;
    }

    // Enter commits a LostFocus binding and moves focus away (for inline title editing).
    public static readonly DependencyProperty CommitOnEnterProperty =
        DependencyProperty.RegisterAttached("CommitOnEnter", typeof(bool), typeof(InputBehavior), new PropertyMetadata(false, OnCommitChanged));
    public static bool GetCommitOnEnter(DependencyObject d) => (bool)d.GetValue(CommitOnEnterProperty);
    public static void SetCommitOnEnter(DependencyObject d, bool v) => d.SetValue(CommitOnEnterProperty, v);

    static void OnCommitChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ComboBox cb)
        {
            // An editable combo bound with UpdateSourceTrigger=LostFocus: Enter or picking from the list commits.
            cb.PreviewKeyDown -= OnComboCommitKey;
            cb.SelectionChanged -= OnComboPicked;
            if (!(bool)e.NewValue) return;
            cb.PreviewKeyDown += OnComboCommitKey;
            cb.SelectionChanged += OnComboPicked;
            return;
        }
        if (d is not TextBox tb) return;
        tb.KeyDown -= OnCommitKey;
        if ((bool)e.NewValue) tb.KeyDown += OnCommitKey;
    }

    static void OnComboCommitKey(object sender, KeyEventArgs e)
    {
        if (sender is not ComboBox cb || e.Key != Key.Enter) return;
        cb.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
        cb.IsDropDownOpen = false;
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    static void OnComboPicked(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: not null } cb) return;
        // The text follows the selection after this event: commit once it has.
        cb.Dispatcher.BeginInvoke(() => cb.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource(),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    static void OnCommitKey(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb) return;
        if (e.Key == Key.Enter && !tb.AcceptsReturn)
        {
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(tb), null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    public static readonly DependencyProperty SelectAllOnFocusProperty =
        DependencyProperty.RegisterAttached("SelectAllOnFocus", typeof(bool), typeof(InputBehavior), new PropertyMetadata(false, OnSelectAllChanged));
    public static bool GetSelectAllOnFocus(DependencyObject d) => (bool)d.GetValue(SelectAllOnFocusProperty);
    public static void SetSelectAllOnFocus(DependencyObject d, bool v) => d.SetValue(SelectAllOnFocusProperty, v);

    static void OnSelectAllChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;
        tb.GotKeyboardFocus -= SelectAll;
        if ((bool)e.NewValue) tb.GotKeyboardFocus += SelectAll;
    }

    static void SelectAll(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

    // Focus when the element becomes visible / loaded.
    public static readonly DependencyProperty FocusOnLoadProperty =
        DependencyProperty.RegisterAttached("FocusOnLoad", typeof(bool), typeof(InputBehavior), new PropertyMetadata(false, OnFocusChanged));
    public static bool GetFocusOnLoad(DependencyObject d) => (bool)d.GetValue(FocusOnLoadProperty);
    public static void SetFocusOnLoad(DependencyObject d, bool v) => d.SetValue(FocusOnLoadProperty, v);

    static void OnFocusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        void Focus()
        {
            fe.Dispatcher.BeginInvoke(new Action(() =>
            {
                fe.Focus();
                Keyboard.Focus(fe);
                if (fe is TextBox tb) tb.CaretIndex = tb.Text.Length;
            }), System.Windows.Threading.DispatcherPriority.Input);
        }
        if (fe.IsLoaded) Focus();
        fe.Loaded += (_, _) => Focus();
        fe.IsVisibleChanged += (_, args) => { if (args.NewValue is true) Focus(); };
    }
}

/// <summary>Pushes ActualWidth / ActualHeight into bindable properties.</summary>
public static class SizeObserver
{
    public static readonly DependencyProperty ObserveProperty =
        DependencyProperty.RegisterAttached("Observe", typeof(bool), typeof(SizeObserver), new PropertyMetadata(false, OnObserve));
    public static bool GetObserve(DependencyObject d) => (bool)d.GetValue(ObserveProperty);
    public static void SetObserve(DependencyObject d, bool v) => d.SetValue(ObserveProperty, v);

    public static readonly DependencyProperty WidthProperty =
        DependencyProperty.RegisterAttached("Width", typeof(double), typeof(SizeObserver), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static double GetWidth(DependencyObject d) => (double)d.GetValue(WidthProperty);
    public static void SetWidth(DependencyObject d, double v) => d.SetValue(WidthProperty, v);

    public static readonly DependencyProperty HeightProperty =
        DependencyProperty.RegisterAttached("Height", typeof(double), typeof(SizeObserver), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static double GetHeight(DependencyObject d) => (double)d.GetValue(HeightProperty);
    public static void SetHeight(DependencyObject d, double v) => d.SetValue(HeightProperty, v);

    static void OnObserve(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.SizeChanged -= OnSize;
        if (e.NewValue is true)
        {
            fe.SizeChanged += OnSize;
            if (fe.IsLoaded) Push(fe);
        }
    }

    static void OnSize(object sender, SizeChangedEventArgs e) => Push((FrameworkElement)sender);

    static void Push(FrameworkElement fe)
    {
        fe.SetCurrentValue(WidthProperty, fe.ActualWidth);
        fe.SetCurrentValue(HeightProperty, fe.ActualHeight);
    }
}

/// <summary>Visual-tree helpers.</summary>
public static class Visuals
{
    public static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    public static T? FindChild<T>(DependencyObject? parent, string? name = null) where T : FrameworkElement
    {
        if (parent == null) return null;
        int n = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t && (name == null || t.Name == name)) return t;
            var deeper = FindChild<T>(child, name);
            if (deeper != null) return deeper;
        }
        return null;
    }

    /// <summary>Whether <paramref name="d"/> is <paramref name="root"/> or inside it (text runs included).</summary>
    public static bool IsInside(DependencyObject? d, DependencyObject root)
    {
        while (d != null)
        {
            if (ReferenceEquals(d, root)) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    public static bool IsInsideTextInput(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is TextBoxBase or PasswordBox or ComboBox or Slider or ScrollBar) return true;
            if (d is ListBoxItem) return false;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }
}

/// <summary>Scrolls an element into view when <c>When</c> turns true (e.g. a selected card in a long lane).</summary>
public static class Reveal
{
    public static readonly DependencyProperty WhenProperty =
        DependencyProperty.RegisterAttached("When", typeof(bool), typeof(Reveal), new PropertyMetadata(false, OnWhenChanged));
    public static bool GetWhen(DependencyObject d) => (bool)d.GetValue(WhenProperty);
    public static void SetWhen(DependencyObject d, bool v) => d.SetValue(WhenProperty, v);

    static void OnWhenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        if (fe.IsLoaded) fe.Dispatcher.BeginInvoke(() => fe.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
        else
        {
            void OnLoaded(object s, RoutedEventArgs a)
            {
                fe.Loaded -= OnLoaded;
                if (GetWhen(fe)) fe.Dispatcher.BeginInvoke(() => fe.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            fe.Loaded += OnLoaded;
        }
    }
}
