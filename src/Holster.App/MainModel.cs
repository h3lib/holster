using System.Collections.ObjectModel;
using Avalonia.Threading;

namespace Holster.Ui;

/// <summary>Where things are. Tests and trials put them elsewhere.</summary>
sealed record Setup(string VentureRoot, Func<DataFolder, string> History, string SettingsFile, Func<bool> GameRuns)
{
    public static Setup Real(string ventureRoot) => new(ventureRoot, ModStore.DefaultHistory, Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Holster", "settings.json"), ModStore.GameIsRunning);
}

/// <summary>Everything the window shows and does. Used from the window's thread only; the files are handled on others.</summary>
sealed class MainModel : Observable
{
    readonly Setup _setup;
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    readonly List<string> _libraries;
    Dictionary<string, Contents> _contents = [];
    int _load;
    bool _busy, _loaded, _gameRuns, _toastUndo;
    PlaceModel? _selected;
    string _title = "", _subtitle = "";
    string? _notice, _toast, _undoes;
    Question? _question;

    sealed record Contents(ModList Mods, string? Undoes);

    public MainModel(Setup setup)
    {
        _setup = setup;
        _libraries = Settings.Load(setup.SettingsFile);
        _toastTimer.Tick += (_, _) => Toast = null;
        CloseNotice = new Command(() => Notice = null);
        UndoLast = new Command(() => _ = Undo());
    }

    public ObservableCollection<PlaceModel> Places { get; } = [];
    public ObservableCollection<ModModel> Mods { get; } = [];
    public ObservableCollection<string> LooseFiles { get; } = [];
    public Command CloseNotice { get; }
    public Command UndoLast { get; }

    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public string? Notice { get => _notice; set => Set(ref _notice, value); }
    public Question? Question { get => _question; private set => Set(ref _question, value); }
    public string? Toast { get => _toast; private set => Set(ref _toast, value); }
    public bool ToastUndo { get => _toastUndo; private set => Set(ref _toastUndo, value); }

    public PlaceModel? Selected
    {
        get => _selected;
        set
        {
            if (value == null || value == _selected) return;   // the list says null while it changes
            Set(ref _selected, value);
            (Notice, Toast) = (null, null);
            Show();
        }
    }

    public bool GameRuns
    {
        get => _gameRuns;
        private set { Set(ref _gameRuns, value); RaiseCan(); }
    }

    bool Busy { get => _busy; set { _busy = value; RaiseCan(); } }

    public bool NothingFound => _loaded && Places.Count == 0;
    public bool HasMods => Mods.Count > 0;
    public bool HasLoose => LooseFiles.Count > 0;
    public bool HasData => Selected?.Data != null;
    public bool CanChange => HasData && !GameRuns && !Busy;
    public bool CanUndo => CanChange && _undoes != null;
    public string UndoTip => _undoes == null ? "There is nothing to undo" : $"Undo: {_undoes}";

    void RaiseCan()
    {
        Raise(nameof(CanChange));
        Raise(nameof(CanUndo));
    }

    /// <summary>At the start: takes back what was cut off last time, then shows everything.</summary>
    public async Task Start()
    {
        GameRuns = _setup.GameRuns();
        if (!GameRuns)
        {
            await Try(() =>
            {
                var cutOff = Everywhere(Find()).Where(p => p.Data != null)
                    .Select(p => Store(p.Data!).Recover()).OfType<string>().ToList();
                return cutOff.Count == 0 ? null : $"“{string.Join("”, “", cutOff)}” was cut off last time, so it has been taken back.";
            }, problem: true);
        }
        await Reload();
    }

    public void CheckGame()
    {
        var runs = _setup.GameRuns();
        if (runs == GameRuns) return;
        GameRuns = runs;
        Show();
    }

    public async Task Reload()
    {
        var load = ++_load;
        try
        {
            var (found, contents) = await Task.Run(() =>
            {
                var f = Find();
                var c = new Dictionary<string, Contents>();
                foreach (var d in Everywhere(f).Select(p => p.Data).OfType<DataFolder>())
                {
                    var store = Store(d);
                    c[d.Folder] = new Contents(store.List(), store.Changes().FirstOrDefault(x => x.State == ChangeState.Done)?.What);
                }
                return (f, c);
            });
            if (load != _load) return;   // a newer one is on its way
            _contents = contents;
            var accounts = Everywhere(found).Select(p => p.Data?.Account).OfType<string>().Distinct().Count();
            Sync(Places, Everywhere(found).Select(p => new PlaceModel(p.Game, p.Data, accounts > 1)).ToList(), p => p.Key, (_, _) => { });
            foreach (var p in Places) p.Note = NoteFor(p);
            foreach (var p in found.Problems) Notice ??= p;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModException)
        {
            if (load != _load) return;
            Notice = e.Message;
        }
        _loaded = true;
        if (_selected == null || !Places.Contains(_selected))
        {
            // The one that is played with mods, if there is one.
            _selected = Places.FirstOrDefault(p => p is { Game.Loader: LoaderState.Installed, Data: not null }) ?? Places.FirstOrDefault();
            Raise(nameof(Selected));
        }
        Show();
    }

    public async Task Add(IReadOnlyList<string> files)
    {
        if (Selected is not { Data: { } data } place || !CanChange || files.Count == 0) return;
        Notice = null;
        var done = new List<string>();
        var problems = new List<string>();
        Busy = true;
        try
        {
            var store = Store(data);
            var packages = new List<ModPackage>();
            foreach (var file in files)
            {
                try { packages.Add(await Task.Run(() => ModPackage.Read(file))); }
                catch (ModException e) { problems.Add(e.Message); }
            }
            // Those that need no other mod first, so that the others find what they need.
            foreach (var p in packages.OrderBy(p => p.Manifest.Dependencies!.Count))
            {
                var name = $"{p.Manifest.Title} {p.Manifest.Version}";
                try
                {
                    var findings = await Task.Run(() => store.Check(p, place.Game?.Version));
                    var stops = findings.Where(f => f.Blocks).Select(f => f.Text).ToList();
                    if (stops.Count > 0) { problems.AddRange(stops); continue; }
                    if (findings.Count > 0 && !await Ask($"Install {name}?", findings.Select(f => f.Text).ToList(), "Install anyway")) continue;
                    var change = await Task.Run(() => store.Install(p));
                    done.Add(change == null ? $"{name} was already installed" : $"Installed {name}");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModException) { problems.Add(e.Message); }
            }
        }
        finally { Busy = false; }
        if (problems.Count > 0) Notice = string.Join("\n", problems);
        await Reload();
        if (done.Count > 0) Say(string.Join(", ", done), undo: done.Any(d => d.StartsWith("Installed")));
    }

    async void Switch(ModModel mod, bool on)
    {
        if (Selected?.Data is not { } data || !CanChange) { await Reload(); return; }
        var store = Store(data);
        var users = on ? [] : await Users(store, mod);
        if (users.Count == 0 || await Ask($"Switch off {mod.Title}?", [Needed(users, mod)], "Switch off"))
            await Do(() => store.SetOn(mod.Id, on) == null ? null : $"{mod.Title} is {(on ? "on" : "off")}");
        else await Reload();
    }

    async void Remove(ModModel mod)
    {
        if (Selected?.Data is not { } data || !CanChange) return;
        var store = Store(data);
        var users = await Users(store, mod);
        if (users.Count > 0 && !await Ask($"Remove {mod.Title}?", [Needed(users, mod)], "Remove")) return;
        await Do(() => store.Remove(mod.Id) == null ? null : $"Removed {mod.Title}. Its settings are kept");
    }

    async Task Undo()
    {
        if (Selected?.Data is not { } data || !CanUndo) return;
        await Do(() => $"Undone: {Store(data).Undo().What}", undo: false);
    }

    public async Task PickLibrary(string folder)
    {
        if (Venture.LibraryOf(folder) is not { } library)
        {
            Notice = $"H3VR2 isn’t in {folder}. Pick the folder Venture installs games in.";
            return;
        }
        Notice = null;
        if (!_libraries.Contains(library, StringComparer.OrdinalIgnoreCase)) _libraries.Add(library);
        await Try(() => { Settings.Save(_setup.SettingsFile, _libraries); return null; }, problem: true);
        await Reload();
    }

    async Task Do(Func<string?> run, bool undo = true)
    {
        Notice = null;
        var said = await Try(run, problem: false);
        await Reload();
        if (said != null) Say(said, undo);
    }

    async Task<string?> Try(Func<string?> run, bool problem)
    {
        Busy = true;
        try
        {
            var text = await Task.Run(run);
            if (problem && text != null) Notice = text;
            return text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModException)
        {
            Notice = e.Message;
            return null;
        }
        finally { Busy = false; }
    }

    async Task<bool> Ask(string title, IReadOnlyList<string> lines, string yes)
    {
        Question = new Question(title, lines, yes);
        try { return await Question.Answer; }
        finally { Question = null; }
    }

    void Say(string text, bool undo)
    {
        (Toast, ToastUndo) = (text, undo);
        HoldToast(false);
    }

    /// <summary>The message stays while the mouse is on it.</summary>
    public void HoldToast(bool hold)
    {
        _toastTimer.Stop();
        if (!hold) _toastTimer.Start();
    }

    void Show()
    {
        var c = Selected?.Data is { } d ? _contents.GetValueOrDefault(d.Folder) : null;
        Sync(Mods, (c?.Mods.Mods ?? []).Select(m => new ModModel(m, Switch, Remove)).ToList(), m => m.Id, (old, _) =>
            old.Update(c!.Mods.Mods.First(m => m.Id == old.Id)));
        LooseFiles.Clear();
        foreach (var f in c?.Mods.LooseFiles ?? []) LooseFiles.Add(f);
        _undoes = c?.Undoes;
        (Title, Subtitle) = Selected == null
            ? ("H3VR2 wasn’t found", "Venture has it nowhere on this PC that Holster knows of. If it is installed, pick the folder Venture installs games in.")
            : Headline(Selected, c?.Mods.Mods ?? []);
        foreach (var name in new[] { nameof(NothingFound), nameof(HasMods), nameof(HasLoose), nameof(HasData), nameof(UndoTip) }) Raise(name);
        RaiseCan();
    }

    (string, string) Headline(PlaceModel p, IReadOnlyList<InstalledMod> mods)
    {
        var where = p.Game == null ? "This folder belongs to none of the copies of the game found on this PC." : $"H3VR2 {p.Game.Version}, with the mod loader.";
        if (p.Game?.Loader == LoaderState.Missing)
            return ("No mod loader", $"H3VR2 {p.Game.Version} starts without mods until it has one. Holster can’t put it in yet.");
        if (p.Data == null) return ("Start the game once", $"Venture makes the mod folder of H3VR2 {p.Game!.Version} then.");
        if (p.Game?.Loader == LoaderState.Unknown) where = $"H3VR2 {p.Game.Version}. Its file can’t be read, so there may be no mod loader.";
        if (GameRuns) where = "H3VR2 is running. Close it to change mods.";

        var broken = mods.Where(m => m.State == ModState.Broken).ToList();
        var on = mods.Count(m => m.State == ModState.On);
        var title = broken.Count == 1 ? $"{broken[0].Manifest?.Title ?? broken[0].Id} needs attention"
            : broken.Count > 1 ? $"{broken.Count} mods need attention"
            : mods.Count == 0 ? "No mods yet"
            : on == mods.Count ? $"{Count(on)} on"
            : on == 0 ? "No mods on" : $"{on} of {Count(mods.Count)} on";
        return (title, where);
    }

    string NoteFor(PlaceModel p)
    {
        if (p.Game?.Loader == LoaderState.Missing) return "No mod loader";
        if (p.Data == null) return "Not started yet";
        var mods = _contents[p.Data.Folder].Mods.Mods;
        return mods.Any(m => m.State == ModState.Broken) ? "Needs attention" : mods.Count == 0 ? "No mods" : mods.Count(m => m.State == ModState.On) is var on and > 0 ? $"{Count(on)} on" : "No mods on";
    }

    static string Count(int n) => n == 1 ? "1 mod" : $"{n} mods";

    static string Needed(IReadOnlyList<string> users, ModModel mod) =>
        $"{string.Join(", ", users)} {(users.Count == 1 ? "needs" : "need")} {mod.Title} and won’t work without it.";

    static Task<List<string>> Users(ModStore store, ModModel mod) => Task.Run(() =>
        store.NeededBy(mod.Id).Where(m => m.State != ModState.Off).Select(m => m.Manifest!.Title).ToList());

    Found Find() => Venture.Find(_setup.VentureRoot, _libraries);

    ModStore Store(DataFolder d) => new(d, _setup.History(d), _setup.GameRuns);

    static IEnumerable<(GameCopy? Game, DataFolder? Data)> Everywhere(Found found) =>
        found.Games.SelectMany(g => g.Data.Count == 0 ? [(g, null)] : g.Data.Select(d => ((GameCopy?)g, (DataFolder?)d)))
            .Concat(found.OtherData.Select(d => ((GameCopy?)null, (DataFolder?)d)));

    /// <summary>Makes a shown list like a new one, but keeps the lines that stay, so that nothing jumps or loses the keyboard.</summary>
    static void Sync<T>(ObservableCollection<T> shown, List<T> now, Func<T, string> key, Action<T, T> update)
    {
        for (var i = shown.Count - 1; i >= 0; i--)
            if (!now.Any(n => key(n) == key(shown[i]))) shown.RemoveAt(i);
        for (var i = 0; i < now.Count; i++)
        {
            var at = -1;
            for (var j = i; j < shown.Count; j++) if (key(shown[j]) == key(now[i])) { at = j; break; }
            if (at < 0) shown.Insert(i, now[i]);
            else
            {
                if (at != i) shown.Move(at, i);
                update(shown[i], now[i]);
            }
        }
    }
}
