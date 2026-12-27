using System.IO.Compression;
using System.Text;

namespace Holster.Tests;

/// <summary>Earlier versions, profiles, save backups and logs.</summary>
public sealed class KeepTests : IDisposable
{
    readonly FakePc _pc = new();
    public void Dispose() => _pc.Dispose();

    SaveBackups Saves => new(_pc.Data, _pc.HistoryFolder, () => _pc.GameRuns);

    void Save(string path, string text)
    {
        var full = Path.Combine(_pc.Data.Folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    string? Saved(string path) => File.Exists(Path.Combine(_pc.Data.Folder, path)) ? File.ReadAllText(Path.Combine(_pc.Data.Folder, path)) : null;

    [Fact]
    public void An_earlier_version_can_be_put_back()
    {
        _pc.Store.Install(_pc.Mod("tunr", "1.0.0"));
        var first = _pc.Bytes("Modloader/early_mods/libtunr.so");
        _pc.Store.Install(_pc.Mod("tunr", "1.1.0"));
        _pc.Store.Install(_pc.Mod("tunr", "1.1.0", "another build"));
        var kept = _pc.Store.Versions("tunr");
        Assert.Equal(["1.1.0", "1.1.0", "1.0.0"], kept.Select(v => v.Version));
        Assert.Equal([true, false, false], kept.Select(v => v.IsInstalled));
        _pc.Store.Install(ModPackage.Read(kept[2].File));
        Assert.Equal(first, _pc.Bytes("Modloader/early_mods/libtunr.so"));
        Assert.Equal("1.0.0", _pc.Store.Versions("tunr").Single(v => v.IsInstalled).Version);
        Assert.Equal(3, _pc.Store.Versions("tunr").Count);
    }

    [Fact]
    public void Only_the_last_builds_are_kept()
    {
        for (var i = 0; i < 9; i++) _pc.Store.Install(_pc.Mod("tunr", $"1.{i}.0"));
        Assert.Equal(["1.8.0", "1.7.0", "1.6.0", "1.5.0", "1.4.0", "1.3.0"], _pc.Store.Versions("tunr").Select(v => v.Version));
    }

    [Fact]
    public void A_profile_brings_back_mods_and_settings_and_can_be_undone()
    {
        foreach (var id in new[] { "one", "two", "three" }) _pc.Store.Install(_pc.Mod(id));
        _pc.Store.SetOn("three", false);
        _pc.Write("one.cfg", "a=1"u8.ToArray());
        _pc.Store.SaveProfile("Raid");
        Assert.Equal((true, true), _pc.Store.Matches(_pc.Store.Profiles()[0]));

        _pc.Store.SetOn("one", false);
        _pc.Store.SetOn("three", true);
        _pc.Store.Install(_pc.Mod("four"));
        _pc.Write("one.cfg", "a=0"u8.ToArray());
        var before = _pc.Snapshot();
        Assert.Equal((false, false), _pc.Store.Matches(_pc.Store.Profiles()[0]));

        Assert.NotNull(_pc.Store.UseProfile("raid"));
        Assert.Equal("four Off, one On, three Off, two On", string.Join(", ", _pc.Store.List().Mods.OrderBy(m => m.Id).Select(m => $"{m.Id} {m.State}")));
        Assert.Equal("a=1"u8.ToArray(), _pc.Bytes("one.cfg"));
        Assert.Null(_pc.Store.UseProfile("raid"));
        _pc.Store.Undo();
        Assert.Equal(before, _pc.Snapshot());
    }

    [Fact]
    public void A_setting_changed_later_does_not_block_undo_and_stays()
    {
        _pc.Store.Install(_pc.Mod("one"));
        _pc.Write("one.cfg", "a=1"u8.ToArray());
        _pc.Store.SaveProfile("Raid");
        _pc.Store.SetOn("one", false);
        _pc.Write("one.cfg", "a=0"u8.ToArray());
        _pc.Store.UseProfile("Raid");
        _pc.Write("one.cfg", "a=5"u8.ToArray());
        _pc.Store.Undo();
        Assert.Equal(ModState.Off, _pc.Installed("one")!.State);
        Assert.Equal("a=5"u8.ToArray(), _pc.Bytes("one.cfg"));
    }

    [Fact]
    public void A_profile_names_what_is_missing_and_refuses_bad_names()
    {
        _pc.Store.Install(_pc.Mod("one"));
        _pc.Store.SaveProfile("Raid");
        _pc.Store.Remove("one");
        Assert.Equal(["one"], _pc.Store.MissingFrom(_pc.Store.Profiles()[0]));
        Assert.Throws<ModException>(() => _pc.Store.SaveProfile("..\\x"));
        Assert.Throws<ModException>(() => _pc.Store.SaveProfile(" "));
        _pc.Store.DeleteProfile("Raid");
        Assert.Empty(_pc.Store.Profiles());
    }

    [Fact]
    public void A_save_comes_back_exactly_and_what_was_there_is_kept_too()
    {
        const string money = "external-data/files/SaveData/Profile0/footlong.base/Economy.json.gz";
        Save(money, "rich");
        Save("shared_prefs/prefs.xml", "x");
        Save("external-data/files/other.bin", "not a save");
        var rich = Saves.Make(automatic: false)!;
        Assert.Null(Saves.Make(automatic: true));   // nothing new

        Save(money, "poor");
        Save("external-data/files/Vault/Objects/gun.json.gz", "new gun");
        Saves.Restore(rich);
        Assert.Equal("rich", Saved(money));
        Assert.Null(Saved("external-data/files/Vault/Objects/gun.json.gz"));
        Assert.Equal("not a save", Saved("external-data/files/other.bin"));

        var all = Saves.All();
        Assert.Equal([true, false], all.Select(b => b.Automatic));
        Saves.Restore(all[0]);
        Assert.Equal(("poor", "new gun"), (Saved(money), Saved("external-data/files/Vault/Objects/gun.json.gz")));
    }

    [Fact]
    public void A_restore_that_fails_changes_nothing()
    {
        const string a = "external-data/files/SaveData/a", b = "external-data/files/SaveData/b";
        Save(a, "1"); Save(b, "1");
        var first = Saves.Make(false)!;
        Save(a, "2"); Save(b, "2");
        using (File.Open(Path.Combine(_pc.Data.Folder, b), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("Nothing was changed", Assert.Throws<ModException>(() => Saves.Restore(first)).Message);
        Assert.Equal(("2", "2"), (Saved(a), Saved(b)));
    }

    [Fact]
    public void Saves_are_left_alone_while_the_game_runs()
    {
        Save("shared_prefs/p", "1");
        var one = Saves.Make(false)!;
        Save("shared_prefs/p", "2");
        _pc.GameRuns = true;
        Assert.Throws<ModException>(() => Saves.Make(false));
        Assert.Throws<ModException>(() => Saves.Restore(one));
        Assert.Equal("2", Saved("shared_prefs/p"));
    }

    [Fact]
    public void A_backup_can_only_write_saves()
    {
        Save("shared_prefs/p", "1");
        var one = Saves.Make(false)!;
        using (var zip = ZipFile.Open(one.File, ZipArchiveMode.Update))
            foreach (var bad in new[] { "shared_prefs/../../evil", "external/evil", "shared_prefs/x:y", "shared_prefs\\..\\evil" }) zip.CreateEntry(bad);
        Save("shared_prefs/p", "2");
        Saves.Restore(one);
        Assert.Equal("1", Saved("shared_prefs/p"));
        Assert.Empty(Directory.GetFiles(_pc.Top, "evil", SearchOption.AllDirectories));
    }

    [Fact]
    public void Ten_automatic_backups_stay_and_all_of_the_others()
    {
        for (var i = 0; i < 13; i++)
        {
            Save("shared_prefs/p", $"{i}");
            Saves.Make(automatic: i > 0);
        }
        Assert.Equal((10, 1), (Saves.All().Count(b => b.Automatic), Saves.All().Count(b => !b.Automatic)));
    }

    [Fact]
    public void Logs_come_without_names_and_addresses()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        _pc.Write("h3mp2.cfg", "name=Zork\nip=play.example.org\nport=7777\n"u8.ToArray());
        Save("external-data/files/h3mp2/loader.log",
            $"Zork joined play.example.org (10.1.2.3:7777, fe80::1c2d:3e4f) {_pc.Data.Account} a@b.com token=abcdefgh1234 at 12:34:56 Zorkmid {Environment.UserName} 123456789012\n");
        Save("external-data/files/Logs/log_1.txt", "with values: UserID=123456789012, Nonce=***");
        var to = Path.Combine(_pc.Top, "logs.zip");
        Assert.Equal(["mods.txt", "loader.log", "log_1.txt"], LogFile.Write(to, _pc.Root, _pc.Data, null, _pc.Store.List()));
        using var zip = ZipFile.OpenRead(to);
        using var log = new StreamReader(zip.GetEntry("loader.log")!.Open(), Encoding.UTF8);
        Assert.Equal("<private> joined <private> (<address>:7777, <address>) <private> <email> token=<secret> at 12:34:56 Zorkmid <private> <private>\n", log.ReadToEnd());
        using var mods = new StreamReader(zip.GetEntry("mods.txt")!.Open());
        Assert.Contains("tunr 1.0.0", mods.ReadToEnd());
    }
}
