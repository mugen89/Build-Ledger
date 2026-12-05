using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Infrastructure;

/// <summary>Data items can expose a file path (dragged out to Explorer / other apps) or a link text.</summary>
public interface IDragPayload
{
    string? DragFilePath { get; }
    string? DragText { get; }

    /// <summary>Every file the drag carries: several when a selection is dragged.</summary>
    IReadOnlyList<string> DragFilePaths => DragFilePath is { } p ? [p] : [];

    /// <summary>The items that travel together (a selection); just the dragged one by default.</summary>
    IReadOnlyList<object> DragGroup => [this];
}

/// <summary>
/// Drag to reorder the items of an ItemsControl. On drop the <c>Command</c> receives
/// <see cref="ReorderArgs"/>(item, target, after). Items also carry their file / link so they can be dragged
/// into other apps.
/// </summary>
public static class DragReorder
{
    public const string Format = "BuildLedger.Item";

    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(DragReorder), new PropertyMetadata(null, OnChanged));
    public static ICommand? GetCommand(DependencyObject d) => (ICommand?)d.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject d, ICommand? v) => d.SetValue(CommandProperty, v);

    /// <summary>Allow dragging items out (files / links) even without reordering.</summary>
    public static readonly DependencyProperty DragOutProperty =
        DependencyProperty.RegisterAttached("DragOut", typeof(bool), typeof(DragReorder), new PropertyMetadata(false, OnChanged));
    public static bool GetDragOut(DependencyObject d) => (bool)d.GetValue(DragOutProperty);
    public static void SetDragOut(DependencyObject d, bool v) => d.SetValue(DragOutProperty, v);

    /// <summary>Use the horizontal position to decide before / after (wrap panels, grids).</summary>
    public static readonly DependencyProperty HorizontalProperty =
        DependencyProperty.RegisterAttached("Horizontal", typeof(bool), typeof(DragReorder), new PropertyMetadata(false));
    public static bool GetHorizontal(DependencyObject d) => (bool)d.GetValue(HorizontalProperty);
    public static void SetHorizontal(DependencyObject d, bool v) => d.SetValue(HorizontalProperty, v);

    /// <summary>
    /// Also take items dragged from other lists (e.g. cards moving between lanes) when the command's
    /// CanExecute accepts the <see cref="ReorderArgs"/>. Without a target item (empty space) they fall through
    /// to outer drop targets.
    /// </summary>
    public static readonly DependencyProperty AcceptForeignProperty =
        DependencyProperty.RegisterAttached("AcceptForeign", typeof(bool), typeof(DragReorder), new PropertyMetadata(false));
    public static bool GetAcceptForeign(DependencyObject d) => (bool)d.GetValue(AcceptForeignProperty);
    public static void SetAcceptForeign(DependencyObject d, bool v) => d.SetValue(AcceptForeignProperty, v);

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(DragReorder), new PropertyMetadata(true));
    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool v) => d.SetValue(IsEnabledProperty, v);

    /// <summary>A press on this element (and what is inside it) never starts a drag: a handle with its own job.</summary>
    public static readonly DependencyProperty IgnoreProperty =
        DependencyProperty.RegisterAttached("Ignore", typeof(bool), typeof(DragReorder), new PropertyMetadata(false));
    public static bool GetIgnore(DependencyObject d) => (bool)d.GetValue(IgnoreProperty);
    public static void SetIgnore(DependencyObject d, bool v) => d.SetValue(IgnoreProperty, v);

    static bool IsIgnored(DependencyObject? d)
    {
        while (d != null)
        {
            if (GetIgnore(d)) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    /// <summary>True while an item is being dragged out of any list.</summary>
    public static bool IsDragging { get; private set; }

    /// <summary>Counts drags started; a press followed by a drag is not a click (compare before and after).</summary>
    public static int DragCount { get; private set; }

    sealed class State
    {
        public Point Start;
        public object? Item;
        public FrameworkElement? Container;
        public InsertionAdorner? Adorner;
        public bool Dragging;
    }

    static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("State", typeof(State), typeof(DragReorder));

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl ic) return;
        if (ic.GetValue(StateProperty) != null) return;
        ic.SetValue(StateProperty, new State());
        ic.PreviewMouseLeftButtonDown += OnDown;
        ic.PreviewMouseMove += OnMove;
        ic.PreviewMouseLeftButtonUp += (_, _) => ((State)ic.GetValue(StateProperty)).Item = null;
        ic.AllowDrop = true;
        ic.DragOver += OnDragOver;
        ic.DragLeave += (_, _) => ClearAdorner((State)ic.GetValue(StateProperty));
        ic.Drop += OnDrop;
    }

    static void OnDown(object sender, MouseButtonEventArgs e)
    {
        var ic = (ItemsControl)sender;
        var st = (State)ic.GetValue(StateProperty);
        st.Item = null;
        if (e.OriginalSource is DependencyObject src && (Visuals.IsInsideTextInput(src) || IsInsideThumb(src) || IsIgnored(src))) return;
        var container = ContainerAt(ic, e.OriginalSource as DependencyObject);
        if (container == null) return;
        st.Start = e.GetPosition(ic);
        st.Container = container;
        st.Item = ic.ItemContainerGenerator.ItemFromContainer(container);
        if (st.Item == DependencyProperty.UnsetValue) st.Item = null;
    }

    static bool IsInsideThumb(DependencyObject d)
    {
        while (d != null)
        {
            if (d is Thumb or ScrollBar) return true;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    static FrameworkElement? ContainerAt(ItemsControl ic, DependencyObject? element)
    {
        if (element == null) return null;
        if (element is not Visual and not System.Windows.Media.Media3D.Visual3D)
            element = LogicalTreeHelper.GetParent(element) ?? element;
        return ItemsControl.ContainerFromElement(ic, element) as FrameworkElement;
    }

    static void OnMove(object sender, MouseEventArgs e)
    {
        var ic = (ItemsControl)sender;
        var st = (State)ic.GetValue(StateProperty);
        if (st.Item == null || e.LeftButton != MouseButtonState.Pressed || st.Dragging) return;
        var pos = e.GetPosition(ic);
        if (Math.Abs(pos.X - st.Start.X) < SystemParameters.MinimumHorizontalDragDistance * 2 &&
            Math.Abs(pos.Y - st.Start.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;

        bool canReorder = GetCommand(ic) != null && GetIsEnabled(ic);
        if (!canReorder && !GetDragOut(ic)) return;

        var item = st.Item;
        var data = new DataObject();
        data.SetData(Format, item);
        var effects = DragDropEffects.Move;
        // A selection moves together: every member's card dims, and Explorer gets all of the files.
        var dimmed = new List<UIElement>();
        if (item is IDragPayload payload)
        {
            var files = payload.DragFilePaths.Where(File.Exists).ToArray();
            if (files.Length > 0)
            {
                var list = new StringCollection();
                list.AddRange(files);
                data.SetFileDropList(list);
                effects |= DragDropEffects.Copy;
            }
            if (payload.DragText != null)
            {
                data.SetText(payload.DragText);
                effects |= DragDropEffects.Copy;
            }
            foreach (var member in payload.DragGroup)
                if (!ReferenceEquals(member, item) && ic.ItemContainerGenerator.ContainerFromItem(member) is UIElement c) dimmed.Add(c);
        }
        if (st.Container != null) dimmed.Add(st.Container);
        st.Dragging = true;
        IsDragging = true;
        DragCount++;
        try
        {
            foreach (var c in dimmed) c.Opacity = 0.5;
            DragDrop.DoDragDrop(ic, data, effects);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        finally
        {
            foreach (var c in dimmed) c.Opacity = 1;
            st.Dragging = false;
            IsDragging = false;
            st.Item = null;
            ClearAdorner(st);
        }
    }

    static void OnDragOver(object sender, DragEventArgs e)
    {
        var ic = (ItemsControl)sender;
        var st = (State)ic.GetValue(StateProperty);
        if (!e.Data.GetDataPresent(Format) || GetCommand(ic) == null || !GetIsEnabled(ic)) return;
        var dragged = e.Data.GetData(Format);
        bool horizontal = GetHorizontal(ic);
        if (!ic.Items.Contains(dragged))
        {
            // Foreign item: accepted only when asked to and when it lands on an item the command takes.
            var over = GetAcceptForeign(ic) && dragged != null ? ContainerAt(ic, e.OriginalSource as DependencyObject) : null;
            var overItem = over == null ? null : ic.ItemContainerGenerator.ItemFromContainer(over);
            if (over == null || overItem == null || overItem == DependencyProperty.UnsetValue)
            {
                ClearAdorner(st);
                return; // let other targets handle it
            }
            var op = e.GetPosition(over);
            bool overAfter = horizontal ? op.X > over.ActualWidth / 2 : op.Y > over.ActualHeight / 2;
            if (!GetCommand(ic)!.CanExecute(new ReorderArgs(dragged!, overItem, overAfter)))
            {
                ClearAdorner(st);
                return;
            }
        }
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
        var target = ContainerAt(ic, e.OriginalSource as DependencyObject);
        if (target == null) { ClearAdorner(st); return; }
        var p = e.GetPosition(target);
        bool after = horizontal ? p.X > target.ActualWidth / 2 : p.Y > target.ActualHeight / 2;
        if (st.Adorner?.AdornedElement != target)
        {
            ClearAdorner(st);
            var layer = AdornerLayer.GetAdornerLayer(target);
            if (layer == null) return;
            st.Adorner = new InsertionAdorner(target, horizontal);
            layer.Add(st.Adorner);
        }
        st.Adorner!.After = after;
    }

    static void OnDrop(object sender, DragEventArgs e)
    {
        var ic = (ItemsControl)sender;
        var st = (State)ic.GetValue(StateProperty);
        ClearAdorner(st);
        if (!e.Data.GetDataPresent(Format)) return;
        var cmd = GetCommand(ic);
        var dragged = e.Data.GetData(Format);
        if (cmd == null || dragged == null || (!ic.Items.Contains(dragged) && !GetAcceptForeign(ic))) return;
        var target = ContainerAt(ic, e.OriginalSource as DependencyObject);
        if (target == null) return;
        var targetItem = ic.ItemContainerGenerator.ItemFromContainer(target);
        if (targetItem == null || targetItem == DependencyProperty.UnsetValue || ReferenceEquals(targetItem, dragged)) return;
        var p = e.GetPosition(target);
        bool after = GetHorizontal(ic) ? p.X > target.ActualWidth / 2 : p.Y > target.ActualHeight / 2;
        var args = new ReorderArgs(dragged, targetItem, after);
        if (cmd.CanExecute(args))
        {
            cmd.Execute(args);
            e.Handled = true;
        }
        else if (ic.Items.Contains(dragged)) e.Handled = true;
    }

    /// <summary>Hides the insertion line, for a nested drop target that takes the drag itself.</summary>
    public static void ClearIndicator(ItemsControl ic)
    {
        if (ic.GetValue(StateProperty) is State st) ClearAdorner(st);
    }

    static void ClearAdorner(State st)
    {
        if (st.Adorner == null) return;
        AdornerLayer.GetAdornerLayer(st.Adorner.AdornedElement)?.Remove(st.Adorner);
        st.Adorner = null;
    }

    sealed class InsertionAdorner : Adorner
    {
        readonly bool _horizontal;
        bool _after;

        public InsertionAdorner(UIElement adorned, bool horizontal) : base(adorned)
        {
            _horizontal = horizontal;
            IsHitTestVisible = false;
        }

        public bool After
        {
            get => _after;
            set { if (_after != value) { _after = value; InvalidateVisual(); } }
        }

        protected override void OnRender(DrawingContext dc)
        {
            var brush = (Brush?)TryFindResource("B.Accent") ?? Brushes.LimeGreen;
            var size = AdornedElement.RenderSize;
            const double t = 3;
            Rect r = _horizontal
                ? new Rect(_after ? size.Width + 4 : -7, 2, t, Math.Max(0, size.Height - 4))
                : new Rect(4, _after ? size.Height - 1 : -2, Math.Max(0, size.Width - 8), t);
            dc.DrawRoundedRectangle(brush, null, r, 1.5, 1.5);
        }
    }
}

/// <summary>Makes an element accept items dragged from a <see cref="DragReorder"/> list.</summary>
public static class ItemDrop
{
    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(ItemDrop), new PropertyMetadata(null, OnChanged));
    public static ICommand? GetCommand(DependencyObject d) => (ICommand?)d.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject d, ICommand? v) => d.SetValue(CommandProperty, v);

    public static readonly DependencyProperty IsOverProperty =
        DependencyProperty.RegisterAttached("IsOver", typeof(bool), typeof(ItemDrop), new PropertyMetadata(false));
    public static bool GetIsOver(DependencyObject d) => (bool)d.GetValue(IsOverProperty);
    public static void SetIsOver(DependencyObject d, bool v) => d.SetValue(IsOverProperty, v);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el) return;
        el.AllowDrop = true;
        el.DragOver -= OnDragOver;
        el.DragLeave -= OnDragLeave;
        el.Drop -= OnDrop;
        if (e.NewValue == null) return;
        el.DragOver += OnDragOver;
        el.DragLeave += OnDragLeave;
        el.Drop += OnDrop;
    }

    static object? Payload(DragEventArgs e) =>
        e.Data.GetDataPresent(DragReorder.Format) ? e.Data.GetData(DragReorder.Format) : null;

    static void OnDragOver(object sender, DragEventArgs e)
    {
        var d = (DependencyObject)sender;
        var item = Payload(e);
        if (item == null || GetCommand(d) is not { } cmd || !cmd.CanExecute(item)) return;
        e.Effects = DragDropEffects.Move;
        SetIsOver(d, true);
        e.Handled = true;
    }

    static void OnDragLeave(object sender, DragEventArgs e) => SetIsOver((DependencyObject)sender, false);

    static void OnDrop(object sender, DragEventArgs e)
    {
        var d = (DependencyObject)sender;
        SetIsOver(d, false);
        var item = Payload(e);
        if (item == null || GetCommand(d) is not { } cmd || !cmd.CanExecute(item)) return;
        cmd.Execute(item);
        e.Handled = true;
    }
}
