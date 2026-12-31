using System.Collections.ObjectModel;
using Avalonia.Threading;

namespace Holster.Ui;

/// <summary>Where things are. Tests and trials put them elsewhere.</summary>
sealed record Setup(string VentureRoot, Func<DataFolder, string> History, string SettingsFile, Func<bool> GameRuns, Machine Machine)
{
    public string RetubedSaves { get; init; } = Retubed.DefaultSaves;
    /// <summary>The folders of the RETUBED that are open now.</summary>
    public Func<IReadOnlyList<string>> OpenRetubed { get; init; } = () => [];
    /// <summary>The program whose icon a copy of the game gets.</summary>
    public Func<GameCopy?, string?> Program { get; init; } = g => g?.Platform == Platform.Retubed ? Retubed.Program(g) : Venture.Program;
    public Updater Updater { get; init; } = Updater.Real;
    /// <summary>Opens a page or a folder.</summary>
    public Action<string> Browse { get; init; } = url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    public static Setup Real(string ventureRoot) => new(ventureRoot, ModStore.DefaultHistory, Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Holster", "settings.json"), ModStore.GameIsRunning, Machine.Real) { OpenRetubed = Retubed.Open };
}

/// <summary>Everything the window shows and does. Used from the window's thread only; the files are handled on others.</summary>
sealed class MainModel : Observable
{
    /// <summary>The mod with a tab of its own.</summary>
    const string Together = "h3mp2";
    const int MultiplayerTab = 1;
    const string LibraryPage = "https://github.com/h3lib/h3lib/releases";

    readonly Setup _setup;
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    Dictionary<string, Contents> _contents = [];
    int _load, _tab;
    ModPage? _page;
    readonly SemaphoreSlim _writes = new(1);
    string _profileName = "";
    // What is going on, for the box with the bar. A step is noted on any thread, and shown from this one.
    readonly DispatcherTimer _workTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly System.Diagnostics.Stopwatch _workTime = new();
    volatile Step? _step;
    string? _work;
    bool _isWorking, _onSettings;
    bool _busy, _loaded, _gameRuns, _starting, _toastUndo;
    PlaceModel? _selected;
    string _title = "", _subtitle = "";
    string? _notice, _toast, _undoes;
    Question? _question;

    sealed record Contents(ModList Mods, IReadOnlyList<Change> Changes, IReadOnlyList<SettingsFile> Settings,
        IReadOnlyList<(Profile Profile, (bool, bool) Same)> Profiles, IReadOnlyList<Backup> Backups, long KeptSize);

    public MainModel(Setup setup)
    {
        _setup = setup;
        Settings = Settings.Load(setup.SettingsFile);
        Preferences = new SettingsPage(setup, this);
        _workTimer.Tick += (_, _) => ShowWork();
        _toastTimer.Tick += (_, _) => Toast = null;
        CloseNotice = new Command(() => Notice = null);
        UndoLast = new Command(() => _ = Undo());
        Back = new Command(() => { Page?.Settle(); Page = null; Show(); });
        SaveProfile = new Command(() => _ = KeepProfile(ProfileName));
        AddLoader = new Command(PutLoaderIn);
        RemoveLoader = new Command(TakeLoaderOut);
        StartGame = new Command(StartSelected);
        QuitGame = new Command(QuitRunning);
        RemoveCopy = new Command(RemoveSelected);
        OpenSettings = new Command(() => OnSettings = true);
        CloseSettings = new Command(() => { if (Preferences.OnNews) Preferences.OnNews = false; else OnSettings = false; });
        OpenGameFolder = new Command(() => ShowFolder(Selected?.Game?.Folder));
        OpenModFolder = new Command(() => ShowFolder(Selected?.Data?.ModData));
        OpenOwnFolder = new Command(() => ShowFolder(Selected?.Data is { } d ? _setup.History(d) : null));
        ClearKept = new Command(ClearOldCopies);
        BackUp = new Command(() => _ = Do("Backing up your saves", () => Saves(Selected!.Data!).Make(automatic: false) == null ? "Nothing to back up since the last one" : "Save backed up", undo: false));
    }

    public ObservableCollection<PlaceModel> Places { get; } = [];
    public ObservableCollection<ModModel> Mods { get; } = [];
    public ObservableCollection<string> LooseFiles { get; } = [];
    public Command CloseNotice { get; }
    public Command UndoLast { get; }
    public Command Back { get; }
    public Command SaveProfile { get; }
    public Command BackUp { get; }
    public Command ClearKept { get; }
    public Command AddLoader { get; }
    public Command RemoveLoader { get; }
    public Command StartGame { get; }
    public Command QuitGame { get; }
    public Command RemoveCopy { get; }
    public Command OpenSettings { get; }
    public Command CloseSettings { get; }
    public Command OpenGameFolder { get; }
    public Command OpenModFolder { get; }
    public Command OpenOwnFolder { get; }
    public ObservableCollection<ProfileModel> Profiles { get; } = [];
    public ObservableCollection<BackupModel> Backups { get; } = [];
    public ObservableCollection<ChangeModel> Changes { get; } = [];
    public ObservableCollection<StrayModel> StraySettings { get; } = [];

    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public string? Notice { get => _notice; set => Set(ref _notice, value); }
    public Question? Question { get => _question; private set { Set(ref _question, value); Raise(nameof(HasQuestion)); } }
    public string? Toast { get => _toast; private set => Set(ref _toast, value); }
    public bool ToastUndo { get => _toastUndo; private set => Set(ref _toastUndo, value); }

    public PlaceModel? Selected
    {
        get => _selected;
        set
        {
            if (value == null || value == _selected) return;   // the list says null while it changes
            Set(ref _selected, value);
            Page?.Settle();
            (Notice, Toast, Page) = (null, null, null);
            Show();
            if (OnMultiplayer) OpenMultiplayer();
        }
    }

    public bool GameRuns
    {
        get => _gameRuns;
        private set { Set(ref _gameRuns, value); RaiseCan(); }
    }

    public int Tab
    {
        get => _tab;
        set
        {
            if (value < 0 || value == _tab) return;   // the list says -1 while it is hidden
            Page?.Settle();
            Set(ref _tab, value);
            (Notice, Toast, Page) = (null, null, null);
            Show();
            if (OnMultiplayer) OpenMultiplayer();
        }
    }

    /// <summary>The mod that is open, on top of the tab.</summary>
    public ModPage? Page { get => _page; private set => Set(ref _page, value); }

    public string ProfileName { get => _profileName; set => Set(ref _profileName, value ?? ""); }

    bool Busy { get => _busy; set { _busy = value; RaiseCan(); } }
    public bool IsIdle => !Busy;

    public Settings Settings { get; private set; }
    /// <summary>The settings page, on top of everything else.</summary>
    public SettingsPage Preferences { get; }
    /// <summary>Set by the window.</summary>
    public Action? CloseWindow { get; set; }

    public bool OnSettings
    {
        get => _onSettings;
        set
        {
            if (value) Page?.Settle();
            Preferences.OnNews = false;
            Set(ref _onSettings, value);
        }
    }

    public void Change(Func<Settings, Settings> change)
    {
        Settings = change(Settings);
        try { Settings.Save(_setup.SettingsFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Notice = e.Message; }
    }

    /// <summary>Until the copies of the game are found.</summary>
    public bool IsLoading => !_loaded;
    /// <summary>For whatever takes longer than a moment.</summary>
    public bool IsWorking { get => _isWorking; private set => Set(ref _isWorking, value); }
    public string? WorkTitle => _work;
    public string WorkStep => _step?.What ?? "One moment…";
    public double WorkPart => (_step?.Part ?? 0) * 100;
    public bool WorkIsOpen => _step?.Part == null;
    public string WorkPercent => _step?.Part is { } p ? $"{(int)(p * 100)}%" : "";

    /// <summary>Everything that runs from here on tells its steps to the box. Call it again for the next part.</summary>
    void BeginWork(string what)
    {
        if (!Busy) _workTime.Restart();
        (_work, _step) = (what, null);
        Steps.Listener = s => _step = s;
        Busy = true;
        _workTimer.Start();
    }

    void EndWork()
    {
        _workTimer.Stop();
        (Busy, IsWorking) = (false, false);
    }

    void ShowWork()
    {
        // What is done at once would only flicker.
        IsWorking = _loaded && Question == null && _workTime.ElapsedMilliseconds > 250;
        if (IsWorking) Toast = null;
        foreach (var name in new[] { nameof(WorkTitle), nameof(WorkStep), nameof(WorkPart), nameof(WorkIsOpen), nameof(WorkPercent) }) Raise(name);
    }

    public bool NothingFound => _loaded && Places.Count == 0;
    public bool HasMods => OnMods && Mods.Count > 0;
    public bool HasLoose => OnMods && LooseFiles.Count > 0;
    public bool HasStray => OnMods && StraySettings.Count > 0;
    public bool HasTabs => HasData && (Page == null || OnMultiplayer);
    public bool OnPage => Page != null;
    public bool HasBack => OnPage && !HasTabs;
    public bool HasMultiplayer => !OnRetubed && Mods.Any(m => m.Id == Together);
    public bool OnMultiplayer => HasData && Tab == MultiplayerTab;
    public bool HasQuestion => Question != null;
    public bool OnMods => HasTabs && Tab == 0;
    public bool OnProfiles => HasTabs && Tab == 2;
    public bool OnSaves => HasTabs && Tab == 3;
    public bool OnHistory => HasTabs && Tab == 4;
    public bool OnHelp => HasTabs && Tab == 5;
    public bool ShowsUndo => OnMods || OnHistory || OnPage;
    public bool HasProfiles => Profiles.Count > 0;
    public bool HasBackups => Backups.Count > 0;
    public bool HasChanges => Changes.Count > 0;
    public bool HasKept => KeptSize > 0;
    public string KeptText => $"Old copies take {Room.Of(KeptSize)}";
    long KeptSize => Selected?.Data is { } d ? _contents.GetValueOrDefault(d.Folder)?.KeptSize ?? 0 : 0;
    public bool HasData => Selected?.Data != null;
    bool OnRetubed => Selected?.Game?.Platform == Platform.Retubed;
    bool WantsLibrary => OnRetubed && HasData && !Mods.Any(m => m.Id == "h3lib");
    public string DropText => OnRetubed ? "You can also drop .qmod files and H3Lib’s .zip anywhere in this window." : "You can also drop .qmod files anywhere in this window.";
    public string LogsText => $"Puts the logs of the game, {(OnRetubed ? "BepInEx" : "the loader and Venture")} and your mod list into one zip. Names, addresses and accounts are taken out where Holster knows them, but look through it before you share it. Holster doesn’t send it anywhere.";
    /// <summary>The first thing to do on this copy, so its button is the light one.</summary>
    public bool WantsLoader => Page == null && (!HasData || Tab == 0) && (WantsLibrary || LacksLoader);
    public bool AddIsFirst => !WantsLoader;
    public string LoaderText => WantsLibrary ? "Get H3Lib" : Selected?.Game?.Loader == LoaderState.Outdated ? "Update the mod loader" : "Add the mod loader";
    public bool LacksLoader => Selected?.Game?.Loader is LoaderState.Missing or LoaderState.Outdated;
    public bool HasOurLoader => Selected?.Game?.Loader is LoaderState.Installed or LoaderState.Outdated;
    public bool CanChangeLoader => Selected?.Game != null && !GameRuns && !Busy;
    public bool HasGame => Selected?.Game != null;
    public bool CanStart => CanChangeLoader && !_starting;
    public bool ShowsStart => HasGame && !GameRuns;
    public bool ShowsQuit => Selected != null && GameRuns;
    public bool IsStarting => _starting && !GameRuns;
    public string StartText => _starting ? "Starting…" : OnRetubed ? "Open RETUBED" : "Start game";
    public bool CanChange => HasData && !GameRuns && !Busy;
    public bool CanUndo => Page != null ? Page.Undoes != null : CanChange && _undoes != null;
    public string UndoTip => (Page != null ? Page.Undoes : _undoes) is { } u ? $"Undo: {u}" : "There is nothing to undo";

    void RaiseCan()
    {
        Raise(nameof(CanChange));
        Raise(nameof(CanChangeLoader));
        Raise(nameof(CanUndo));
        Raise(nameof(CanStart));
        Raise(nameof(StartText));
        Raise(nameof(ShowsStart));
        Raise(nameof(ShowsQuit));
        Raise(nameof(IsStarting));
        Raise(nameof(IsIdle));
    }

    /// <summary>At the start: takes back what was cut off last time, then shows everything.</summary>
    public async Task Start()
    {
        GameRuns = _setup.GameRuns();
        if (!GameRuns)
        {
            await Try("Looking for H3VR2", () =>
            {
                var found = Find();
                foreach (var g in found.Games.Where(g => g.Platform == Platform.Venture)) GameFile.Recover(g.Folder);
                var cutOff = Everywhere(found).Where(p => p.Data != null)
                    .SelectMany(p => new[] { Store(p.Data!).Recover(), Saves(p.Data!).Recover() }).OfType<string>().ToList();
                return cutOff.Count == 0 ? null : $"“{string.Join("”, “", cutOff)}” was cut off last time, so it has been taken back.";
            }, problem: true);
            await BackUpAll();
        }
        await Reload();
        if (Settings.LooksForUpdates) await Preferences.Look();
        _ = Task.Run(() => Updates.CleanUp(_setup.Updater.Folder));
    }

    /// <summary>At the start and after the game: keeps a copy of every save that is different from its last backup.</summary>
    Task BackUpAll() => Try("Backing up your saves", () =>
    {
        foreach (var d in Everywhere(Find()).Select(p => p.Data).OfType<DataFolder>()) Saves(d).Make(automatic: true);
        return null;
    }, problem: false);

    public async void CheckGame()
    {
        var runs = _setup.GameRuns();
        if (Page?.Multiplayer is { } together) _ = together.Poll();
        if (runs == GameRuns) return;
        GameRuns = runs;
        Show();
        if (runs) return;
        await BackUpAll();
        await Reload();
    }

    public async Task Reload()
    {
        var load = ++_load;
        try
        {
            var (found, contents) = await Task.Run(() =>
            {
                // One that is open is remembered, so that nobody has to look for its folder.
                var opened = _setup.OpenRetubed().Except(Settings.Libraries, StringComparer.OrdinalIgnoreCase).ToList();
                if (opened.Count > 0) (Settings = Settings with { Libraries = [.. Settings.Libraries, .. opened] }).Save(_setup.SettingsFile);
                var f = Find();
                var c = new Dictionary<string, Contents>();
                foreach (var d in Everywhere(f).Select(p => p.Data).OfType<DataFolder>())
                {
                    var store = Store(d);
                    c[d.Folder] = new Contents(store.List(), store.Changes(), store.SettingsFiles(),
                        store.Profiles().Select(p => (p, store.Matches(p))).ToList(), Saves(d).All(), store.KeptSize());
                }
                return (f, c);
            });
            if (load != _load) return;   // a newer one is on its way
            _contents = contents;
            var accounts = Everywhere(found).Select(p => p.Data?.Account).Where(a => !string.IsNullOrEmpty(a)).Distinct().Count();
            var was = _selected;
            Sync(Places, Everywhere(found).Select(p => new PlaceModel(p.Game, p.Data, accounts > 1, ProgramIcon.Of(_setup.Program(p.Game)))).ToList(), p => p.Key, (_, _) => { });
            foreach (var p in Places) p.Note = NoteFor(p);
            // The same copy is a new line once its loader or data is different.
            if (was != null && !Places.Contains(was) && Places.FirstOrDefault(p => was.Game != null ? p.Game?.Folder == was.Game.Folder && (was.Data == null || p.Data?.Folder == was.Data.Folder)
                    : p.Data?.Folder == was.Data!.Folder) is { } same)
            {
                _selected = same;
                Raise(nameof(Selected));
            }
            foreach (var p in found.Problems) Notice ??= p;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModException)
        {
            if (load != _load) return;
            Notice = e.Message;
        }
        _loaded = true;
        Raise(nameof(IsLoading));
        if (_selected == null || !Places.Contains(_selected))
        {
            // The one that is played with mods, if there is one.
            _selected = Places.FirstOrDefault(p => p is { Game.LoadsMods: true, Data: not null }) ?? Places.FirstOrDefault();
            Raise(nameof(Selected));
        }
        Show();
    }

    public async Task Add(IReadOnlyList<string> files)
    {
        await AddAll(files);
        FreeMemory();
    }

    /// <summary>A change has whole mods in memory, and nothing else would clear them out while the window just sits there.</summary>
    static void FreeMemory() => _ = Task.Run(() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive));

    async Task AddAll(IReadOnlyList<string> files)
    {
        if (Selected is not { Data: { } data } place || !CanChange || files.Count == 0) return;
        (Notice, OnSettings) = (null, false);
        var done = new List<string>();
        var problems = new List<string>();
        BeginWork(files.Count == 1 ? $"Opening {Path.GetFileName(files[0])}" : $"Opening {files.Count} files");
        try
        {
            var store = Store(data);
            var packages = new List<ModPackage>();
            foreach (var file in files)
            {
                try { packages.Add(await Task.Run(() => ModPackage.Read(file))); }
                catch (ModException e) { problems.Add(e.Message); }
            }
            var at = 0;
            // Those that need no other mod first, so that the others find what they need.
            foreach (var p in packages.OrderBy(p => p.Manifest.Dependencies!.Count))
            {
                var name = $"{p.Manifest.Title} {p.Manifest.Version}";
                BeginWork($"Installing {name}{(packages.Count > 1 ? $", {++at} of {packages.Count}" : "")}");
                try
                {
                    var findings = await Task.Run(() => store.Check(p, place.Game is { Platform: Platform.Venture } g ? g.Version : null));
                    var stops = findings.Where(f => f.Blocks).Select(f => f.Text).ToList();
                    if (stops.Count > 0) { problems.AddRange(stops); continue; }
                    if (findings.Count > 0 && !await Ask($"Install {name}?", findings.Select(f => f.Text).ToList(), "Install anyway")) continue;
                    var change = await Task.Run(() => store.Install(p));
                    done.Add(change == null ? $"{name} was already installed" : $"Installed {name}");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModException) { problems.Add(e.Message); }
            }
        }
        finally { EndWork(); }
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
            await Do($"Switching {(on ? "on" : "off")} {mod.Title}", () => store.SetOn(mod.Id, on) == null ? null : $"{mod.Title} is {(on ? "on" : "off")}");
        else await Reload();
    }

    async void Remove(ModModel mod)
    {
        if (Selected?.Data is not { } data || !CanChange) return;
        var store = Store(data);
        var users = await Users(store, mod);
        if (users.Count > 0 && !await Ask($"Remove {mod.Title}?", [Needed(users, mod)], "Remove")) return;
        await Do($"Removing {mod.Title}", () => store.Remove(mod.Id) == null ? null : $"Removed {mod.Title}. Its settings are kept");
    }

    async void StartSelected()
    {
        if (Selected?.Game is not { } game || !CanStart) return;
        (Notice, _starting) = (null, true);
        RaiseCan();
        try
        {
            // A setting that was just typed in goes to its file first.
            Page?.Settle();
            await _writes.WaitAsync();
            _writes.Release();
            await Task.Run(() => _setup.Machine.Start(game));
            // Venture takes a while before the game itself is there.
            for (var i = 0; i < 60 && !GameRuns && game.Platform == Platform.Venture; i++)
            {
                await Task.Delay(500);
                CheckGame();
            }
        }
        catch (Exception e) when (e is ModException or System.ComponentModel.Win32Exception) { Notice = e.Message; }
        finally { _starting = false; }
        RaiseCan();
        CheckGame();
    }

    async void QuitRunning()
    {
        if (!GameRuns || Busy) return;
        if (!await Ask("Quit H3VR2?", ["It closes at once. What the game hasn’t saved yet is lost."], "Quit game")) return;
        Notice = null;
        if (await Work("Closing H3VR2", _setup.Machine.Quit)) Say("H3VR2 is closed", undo: false);
        CheckGame();
    }

    async void RemoveSelected()
    {
        if (Selected is not { } place || Busy) return;
        if (!await Ask($"Remove {place.Name} from Holster?", ["The game, its mods and its saves stay on this PC. Holster stops backing up its saves.", "You can add it back in Settings."], "Remove")) return;
        Page?.Settle();
        (Notice, Page, _tab) = (null, null, 0);
        Raise(nameof(Tab));
        Change(s => s with { Removed = [.. s.Removed.Where(r => !r.Is(place.Folder)), new RemovedCopy(place.Folder, place.Name)] });
        Preferences.ShowRemoved();
        await Reload();
        if (Notice == null) Say($"Removed {place.Name} from Holster", undo: false);
    }

    public async Task BringBack(RemovedCopy copy)
    {
        Change(s => s with { Removed = s.Removed.Where(r => r != copy).ToList() });
        Preferences.ShowRemoved();
        await Reload();
        if (Notice == null) Say(Places.Any(p => copy.Is(p.Folder)) ? $"{copy.Name} is back" : $"{copy.Name} isn’t on this PC any more", undo: false);
    }

    void ShowFolder(string? folder)
    {
        if (Directory.Exists(folder)) _setup.Browse(folder);
        else Notice = "That folder doesn’t exist yet.";
    }

    async void PutLoaderIn()
    {
        if (Selected?.Game is not { } game || !CanChangeLoader) return;
        if (WantsLibrary) { _setup.Browse(LibraryPage); return; }
        await Do("Adding the mod loader", () => { GameFile.AddLoader(game.Folder, _setup.GameRuns); return $"The mod loader is in H3VR2 {game.Version}"; }, undo: false);
    }

    async void TakeLoaderOut()
    {
        if (Selected?.Game is not { } game || !CanChangeLoader) return;
        if (!await Ask("Take out the mod loader?", [$"H3VR2 {game.Version} starts without mods then. Its file is again exactly the one Venture downloaded.", "Your mods, settings and saves stay."], "Take it out")) return;
        await Do("Taking out the mod loader", () => { GameFile.RemoveLoader(game.Folder, _setup.GameRuns); return $"H3VR2 {game.Version} is the original again"; }, undo: false);
    }

    async void Open(ModModel mod)
    {
        if (mod.Id == Together) { Tab = MultiplayerTab; return; }
        await OpenMod(mod, null);
    }

    async void OpenMultiplayer()
    {
        if (Mods.FirstOrDefault(m => m.Id == Together) is not { } mod) return;
        await OpenMod(mod, new Multiplayer(_setup.Machine, _setup.VentureRoot, () => GameRuns, n => Notice = n, ShowHeadline));
    }

    void ShowHeadline()
    {
        if (OnMultiplayer && Page?.Multiplayer is { } together) (Title, Subtitle) = together.Headline();
    }

    async Task OpenMod(ModModel mod, Multiplayer? multiplayer)
    {
        if (Selected?.Data is not { } data || !_contents.TryGetValue(data.Folder, out var c)) return;
        var files = c.Settings.Where(f => f.ModId == mod.Id).ToList();
        await OpenPage(() => new ModPage(mod.Id, mod.Title, mod.Version, mod.Description, files, Store(data).Versions(mod.Id), WriteSetting, n => Notice = n, GoBack, multiplayer));
    }

    async void OpenStray(SettingsFile file) =>
        await OpenPage(() => new ModPage(null, file.Name, null, null, [file], [], WriteSetting, n => Notice = n, _ => { }));

    async Task OpenPage(Func<ModPage> make)
    {
        (Notice, Toast) = (null, null);
        var (place, tab) = (Selected, Tab);
        try
        {
            var page = await Task.Run(make);
            if (place != Selected || tab != Tab) return;   // the user went on
            page.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ModPage.Undoes)) { Raise(nameof(CanUndo)); Raise(nameof(UndoTip)); } };
            Page = page;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Notice = e.Message; }
        Show();
    }

    /// <summary>One after the other, and never in the way of the game, so this doesn't wait for it to close.</summary>
    async Task<bool> WriteSetting(SettingsFile file, string key, string value)
    {
        await _writes.WaitAsync();
        try { await Task.Run(() => file.Set(key, value)); return true; }
        catch (ModException e) { Notice = e.Message; return false; }
        finally { _writes.Release(); }
    }

    async void GoBack(KeptVersion version)
    {
        if (!CanChange) { Notice = "Close H3VR2 first."; return; }
        await Add([version.File]);
        if (Page?.Id is { } id && Mods.FirstOrDefault(m => m.Id == id) is { } mod)
        {
            if (id == Together) OpenMultiplayer(); else Open(mod);
        }
    }

    async Task KeepProfile(string name)
    {
        if (Selected?.Data is not { } data || Busy) return;
        name = name.Trim();
        if (name.Length == 0) { Notice = "Give the profile a name first."; return; }
        if (Profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            && !await Ask($"Replace {name}?", ["It will keep the mods and settings as they are now."], "Replace")) return;
        await Do($"Saving {name}", () => { Store(data).SaveProfile(name); return $"Saved {name}"; }, undo: false);
        if (Notice == null) ProfileName = "";
    }

    async void UseProfile(Profile p)
    {
        if (Selected?.Data is not { } data || !CanChange) return;
        var missing = await Task.Run(() => Store(data).MissingFrom(p));
        if (missing.Count > 0 && !await Ask($"Use {p.Name}?", [$"{string.Join(", ", missing)} {(missing.Count == 1 ? "isn’t" : "aren’t")} installed any more. The rest of the profile still works."], "Use it")) return;
        await Do($"Switching to {p.Name}", () => Store(data).UseProfile(p.Name) == null ? null : $"Using {p.Name}");
    }

    async void DeleteProfile(Profile p)
    {
        if (Selected?.Data is not { } data || Busy || !await Ask($"Delete {p.Name}?", ["Your mods and settings stay as they are. The profile can’t be brought back."], "Delete")) return;
        await Do($"Deleting {p.Name}", () => { Store(data).DeleteProfile(p.Name); return $"Deleted {p.Name}"; }, undo: false);
    }

    async void Restore(Backup b)
    {
        if (Selected?.Data is not { } data || !CanChange) return;
        if (!await Ask("Restore this save?", [$"Your progress, vault and preferences go back to {When.In(b.Time)}.", "What you have now is backed up first, so you can return to it."], "Restore")) return;
        await Do("Restoring your save", () => { Saves(data).Restore(b); return $"Your save is as it was {When.In(b.Time)}"; }, undo: false);
    }

    async void DeleteBackup(Backup b)
    {
        if (Selected?.Data is not { } data || Busy || !await Ask("Delete this backup?", [$"The one from {When.In(b.Time)} can’t be brought back."], "Delete")) return;
        await Do("Deleting the backup", () => { Saves(data).Delete(b); return "Backup deleted"; }, undo: false);
    }

    async void ClearOldCopies()
    {
        if (Selected?.Data is not { } data || !CanChange) return;
        if (!await Ask("Clear the old copies?", ["Your mods, settings, profiles and save backups stay as they are.", "You can’t undo earlier changes or go back to earlier versions after this."], "Clear")) return;
        var before = KeptSize;
        await Do("Clearing the old copies", () =>
        {
            var store = Store(data);
            store.ClearKept();
            return $"Freed {Room.Of(before - store.KeptSize())}";
        }, undo: false);
    }

    public async Task CollectLogs(string to)
    {
        if (Selected is not { Data: { } data } place) return;
        await Do("Collecting logs", () => $"Saved {LogFile.Write(to, _setup.VentureRoot, data, place.Game, Store(data).List()).Count} files to {Path.GetFileName(to)}", undo: false);
    }

    async Task Undo()
    {
        if (Page != null) { await Page.Undo(); return; }
        if (Selected?.Data is not { } data || !CanUndo) return;
        await Do($"Undoing: {_undoes}", () => $"Undone: {Store(data).Undo().What}", undo: false);
    }

    public async Task PickLibrary(string folder)
    {
        if ((Retubed.FolderOf(folder) ?? Venture.LibraryOf(folder)) is not { } library)
        {
            Notice = $"H3VR2 isn’t in {folder}. Pick the folder Venture installs games in, or the one of RETUBED.";
            return;
        }
        Notice = null;
        OnSettings = false;
        if (!Settings.Libraries.Contains(library, StringComparer.OrdinalIgnoreCase)) Change(s => s with { Libraries = [.. s.Libraries, library] });
        // The one that was picked comes back, or all in there if it was the folder of several.
        var back = Settings.Removed.Where(r => new RemovedCopy(folder, "").IsIn(r.Folder)).ToList();
        if (back.Count == 0) back = Settings.Removed.Where(r => r.IsIn(library)).ToList();
        if (back.Count > 0) Change(s => s with { Removed = s.Removed.Except(back).ToList() });
        Preferences.ShowRemoved();
        await Reload();
    }

    /// <param name="doing">What the box with the bar says meanwhile.</param>
    async Task Do(string doing, Func<string?> run, bool undo = true)
    {
        Notice = null;
        var said = await Try(doing, run, problem: false);
        await Reload();
        if (said != null) Say(said, undo);
        FreeMemory();
    }

    /// <summary>False if it failed. The notice says why then.</summary>
    public async Task<bool> Work(string doing, Action run) => await Try(doing, () => { run(); return ""; }, problem: false) != null;

    async Task<string?> Try(string doing, Func<string?> run, bool problem)
    {
        BeginWork(doing);
        try
        {
            var text = await Task.Run(run);
            if (problem && text != null) Notice = text;
            return text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModException or System.ComponentModel.Win32Exception)
        {
            Notice = e.Message;
            return null;
        }
        finally { EndWork(); }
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
        Sync(Mods, (c?.Mods.Mods ?? []).Select(m => new ModModel(m, HasSettings(m.Id), Switch, Remove, Open)).ToList(), m => m.Id, (old, _) =>
            old.Update(c!.Mods.Mods.First(m => m.Id == old.Id), HasSettings(old.Id)));
        bool HasSettings(string id) => c!.Settings.Any(f => f.ModId == id);
        Fill(Profiles, c?.Profiles.Select(p => new ProfileModel(p.Profile, p.Same, UseProfile, x => _ = KeepProfile(x.Name), DeleteProfile)));
        Fill(Backups, c?.Backups.Select(b => new BackupModel(b, Restore, DeleteBackup)));
        Fill(Changes, c?.Changes.Select(x => new ChangeModel(x.What, When.At(x.Time.LocalDateTime), x.State != ChangeState.Done)));
        Fill(StraySettings, c?.Settings.Where(f => f.ModId == null).Select(f => new StrayModel(f.Name, new Command(() => OpenStray(f)))));
        if (Tab == MultiplayerTab && !HasMultiplayer) (Tab, Page) = (0, null);   // removed, or not in this copy
        try { Page?.Refresh(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Notice = e.Message; }
        LooseFiles.Clear();
        foreach (var f in c?.Mods.LooseFiles ?? []) LooseFiles.Add(f);
        _undoes = c?.Changes.FirstOrDefault(x => x.State == ChangeState.Done)?.What;
        (Title, Subtitle) = Selected == null && Settings.Removed.Count > 0
            ? ("No games in Holster", "")
            : Selected == null
            ? ("H3VR2 wasn’t found", "Holster knows of no copy in Venture or RETUBED on this PC. If you have one, pick the folder Venture installs games in, or the one of RETUBED.")
            : Page != null ? Page.Multiplayer?.Headline() ?? (Page.Title, Page.Subtitle)
            : OnMultiplayer ? ("H3MP2", "")   // for the moment until its page is there
            : !HasData || Tab == 0 ? Headline(Selected, c?.Mods.Mods ?? [])
            : Tab switch
            {
                2 => (Profiles.FirstOrDefault(p => p.InUse) is { } used ? $"{used.Name} is in use" : HasProfiles ? "No profile in use" : "No profiles yet",
                    "A profile keeps which mods are on and all their settings, so you can switch between setups."),
                3 => (c!.Backups.Count > 0 ? $"Last backup {When.In(c.Backups[0].Time)}" : "No backups yet",
                    "Your progress, vault and preferences are backed up when Holster starts and after you play, if they changed. The last 10 automatic ones are kept."),
                4 => (HasChanges ? _undoes != null ? $"Last change: {_undoes}" : "Everything is undone" : "Nothing changed yet", "Undo takes back the newest one first. Up to 20 are kept."),
                _ => ("Logs and folders", "For when a mod doesn’t do what it should."),
            };
        if (GameRuns && HasTabs && Tab is (2 or 3)) Subtitle = "H3VR2 is running. Close it to change this.";
        foreach (var name in new[] { nameof(NothingFound), nameof(HasData), nameof(UndoTip), nameof(HasMods), nameof(HasLoose), nameof(HasStray), nameof(HasTabs), nameof(OnPage), nameof(HasBack), nameof(HasMultiplayer),
            nameof(WantsLoader), nameof(AddIsFirst), nameof(LoaderText), nameof(HasOurLoader), nameof(LacksLoader), nameof(HasGame), nameof(DropText), nameof(LogsText),
            nameof(OnMods), nameof(OnProfiles), nameof(OnSaves), nameof(OnHistory), nameof(OnHelp), nameof(ShowsUndo), nameof(HasProfiles), nameof(HasBackups), nameof(HasChanges), nameof(HasKept), nameof(KeptText) }) Raise(name);
        RaiseCan();
    }

    (string, string) Headline(PlaceModel p, IReadOnlyList<InstalledMod> mods)
    {
        var where = p.Game == null ? "This folder belongs to none of the copies of the game found on this PC." : $"H3VR2 {p.Game.Version}, with the mod loader.";
        if (p.Game is { Platform: Platform.Retubed } r)
        {
            if (p.Data == null) return ("Turn mods on in RETUBED", $"Do that on its Mods page. It gets BepInEx then, which {r.Title} needs for mods.");
            where = r.Loader == LoaderState.Off ? $"Mods are off in {r.Title}. Turn them on on its Mods page."
                : !mods.Any(m => m.Id == "h3lib") ? $"{r.Title} needs H3Lib to run .qmod mods. Get its .zip and add it here."
                : $"{r.Title}. Its own Mods page has the other BepInEx mods.";
        }
        if (p.Game?.Loader == LoaderState.Missing)
            return ("No mod loader", $"H3VR2 {p.Game.Version} starts without mods until it has one. Holster adds it to this copy’s file, and can take it out again without a trace.{(GameRuns ? " Close the game first." : "")}");
        if (p.Data == null) return ("Start the game once", $"Venture makes the mod folder of H3VR2 {p.Game!.Version} then.");
        if (p.Game?.Loader == LoaderState.Unknown) where = $"H3VR2 {p.Game.Version}. Its file can’t be read, so there may be no mod loader.";
        if (p.Game?.Loader == LoaderState.Outdated) where = $"H3VR2 {p.Game.Version}. Holster has a newer mod loader for it.";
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
        if (p.Game is { Platform: Platform.Retubed, Loader: LoaderState.Off }) return "Mods are off";
        if (p.Data == null) return "Not started yet";
        var mods = _contents[p.Data.Folder].Mods.Mods;
        return mods.Any(m => m.State == ModState.Broken) ? "Needs attention" : mods.Count == 0 ? "No mods" : mods.Count(m => m.State == ModState.On) is var on and > 0 ? $"{Count(on)} on" : "No mods on";
    }

    static string Count(int n) => n == 1 ? "1 mod" : $"{n} mods";

    static string Needed(IReadOnlyList<string> users, ModModel mod) =>
        $"{string.Join(", ", users)} {(users.Count == 1 ? "needs" : "need")} {mod.Title} and won’t work without it.";

    static Task<List<string>> Users(ModStore store, ModModel mod) => Task.Run(() =>
        store.NeededBy(mod.Id).Where(m => m.State != ModState.Off).Select(m => m.Manifest!.Title).ToList());

    Found Find()
    {
        var all = Retubed.AddTo(Venture.Find(_setup.VentureRoot, Settings.Libraries), Settings.Libraries, _setup.RetubedSaves);
        bool Stays(string folder) => !Settings.Removed.Any(r => r.Is(folder));
        return all with { Games = all.Games.Where(g => Stays(g.Folder)).ToList(), OtherData = all.OtherData.Where(d => Stays(d.Folder)).ToList() };
    }

    ModStore Store(DataFolder d) => ModStore.Of(d, _setup.History(d), _setup.GameRuns);

    SaveBackups Saves(DataFolder d) => new(d, _setup.History(d), _setup.GameRuns);

    static void Fill<T>(ObservableCollection<T> shown, IEnumerable<T>? now)
    {
        shown.Clear();
        foreach (var x in now ?? []) shown.Add(x);
    }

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
