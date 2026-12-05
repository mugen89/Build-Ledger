using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.Services;

/// <summary>Base for in-window modal dialogs (rendered as an overlay by the main window).</summary>
public abstract partial class DialogViewModel : ObservableObject
{
    readonly TaskCompletionSource<bool> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<bool> Result => _tcs.Task;
    public virtual string Title => "";
    public virtual string ConfirmText => "OK";
    public virtual string CancelText => "Cancel";
    public virtual bool IsDanger => false;
    public virtual double Width => 440;

    [ObservableProperty] string? error;

    [RelayCommand]
    protected virtual void Confirm()
    {
        Error = Validate();
        if (Error == null) Close(true);
    }

    [RelayCommand]
    protected virtual void Cancel() => Close(false);

    /// <summary>Returns an error message, or null when the input is valid.</summary>
    protected virtual string? Validate() => null;

    public void Close(bool result)
    {
        AppServices.Dialogs.Remove(this);
        _tcs.TrySetResult(result);
    }
}

public sealed partial class ConfirmDialog : DialogViewModel
{
    public ConfirmDialog(string title, string message, string confirm, bool danger)
    {
        _title = title; Message = message; _confirm = confirm; _danger = danger;
    }
    readonly string _title, _confirm;
    readonly bool _danger;
    public string Message { get; }
    public override string Title => _title;
    public override string ConfirmText => _confirm;
    public override bool IsDanger => _danger;
    /// <summary>Shows "Don't ask again" (turns quiet deleting on).</summary>
    public bool OffersQuiet { get; init; }
    [ObservableProperty] bool quiet;
}

public sealed partial class PromptDialog : DialogViewModel
{
    public PromptDialog(string title, string label, string text, string? placeholder, string confirm, bool multiline)
    {
        _title = title; Label = label; this.text = text; Placeholder = placeholder ?? ""; _confirm = confirm; IsMultiline = multiline;
    }
    readonly string _title, _confirm;
    public override string Title => _title;
    public override string ConfirmText => _confirm;
    public string Label { get; }
    public string Placeholder { get; }
    public bool IsMultiline { get; }
    public Func<string, string?>? Validator { get; init; }

    [ObservableProperty] string text;

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Text) && !IsMultiline) return "Please enter a value.";
        return Validator?.Invoke(Text);
    }
}

public sealed partial class DialogService : ObservableObject
{
    public ObservableCollection<DialogViewModel> Stack { get; } = [];

    public DialogViewModel? Current => Stack.Count > 0 ? Stack[^1] : null;
    public bool IsOpen => Stack.Count > 0;

    public async Task<bool> ShowAsync(DialogViewModel dialog)
    {
        Stack.Add(dialog);
        Changed();
        return await dialog.Result;
    }

    internal void Remove(DialogViewModel dialog)
    {
        if (Stack.Remove(dialog)) Changed();
    }

    void Changed()
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(IsOpen));
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirm = "OK", bool danger = false) =>
        ShowAsync(new ConfirmDialog(title, message, confirm, danger));

    /// <summary>
    /// "Are you sure?" before a delete that can be undone. With quiet deleting on it is skipped;
    /// otherwise the dialog offers to turn quiet deleting on.
    /// </summary>
    public async Task<bool> ConfirmDeleteAsync(string title, string message, string confirm = "Delete")
    {
        if (AppServices.Settings.QuietDeletes) return true;
        var d = new ConfirmDialog(title, message, confirm, danger: true) { OffersQuiet = true };
        if (!await ShowAsync(d)) return false;
        if (d.Quiet) AppServices.Main.QuietDeletes = true;
        return true;
    }

    public async Task<string?> PromptAsync(string title, string label, string initial = "", string? placeholder = null,
        string confirm = "Save", bool multiline = false, Func<string, string?>? validator = null)
    {
        var d = new PromptDialog(title, label, initial, placeholder, confirm, multiline) { Validator = validator };
        return await ShowAsync(d) ? d.Text.Trim() : null;
    }

    public void CancelTop() => Current?.Close(false);
}
