using System.Text;

namespace Holster.Tests;

public sealed class HistoryTests : IDisposable
{
    readonly FakePc _pc = new();
    public void Dispose() => _pc.Dispose();

    /// <summary>Makes the last change look cut off, as after a power cut.</summary>
    void CutOff()
    {
        var list = Path.Combine(Directory.GetDirectories(_pc.HistoryFolder, "0*").Order().Last(), "change.json");
        var text = File.ReadAllText(list);
        Assert.Contains("\"Done\"", text);
        File.WriteAllText(list, text.Replace("\"Done\"", "\"Unfinished\""));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Any_changes_can_be_undone_step_by_step(int seed)
    {
        var random = new Random(seed);
        string[] ids = ["a", "b", "c"];
        var steps = new Stack<string>();
        for (var i = 0; i < 19; i++)
        {
            var id = ids[random.Next(3)];
            var before = _pc.Snapshot();
            var change = _pc.Installed(id) is { } mod && random.Next(3) is var what and > 0
                ? what == 1 ? _pc.Store.SetOn(id, mod.State != ModState.On) : _pc.Store.Remove(id)
                : _pc.Store.Install(_pc.Mod(id, $"1.{i}.0"));
            Assert.NotNull(change);
            steps.Push(before);
        }
        while (steps.TryPop(out var before))
        {
            _pc.Store.Undo();
            Assert.Equal(before, _pc.Snapshot());
        }
        Assert.Throws<ModException>(() => _pc.Store.Undo());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void A_change_that_was_cut_off_is_taken_back(int notWrittenYet)
    {
        _pc.Store.Install(_pc.Mod("tunr", "1.0.0"));
        var before = _pc.Snapshot();
        var old = Directory.GetFiles(_pc.Data.ModData, "*", SearchOption.AllDirectories).Order().ToDictionary(f => f, File.ReadAllBytes);
        _pc.Store.Install(_pc.Mod("tunr", "2.0.0"));
        CutOff();
        foreach (var (file, content) in old.Take(notWrittenYet)) File.WriteAllBytes(file, content);
        _pc.Write("Modloader/early_mods/libtunr.so.holster-new", [1]);

        Assert.Equal("Install TUNR 2.0.0", _pc.Store.Recover());
        Assert.Equal(before, _pc.Snapshot());
        Assert.Null(_pc.Store.Recover());
        _pc.Store.Undo();
        Assert.Equal("", _pc.Snapshot());
    }

    [Fact]
    public void The_next_change_recovers_by_itself()
    {
        _pc.Store.Install(_pc.Mod("a"));
        CutOff();
        _pc.Store.Install(_pc.Mod("b"));
        Assert.Equal("b", Assert.Single(_pc.Store.List().Mods).Id);
    }

    [Fact]
    public void A_file_in_use_means_nothing_changes()
    {
        _pc.Store.Install(_pc.Mod("tunr", "1.0.0"));
        var before = _pc.Snapshot();
        using (File.Open(_pc.PathOf("Modloader/early_mods/libtunr.so"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("Nothing was changed", Assert.Throws<ModException>(() => _pc.Store.Install(_pc.Mod("tunr", "2.0.0"))).Message);
        Assert.Equal(before, _pc.Snapshot());
        Assert.Single(_pc.Store.Changes());
    }

    [Fact]
    public void Undo_never_overwrites_what_something_else_did()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        _pc.Write("Modloader/early_mods/libtunr.so", FakePc.So("by hand"));
        var before = _pc.Snapshot();
        Assert.Contains("changed by something else", Assert.Throws<ModException>(() => _pc.Store.Undo()).Message);
        Assert.Equal(before, _pc.Snapshot());
    }

    [Fact]
    public void Write_protected_files_can_be_replaced()
    {
        _pc.Store.Install(_pc.Mod("tunr", "1.0.0"));
        File.SetAttributes(_pc.PathOf("Modloader/early_mods/libtunr.so"), FileAttributes.ReadOnly);
        _pc.Store.Install(_pc.Mod("tunr", "2.0.0"));
        Assert.Equal("2.0.0", _pc.Installed("tunr")!.Manifest!.Version);
    }

    [Fact]
    public void Nothing_changes_while_the_game_runs()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        var before = _pc.Snapshot();
        _pc.GameRuns = true;
        Assert.Throws<ModException>(() => _pc.Store.Install(_pc.Mod("b")));
        Assert.Throws<ModException>(() => _pc.Store.SetOn("tunr", false));
        Assert.Throws<ModException>(() => _pc.Store.Remove("tunr"));
        Assert.Throws<ModException>(() => _pc.Store.Undo());
        Assert.Equal(before, _pc.Snapshot());
        Assert.Single(_pc.Store.List().Mods);
    }

    [Fact]
    public void Looking_changes_nothing()
    {
        _pc.Store.List();
        _pc.Store.Changes();
        _pc.Store.Recover();
        Assert.False(Directory.Exists(_pc.HistoryFolder));
        Assert.False(Directory.Exists(_pc.Data.ModData));
    }

    [Fact]
    public void Only_the_last_changes_are_kept()
    {
        for (var i = 0; i < 30; i++) _pc.Store.Install(_pc.Mod("tunr", $"1.{i}.0"));
        var changes = _pc.Store.Changes();
        Assert.Equal(20, changes.Count);
        Assert.Equal("Install TUNR 1.29.0", changes[0].What);
    }

    [Fact]
    public void Two_folders_of_the_same_name_have_their_own_history() => Assert.NotEqual(
        ModStore.DefaultHistory(new DataFolder(@"C:\one\com.rustltd.h3vr2", "a")), ModStore.DefaultHistory(new DataFolder(@"D:\two\com.rustltd.h3vr2", "a")));
}
