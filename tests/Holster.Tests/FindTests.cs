using System.Diagnostics;

namespace Holster.Tests;

public sealed class FindTests : IDisposable
{
    readonly FakePc _pc = new();
    public void Dispose() => _pc.Dispose();

    [Fact]
    public void Each_version_is_listed_by_itself_with_its_own_data()
    {
        _pc.AddGame("200609-29392968997050072", "20261221A", loader: false);
        _pc.AddData("com.rustltd.h3vr2");
        _pc.AddData("com.other.game");

        var found = Venture.Find(_pc.Root);

        Assert.Empty(found.Problems);
        Assert.Equal(["20261221A", "20261210B"], found.Games.Select(g => g.Version));
        Assert.Equal([LoaderState.Missing, LoaderState.Installed], found.Games.Select(g => g.Loader));
        Assert.Empty(found.Games[0].Data);
        Assert.Equal(_pc.Data.Folder, Assert.Single(found.Games[1].Data).Folder);
        Assert.Equal("com.rustltd.h3vr2", Assert.Single(found.OtherData).Name);
    }

    [Fact]
    public void A_junction_to_a_copy_is_not_a_second_copy()
    {
        var games = Path.Combine(_pc.Library, "com.rustltd.h3vr2");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe",
            ["/c", "mklink", "/J", Path.Combine(games, "200596"), Path.Combine(games, FakePc.Copy)]) { RedirectStandardOutput = true })!)
        {
            p.WaitForExit();
            Assert.Equal(0, p.ExitCode);
        }
        try
        {
            var game = Assert.Single(Venture.Find(_pc.Root).Games);
            Assert.Equal(FakePc.Copy, game.Name);
            Assert.Single(game.Data);
        }
        finally { Directory.Delete(Path.Combine(games, "200596")); }
    }

    [Fact]
    public void An_unfinished_download_is_left_out()
    {
        File.Delete(Path.Combine(_pc.AddGame("200700-1", "20270101A", loader: false), "com.rustltd.h3vr2.apk"));
        Assert.Single(Venture.Find(_pc.Root).Games);
    }

    [Fact]
    public void An_unreadable_game_file_is_not_called_unmodded()
    {
        File.WriteAllText(Path.Combine(_pc.AddGame("200700-1", "20270101A", loader: false), "com.rustltd.h3vr2.apk"), "no zip");
        Assert.Equal(LoaderState.Unknown, Venture.Find(_pc.Root).Games[0].Loader);
    }

    [Fact]
    public void Damaged_settings_are_reported()
    {
        File.WriteAllText(Path.Combine(_pc.Root, "settings.json"), "{ not json");
        var found = Venture.Find(_pc.Root);
        Assert.Single(found.Problems);
        Assert.Empty(found.Games);
        Assert.Single(Venture.Find(_pc.Root, [_pc.Library]).Games);
    }

    [Fact]
    public void No_Venture_at_all_is_fine() => Assert.Empty(Venture.Find(Path.Combine(_pc.Top, "nothing")).Games);
}
