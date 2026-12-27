using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;

namespace Holster.Ui;

/// <summary>One setting and its control. A change shows at once and is written right after.</summary>
sealed class SettingModel : Observable
{
    readonly Action<SettingModel, string> _save;
    readonly Action<string> _refuse;
    DispatcherTimer? _settle;
    string? _sliding;

    public SettingModel(Setting setting, SettingsFile file, Action<SettingModel, string> save, Action<string> refuse)
    {
        (Setting, File, _save, _refuse) = (setting, file, save, refuse);
        Up = new Command(() => Save(Setting.Stepped(1)));
        Down = new Command(() => Save(Setting.Stepped(-1)));
    }

    public Setting Setting { get; private set; }
    public SettingsFile File { get; }
    public Command Up { get; }
    public Command Down { get; }

    public string Label => Setting.Label;
    public string Help => Setting.Help;
    public string Tip => $"{Setting.Key} in {File.Name}{(Setting.InFile ? "" : ". Not in the file yet, so this is the mod’s default")}";
    public string LessName => $"Less: {Label}";
    public string MoreName => $"More: {Label}";
    public string SliderName => $"{Label}, slider";
    public bool HasHelp => Help.Length > 0;
    public bool IsSwitch => Setting.Kind == SettingKind.Switch;
    public bool IsChoice => Setting.Kind == SettingKind.Choice;
    public bool IsNumber => Setting.Kind == SettingKind.Number;
    public bool IsText => Setting.Kind == SettingKind.Text;
    public bool HasSlider => IsNumber && Setting is { Max: <= 2000, ZeroToo: false };
    public double Min => Setting.Min ?? 0;
    public double Max => Setting.Max ?? 100;
    public string? Range => !IsNumber || Setting.Max == null ? null : $"{(Setting.ZeroToo ? "0, or " : "")}{Setting.Min} to {Setting.Max}";

    public bool IsOn { get => Setting.IsOn; set { if (IsSwitch && value != Setting.IsOn) Save(Setting.Switched(value)); } }

    public IReadOnlyList<Option> Options => Setting.Options;
    public Option? Choice
    {
        get => Setting.Options.FirstOrDefault(o => o.Value == Setting.Value);
        set { if (IsChoice && value != null) Save(value.Value); }
    }

    public string Entry
    {
        get => _sliding ?? Setting.Value;
        set
        {
            if (value == Entry || !IsNumber && !IsText) return;
            if (Setting.Fit(value) is { } fits) Save(fits);
            else _refuse(IsNumber ? $"“{value}” isn’t a number, so {Label} stays {Setting.Value}." : $"{Label} can’t have “ #” in it.");
        }
    }

    public double Slide
    {
        get => double.TryParse(Entry, CultureInfo.InvariantCulture, out var n) ? n : Min;
        set
        {
            if (!HasSlider || Math.Round(value) == Math.Round(Slide)) return;
            _sliding = Math.Round(value).ToString(CultureInfo.InvariantCulture);
            // Dragging gives many values a second; only the one it stops at is written. The timer is made here
            // because it belongs to the thread that makes it, and the page is made on another one.
            _settle ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) => Settle());
            _settle.Stop();
            _settle.Start();
            Raise(nameof(Entry));
        }
    }

    public void Settle()
    {
        _settle?.Stop();
        if (_sliding is not { } to) return;
        _sliding = null;
        Save(to);
    }

    void Save(string value)
    {
        if (value != Setting.Value) _save(this, value);
    }

    public void Show(Setting now)
    {
        if (now == Setting || _sliding != null) return;
        Setting = now;
        Raise("");
    }
}

sealed record SectionModel(string Name, IReadOnlyList<SettingModel> Settings)
{
    public bool HasName => Name.Length > 0;
}

sealed class VersionModel(KeptVersion kept, Action<KeptVersion> use)
{
    public string Version => kept.Version;
    public string Note => (kept.IsInstalled ? "Installed now, since " : "Last used ") + When.In(kept.Time);
    public bool CanUse => !kept.IsInstalled;
    public string UseName => $"Go back to {kept.Version} from {When.At(kept.Time)}";
    public Command Use { get; } = new(() => use(kept));
}

/// <summary>A mod's settings and earlier versions, or a settings file whose mod isn't here.</summary>
sealed class ModPage : Observable
{
    readonly Func<SettingsFile, string, string, Task<bool>> _write;
    readonly Action<string?> _notice;
    readonly Stack<(SettingModel Setting, string Old)> _undo = new();
    readonly IReadOnlyList<SettingsFile> _files;
    readonly string? _version;
    List<SectionModel> _all = [];
    IReadOnlyList<SettingModel> _card = [];
    string _filter = "";
    int _writing;

    public ModPage(string? id, string title, string? version, string? description, IReadOnlyList<SettingsFile> files, IReadOnlyList<KeptVersion> versions,
        Func<SettingsFile, string, string, Task<bool>> write, Action<string?> notice, Action<KeptVersion> use, Multiplayer? multiplayer = null)
    {
        Multiplayer = multiplayer;
        (Id, Title, _version, Description, _files, _write, _notice) = (id, title, version, description, files, write, notice);
        Versions = versions.Select(v => new VersionModel(v, use)).ToList();
        Fill(ReadAll());
    }

    /// <summary>The card at the top, on H3MP2's page only.</summary>
    public Multiplayer? Multiplayer { get; }
    public string? Id { get; }
    public string Title { get; }
    public string? Description { get; }
    public bool HasDescription => Multiplayer == null && !string.IsNullOrWhiteSpace(Description);
    public string Subtitle =>
        _all.Count == 0 ? "This mod has no settings here. Some mods make their settings file the first time the game runs with them."
        : _files.All(f => f.IsLive) ? "Changes are saved at once. A running game follows within a second or two."
        : "Changes are saved at once. If the game is running, it may need a restart to notice.";
    public IReadOnlyList<VersionModel> Versions { get; }
    public bool HasVersions => Versions.Count > 1;
    public ObservableCollection<SectionModel> Sections { get; } = [];
    public bool HasFile => _files.Any(f => File.Exists(f.Path));
    public string? FilePath => _files.Select(f => f.Path).FirstOrDefault(File.Exists);
    public bool CanSearch => _all.Sum(s => s.Settings.Count) > 8;
    public bool NothingFits => _all.Count > 0 && Sections.Count == 0;
    public string? Undoes => _undo.TryPeek(out var u) ? $"{u.Setting.Label} back to {Shown(u.Setting, u.Old)}" : null;

    public string Filter
    {
        get => _filter;
        set { Set(ref _filter, value ?? ""); Search(); }
    }

    List<(SettingsFile File, Setting Setting)> ReadAll() => _files.SelectMany(f => f.Read(_version).Select(s => (f, s))).ToList();

    void Fill(List<(SettingsFile File, Setting Setting)> found)
    {
        _all = found.GroupBy(f => f.Setting.Section.Length > 0 ? f.Setting.Section : _files.Count > 1 ? f.File.Name : found.Any(o => o.Setting.Section.Length > 0) ? "Other" : "")
            .Select(g => new SectionModel(g.Key, g.Select(f => new SettingModel(f.Setting, f.File, Save, _notice)).ToList())).ToList();
        if (Multiplayer != null && _all.FirstOrDefault(s => s.Name == "Connection") is { } connection)
        {
            _all.Remove(connection);
            _card = connection.Settings;
            Multiplayer.Take(_card);
        }
        Search();
    }

    void Search()
    {
        var words = _filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Sections.Clear();
        foreach (var s in _all)
        {
            var fits = s.Settings.Where(x => words.All(w => $"{s.Name} {x.Label} {x.Help} {x.Setting.Key}".Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
            if (fits.Count > 0) Sections.Add(s with { Settings = fits });
        }
        Raise(nameof(NothingFits));
    }

    /// <summary>Shows what is in the files now: the game or its mods may have written them.</summary>
    public void Refresh()
    {
        if (_writing > 0) return;
        var now = ReadAll();
        var shown = Shown().ToList();
        if (!shown.Select(s => (s.File.Path, s.Setting.Key)).ToHashSet().SetEquals(now.Select(n => (n.File.Path, n.Setting.Key)))) { _undo.Clear(); Fill(now); }
        else foreach (var s in shown) s.Show(now.First(n => n.File.Path == s.File.Path && n.Setting.Key == s.Setting.Key).Setting);
        Raise(nameof(HasFile));
    }

    async void Save(SettingModel s, string value)
    {
        _undo.Push((s, s.Setting.Value));
        await Write(s, value);
    }

    async Task Write(SettingModel s, string value)
    {
        _notice(null);
        s.Show(s.Setting with { Value = value, InFile = true });
        Raise(nameof(Undoes));
        _writing++;
        var done = false;
        try { done = await _write(s.File, s.Setting.Key, value); }
        finally { _writing--; }
        if (!done) { _undo.Clear(); Raise(nameof(Undoes)); }
        Refresh();
    }

    public async Task Undo()
    {
        if (_undo.TryPop(out var u)) await Write(u.Setting, u.Old);
    }

    /// <summary>Writes what a slider hasn't yet.</summary>
    public void Settle() { foreach (var s in Shown()) s.Settle(); }

    IEnumerable<SettingModel> Shown() => _all.SelectMany(s => s.Settings).Concat(_card);

    static string Shown(SettingModel s, string value) => s.IsSwitch ? (s.Setting with { Value = value }).IsOn ? "on" : "off"
        : s.Options.FirstOrDefault(o => o.Value == value)?.Label ?? (value.Length == 0 ? "empty" : value);
}

static class When
{
    static readonly CultureInfo English = CultureInfo.InvariantCulture;

    public static string At(DateTime t) => t.Date == DateTime.Today ? $"Today at {t.ToString("HH:mm", English)}"
        : t.Date == DateTime.Today.AddDays(-1) ? $"Yesterday at {t.ToString("HH:mm", English)}"
        : t.ToString("d MMM yyyy 'at' HH:mm", English);

    /// <summary>The same inside a sentence.</summary>
    public static string In(DateTime t) => char.ToLowerInvariant(At(t)[0]) is 't' or 'y' ? char.ToLowerInvariant(At(t)[0]) + At(t)[1..] : At(t);
}
