using System.IO.Compression;
using System.Text.Json;

namespace Holster.Tests;

public sealed class GameFileTests : IDisposable
{
    readonly FakePc _pc = new();
    readonly string _game, _apk, _plan;
    readonly byte[] _apkBefore, _planBefore;

    public GameFileTests()
    {
        _game = _pc.AddGame("200609-29392968997050072", "20261221A", loader: false);
        (_apk, _plan) = (Path.Combine(_game, "com.rustltd.h3vr2.apk"), Path.Combine(_game, "plan.json"));
        (_apkBefore, _planBefore) = (File.ReadAllBytes(_apk), File.ReadAllBytes(_plan));
    }

    public void Dispose() => _pc.Dispose();

    void Add() => GameFile.AddLoader(_game, () => false);
    void Remove() => GameFile.RemoveLoader(_game, () => false);

    byte[] Entry(string name)
    {
        using var zip = ZipFile.OpenRead(_apk);
        using var from = zip.GetEntry(name)!.Open();
        using var to = new MemoryStream();
        from.CopyTo(to);
        return to.ToArray();
    }

    void AssertUntouched()
    {
        Assert.Equal(_apkBefore, File.ReadAllBytes(_apk));
        Assert.Equal(_planBefore, File.ReadAllBytes(_plan));
        Assert.Empty(Directory.GetFiles(_game, "*.holster-new"));
    }

    [Fact]
    public void Goes_in_beside_the_games_own_and_out_without_a_trace()
    {
        Add();
        Assert.Equal(LoaderState.Installed, GameFile.Read(_game));
        Assert.Equal(FakePc.So("the game's own 20261221A"), Entry("lib/arm64-v8a/libmain_original.so"));
        Assert.Equal("\x7f" + "ELF", System.Text.Encoding.ASCII.GetString(Entry("lib/arm64-v8a/libmain.so"), 0, 4));
        using (var zip = ZipFile.OpenRead(_apk)) Assert.Equal(4, zip.Entries.Count);
        using (var plan = JsonDocument.Parse(File.ReadAllBytes(_plan)))
        {
            var files = plan.RootElement.GetProperty("files");
            Assert.Equal(new FileInfo(_apk).Length, files[0].GetProperty("size").GetInt64());
            Assert.Equal(1, files[0].GetProperty("iap_item").GetProperty("size").GetInt64());
            Assert.Equal(2783160088, files[1].GetProperty("size").GetInt64());
        }
        Remove();
        AssertUntouched();
        Assert.Equal(LoaderState.Missing, GameFile.Read(_game));
    }

    [Fact]
    public void An_older_loader_is_replaced_and_the_original_is_still_there()
    {
        Add();
        var now = File.ReadAllBytes(_apk);
        // The same file with another libmain.so in it is what an older Holster would have left.
        using (var zip = ZipFile.Open(_apk, ZipArchiveMode.Update))
        {
            zip.GetEntry("lib/arm64-v8a/libmain.so")!.Delete();
            using var old = zip.CreateEntry("lib/arm64-v8a/libmain.so").Open();
            old.Write(FakePc.So("older"));
        }
        Assert.Equal(LoaderState.Outdated, GameFile.Read(_game));
        var older = File.ReadAllBytes(_apk);
        Add();
        Assert.Equal(now, File.ReadAllBytes(_apk));

        File.WriteAllBytes(_apk, older);
        Remove();
        AssertUntouched();
    }

    [Fact]
    public void Doesnt_pretend_to_have_the_original_when_the_file_was_changed()
    {
        Add();
        var changed = File.ReadAllBytes(_apk);
        changed[45] ^= 1;
        File.WriteAllBytes(_apk, changed);
        Assert.Contains("can’t be made again", Assert.Throws<ModException>(Remove).Message);
        Assert.Equal(changed, File.ReadAllBytes(_apk));
        Assert.Empty(Directory.GetFiles(_game, "*.holster-new"));
    }

    [Fact]
    public void Leaves_the_other_loader_a_running_game_and_a_file_in_use_alone()
    {
        var other = Path.Combine(_pc.Library, "com.rustltd.h3vr2", FakePc.Copy);
        Assert.Contains("H3VR2 Mod Manager", Assert.Throws<ModException>(() => GameFile.AddLoader(other, () => false)).Message);
        Assert.Equal(LoaderState.Other, GameFile.Read(other));

        Assert.Contains("running", Assert.Throws<ModException>(() => GameFile.AddLoader(_game, () => true)).Message);
        using (File.Open(_apk, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.Contains("can’t be changed", Assert.Throws<ModException>(Add).Message);
        Assert.Contains("doesn’t have", Assert.Throws<ModException>(Remove).Message);
        AssertUntouched();
    }

    [Fact]
    public void A_file_it_doesnt_know_stays_as_it_is()
    {
        foreach (var bad in new[] { _apkBefore[..^30], [.. _apkBefore[..^22], 1, 2, 3, .. _apkBefore[^22..]], "no zip"u8.ToArray() })
        {
            File.WriteAllBytes(_apk, bad);
            Assert.Throws<ModException>(Add);
            Assert.Equal(bad, File.ReadAllBytes(_apk));
            Assert.Empty(Directory.GetFiles(_game, "*.holster-new"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_power_cut_leaves_a_plan_that_fits_the_file(bool afterTheGame)
    {
        Add();
        byte[] apk = File.ReadAllBytes(_apk), plan = File.ReadAllBytes(_plan);
        File.WriteAllBytes(_plan, _planBefore);
        File.WriteAllBytes(_plan + ".holster-new", plan);
        if (!afterTheGame)
        {
            File.WriteAllBytes(_apk, _apkBefore);
            File.WriteAllBytes(_apk + ".holster-new", apk);
        }
        GameFile.Recover(_game);
        Assert.Equal(afterTheGame ? apk : _apkBefore, File.ReadAllBytes(_apk));
        Assert.Equal(afterTheGame ? plan : _planBefore, File.ReadAllBytes(_plan));
        Assert.Empty(Directory.GetFiles(_game, "*.holster-new"));
    }
}
