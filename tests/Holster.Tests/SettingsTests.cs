using System.Text;

namespace Holster.Tests;

public sealed class SettingsTests : IDisposable
{
    readonly FakePc _pc = new();
    public void Dispose() => _pc.Dispose();

    SettingsFile Cfg(string text, string name = "other.cfg", Encoding? encoding = null)
    {
        _pc.Write(name, (encoding ?? new UTF8Encoding(false)).GetBytes(text));
        return new SettingsFile(_pc.PathOf(name), null);
    }

    string Text(string name = "other.cfg") => Encoding.UTF8.GetString(_pc.Bytes(name));

    [Theory]
    [InlineData("a=1", SettingKind.Switch)]
    [InlineData("a=off", SettingKind.Switch)]
    [InlineData("a=2   # 2 = all, 1 = some, 0 = none", SettingKind.Choice)]
    [InlineData("a=100   # percent (0–300)", SettingKind.Number)]
    [InlineData("a=1   # percent (0-300)", SettingKind.Number)]
    [InlineData("a=20", SettingKind.Number)]
    [InlineData("a=0.5", SettingKind.Number)]
    [InlineData("a=Tom", SettingKind.Text)]
    [InlineData("a=", SettingKind.Text)]
    public void The_control_follows_from_the_line(string line, SettingKind kind) => Assert.Equal(kind, Assert.Single(Cfg(line).Read()).Kind);

    [Fact]
    public void Choices_have_the_words_of_the_comment()
    {
        var s = Assert.Single(Cfg("snap=2    # wrong one: 2 = goes in, up to the click, 1 = halfway, 0 = not").Read());
        Assert.Equal([new("0", "not"), new("1", "halfway"), new("2", "goes in, up to the click")], s.Options);
    }

    [Fact]
    public void Only_the_value_changes()
    {
        const string before = "\uFEFF# head\r\n\r\n  any = 1   # note (a=1)\r\nb=2\r\n";
        var cfg = Cfg(before);
        cfg.Set("any", "0");
        Assert.Equal(before.Replace("any = 1", "any = 0"), Text());
        cfg.Set("any", "1");
        Assert.Equal(before, Text());
    }

    [Fact]
    public void A_file_in_an_old_encoding_keeps_its_bytes()
    {
        byte[] before = [(byte)'a', (byte)'=', (byte)'1', (byte)' ', (byte)'#', 0xCF, 0xF0, (byte)'\n'];
        _pc.Write("other.cfg", before);
        new SettingsFile(_pc.PathOf("other.cfg"), null).Set("a", "0");
        Assert.Equal([.. before[..2], (byte)'0', .. before[3..]], _pc.Bytes("other.cfg"));
    }

    [Theory]
    [InlineData("", "k=5\n")]
    [InlineData("a=1", "a=1\nk=5\n")]
    [InlineData("a=1\r\n", "a=1\r\nk=5\r\n")]
    [InlineData("k=1\nk=2\n", "k=1\nk=5\n")]
    public void A_missing_key_goes_to_the_end_and_the_last_of_two_wins(string before, string after)
    {
        Cfg(before).Set("k", "5");
        Assert.Equal(after, Text());
    }

    [Fact]
    public void What_does_not_fit_is_refused_or_moved_into_the_range()
    {
        var text = Assert.Single(Cfg("name=Tom").Read());
        Assert.Null(text.Fit("a\nb=1"));
        Assert.Null(text.Fit("Tom #1"));
        Assert.Equal("Tom Two", text.Fit(" Tom Two "));
        var range = Assert.Single(Cfg("a=0  # 0 = no limit, else (120-1200)").Read());
        Assert.Equal(["0", "120", "1200", "300"], new[] { "0", "5", "9999", "300" }.Select(v => range.Fit(v)));
        Assert.Null(range.Fit("lots"));
        Assert.Equal("120", range.Stepped(1));
        Assert.Equal("0", (range with { Value = "120" }).Stepped(-1));
        Assert.Equal("0.4", Assert.Single(Cfg("a=0.5").Read()).Stepped(-1));
    }

    [Fact]
    public void Files_go_to_the_mod_with_the_nearest_name()
    {
        foreach (var id in new[] { "testr", "modrcs", "h3mp2", "h3mp2-extra" }) _pc.Store.Install(_pc.Mod(id));
        foreach (var f in new[] { "testr-app", "modr", "h3mp2", "h3mp2-extra", "testrunner", "x" }) Cfg("a=1", f + ".cfg");
        Assert.Equal("h3mp2-extra: h3mp2-extra, h3mp2: h3mp2, modr: modrcs, testr-app: testr, testrunner: , x: ",
            string.Join(", ", _pc.Store.SettingsFiles().Select(f => $"{Path.GetFileNameWithoutExtension(f.Name)}: {f.ModId}").Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void A_known_mod_shows_its_defaults_and_nothing_its_version_lacks()
    {
        _pc.Store.Install(_pc.Mod("h3mp2", "1.0.1"));
        var file = Assert.Single(_pc.Store.SettingsFiles());
        Assert.False(File.Exists(file.Path));
        var old = file.Read("1.0.1");
        Assert.DoesNotContain(old, s => s.Key == "snatch");
        Assert.Contains(file.Read("1.2.0"), s => s.Key == "snatch");
        Assert.False(old.Single(s => s.Key == "pvp").InFile);
        file.Set("pvp", "0");
        Assert.Equal("pvp=0\n", Text("h3mp2.cfg"));
        Assert.False(file.Read("1.0.1").Single(s => s.Key == "pvp").IsOn);
        // A name that is a number, or 1, is still a name.
        file.Set("name", "1");
        Assert.Equal(SettingKind.Text, file.Read().Single(s => s.Key == "name").Kind);
    }

    [Fact]
    public void Settings_can_be_changed_while_the_game_runs()
    {
        _pc.GameRuns = true;
        Cfg("a=1").Set("a", "0");
        Assert.Equal("a=0", Text());
    }
}
