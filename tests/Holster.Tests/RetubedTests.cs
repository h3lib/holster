namespace Holster.Tests;

public sealed class RetubedTests : IDisposable
{
    readonly FakePc _pc = new();
    readonly FakeRetubed _r;

    public RetubedTests() => _r = new FakeRetubed(_pc);
    public void Dispose() => _pc.Dispose();

    InstalledMod Mod(string id) => _r.Store.List().Mods.Single(m => m.Id == id);

    [Fact]
    public void Is_found_from_any_folder_of_it()
    {
        foreach (var f in new[] { "", "..", "recompdata", "recompdata/game" })
            Assert.Equal(_r.Folder, Retubed.FolderOf(Path.GetFullPath(Path.Combine(_r.Folder, f))));
        Assert.Null(Retubed.FolderOf(_pc.Library));
        Assert.Equal(("RETUBED 0.3.4", LoaderState.Other), (_r.Game.Title, _r.Game.Loader));
    }

    [Fact]
    public void Mods_that_are_off_in_RETUBED_are_seen()
    {
        _r.Write("recompdata/mods/mods.json", """{ "on": false }""");
        Assert.Equal(LoaderState.Off, _r.Game.Loader);
        Assert.Single(_r.Game.Data);
        Directory.Delete(_r.PathOf(""), true);
        Assert.Empty(_r.Game.Data);
    }

    [Fact]
    public void Installs_switches_removes_and_undoes_a_mod()
    {
        _r.Install(_r.Library());
        var before = _r.Snapshot();
        _r.Install(_r.Shared("tunr"));
        Assert.True(_r.Has("plugins/tunr.qmod"));
        Assert.Equal(ModState.On, Mod("tunr").State);

        var on = _r.Snapshot();
        _r.Store.SetOn("tunr", false);
        Assert.Equal(ModState.Off, Mod("tunr").State);
        Assert.False(_r.Has("plugins/tunr.qmod"));
        _r.Install(_r.Shared("tunr", "1.1.0"));
        Assert.Equal((ModState.Off, "1.1.0"), (Mod("tunr").State, Mod("tunr").Manifest!.Version));
        Assert.Equal(["1.1.0", "1.0.0"], _r.Store.Versions("tunr").Select(v => v.Version));
        _r.Store.Undo();
        _r.Store.Undo();
        Assert.Equal(on, _r.Snapshot());

        _r.Store.Remove("tunr");
        Assert.Equal(before, _r.Snapshot());
    }

    [Fact]
    public void Updates_a_mod_where_it_was_put_by_hand()
    {
        _r.Install(_r.Library());
        File.Copy(_r.Shared("tunr"), _r.PathOf("plugins/H3Lib-H3Lib/my tunr.qmod"));
        _r.Install(_r.Shared("tunr", "2.0.0"));
        Assert.True(_r.Has("plugins/H3Lib-H3Lib/my tunr.qmod"));
        Assert.False(_r.Has("plugins/tunr.qmod"));
        Assert.Equal("2.0.0", Mod("tunr").Manifest!.Version);
    }

    [Fact]
    public void H3Lib_updates_and_switches_without_touching_the_mods_in_its_folder()
    {
        _r.Install(_r.Library("0.15.0"));
        File.Copy(_r.Shared("tunr"), _r.PathOf("plugins/H3Lib-H3Lib/tunr.qmod"));
        _r.Install(_r.Library("0.16.0"));
        Assert.Equal("plugin 0.16.0", File.ReadAllText(_r.PathOf("plugins/H3Lib-H3Lib/H3Lib.PC.dll")));
        var on = _r.Snapshot();

        _r.Store.SetOn("h3lib", false);
        // Where RETUBED's own Mods page looks for one that is off.
        Assert.True(_r.Has("disabled/H3Lib-H3Lib/plugins/H3Lib-H3Lib/H3Lib.PC.dll"));
        Assert.True(_r.Has("plugins/H3Lib-H3Lib/tunr.qmod"));
        Assert.Equal(ModState.Off, Mod("h3lib").State);
        _r.Store.SetOn("h3lib", true);
        Assert.Equal(on, _r.Snapshot());
        Assert.False(Directory.Exists(_r.PathOf("disabled/H3Lib-H3Lib")));
    }

    [Fact]
    public void Leaves_other_plugins_alone_and_out_of_the_list()
    {
        _r.Install(_r.Library());
        _r.Install(_r.Shared("tunr"));
        Assert.Equal(["h3lib", "tunr"], _r.Store.List().Mods.Select(m => m.Id));
        _r.Store.Remove("h3lib");
        _r.Store.Remove("tunr");
        Assert.Equal("another mod", File.ReadAllText(_r.PathOf("plugins/Someone-Else/Else.dll")));
        Assert.Equal(2, _r.Snapshot().Split('\n').Length);
    }

    [Fact]
    public void Says_which_mods_only_work_in_the_Quest_version()
    {
        var no = Assert.Single(_r.Store.Check(_pc.Mod("old")));
        Assert.True(no.Blocks);
        Assert.Contains("only works in the Quest version", no.Text);
        Assert.Throws<ModException>(() => _r.Store.Install(_pc.Mod("old")));
        Assert.Contains("needs the .zip", Assert.Single(_r.Store.Check(_pc.Mod("h3lib"))).Text);
        Assert.Contains("isn't installed", Assert.Single(_r.Store.Check(ModPackage.Read(_r.Shared("tunr")))).Text);
        // And the other way round.
        Assert.True(Assert.Single(_pc.Store.Check(ModPackage.Read(_r.Library()))).Blocks);
    }

    [Fact]
    public void Refuses_other_zips_and_names_that_lead_outside()
    {
        var other = _pc.Qmod(new { }, ("Else.dll", [1]));
        File.Move(other, other + ".zip");
        Assert.Contains("isn’t H3Lib", Assert.Throws<ModException>(() => ModPackage.Read(other + ".zip")).Message);
        Assert.Contains("isn’t allowed", Assert.Throws<ModException>(() => ModPackage.Read(_r.Library(extra: "../../evil.dll"))).Message);
    }

    [Fact]
    public void Twice_the_same_mod_is_a_problem_that_repair_solves()
    {
        _r.Install(_r.Library());
        _r.Install(_r.Shared("tunr", "1.0.0"));
        File.Copy(_r.Shared("tunr", "2.0.0"), _r.PathOf("plugins/newer.qmod"));
        File.SetLastWriteTimeUtc(_r.PathOf("plugins/tunr.qmod"), DateTime.UtcNow.AddDays(-1));
        Assert.Equal(ModState.Broken, Mod("tunr").State);
        _r.Store.SetOn("tunr", true);
        Assert.Equal((ModState.On, "2.0.0"), (Mod("tunr").State, Mod("tunr").Manifest!.Version));
        Assert.False(_r.Has("plugins/tunr.qmod"));
    }

    [Fact]
    public void Profiles_keep_what_is_on_and_the_settings()
    {
        _r.Install(_r.Library());
        _r.Install(_r.Shared("tunr"));
        _r.Write("recompdata/mods/BepInEx/config/H3Lib/tunr.cfg", "volume=3");
        Assert.Equal("tunr", Assert.Single(_r.Store.SettingsFiles()).ModId);
        _r.Store.SaveProfile("loud");
        _r.Store.SetOn("tunr", false);
        _r.Write("recompdata/mods/BepInEx/config/H3Lib/tunr.cfg", "volume=1");
        _r.Store.UseProfile("loud");
        Assert.Equal(ModState.On, Mod("tunr").State);
        Assert.Equal("volume=3", File.ReadAllText(_r.PathOf("config/H3Lib/tunr.cfg")));
        Assert.Equal((true, true), _r.Store.Matches(_r.Store.Profiles()[0]));
    }

    [Fact]
    public void Nothing_changes_while_the_game_runs()
    {
        var before = _r.Snapshot();
        _pc.GameRuns = true;
        Assert.Throws<ModException>(() => _r.Install(_r.Library()));
        Assert.Equal(before, _r.Snapshot());
    }

    [Fact]
    public void Backs_up_and_restores_the_save()
    {
        var file = Path.Combine(_r.Saves, "SaveData", "Profile0", "Economy.json.gz");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "rich");
        File.WriteAllText(Path.Combine(_r.Saves, "Player.log"), "not a save");
        var saves = new SaveBackups(_r.Game.Data[0], _r.HistoryFolder, () => false);
        var made = saves.Make(automatic: false)!;
        File.WriteAllText(file, "poor");
        saves.Restore(made);
        Assert.Equal("rich", File.ReadAllText(file));
        Assert.Equal("not a save", File.ReadAllText(Path.Combine(_r.Saves, "Player.log")));
    }

    [Fact]
    public void Collects_its_logs()
    {
        _r.Write("recompdata/mods/BepInEx/LogOutput.log", "from me@example.com");
        _r.Write("recompdata/game/logs/player_1.log", "hello");
        var to = Path.Combine(_pc.Top, "logs.zip");
        Assert.Equal(["mods.txt", "LogOutput.log", "player_1.log"], LogFile.Write(to, _pc.Root, _r.Game.Data[0], _r.Game, _r.Store.List()));
    }
}
