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

    ModStore Small(long limit) => new(_pc.Data, _pc.HistoryFolder, () => _pc.GameRuns) { Limit = limit };

    string Entry(int n) => Path.Combine(_pc.HistoryFolder, n.ToString("D6"));

    static readonly string Much = new('x', 100_000);

    [Fact]
    public void The_same_old_file_is_kept_once()
    {
        _pc.Store.Install(_pc.Mod("big", "1.0.0", Much));
        var before = _pc.Snapshot();
        _pc.Store.Install(_pc.Mod("big", "1.1.0", Much));
        Assert.Single(new DirectoryInfo(Entry(2)).GetFiles("*.old"), f => f.Length > Much.Length);
        _pc.Store.Undo();
        Assert.Equal(before, _pc.Snapshot());
    }

    [Fact]
    public void Doubles_from_before_are_thrown_away_and_undo_still_works()
    {
        _pc.Store.Install(_pc.Mod("big", "1.0.0", Much));
        var before = _pc.Snapshot();
        _pc.Store.Install(_pc.Mod("big", "1.1.0", Much));
        // As 0.3.0 left it: each file has its own copy.
        var files = _pc.Store.Changes()[0].Files.ToList();
        var first = files.FindIndex(f => f.Path.EndsWith(".so"));
        var second = files.FindLastIndex(f => f.Path.EndsWith(".so"));
        Assert.True(first < second);
        File.Copy(Path.Combine(Entry(2), first + ".old"), Path.Combine(Entry(2), second + ".old"));

        _pc.Store.Recover();
        Assert.False(File.Exists(Path.Combine(Entry(2), second + ".old")));
        _pc.Store.Undo();
        Assert.Equal(before, _pc.Snapshot());
    }

    [Fact]
    public void Undo_works_with_the_doubles_still_there()
    {
        _pc.Store.Install(_pc.Mod("big", "1.0.0", Much));
        var before = _pc.Snapshot();
        _pc.Store.Install(_pc.Mod("big", "1.1.0", Much));
        var files = _pc.Store.Changes()[0].Files.ToList();
        File.Copy(Path.Combine(Entry(2), files.FindIndex(f => f.Path.EndsWith(".so")) + ".old"), Path.Combine(Entry(2), files.FindLastIndex(f => f.Path.EndsWith(".so")) + ".old"));
        _pc.Store.Undo();
        Assert.Equal(before, _pc.Snapshot());
    }

    [Fact]
    public void Old_copies_stay_below_the_limit()
    {
        var store = Small(350_000);
        var before = "";
        for (var i = 0; i < 10; i++)
        {
            before = _pc.Snapshot();
            store.Install(_pc.Mod("big", $"1.{i}.0", Much));
            Assert.InRange(store.KeptSize(), 1, 350_000);
        }
        Assert.InRange(store.Changes().Count, 1, 4);
        store.Undo();
        Assert.Equal(before, _pc.Snapshot());
    }

    [Fact]
    public void The_newest_change_can_be_undone_even_if_it_is_too_big()
    {
        var store = Small(1000);
        store.Install(_pc.Mod("big", "1.0.0", Much));
        var before = _pc.Snapshot();
        store.Install(_pc.Mod("big", "1.1.0", Much));
        Assert.Single(store.Changes());
        store.Undo();
        Assert.Equal(before, _pc.Snapshot());
    }

    [Fact]
    public void A_big_mod_does_not_push_out_the_versions_of_a_small_one()
    {
        var store = Small(250_000);
        store.Install(_pc.Mod("small", "1.0.0"));
        store.Install(_pc.Mod("small", "1.1.0"));
        // Compresses badly, so that its versions are big too.
        for (var i = 0; i < 5; i++)
        {
            var noise = new byte[75_000];
            new Random(i).NextBytes(noise);
            store.Install(_pc.Mod("big", $"1.{i}.0", Convert.ToBase64String(noise)));
        }
        Assert.InRange(store.KeptSize(), 1, 250_000);
        Assert.Equal(["1.1.0", "1.0.0"], store.Versions("small").Select(v => v.Version));
    }

    [Fact]
    public void Clearing_leaves_the_mods_and_everything_else()
    {
        _pc.Store.Install(_pc.Mod("tunr", "1.0.0"));
        _pc.Store.Install(_pc.Mod("tunr", "1.1.0"));
        _pc.Store.SaveProfile("Raid");
        var before = _pc.Snapshot();
        _pc.GameRuns = true;
        Assert.Throws<ModException>(_pc.Store.ClearKept);
        _pc.GameRuns = false;
        _pc.Store.ClearKept();
        Assert.Equal(0, _pc.Store.KeptSize());
        Assert.Equal(before, _pc.Snapshot());
        Assert.Empty(_pc.Store.Changes());
        Assert.Single(_pc.Store.Profiles());
        Assert.Throws<ModException>(() => _pc.Store.Undo());
        _pc.Store.Install(_pc.Mod("tunr", "1.2.0"));
        _pc.Store.Undo();
        Assert.Equal(before, _pc.Snapshot());
    }

    [Fact]
    public void Two_folders_of_the_same_name_have_their_own_history() => Assert.NotEqual(
        ModStore.DefaultHistory(new DataFolder(@"C:\one\com.rustltd.h3vr2", "a")), ModStore.DefaultHistory(new DataFolder(@"D:\two\com.rustltd.h3vr2", "a")));
}
