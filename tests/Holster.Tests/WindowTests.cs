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

    public void Dispose() => _pc.Dispose();

    Task Run(Func<MainWindow, MainModel, Task> test) => Session.Dispatch(async () =>
    {
        var model = new MainModel(new Setup(_pc.Root, d => d.Folder == _pc.Data.Folder ? _pc.HistoryFolder : d.Folder + "-history",
            Path.Combine(_pc.Top, "settings.json"), () => _pc.GameRuns));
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
            Assert.Equal(["20261221A: No mod loader", "20261210B: 1 mod on"], model.Places.Select(p => $"{p.Name}: {p.Note}"));
            Assert.Equal("20261210B", model.Selected!.Name);
            Assert.Equal("1 of 2 mods on", model.Title);
            model.Selected = model.Places[0];
            Assert.Equal("No mod loader", model.Title);
            Assert.Empty(model.Mods);
            await Task.Delay(20);
            Shot(window, "no-loader");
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
            Assert.True(model.CanChange);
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
            Assert.Equal([_pc.Library], Settings.Load(Path.Combine(_pc.Top, "settings.json")));
        });
    }

    /// <summary>For looking at the window with real mods: HOLSTER_TRIAL is a copy of Venture's folder.</summary>
    [Fact]
    public Task Pictures_of_a_copy_of_real_mods()
    {
        if (Environment.GetEnvironmentVariable("HOLSTER_TRIAL") is not { Length: > 0 } copy) return Task.CompletedTask;
        return Session.Dispatch(async () =>
        {
            var model = new MainModel(new Setup(copy, d => Path.Combine(_pc.Top, "h"), Path.Combine(_pc.Top, "s.json"), () => false));
            var window = new MainWindow(model);
            window.Show();
            await Until(() => model.Title != "");
            Shot(window, "real");
            (window.Width, window.Height) = (760, 460);
            await Task.Delay(50);
            Shot(window, "small");
            window.Close();
            return true;
        }, CancellationToken.None);
    }
}
