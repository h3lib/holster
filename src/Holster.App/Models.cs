using System.Windows.Input;

namespace Holster.Ui;

/// <summary>One line in the sidebar: a copy of the game with its data, or data without a game.</summary>
sealed class PlaceModel(GameCopy? game, DataFolder? data, bool nameAccount) : Observable
{
    string _note = "";

    public GameCopy? Game { get; } = game;
    public DataFolder? Data { get; } = data;
    public string Key { get; } = $"{game?.Folder}|{game?.Loader}|{data?.Folder}";
    public string Name { get; } = (game?.Version ?? "Other data") + (nameAccount && data != null ? $" ({data.Account})" : "");
    public string Tip { get; } = (game?.Folder ?? data?.Folder)!;
    public string Note { get => _note; set => Set(ref _note, value); }
}

sealed class ModModel : Observable
{
    readonly Action<ModModel, bool> _switch;
    InstalledMod _mod;
    bool _isOn;

    public ModModel(InstalledMod mod, Action<ModModel, bool> switchTo, Action<ModModel> remove)
    {
        (_mod, _switch) = (mod, switchTo);
        _isOn = mod.State != ModState.Off;
        Remove = new Command(() => remove(this));
        Repair = new Command(() => switchTo(this, true));
    }

    public string Id => _mod.Id;
    public string Title => _mod.Manifest?.Title ?? _mod.Id;
    public string? Version => _mod.Manifest?.Version;
    public string? Author => _mod.Manifest?.Author is { Length: > 0 } a ? "by " + a : null;
    public string? Description => _mod.Manifest?.Description;
    public string? Problem => _mod.Problem;
    public bool CanSwitch => _mod.Manifest != null;
    public bool CanRepair => CanSwitch && Problem != null;
    public string RemoveName => "Remove " + Title;
    public ICommand Remove { get; }
    public ICommand Repair { get; }

    /// <summary>The switch. It moves at once; <see cref="Update"/> puts it back if the change failed.</summary>
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value) return;
            Set(ref _isOn, value);
            _switch(this, value);
        }
    }

    public void Update(InstalledMod mod)
    {
        _mod = mod;
        _isOn = mod.State != ModState.Off;
        Raise("");   // all of them
    }
}

/// <summary>Asked before something that may not go well.</summary>
sealed class Question
{
    readonly TaskCompletionSource<bool> _answer = new();

    public Question(string title, IReadOnlyList<string> lines, string yes)
    {
        (Title, Lines, Yes) = (title, lines, yes);
        Accept = new Command(() => _answer.TrySetResult(true));
        Cancel = new Command(() => _answer.TrySetResult(false));
    }

    public string Title { get; }
    public IReadOnlyList<string> Lines { get; }
    public string Yes { get; }
    public ICommand Accept { get; }
    public ICommand Cancel { get; }
    public Task<bool> Answer => _answer.Task;
}
