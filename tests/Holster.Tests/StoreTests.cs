using System.Text;
using System.Text.Json.Nodes;

namespace Holster.Tests;

public sealed class StoreTests : IDisposable
{
    readonly FakePc _pc = new();
    public void Dispose() => _pc.Dispose();

    ModPackage WithSettings(string version, string settings) => ModPackage.Read(_pc.Qmod(
        new
        {
            id = "cfg", version, modFiles = new[] { "libcfg.so" },
            fileCopies = new[] { new { name = "default.cfg", destination = "/sdcard/ModData/com.rustltd.h3vr2/cfg/user.cfg" } },
        },
        ("libcfg.so", FakePc.So(version)), ("default.cfg", Encoding.UTF8.GetBytes(settings))));

    ModPackage WithLibrary(string id, string build) => ModPackage.Read(_pc.Qmod(
        new { id, version = "1.0.0", modFiles = new[] { $"lib{id}.so" }, libraryFiles = new[] { "libshared.so" } },
        ($"lib{id}.so", FakePc.So(id)), ("libshared.so", FakePc.So(build))));

    [Fact]
    public void A_new_mod_is_on()
    {
        _pc.Store.Install(_pc.Mod("tunr"));

        Assert.Equal(_pc.Bytes("Mods/tunr/libtunr.so"), _pc.Bytes("Modloader/early_mods/libtunr.so"));
        Assert.Equal(ModState.On, _pc.Installed("tunr")!.State);
        Assert.Empty(_pc.Store.List().LooseFiles);
    }

    [Fact]
    public void Late_mods_and_libraries_go_to_their_folders()
    {
        _pc.Store.Install(ModPackage.Read(_pc.Qmod(
            new { id = "m", version = "1.0.0", lateModFiles = new[] { "liblate.so" }, libraryFiles = new[] { "libshared.so" } },
            ("liblate.so", FakePc.So()), ("libshared.so", FakePc.So()))));
        Assert.True(_pc.Has("Modloader/mods/liblate.so"));
        Assert.True(_pc.Has("Modloader/libs/libshared.so"));
        Assert.Equal(ModState.On, _pc.Installed("m")!.State);
    }

    [Fact]
    public void Off_goes_where_MODR_puts_it_and_on_brings_it_back()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        var on = _pc.Snapshot();

        _pc.Store.SetOn("tunr", false);
        Assert.False(_pc.Has("Modloader/early_mods/libtunr.so"));
        Assert.True(_pc.Has("Modloader/off/early_mods/libtunr.so"));
        Assert.Equal(ModState.Off, _pc.Installed("tunr")!.State);

        _pc.Store.SetOn("tunr", true);
        Assert.Equal(on, _pc.Snapshot());
        Assert.Null(_pc.Store.SetOn("tunr", true));
    }

    [Fact]
    public void An_update_leaves_a_mod_off_and_leaves_no_old_files()
    {
        _pc.Store.Install(ModPackage.Read(_pc.Qmod(new { id = "tunr", version = "0.9.0", modFiles = new[] { "libold.so" } }, ("libold.so", FakePc.So()))));
        _pc.Store.SetOn("tunr", false);
        _pc.Store.Install(_pc.Mod("tunr"));

        Assert.Equal(ModState.Off, _pc.Installed("tunr")!.State);
        Assert.False(_pc.Has("Modloader/early_mods/libtunr.so"));
        Assert.DoesNotContain("libold.so", _pc.Snapshot());
        _pc.Store.SetOn("tunr", true);
        Assert.Equal(_pc.Bytes("Mods/tunr/libtunr.so"), _pc.Bytes("Modloader/early_mods/libtunr.so"));
    }

    [Fact]
    public void Removing_leaves_settings_and_other_mods_alone()
    {
        _pc.Store.Install(_pc.Mod("other"));
        _pc.Write("tunr.cfg", [1, 2, 3]);
        var before = _pc.Snapshot();
        _pc.Store.Install(_pc.Mod("tunr"));
        _pc.Store.Remove("tunr");

        Assert.Equal(before, _pc.Snapshot());
        Assert.False(Directory.Exists(_pc.PathOf("Mods/tunr")));
    }

    [Fact]
    public void Settings_the_user_changed_survive_update_and_removal()
    {
        _pc.Store.Install(WithSettings("1.0.0", "a=1"));
        _pc.Store.Install(WithSettings("1.1.0", "a=2"));
        Assert.Equal("a=2", Encoding.UTF8.GetString(_pc.Bytes("cfg/user.cfg")));

        _pc.Write("cfg/user.cfg", "a=mine"u8.ToArray());
        _pc.Store.Install(WithSettings("1.2.0", "a=3"));
        Assert.Equal("a=mine", Encoding.UTF8.GetString(_pc.Bytes("cfg/user.cfg")));
        _pc.Store.Remove("cfg");
        Assert.True(_pc.Has("cfg/user.cfg"));
    }

    [Fact]
    public void What_a_mod_keeps_in_its_own_folder_survives_update_and_removal()
    {
        _pc.Store.Install(_pc.Mod("toppings"));
        _pc.Write("Mods/toppings/kept.json", [1, 2, 3]);
        _pc.Write("Mods/toppings/more/deep.json", [4]);

        _pc.Store.Install(_pc.Mod("toppings", "1.1.0", "new"));
        Assert.Equal("1.1.0", _pc.Installed("toppings")!.Manifest!.Version);
        Assert.Equal([1, 2, 3], _pc.Bytes("Mods/toppings/kept.json"));

        _pc.Store.Remove("toppings");
        Assert.Null(_pc.Installed("toppings"));
        Assert.False(_pc.Has("Mods/toppings/libtoppings.so"));
        Assert.Equal([1, 2, 3], _pc.Bytes("Mods/toppings/kept.json"));
        Assert.Equal([4], _pc.Bytes("Mods/toppings/more/deep.json"));

        _pc.Store.Install(_pc.Mod("toppings", "1.1.0", "new"));
        Assert.Equal(ModState.On, _pc.Installed("toppings")!.State);
        Assert.Equal([1, 2, 3], _pc.Bytes("Mods/toppings/kept.json"));
    }

    [Fact]
    public void A_damaged_manifest_does_not_cost_what_the_mod_keeps()
    {
        _pc.Store.Install(_pc.Mod("toppings"));
        _pc.Write("Mods/toppings/kept.json", [1, 2, 3]);
        _pc.Write("Mods/toppings/mod.json", [0]);

        _pc.Store.Install(_pc.Mod("toppings", "1.1.0", "new"));
        Assert.Equal(ModState.On, _pc.Installed("toppings")!.State);
        Assert.Equal([1, 2, 3], _pc.Bytes("Mods/toppings/kept.json"));
    }

    [Fact]
    public void A_shared_library_stays_until_its_last_mod_goes()
    {
        _pc.Store.Install(WithLibrary("one", "same"));
        _pc.Store.Install(WithLibrary("two", "same"));
        _pc.Store.Remove("one");
        Assert.True(_pc.Has("Modloader/libs/libshared.so"));
        Assert.Equal(ModState.On, _pc.Installed("two")!.State);
        _pc.Store.Remove("two");
        Assert.False(_pc.Has("Modloader/libs/libshared.so"));
    }

    [Fact]
    public void Mods_that_fight_over_a_file_are_refused()
    {
        _pc.Store.Install(WithLibrary("one", "same"));
        var before = _pc.Snapshot();
        var second = WithLibrary("two", "different");
        Assert.True(Assert.Single(_pc.Store.Check(second)).Blocks);
        Assert.Throws<ModException>(() => _pc.Store.Install(second));

        var thief = ModPackage.Read(_pc.Qmod(new { id = "thief", version = "1.0.0", modFiles = new[] { "LIBONE.so" } }, ("LIBONE.so", FakePc.So())));
        Assert.Throws<ModException>(() => _pc.Store.Install(thief));
        Assert.Equal(before, _pc.Snapshot());
    }

    [Fact]
    public void Checks_name_the_game_the_loader_and_what_is_missing()
    {
        ModPackage Needs(string range) => ModPackage.Read(_pc.Qmod(new { id = "m", version = "1.0.0", dependencies = new[] { new { id = "lib", version = range } } }));

        Assert.Empty(_pc.Store.Check(_pc.Mod("a"), "20261210B"));
        Assert.False(Assert.Single(_pc.Store.Check(_pc.Mod("a"), "20261221A")).Blocks);
        Assert.True(Assert.Single(_pc.Store.Check(ModPackage.Read(_pc.Qmod(new { id = "m", version = "1.0.0", packageId = "com.beatgames.beatsaber" })))).Blocks);
        Assert.True(Assert.Single(_pc.Store.Check(ModPackage.Read(_pc.Qmod(new { id = "m", version = "1.0.0", modloader = "QuestLoader" })))).Blocks);

        Assert.Contains("isn't installed", Assert.Single(_pc.Store.Check(Needs("^1.0.0"))).Text);
        _pc.Store.Install(_pc.Mod("lib", "1.5.0"));
        Assert.Empty(_pc.Store.Check(Needs("^1.0.0")));
        Assert.Contains("1.5.0 is installed", Assert.Single(_pc.Store.Check(Needs("^2.0.0"))).Text);
        Assert.Contains("newer", Assert.Single(_pc.Store.Check(_pc.Mod("lib", "1.4.0"))).Text);
        _pc.Store.SetOn("lib", false);
        Assert.Contains("isn't on", Assert.Single(_pc.Store.Check(Needs("^1.0.0"))).Text);

        _pc.Store.Install(Needs("^1.0.0"));
        Assert.Equal("m", Assert.Single(_pc.Store.NeededBy("lib")).Id);
    }

    [Fact]
    public void Looking_at_the_mods_does_not_load_big_files()
    {
        var big = new string('x', 30_000_000);
        _pc.Store.Install(_pc.Mod("big", build: big));
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(ModState.On, _pc.Installed("big")!.State);
        Assert.Single(_pc.Store.Versions("big"));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 10_000_000);

        // As long, and different only at its end.
        _pc.Write("Modloader/early_mods/libbig.so", FakePc.So("big1.0.0" + big[..^1] + "y"));
        Assert.Contains("different build", _pc.Installed("big")!.Problem);
    }

    [Fact]
    public void Damage_is_shown_and_switching_on_repairs_it()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        var good = _pc.Snapshot();
        _pc.Write("Modloader/early_mods/libtunr.so", FakePc.So("an old build"));
        Assert.Contains("different build", _pc.Installed("tunr")!.Problem);
        _pc.Store.SetOn("tunr", true);
        Assert.Equal(good, _pc.Snapshot());

        _pc.Store.Install(WithLibrary("lib", "x"));
        File.Delete(_pc.PathOf("Modloader/libs/libshared.so"));
        Assert.Equal(ModState.Broken, _pc.Installed("lib")!.State);
        _pc.Store.SetOn("lib", true);
        Assert.Equal(ModState.On, _pc.Installed("lib")!.State);
    }

    [Fact]
    public void A_mod_with_a_damaged_manifest_can_be_removed_whole()
    {
        _pc.Store.Install(_pc.Mod("tunr"));
        _pc.Write("Mods/tunr/mod.json", "{ oops"u8.ToArray());
        Assert.Equal(ModState.Broken, _pc.Installed("tunr")!.State);
        Assert.Throws<ModException>(() => _pc.Store.SetOn("tunr", false));
        _pc.Store.Remove("tunr");
        Assert.DoesNotContain("tunr", _pc.Snapshot());
    }

    [Fact]
    public void Files_without_a_mod_are_shown()
    {
        _pc.Write("Modloader/early_mods/libstray.so", FakePc.So());
        Assert.Equal("Modloader/early_mods/libstray.so", Assert.Single(_pc.Store.List().LooseFiles));
    }

    [Fact]
    public void The_other_managers_list_keeps_what_we_do_not_know()
    {
        _pc.Write("Mods/state.json", """{"mods":{"h3mp2":{"dependency":true,"enabled":true,"x":1}},"more":5}"""u8.ToArray());
        _pc.Store.Install(_pc.Mod("tunr"));
        _pc.Store.SetOn("tunr", false);
        var state = JsonNode.Parse(_pc.Bytes("Mods/state.json"))!;
        Assert.Equal("""{"dependency":true,"enabled":true,"x":1}""", state["mods"]!["h3mp2"]!.ToJsonString());
        Assert.Equal("""{"dependency":false,"enabled":false}""", state["mods"]!["tunr"]!.ToJsonString());
        Assert.Equal(5, (int)state["more"]!);
        _pc.Store.Remove("tunr");
        Assert.Null(JsonNode.Parse(_pc.Bytes("Mods/state.json"))!["mods"]!["tunr"]);
    }
}
