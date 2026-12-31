using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Holster.Ui;

namespace Holster.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure(() => new App())
        .UseSkia().UseHarfBuzz().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>The real window without a screen: clicks and keys go through its controls.
/// With HOLSTER_SHOTS set to a folder, pictures of it are put there.</summary>
public sealed class WindowTests : IDisposable
{
    static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
    readonly FakePc _pc = new();
    readonly HashSet<int> _open = [];
    readonly List<string> _started = [], _openRetubed = [], _browsed = [];
    readonly List<string> _setups = [];
    bool _firewall, _failStart, _installed = true;
    readonly bool _icons = Environment.GetEnvironmentVariable("HOLSTER_SHOTS") is { Length: > 0 };
    Machine _machine => new(() => [new("100.64.0.9", "For friends in your Tailscale network"), new("192.168.1.9", "For players on your home network")],
        _open.Contains, _ => _firewall, _ => Task.FromResult(_firewall = true), g => { if (_failStart) throw new ModException("Venture is away"); _started.Add(g.Version); },
        () => { if (_quit == null) throw new ModException("It stays"); _quit(); });
    Action? _quit;
    FakeGitHub _gitHub = new();

    public void Dispose() => _pc.Dispose();

    Task Run(Func<MainWindow, MainModel, Task> test) => Session.Dispatch(async () =>
    {
        var model = new MainModel(new Setup(_pc.Root, d => d.Folder == _pc.Data.Folder ? _pc.HistoryFolder : d.Folder + "-history",
            Path.Combine(_pc.Top, "settings.json"), () => _pc.GameRuns, _machine)
            { RetubedSaves = Path.Combine(_pc.Top, "retubed-saves"), OpenRetubed = () => _openRetubed, Browse = _browsed.Add,
              Updater = new Updater(new HttpClient(_gitHub), "0.4.0", _installed, Path.Combine(_pc.Top, "update"), _setups.Add),
              // The programs' own icons only in pictures, as not every PC has them.
              Program = g => !_icons ? null : g?.Platform == Platform.Retubed ? Environment.GetEnvironmentVariable("HOLSTER_RETUBED") : Venture.Program });
        var window = new MainWindow(model);
        window.Show();
        await Until(() => model.Title != "");
        try { await test(window, model); }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None);

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done(), "it never happened");
        await Task.Delay(30);
    }

    static void Shot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("HOLSTER_SHOTS") is not { Length: > 0 } folder) return;
        for (var i = 0; i < 30; i++) AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    static T Find<T>(Window window, string name) where T : Control
    {
        window.UpdateLayout();
        return window.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible && (AutomationProperties.GetName(c) == name || c is Button b and not ToggleButton && b.Content as string == name));
    }

    static void Click(Window window, Control control)
    {
        window.UpdateLayout();
        control.BringIntoView();
        window.UpdateLayout();
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
    }

    string QmodOf(object manifest, string so) => _pc.Qmod(manifest, (so, FakePc.So()));

    [Fact]
    public Task Shows_each_copy_and_opens_on_the_one_with_the_loader()
    {
        _pc.AddGame("200609-29392968997050072", "20261221A", loader: false);
        _pc.Store.Install(_pc.Mod("tunr"));
        _pc.Store.Install(_pc.Mod("testr"));
        _pc.Store.SetOn("testr", false);
        return Run(async (window, model) =>
        {
            Assert.Equal(["Venture 20261221A: No mod loader", "Venture 20261210B: 1 mod on"], model.Places.Select(p => $"{p.Name}: {p.Note}"));
            Assert.Equal("Venture 20261210B", model.Selected!.Name);
            Assert.Equal("1 of 2 mods on", model.Title);
            model.Selected = model.Places[0];
            Assert.Equal("No mod loader", model.Title);
            Assert.Empty(model.Mods);
            await Task.Delay(20);
            Shot(window, "no-loader");
        });
    }

    [Fact]
    public Task Shows_RETUBED_next_to_Venture_and_installs_there()
    {
        _pc.Store.Install(_pc.Mod("h3mp2"));
        var retubed = new FakeRetubed(_pc);
        return Run(async (window, model) =>
        {
            Assert.Single(model.Places);
            await model.PickLibrary(Path.Combine(_pc.Top, "RETUBED"));
            Assert.Equal(["Venture 20261210B: 1 mod on", "RETUBED 0.3.4: No mods"], model.Places.Select(p => $"{p.Name}: {p.Note}"));
            Assert.True(model.HasMultiplayer);
            model.Selected = model.Places[1];
            Assert.False(model.HasMultiplayer);
            Assert.False(model.HasOurLoader);
            Shot(window, "retubed-empty");
            Click(window, Find<Button>(window, "Get H3Lib"));
            Assert.Single(_browsed);

            await model.Add([retubed.Shared("tunr"), retubed.Library()]);
            Assert.Null(model.Notice);
            Assert.Null(model.Question);
            Assert.Equal("2 mods on", model.Title);
            Assert.False(model.WantsLoader);
            Shot(window, "retubed");
            await model.Add([_pc.Qmod(new { id = "old", name = "Old", version = "1.0.0", modFiles = new[] { "libold.so" } }, ("libold.so", FakePc.So()))]);
            Assert.Contains("only works in the Quest version", model.Notice);
            Shot(window, "retubed-quest-only");

            Click(window, Find<ToggleButton>(window, "TUNR"));
            await Until(() => model.Toast == "TUNR is off");
            Assert.True(retubed.Has("holster/off/tunr.qmod"));
            Click(window, Find<Button>(window, "Undo"));
            await Until(() => retubed.Has("plugins/tunr.qmod"));
            model.Tab = 5;
            Shot(window, "retubed-help");
        });
    }

    [Fact]
    public Task A_right_click_has_a_menu_for_that_copy()
    {
        var newer = _pc.AddGame("200609-29392968997050072", "20261221A", loader: false);
        _pc.Store.Install(_pc.Mod("tunr"));
        _openRetubed.Add(new FakeRetubed(_pc).Folder);
        return Run(async (window, model) =>
        {
            window.UpdateLayout();
            var list = window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "PlaceList");
            var menu = list.ContextMenu!;
            Assert.Equal("Venture 20261210B", model.Selected!.Name);

            RightClick(list.ContainerFromIndex(0)!);
            Assert.True(menu.IsOpen);
            Assert.Equal("Venture 20261221A", model.Selected!.Name);
            Assert.Equal(["Start game", "Open game folder", "Add the mod loader", "Remove from Holster"], Lines());
            Shot(window, "menu-no-loader");
            Choose("Open game folder");
            Assert.Equal([newer], _browsed);
            Assert.False(menu.IsOpen);

            RightClick(list.ContainerFromIndex(2)!);
            Assert.Equal("RETUBED 0.3.4", model.Selected!.Name);
            Assert.Equal(["Open RETUBED", "Open game folder", "Open mod folder", "Back up saves", "Remove from Holster"], Lines());
            Shot(window, "menu-retubed");
            menu.Close();

            RightClick(list.ContainerFromIndex(1)!);
            Assert.Equal(["Start game", "Open game folder", "Open mod folder", "Back up saves", "Remove from Holster"], Lines());
            Shot(window, "menu");
            Choose("Start game");
            await Until(() => _started.Count > 0);
            Assert.Equal(["20261210B"], _started);

            // Beside the copies there is nothing it could be about.
            var below = list.TranslatePoint(new Point(40, list.Bounds.Height - 10), window)!.Value;
            window.MouseDown(below, MouseButton.Right);
            window.MouseUp(below, MouseButton.Right);
            Assert.False(menu.IsOpen);

            _pc.GameRuns = true;
            model.CheckGame();
            Assert.False(model.CanStart);
            RightClick(list.ContainerFromIndex(1)!);
            Assert.Equal("Quit game", Lines().First());
            menu.Close();
            Shot(window, "start-running");

            void RightClick(Control c)
            {
                var at = c.TranslatePoint(new Point(4, 4), window)!.Value;
                window.MouseDown(at, MouseButton.Right);
                window.MouseUp(at, MouseButton.Right);
                window.UpdateLayout();
            }
            IEnumerable<string?> Lines() => menu.Items.OfType<MenuItem>().Where(i => i.IsVisible).Select(i => i.Header as string);
            void Choose(string text)
            {
                var line = menu.Items.OfType<MenuItem>().First(i => i.Header as string == text);
                Assert.True(line.IsEffectivelyEnabled);
                var top = TopLevel.GetTopLevel(line)!;
                var at = line.TranslatePoint(new Point(20, 10), top)!.Value;
                top.MouseMove(at);
                top.MouseDown(at, MouseButton.Left);
                top.MouseUp(at, MouseButton.Left);
            }
        });
    }

    [Fact]
    public Task Says_why_the_game_did_not_start()
    {
        _failStart = true;
        return Run(async (window, model) =>
        {
            Click(window, Find<Button>(window, "Start game"));
            await Until(() => model.Notice == "Venture is away");
            Assert.True(model.CanStart);
        });
    }

    [Fact]
    public Task The_game_is_closed_only_after_a_yes()
    {
        _pc.GameRuns = true;
        return Run(async (window, model) =>
        {
            Click(window, Find<Button>(window, "Quit game"));
            await Until(() => model.HasQuestion);
            Shot(window, "quit");
            Click(window, Find<Button>(window, "Cancel"));
            await Until(() => !model.HasQuestion);
            Assert.True(model.GameRuns);

            Click(window, Find<Button>(window, "Quit game"));
            await Until(() => model.HasQuestion);
            model.Question!.Accept.Execute(null);
            await Until(() => model.Notice == "It stays");

            _quit = () => _pc.GameRuns = false;
            Click(window, Find<Button>(window, "Quit game"));
            await Until(() => model.HasQuestion);
            model.Question!.Accept.Execute(null);
            await Until(() => !model.GameRuns && model.CanStart);
            Find<Button>(window, "Start game");
        });
    }

    [Fact]
    public Task Settings_offer_a_newer_version_and_install_it()
    {
        _gitHub.Add("0.4.1", new byte[300_000]);
        _gitHub.Gate = new SemaphoreSlim(1);
        return Run(async (window, model) =>
        {
            await Until(() => model.Preferences.HasNewer);
            Shot(window, "update-badge");
            Click(window, Find<Button>(window, "Settings"));
            Assert.Equal("Holster 0.4.1 is out", model.Preferences.Headline);
            Shot(window, "settings-page");
            var closed = false;
            window.Closed += (_, _) => closed = true;
            Click(window, Find<Button>(window, "Update now"));
            await Until(() => model.IsWorking && !model.WorkIsOpen);
            Assert.Equal(("Updating to Holster 0.4.1", "Downloading Holster 0.4.1", false), (model.WorkTitle, model.WorkStep, model.CanChange));
            Assert.InRange(model.WorkPart, 1, 99);
            window.UpdateLayout();
            Shot(window, "progress");
            _gitHub.Gate.Release(1000);
            await Until(() => closed);
            Assert.Equal("Holster-0.4.1-setup.exe", Path.GetFileName(Assert.Single(_setups)));
            Assert.Equal(300_000, new FileInfo(_setups[0]).Length);
        });
    }

    [Fact]
    public Task The_changelog_opens_in_holster()
    {
        new Settings([], LooksForUpdates: false).Save(Path.Combine(_pc.Top, "settings.json"));
        _gitHub.Fails = true;
        _gitHub.Add("0.4.0", []);
        _gitHub.Add("0.4.1", []);
        _gitHub.Notes["0.4.1"] = "**Fixed**\r\n\r\n- Switching a mod off said \"Copying\".\r\n  - It has its own words now.\r\n\r\n**Install**\r\n\r\n- Run it.\r\n\r\nSHA-256:\r\n\r\n- zip: `00`\r\n";
        _gitHub.Notes["0.4.0"] = "**New**\n\n- **Quit game** closes H3VR2 from Holster. It asks first.\n- A box shows what Holster is doing and how far it is, such as when it copies a big mod into the game or gets a newer Holster.\n\n**Tested**\n\n- All of it.";
        return Run(async (window, model) =>
        {
            Click(window, Find<Button>(window, "Settings"));
            Click(window, Find<Button>(window, "What’s new"));
            await Until(() => model.Preferences.HasProblem);
            Assert.Equal("What’s new", model.Preferences.Title);
            Shot(window, "changelog-problem");
            _gitHub.Fails = false;
            Click(window, Find<Button>(window, "Try again"));
            await Until(() => model.Preferences.News.Count == 2);
            window.UpdateLayout();
            Shot(window, "changelog");
            var (newer, current) = (model.Preferences.News[0], model.Preferences.News[1]);
            Assert.Equal(("0.4.1", true, false, "30 December 2026"), (newer.Version, newer.IsNew, newer.IsInstalled, newer.Date));
            Assert.Equal(("0.4.0", false, true), (current.Version, current.IsNew, current.IsInstalled));
            Assert.Equal(["Fixed", "Switching a mod off said \"Copying\".", "It has its own words now."], newer.Lines.Select(l => l.Text));
            Assert.Empty(_browsed);

            // Back goes to the settings first, and so does Escape.
            Click(window, Find<Button>(window, "Close this page"));
            Assert.Equal((true, "Settings"), (model.OnSettings, model.Preferences.Title));
            Assert.True(model.Preferences.HasNewer);
            var asked = _gitHub.Asked;
            Click(window, Find<Button>(window, "What’s new"));
            Assert.Equal(asked, _gitHub.Asked);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.True(model is { OnSettings: true, Preferences.OnNews: false });
            Click(window, Find<Button>(window, "Close this page"));
            Assert.False(model.OnSettings);
        });
    }

    [Fact]
    public Task A_big_mod_shows_how_far_it_is()
    {
        var file = _pc.Qmod(new { _QPVersion = "1.0.0", name = "Big", id = "big", version = "1.0.0", packageId = ModFolder.Package, modFiles = new[] { "libbig.so" } }, ("libbig.so", [.. FakePc.So(), .. new byte[150 << 20]]));
        return Run(async (window, model) =>
        {
            var seen = new List<(string? Title, string Step, double Part)>();
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainModel.WorkPercent) || !model.IsWorking) return;
                seen.Add((model.WorkTitle, model.WorkStep, model.WorkPart));
                if (model.WorkStep == "Copying into the game" && model.WorkPart is > 20 and < 90) Shot(window, "installing");
            };
            await model.Add([file]);
            Assert.Equal("Installed Big 1.0.0", model.Toast);
            Assert.False(model.IsWorking);
            Assert.Contains(seen, s => s is { Title: "Installing Big 1.0.0", Step: "Copying into the game", Part: > 0 });
            Shot(window, "installed");
        });
    }

    [Fact]
    public Task A_removed_copy_stays_away_until_it_is_added_back()
    {
        var second = _pc.AddGame("200609-1", "20261221A", loader: true);
        var file = Path.Combine(_pc.Top, "settings.json");
        return Run(async (window, model) =>
        {
            Assert.Equal(2, model.Places.Count);
            model.Selected = model.Places.First(p => p.Folder == second);
            var name = model.Selected.Name;
            model.RemoveCopy.Execute(null);
            await Until(() => model.HasQuestion);
            Shot(window, "remove-question");
            model.Question!.Cancel.Execute(null);
            await Until(() => !model.HasQuestion);
            Assert.Equal(2, model.Places.Count);

            await Remove();
            Assert.DoesNotContain(model.Places, p => p.Folder == second);
            Assert.NotNull(model.Selected);
            Assert.True(Directory.Exists(second));
            Assert.Equal(new RemovedCopy(second, name), Assert.Single(Settings.Load(file).Removed));
            await model.Reload();
            Assert.Single(model.Places);

            Click(window, Find<Button>(window, "Settings"));
            Shot(window, "removed");
            Click(window, Find<Button>(window, "Add back " + name));
            await Until(() => model.Places.Count == 2);
            Assert.Empty(Settings.Load(file).Removed);
            Assert.False(model.Preferences.HasRemoved);

            // Picking the folder does it too.
            model.OnSettings = false;
            model.Selected = model.Places.First(p => p.Folder == second);
            await Remove();
            await Remove();
            Assert.Equal("No games in Holster", model.Title);
            Shot(window, "all-removed");
            await model.PickLibrary(second);
            Assert.Equal(second, Assert.Single(model.Places).Folder);
            await model.PickLibrary(_pc.Library);
            Assert.Equal(2, model.Places.Count);

            async Task Remove()
            {
                var count = model.Places.Count;
                model.RemoveCopy.Execute(null);
                await Until(() => model.HasQuestion);
                model.Question!.Accept.Execute(null);
                await Until(() => model.Places.Count == count - 1);
            }
        });
    }

    [Fact]
    public Task A_damaged_update_is_not_run()
    {
        _gitHub.Add("0.4.1", new byte[100], hash: new string('0', 64));
        return Run(async (window, model) =>
        {
            await Until(() => model.Preferences.HasNewer);
            model.OpenSettings.Execute(null);
            Click(window, Find<Button>(window, "Update now"));
            await Until(() => model.Notice != null);
            Assert.StartsWith("The download is damaged", model.Notice);
            Assert.Empty(_setups);
            Assert.Empty(Directory.GetFiles(Path.Combine(_pc.Top, "update")));
            Assert.True(model.IsIdle);
        });
    }

    [Fact]
    public Task The_zip_version_opens_the_page_instead()
    {
        _installed = false;
        _gitHub.Add("0.4.1", []);
        return Run(async (window, model) =>
        {
            await Until(() => model.Preferences.HasNewer);
            model.OpenSettings.Execute(null);
            Click(window, Find<Button>(window, "Open download page"));
            Assert.Equal(["https://github.com/h3lib/holster/releases/tag/v0.4.1"], _browsed);
        });
    }

    [Fact]
    public Task The_check_at_the_start_can_be_switched_off()
    {
        var file = Path.Combine(_pc.Top, "settings.json");
        new Settings(["C:\\games"], LooksForUpdates: false).Save(file);
        _gitHub.Fails = true;
        return Run(async (window, model) =>
        {
            Assert.Equal(0, _gitHub.Asked);
            Click(window, Find<Button>(window, "Settings"));
            Click(window, Find<Button>(window, "Check now"));
            await Until(() => model.Preferences.Headline == "Couldn’t look for updates");
            Assert.Null(model.Notice);
            _gitHub.Fails = false;
            _gitHub.Add("0.4.0", []);
            _gitHub.Add("0.5.0-test", []);
            Click(window, Find<Button>(window, "Check now"));
            await Until(() => model.Preferences.Headline == "Holster is up to date");
            Shot(window, "settings-new");
            Click(window, Find<ToggleButton>(window, "Check when Holster starts"));
            await Until(() => Settings.Load(file).LooksForUpdates);
            Assert.Equal(["C:\\games"], Settings.Load(file).Libraries);

            // The copy that was open is where it was.
            Click(window, window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "PlaceList").ContainerFromIndex(0)!);
            Assert.False(model.OnSettings);
        });
    }

    [Fact]
    public Task The_icon_of_a_program_is_read_or_is_nothing() => Session.Dispatch(() =>
    {
        Assert.NotNull(ProgramIcon.Of(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")));
        var empty = Path.Combine(_pc.Top, "empty.exe");
        Assert.Null(ProgramIcon.Of(empty));
        File.WriteAllText(empty, "");
        Assert.Null(ProgramIcon.Of(empty));
        Assert.Null(ProgramIcon.Of(null));
    }, CancellationToken.None);

    [Fact]
    public Task Remembers_a_RETUBED_that_was_open()
    {
        _openRetubed.Add(new FakeRetubed(_pc, modsOn: false).Folder);
        return Run(async (window, model) =>
        {
            _openRetubed.Clear();
            await model.Reload();
            Assert.Equal("RETUBED 0.3.4: Mods are off", model.Places.Select(p => $"{p.Name}: {p.Note}").Last());
            model.Selected = model.Places[^1];
            Assert.Equal("Turn mods on in RETUBED", model.Title);
            Assert.False(model.WantsLoader);
            Shot(window, "retubed-mods-off");
        });
    }

    [Fact]
    public Task Puts_the_loader_in_and_takes_it_out()
    {
        var game = _pc.AddGame("200609-29392968997050072", "20261221A", loader: false);
        _pc.AddData("com.rustltd.h3vr2@200609-29392968997050072");
        var apk = Path.Combine(game, "com.rustltd.h3vr2.apk");
        var before = File.ReadAllBytes(apk);
        return Run(async (window, model) =>
        {
            model.Selected = model.Places[0];
            Shot(window, "no-loader-data");
            Click(window, Find<Button>(window, "Add the mod loader"));
            await Until(() => model.Toast != null);
            Assert.Null(model.Notice);
            Assert.Equal("Venture 20261221A", model.Selected!.Name);
            Assert.Equal(LoaderState.Installed, model.Selected.Game!.Loader);
            Assert.Equal("No mods yet", model.Title);
            Assert.False(model.WantsLoader);
            Shot(window, "loader-in");

            model.Tab = 5;
            Shot(window, "loader-help");
            Click(window, Find<Button>(window, "Take out the mod loader"));
            await Until(() => model.Question != null);
            Shot(window, "loader-out");
            Click(window, Find<Button>(window, "Take it out"));
            await Until(() => model.Selected!.Game!.Loader == LoaderState.Missing);
            Assert.Equal(before, File.ReadAllBytes(apk));
            Assert.Equal("Venture 20261221A", model.Selected!.Name);
        });
    }

    [Fact]
    public Task The_switch_switches_and_undo_takes_it_back()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        return Run(async (window, model) =>
        {
            Click(window, Find<ToggleButton>(window, "TUNR"));
            await Until(() => model.Toast != null);
            Assert.Equal(ModState.Off, _pc.Installed("tunr")!.State);
            Assert.Equal("TUNR is off", model.Toast);
            Assert.Equal("No mods on", model.Title);
            Shot(window, "toast");

            window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
            await Until(() => model.Mods[0].IsOn);
            Assert.Equal(ModState.On, _pc.Installed("tunr")!.State);
            Assert.True(Find<ToggleButton>(window, "TUNR").IsChecked);
        });
    }

    [Fact]
    public Task A_failed_switch_goes_back_and_says_why()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        return Run(async (window, model) =>
        {
            using (File.Open(_pc.PathOf("Modloader/early_mods/libtunr.so"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Click(window, Find<ToggleButton>(window, "TUNR"));
                await Until(() => model.Notice != null && model.CanChange && model.Mods[0].IsOn);
            }
            Assert.Contains("Nothing was changed", model.Notice);
            Assert.True(Find<ToggleButton>(window, "TUNR").IsChecked);
            Assert.Equal(ModState.On, _pc.Installed("tunr")!.State);
        });
    }

    [Fact]
    public Task A_mod_for_another_version_is_asked_about_first()
    {
        var file = QmodOf(new { id = "new", name = "Newer", version = "2.0.0", packageVersion = "20261221A", modFiles = new[] { "libnew.so" } }, "libnew.so");
        return Run(async (window, model) =>
        {
            var adding = model.Add([file]);
            await Until(() => model.Question != null);
            Assert.True(Find<Button>(window, "Cancel").IsFocused);
            Shot(window, "question");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await adding;
            Assert.Null(_pc.Installed("new"));

            adding = model.Add([file]);
            await Until(() => model.Question != null);
            Click(window, Find<Button>(window, "Install anyway"));
            await adding;
            Assert.Equal(ModState.On, _pc.Installed("new")!.State);
            Assert.Equal("Installed Newer 2.0.0", model.Toast);
        });
    }

    [Fact]
    public Task Several_files_at_once_install_what_works_and_name_what_does_not()
    {
        var needy = QmodOf(new { id = "needy", version = "1.0.0", modFiles = new[] { "libneedy.so" }, dependencies = new[] { new { id = "base", version = "^1.0.0" } } }, "libneedy.so");
        var needed = QmodOf(new { id = "base", version = "1.0.0", modFiles = new[] { "libbase.so" } }, "libbase.so");
        var broken = Path.Combine(_pc.Top, "photo.qmod");
        File.WriteAllText(broken, "no zip");
        return Run(async (window, model) =>
        {
            await model.Add([needy, broken, needed]);
            Assert.Contains("photo.qmod is damaged", model.Notice);
            Assert.Equal("Installed base 1.0.0, Installed needy 1.0.0", model.Toast);
            Assert.Equal(2, model.Mods.Count);

            Click(window, Find<Button>(window, "Remove base"));
            await Until(() => model.Question != null);
            Assert.Contains("needy needs base", Assert.Single(model.Question!.Lines));
            Click(window, Find<Button>(window, "Cancel"));
            await Until(() => model.Question == null);
            Assert.NotNull(_pc.Installed("base"));
        });
    }

    [Fact]
    public Task Damage_is_shown_and_repaired()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        _pc.Store.Install(_pc.Mod("testr"));
        _pc.Write("Modloader/early_mods/libtunr.so", FakePc.So("old"));
        _pc.Write("Modloader/early_mods/libstray.so", FakePc.So());
        return Run(async (window, model) =>
        {
            Assert.Equal("TUNR needs attention", model.Title);
            Assert.Single(model.LooseFiles);
            Shot(window, "problem");
            Click(window, Find<Button>(window, "Repair"));
            await Until(() => model.Title == "2 mods on");
            Assert.Equal(ModState.On, _pc.Installed("tunr")!.State);
        });
    }

    [Fact]
    public Task Nothing_can_be_changed_while_the_game_runs()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        return Run(async (window, model) =>
        {
            _pc.GameRuns = true;
            model.CheckGame();
            await Task.Delay(20);
            Assert.Contains("is running", model.Subtitle);
            Assert.False(Find<ToggleButton>(window, "TUNR").IsEffectivelyEnabled);
            Assert.False(Find<Button>(window, "Add mod").IsEffectivelyEnabled);
            Shot(window, "running");
            _pc.GameRuns = false;
            model.CheckGame();
            await Until(() => model.CanChange);   // after the backup of what was played
        });
    }

    [Fact]
    public Task A_cut_off_change_is_taken_back_at_the_start()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        var list = Path.Combine(_pc.HistoryFolder, "000001", "change.json");
        File.WriteAllText(list, File.ReadAllText(list).Replace("\"Done\"", "\"Unfinished\""));
        return Run((_, model) =>
        {
            Assert.Contains("was cut off last time", model.Notice);
            Assert.Equal("No mods yet", model.Title);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task A_picked_game_folder_is_remembered()
    {
        File.Delete(Path.Combine(_pc.Root, "settings.json"));
        Directory.Delete(Path.Combine(_pc.Root, "data"), true);
        return Run(async (window, model) =>
        {
            Assert.True(model.NothingFound);
            Shot(window, "nothing");
            await model.PickLibrary(_pc.Top);
            Assert.Contains("isn’t in", model.Notice);
            await model.PickLibrary(Path.Combine(_pc.Library, "com.rustltd.h3vr2", FakePc.Copy));
            Assert.Equal("Start the game once", model.Title);
            Assert.Equal([_pc.Library], Settings.Load(Path.Combine(_pc.Top, "settings.json")).Libraries);
        });
    }

    const string Cursed = "any_round=1   # some round\nmagazine_snap=2  # 2 = x, 1 = y, 0 = z\nrecoil_scale=100  # percent (0-300)\nfull_auto_rpm=0  # 0 = free, else (120-1200)\nlog_hits=20\n";

    string CfgText(string name) => File.ReadAllText(_pc.PathOf(name));

    async Task<ModPage> OpenSettings(MainWindow window, MainModel model, string mod)
    {
        Click(window, Find<Button>(window, $"Settings of {mod}"));
        await Until(() => model.Page != null);
        return model.Page!;
    }

    [Fact]
    public Task Settings_of_every_kind_are_written_and_undone()
    {
        _pc.Store.Install(_pc.Mod("cursed"));
        _pc.Write("cursed.cfg", System.Text.Encoding.UTF8.GetBytes(Cursed));
        return Run(async (window, model) =>
        {
            var page = await OpenSettings(window, model, "CURSED");
            Assert.Equal("CURSED", model.Title);
            Assert.False(model.CanUndo);

            Click(window, Find<ToggleButton>(window, "Any round in any gun"));
            await Until(() => CfgText("cursed.cfg").Contains("any_round=0   # some round"));

            var recoil = Find<TextBox>(window, "Recoil of semi-automatic and automatic guns");
            Click(window, recoil);
            recoil.SelectAll();
            window.KeyTextInput("9999");
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Until(() => CfgText("cursed.cfg").Contains("recoil_scale=300  #"));
            Assert.Equal("300", recoil.Text);
            recoil.SelectAll();
            window.KeyTextInput("lots");
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Until(() => model.Notice != null && recoil.Text == "300");
            Assert.Contains("isn’t a number", model.Notice);

            Click(window, recoil);
            recoil.SelectAll();
            window.KeyTextInput("many");
            Click(window, Find<TextBox>(window, "Uses written to the log"));   // leaving the box counts too
            await Until(() => recoil.Text == "300");

            Click(window, Find<RepeatButton>(window, "More: Most rounds a minute"));
            await Until(() => CfgText("cursed.cfg").Contains("full_auto_rpm=120  #"));

            var snap = Find<ComboBox>(window, "How a wrong magazine goes in");
            Assert.Equal("All the way", ((Option)snap.SelectedItem!).Label);
            snap.SelectedIndex = 2;
            await Until(() => CfgText("cursed.cfg").Contains("magazine_snap=0  #"));

            var slider = Find<Slider>(window, "Recoil of semi-automatic and automatic guns, slider");
            slider.Value = 200; slider.Value = 151.2; slider.Value = 150.4;
            await Until(() => CfgText("cursed.cfg").Contains("recoil_scale=150  #"));

            for (var i = 0; i < 5; i++)
            {
                Assert.True(model.CanUndo);
                Click(window, Find<Button>(window, "Undo"));
                await Task.Delay(80);
            }
            Assert.False(model.CanUndo);
            Assert.Equal(Cursed, CfgText("cursed.cfg"));
            Assert.Equal("All the way", ((Option)snap.SelectedItem!).Label);

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.Null(model.Page);
            Assert.Equal("1 mod on", model.Title);
        });
    }

    [Theory]
    [InlineData("Мод для игры. Adds a second vendo to the hub.", "Adds a second vendo to the hub.")]
    [InlineData("Мод для игры.", "Мод для игры.")]
    [InlineData("Für dich. Ganz schön!", "Für dich. Ganz schön!")]
    public void A_description_in_two_languages_shows_the_readable_one(string text, string shown) => Assert.Equal(shown, ModModel.Readable(text));

    [Fact]
    public Task Settings_work_while_the_game_runs_and_follow_the_file()
    {
        _pc.Store.Install(_pc.Mod("h3mp2", "1.0.1"));
        _pc.GameRuns = true;
        return Run(async (window, model) =>
        {
            var page = await OpenSettings(window, model, "H3MP2");
            Click(window, Find<ToggleButton>(window, "Friendly fire"));
            await Until(() => File.Exists(_pc.PathOf("h3mp2.cfg")));
            Assert.Equal("pvp=0\n", CfgText("h3mp2.cfg"));
            _pc.Write("h3mp2.cfg", "pvp=1\n"u8.ToArray());
            await model.Reload();
            Assert.True(Find<ToggleButton>(window, "Friendly fire").IsChecked);

            page.Filter = "grenades";
            Assert.Equal("Grenades of others hurt you", Assert.Single(Assert.Single(page.Sections).Settings).Label);
            page.Filter = "zzz";
            Assert.True(page.NothingFits);
        });
    }

    [Fact]
    public Task A_setting_that_cannot_be_written_goes_back_and_says_why()
    {
        _pc.Store.Install(_pc.Mod("cursed"));
        _pc.Write("cursed.cfg", System.Text.Encoding.UTF8.GetBytes(Cursed));
        return Run(async (window, model) =>
        {
            await OpenSettings(window, model, "CURSED");
            using (File.Open(_pc.PathOf("cursed.cfg"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Click(window, Find<ToggleButton>(window, "Any round in any gun"));
                await Until(() => model.Notice != null);
            }
            Assert.True(Find<ToggleButton>(window, "Any round in any gun").IsChecked);
            Assert.Equal(Cursed, CfgText("cursed.cfg"));
        });
    }

    [Fact]
    public Task An_earlier_version_goes_back_from_the_page()
    {
        _pc.Store.Install(_pc.Mod("tunr", "1.0.0"));
        _pc.Store.Install(_pc.Mod("tunr", "1.1.0"));
        return Run(async (window, model) =>
        {
            Click(window, Find<Button>(window, "Details of TUNR"));
            await Until(() => model.Page != null);
            var back = model.Page!.Versions.Single(v => v.CanUse);
            Assert.Equal("1.0.0", back.Version);
            Click(window, Find<Button>(window, back.UseName));
            await Until(() => model.Question != null);
            Click(window, Find<Button>(window, "Install anyway"));
            await Until(() => model.Page!.Versions.Any(v => v is { Version: "1.1.0", CanUse: true }));
            Assert.Equal("1.0.0", _pc.Installed("tunr")!.Manifest!.Version);
        });
    }

    [Fact]
    public Task Profiles_are_saved_used_and_deleted()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        _pc.Store.Install(_pc.Mod("testr"));
        return Run(async (window, model) =>
        {
            model.Tab = 2;
            Assert.Equal("No profiles yet", model.Title);
            var name = Find<TextBox>(window, "Name of the new profile");
            Click(window, name);
            window.KeyTextInput("Raids");
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Until(() => model.Title == "Raids is in use");
            _pc.Store.SetOn("tunr", false);
            await model.Reload();
            Assert.Equal("No profile in use", model.Title);
            Click(window, Find<Button>(window, "Use Raids"));
            await Until(() => model.Title == "Raids is in use");
            Assert.Equal(ModState.On, _pc.Installed("tunr")!.State);
            Assert.True(model.ToastUndo);
            Click(window, Find<Button>(window, "Delete Raids"));
            await Until(() => model.Question != null);
            Click(window, window.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Content as string == "Delete"));
            await Until(() => !model.HasProfiles);
        });
    }

    [Fact]
    public Task Saves_are_backed_up_by_themselves_and_restored()
    {
        var save = Path.Combine(_pc.Data.Folder, "external-data", "files", "SaveData", "money");
        Directory.CreateDirectory(Path.GetDirectoryName(save)!);
        File.WriteAllText(save, "rich");
        return Run(async (window, model) =>
        {
            await Until(() => model.HasBackups);
            model.Tab = 3;
            Assert.StartsWith("Last backup today at", model.Title);

            _pc.GameRuns = true;
            model.CheckGame();
            Assert.False(Find<Button>(window, "Back up now").IsEffectivelyEnabled);
            File.WriteAllText(save, "poor");
            _pc.GameRuns = false;
            model.CheckGame();
            await Until(() => model.Backups.Count == 2);

            model.Backups[1].Restore.Execute(null);
            await Until(() => model.Question != null);
            Click(window, window.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Content as string == "Restore"));
            await Until(() => model.Toast != null);
            Assert.Equal("rich", File.ReadAllText(save));
        });
    }

    [Fact]
    public Task Every_tab_opens_by_mouse_and_history_can_be_undone_there()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        return Run(async (window, model) =>
        {
            foreach (var (tab, title) in new[] { ("Help", "Logs and folders"), ("Saves", "No backups yet"), ("History", "Last change: Install TUNR 1.0.0") })
            {
                window.UpdateLayout();
                Click(window, window.GetVisualDescendants().OfType<ListBoxItem>().First(i => i.Content as string == tab));
                Assert.Equal(title, model.Title);
            }
            Click(window, Find<Button>(window, "Undo"));
            await Until(() => model.Title == "Everything is undone");
            Assert.Null(_pc.Installed("tunr"));
            await model.CollectLogs(Path.Combine(_pc.Top, "logs.zip"));
            Assert.True(File.Exists(Path.Combine(_pc.Top, "logs.zip")));
        });
    }

    [Fact]
    public Task The_old_copies_can_be_cleared()
    {
        _pc.Store.Install(_pc.Mod("tunr", "1.0.0"));
        _pc.Store.Install(_pc.Mod("tunr", "1.1.0"));
        return Run(async (window, model) =>
        {
            Tab(window, "History");
            Assert.True(model.HasKept);
            Shot(window, "history-size");
            Click(window, Find<Button>(window, "Clear the old copies"));
            await Until(() => model.Question != null);
            Shot(window, "history-clear");
            model.Question!.Accept.Execute(null);
            await Until(() => model.Toast != null);
            Assert.StartsWith("Freed ", model.Toast);
            Assert.False(model.HasKept);
            Assert.False(model.CanUndo);
            Assert.Equal("1.1.0", _pc.Installed("tunr")!.Manifest!.Version);
        });
    }

    void SessionLine(string state, params string[] others)
    {
        var logs = Directory.CreateDirectory(Path.Combine(_pc.Root, "logs")).FullName;
        File.AppendAllText(Path.Combine(logs, "runtime-com.rustltd.h3vr2.log"), $"""
                 12682.769 22816 I [H3MP2] статус: {state}, я=0, игроков {others.Length + 1}, пинг 0 мс, сцена «x»; моя голова (0.00, 1.70, 0.00)

            """ + string.Concat(others.Select((o, i) => $"     12682.772 22816 I [H3MP2]     игрок {i + 1} «{o}»: голова (0.28, 4.78, 15.34)\n")));
    }

    static void Tab(Window window, string name) =>
        Click(window, window.GetVisualDescendants().OfType<ListBoxItem>().First(i => i.IsEffectivelyVisible && i.Content as string == name));

    [Fact]
    public Task Hosting_is_switched_on_started_and_followed()
    {
        _pc.Store.Install(_pc.Mod("h3mp2", "1.0.1"));
        _pc.Write("h3mp2.cfg", "mode=join\nip=100.64.0.1\nport=7777\nname=Test\n"u8.ToArray());
        return Run(async (window, model) =>
        {
            Tab(window, "Multiplayer");
            await Until(() => model.Page != null);
            Assert.Equal("Your game will join a server", model.Title);
            Shot(window, "mp-join");
            Tab(window, "Host");
            await Until(() => model.Title == "Your game will be the server" && _pc.Read("h3mp2.cfg").Contains("mode=host"));
            Assert.Equal("mode=host\nip=100.64.0.1\nport=7777\nname=Test\n", _pc.Read("h3mp2.cfg"));
            await Until(() => model.Page!.Multiplayer!.AsksFirewall);
            Shot(window, "mp-host");
            Click(window, Find<Button>(window, "Let friends in"));
            await Until(() => !model.Page!.Multiplayer!.AsksFirewall);
            Click(window, Find<Button>(window, "Start game"));
            await Until(() => _started.Count > 0);
            Assert.Equal(["20261210B"], _started);

            _pc.GameRuns = true;
            model.CheckGame();
            await Until(() => model.Title == "The server isn’t up yet");
            _open.Add(7777);
            SessionLine("подключён");
            model.CheckGame();
            await Until(() => model.Title == "Your server is up, nobody joined yet");
            Assert.False(model.CanStart);
            SessionLine("подключён", "Ann", "Bo");
            model.CheckGame();
            await Until(() => model.Title == "Playing with Ann, Bo");
            Shot(window, "mp-playing");

            // Another port, while the game runs, and back.
            var port = Find<TextBox>(window, "Port");
            port.Focus();
            port.Text = "17999";
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Until(() => _pc.Read("h3mp2.cfg").Contains("port=17999"));
            await Until(() => model.Page!.Multiplayer!.Addresses[0].Text == "100.64.0.9:17999");
            Click(window, Find<Button>(window, "Undo"));
            await Until(() => _pc.Read("h3mp2.cfg").Contains("port=7777"));
            Tab(window, "Play alone");
            await Until(() => model.Title == "Playing alone" && _pc.Read("h3mp2.cfg").Contains("mode=off"));
        });
    }

    [Fact]
    public Task A_friends_address_is_taken_and_a_wrong_one_refused()
    {
        _pc.Store.Install(_pc.Mod("h3mp2", "1.0.1"));
        return Run(async (window, model) =>
        {
            Tab(window, "Multiplayer");
            await Until(() => model.Page != null);
            var box = Find<TextBox>(window, "Server address");
            async Task Enter(string text)
            {
                box.Focus();
                box.Text = text;
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                await Task.Delay(100);
            }
            await Enter("H3-7KQ2-M9TX");
            Assert.Contains("only it can read", model.Notice);
            Assert.False(_pc.Has("h3mp2.cfg"));
            await Enter("my friend");
            Assert.Contains("isn’t an address", model.Notice);
            await Enter(" 100.64.0.7:7800 ");
            await Until(() => _pc.Has("h3mp2.cfg") && _pc.Read("h3mp2.cfg").Contains("port=7800"));
            Assert.Null(model.Notice);
            Assert.Contains("ip=100.64.0.7\n", _pc.Read("h3mp2.cfg"));
            Assert.Equal("100.64.0.7:7800", box.Text);
        });
    }

    [Fact]
    public Task The_multiplayer_tab_comes_and_goes_with_the_mod()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        return Run(async (window, model) =>
        {
            Assert.False(model.HasMultiplayer);
            _pc.Store.Install(_pc.Mod("h3mp2", "1.0.1"));
            await model.Reload();
            Click(window, Find<Button>(window, "Settings of H3MP2"));
            await Until(() => model.Page?.Multiplayer != null);
            Assert.True(model.HasTabs);
            Assert.False(model.HasBack);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.NotNull(model.Page);
            Tab(window, "Saves");
            Assert.Null(model.Page);
            Tab(window, "Multiplayer");
            await Until(() => model.Page != null);
            _pc.Store.Remove("h3mp2");
            await model.Reload();
            Assert.Null(model.Page);
            Assert.Equal((0, "1 mod on"), (model.Tab, model.Title));
        });
    }

    /// <summary>For looking at the window with real mods: HOLSTER_TRIAL is a copy of Venture's folder, HOLSTER_TRIAL_RETUBED one of RETUBED's.</summary>
    [Fact]
    public Task Pictures_of_a_copy_of_real_mods()
    {
        if (Environment.GetEnvironmentVariable("HOLSTER_TRIAL") is not { Length: > 0 } copy) return Task.CompletedTask;
        return Session.Dispatch(async () =>
        {
            var model = new MainModel(new Setup(copy, d => Path.Combine(_pc.Top, "h"), Path.Combine(_pc.Top, "s.json"), () => false, _machine)
            {
                RetubedSaves = Path.Combine(_pc.Top, "retubed-saves"),
                Updater = new Updater(new HttpClient(_gitHub), "0.4.0", true, _pc.Top, _setups.Add),
                OpenRetubed = () => Environment.GetEnvironmentVariable("HOLSTER_TRIAL_RETUBED") is { Length: > 0 } r ? [r] : [],
            });
            var window = new MainWindow(model);
            window.Show();
            await Until(() => model.Title != "");
            Shot(window, "real");
            foreach (var mod in new[] { "Cursed", "H3MP2" })
            {
                model.Mods.First(m => m.Title == mod).Open.Execute(null);
                await Until(() => model.Page?.Title == mod);
                Shot(window, "settings-" + mod.ToLowerInvariant());
                var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
                scroller.ScrollToEnd();
                await Task.Delay(30);
                Shot(window, "settings-" + mod.ToLowerInvariant() + "-end");
                var choice = window.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
                choice.BringIntoView();
                choice.IsDropDownOpen = true;
                await Task.Delay(50);
                Shot(window, "choice-" + mod.ToLowerInvariant());
                choice.IsDropDownOpen = false;
                model.Back.Execute(null);
            }
            model.ProfileName = "Raids with friends";
            model.Tab = 2;
            model.SaveProfile.Execute(null);
            await Until(() => model.HasProfiles && model.CanChange);
            model.ProfileName = "";
            foreach (var (i, name) in new[] { "mods", "multiplayer", "profiles", "saves", "history", "help" }.Index())
            {
                model.Tab = i;
                await Task.Delay(30);
                Shot(window, "tab-" + name);
            }
            (window.Width, window.Height) = (900, 460);
            model.Tab = 0;
            await Task.Delay(50);
            Shot(window, "small");
            model.Mods.First(m => m.Title == "Cursed").Open.Execute(null);
            await Until(() => model.Page != null);
            Shot(window, "small-settings");
            window.Close();
            return true;
        }, CancellationToken.None);
    }
}
