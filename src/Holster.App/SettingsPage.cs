using System.Globalization;
using Avalonia;

namespace Holster.Ui;

/// <summary>What the update check needs. Tests put something else here.</summary>
sealed record Updater(HttpClient Http, string Version, bool IsInstalled, string Folder, Action<string> RunSetup)
{
    public static Updater Real { get; } = new(new HttpClient(), typeof(Updater).Assembly.GetName().Version!.ToString(3),
        // Only the installer's copy has this. The .zip may be anywhere, so that one is left to the user.
        File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe")), Path.Combine(Path.GetTempPath(), "Holster-update"),
        // It shows how far it is, asks nothing and opens Holster again.
        setup => Programs.Start(setup, ["/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/REOPEN=yes"], Path.GetDirectoryName(setup)!));
}

sealed record RemovedModel(RemovedCopy Copy, Command Add)
{
    public string Name => Copy.Name;
    public string Folder => Copy.Folder;
    public string AddName => "Add back " + Copy.Name;
}

/// <summary>One version in the changelog.</summary>
sealed record NewsModel(Release Release, string Current)
{
    public string Version => Release.Version;
    public string? Date => Release.Date?.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
    public bool IsInstalled => Version == Current;
    public bool IsNew => VersionRange.Compare(Version, Current) > 0;
    public IReadOnlyList<NewsLine> Lines { get; } = Notes.Read(Release.Notes).Select(l => new NewsLine(l)).ToList();
}

sealed record NewsLine(NoteLine Line)
{
    public string Text => Line.Text;
    public bool IsHeading => Line.IsHeading;
    public bool IsPoint => Line.Level >= 0;
    public Thickness Margin => new(Math.Max(Line.Level, 0) * 18, IsHeading ? 14 : 5, 0, 0);
}

/// <summary>Holster's own settings, its updates, and what it is.</summary>
sealed class SettingsPage : Observable
{
    readonly Setup _setup;
    readonly MainModel _main;
    bool _checking, _onNews;
    string? _problem;
    Release? _newer;
    IReadOnlyList<Release>? _releases;

    public SettingsPage(Setup setup, MainModel main)
    {
        (_setup, _main) = (setup, main);
        Check = new Command(() => _ = Look());
        Update = new Command(UpdateNow);
        ShowNews = new Command(() =>
        {
            OnNews = true;
            if (_releases == null) _ = Look();
        });
        Project = new Command(() => setup.Browse(Updates.Page));
        Report = new Command(() => setup.Browse(Updates.Page + "/issues"));
    }

    /// <summary>The copies that were taken off the list.</summary>
    public IReadOnlyList<RemovedModel> Removed => _main.Settings.Removed.Select(r => new RemovedModel(r, new Command(() => _ = _main.BringBack(r)))).ToList();
    public bool HasRemoved => _main.Settings.Removed.Count > 0;

    public void ShowRemoved()
    {
        Raise(nameof(Removed));
        Raise(nameof(HasRemoved));
    }

    public Command Check { get; }
    public Command Update { get; }
    public Command ShowNews { get; }
    public Command Project { get; }
    public Command Report { get; }

    /// <summary>Whether the changelog is there instead of the settings.</summary>
    public bool OnNews
    {
        get => _onNews;
        set
        {
            Set(ref _onNews, value);
            Raise(nameof(Title));
        }
    }

    public string Title => OnNews ? "What’s new" : "Settings";
    public IReadOnlyList<NewsModel> News { get; private set; } = [];
    public bool HasNoNews => _releases == null;
    public bool HasProblem => _problem != null;

    public string Version => $"Version {_setup.Updater.Version}";
    public bool IsChecking => _checking;
    public bool HasNewer => _newer != null;
    public bool CanCheck => !_checking;
    public bool ShowsCheck => _newer == null;
    public string UpdateText => InstallsItself ? "Update now" : "Open download page";
    bool InstallsItself => _setup.Updater.IsInstalled && _newer?.Setup != null;

    public string Headline => _checking ? "Looking for a newer version…"
        : _newer != null ? $"Holster {_newer.Version} is out"
        : _problem != null ? "Couldn’t look for updates"
        : _releases != null ? "Holster is up to date" : "Updates";

    public string Details => _problem ?? (_newer != null
        ? InstallsItself ? $"You have {_setup.Updater.Version}. Holster closes, updates and opens again. The game can stay open." : $"You have {_setup.Updater.Version}."
        : $"You have {_setup.Updater.Version}.");

    public bool LooksForUpdates
    {
        get => _main.Settings.LooksForUpdates;
        set
        {
            if (value == LooksForUpdates) return;
            _main.Change(s => s with { LooksForUpdates = value });
            Raise(nameof(LooksForUpdates));
        }
    }

    public async Task Look()
    {
        if (_checking) return;
        (_checking, _problem) = (true, null);
        Raise("");
        try
        {
            _releases = await Updates.All(_setup.Updater.Http);
            _newer = Updates.Newest(_releases, _setup.Updater.Version);
            News = _releases.Select(r => new NewsModel(r, _setup.Updater.Version)).ToList();
        }
        catch (ModException e) { _problem = e.Message; }
        _checking = false;
        Raise("");
    }

    async void UpdateNow()
    {
        if (_newer is not { } release) return;
        if (!InstallsItself) { _setup.Browse(release.Page); return; }
        if (await _main.Work($"Updating to Holster {release.Version}", () =>
            {
                var setup = Updates.Download(_setup.Updater.Http, release, _setup.Updater.Folder).GetAwaiter().GetResult();
                Steps.Say("Starting the installer");
                _setup.Updater.RunSetup(setup);
            })) _main.CloseWindow?.Invoke();
    }
}
