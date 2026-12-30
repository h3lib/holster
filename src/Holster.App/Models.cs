using System.Windows.Input;

namespace Holster.Ui;

/// <summary>One line in the sidebar: a copy of the game with its data, or data without a game.</summary>
sealed class PlaceModel(GameCopy? game, DataFolder? data, bool nameAccount, Avalonia.Media.Imaging.Bitmap? icon) : Observable
{
    string _note = "";

    public GameCopy? Game { get; } = game;
    public DataFolder? Data { get; } = data;
    /// <summary>What tells it from the others, for as long as it is on this PC.</summary>
    public string Folder { get; } = game?.Folder ?? data!.Folder;
    public string Key { get; } = $"{game?.Folder}|{game?.Loader}|{data?.Folder}";
    public string Name { get; } = (game == null ? "Other data" : game.Platform == Platform.Retubed ? game.Title : $"Venture {game.Version}") + (nameAccount && data is { Account.Length: > 0 } ? $" ({data.Account})" : "");
    public string Tip { get; } = game == null ? $"Mods and saves of a copy of the game that isn’t on this PC\n{data?.Folder}" : $"H3VR2 in {(game.Platform == Platform.Retubed ? "RETUBED" : "Venture")}\n{game.Folder}";
    public Avalonia.Media.Imaging.Bitmap? Icon { get; } = icon;
    /// <summary>Instead of the icon, if the program isn't in its usual folder.</summary>
    public string Letter { get; } = game?.Platform == Platform.Retubed ? "R" : "V";
    public string Note { get => _note; set => Set(ref _note, value); }
}

sealed class ModModel : Observable
{
    readonly Action<ModModel, bool> _switch;
    InstalledMod _mod;
    bool _isOn, _hasSettings;

    public ModModel(InstalledMod mod, bool hasSettings, Action<ModModel, bool> switchTo, Action<ModModel> remove, Action<ModModel> open)
    {
        (_mod, _hasSettings, _switch) = (mod, hasSettings, switchTo);
        Open = new Command(() => open(this));
        _isOn = mod.State != ModState.Off;
        Remove = new Command(() => remove(this));
        Repair = new Command(() => switchTo(this, true));
    }

    public string Id => _mod.Id;
    public string Title => _mod.Manifest?.Title ?? _mod.Id;
    public string? Version => _mod.Manifest?.Version is { Length: > 0 } v ? v : null;
    public string? Author => _mod.Manifest?.Author is { Length: > 0 } a ? "by " + a : null;
    public string? Description => Readable(_mod.Manifest?.Description);
    public string? Problem => _mod.Problem;
    public bool CanSwitch => _mod.Manifest != null;
    public bool CanRepair => CanSwitch && Problem != null;
    public string RemoveName => "Remove " + Title;
    public string OpenText => _hasSettings ? "Settings" : "Details";
    public string OpenName => $"{OpenText} of {Title}";
    public ICommand Open { get; }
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

    /// <summary>Some authors write a description in two languages, one after the other. Shows the sentences in Latin letters, if there are any.</summary>
    internal static string? Readable(string? text)
    {
        if (text == null || !text.Any(IsForeign)) return text;
        var latin = System.Text.RegularExpressions.Regex.Split(text, @"(?<=[.!?])\s+").Where(s => !s.Any(IsForeign)).ToList();
        return latin.Sum(s => s.Length) >= 20 ? string.Join(" ", latin) : text;
        static bool IsForeign(char c) => char.IsLetter(c) && c > '\u024F';
    }

    public void Update(InstalledMod mod, bool hasSettings)
    {
        (_mod, _hasSettings) = (mod, hasSettings);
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

sealed class ProfileModel(Profile p, (bool Mods, bool Settings) same, Action<Profile> use, Action<Profile> save, Action<Profile> delete)
{
    public string Name => p.Name;
    public bool InUse => same is (true, true);
    public string Note => $"{(p.On.Count == 1 ? "1 mod" : $"{p.On.Count} mods")} on" + same switch
    {
        (true, true) => ". In use",
        (true, false) => ". In use, but its settings were changed since",
        _ => "",
    };
    public bool CanUse => !InUse;
    public bool CanSave => same is (true, false);
    public string UseName => $"Use {p.Name}";
    public string SaveName => $"Update {p.Name}";
    public string DeleteName => $"Delete {p.Name}";
    public Command Use { get; } = new(() => use(p));
    public Command Save { get; } = new(() => save(p));
    public Command Delete { get; } = new(() => delete(p));
}

sealed class BackupModel(Backup b, Action<Backup> restore, Action<Backup> delete)
{
    public string Time => When.At(b.Time);
    public string Note => $"{(b.Automatic ? "Automatic" : "Made by you")}, {Math.Max(1, b.Size / 1024)} KB";
    public string RestoreName => $"Restore {Time}";
    public string DeleteName => $"Delete {Time}";
    public Command Restore { get; } = new(() => restore(b));
    public Command Delete { get; } = new(() => delete(b));
}

sealed record ChangeModel(string What, string Time, bool Undone)
{
    public string Note => Undone ? Time + ". Undone" : Time;
}

static class Room
{
    public static string Of(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB"
        : bytes >= 1L << 20 ? $"{bytes >> 20} MB" : $"{Math.Max(1, bytes >> 10)} KB";
}

/// <summary>A settings file of no mod that is installed.</summary>
sealed record StrayModel(string Name, Command Open)
{
    public string OpenName => $"Settings in {Name}";
}
