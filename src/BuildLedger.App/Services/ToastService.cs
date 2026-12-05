using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.Services;

public enum ToastKind { Info, Success, Warning, Error }

public sealed partial class Toast : ObservableObject
{
    public required string Message { get; init; }
    public ToastKind Kind { get; init; }
    public string? ActionText { get; init; }
    public Action? Action { get; init; }
    internal DispatcherTimer? Timer { get; set; }

    public string Glyph => Kind switch
    {
        ToastKind.Success => "",
        ToastKind.Warning => "",
        ToastKind.Error => "",
        _ => "",
    };

    public string KindName => Kind.ToString();
    public bool HasAction => ActionText != null;
}

/// <summary>Small non-blocking notifications with an optional action (e.g. Undo).</summary>
public sealed partial class ToastService : ObservableObject
{
    public ObservableCollection<Toast> Items { get; } = [];

    public Toast Show(string message, ToastKind kind = ToastKind.Info, string? actionText = null, Action? action = null, double seconds = 0)
    {
        var t = new Toast { Message = message, Kind = kind, ActionText = actionText, Action = action };
        if (seconds <= 0) seconds = action != null ? 7 : kind == ToastKind.Error ? 7 : 4;
        Items.Add(t);
        while (Items.Count > 4) Dismiss(Items[0]);
        t.Timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Timer.Tick += (_, _) => Dismiss(t);
        t.Timer.Start();
        return t;
    }

    public Toast Info(string message) => Show(message);
    public Toast Success(string message) => Show(message, ToastKind.Success);
    public Toast Warn(string message) => Show(message, ToastKind.Warning);
    public Toast Error(string message) => Show(message, ToastKind.Error);
    public Toast Undoable(string message, Action undo) => Show(message, ToastKind.Info, "Undo", undo);

    [RelayCommand]
    public void Dismiss(Toast? t)
    {
        if (t == null) return;
        t.Timer?.Stop();
        Items.Remove(t);
    }

    [RelayCommand]
    void Run(Toast? t)
    {
        if (t == null) return;
        Dismiss(t);
        try { t.Action?.Invoke(); }
        catch (Exception ex) { Error(ex.Message); }
    }

    /// <summary>Pauses auto-dismiss while hovered.</summary>
    public void Hold(Toast t, bool hold)
    {
        if (t.Timer == null) return;
        if (hold) t.Timer.Stop(); else t.Timer.Start();
    }
}
