namespace Holster.Tests;

public sealed class PackageTests : IDisposable
{
    readonly FakePc _pc = new();
    public void Dispose() => _pc.Dispose();

    string Refused(object manifest, params (string, byte[])[] files) =>
        Assert.Throws<ModException>(() => ModPackage.Read(_pc.Qmod(manifest, files))).Message;

    [Theory]
    [InlineData("..")]
    [InlineData("../evil")]
    [InlineData("a\\b")]
    [InlineData("C:")]
    [InlineData("nul")]
    [InlineData("dot.")]
    [InlineData("")]
    public void An_id_that_is_no_plain_name_is_refused(string id) =>
        Assert.Contains("id", Refused(new { id, version = "1.0.0" }));

    [Theory]
    [InlineData("../../evil.so")]
    [InlineData("C:\\evil.so")]
    [InlineData("evil.exe")]
    [InlineData("x.so:stream.so")]
    public void A_file_outside_the_mod_folder_is_refused(string file) =>
        Assert.Contains("plain .so", Refused(new { id = "m", version = "1.0.0", modFiles = new[] { file } }, (file, FakePc.So())));

    [Theory]
    [InlineData("/sdcard/ModData/com.rustltd.h3vr2/../../../evil.txt")]
    [InlineData("/sdcard/Other/evil.txt")]
    [InlineData("/sdcard/ModData/com.rustltd.h3vr2/Modloader/early_mods/evil.so")]
    [InlineData("/sdcard/ModData/com.rustltd.h3vr2/mods/other/mod.json")]
    [InlineData("C:/evil.txt")]
    public void A_file_copy_may_not_leave_the_mod_data_or_touch_mods(string destination) =>
        Assert.Contains("outside", Refused(new { id = "m", version = "1.0.0", fileCopies = new[] { new { name = "a.txt", destination } } }, ("a.txt", [1])));

    [Fact]
    public void A_missing_file_is_named() =>
        Assert.Contains("libm.so is missing", Refused(new { id = "m", version = "1.0.0", modFiles = new[] { "libm.so" } }));

    [Fact]
    public void A_mod_with_its_models_inside_may_be_big()
    {
        var big = new byte[300 * 1024 * 1024];
        FakePc.So().CopyTo(big, 0);
        big[^1] = 7;
        var read = ModPackage.Read(_pc.Qmod(new { id = "m", version = "1.0.0", modFiles = new[] { "libm.so" } }, ("libm.so", big)))["libm.so"];
        Assert.True(big.AsSpan().SequenceEqual(read));
    }

    [Fact]
    public void A_library_for_a_PC_is_refused()
    {
        var x64 = FakePc.So();
        x64[18] = 0x3E;
        Assert.Contains("arm64", Refused(new { id = "m", version = "1.0.0", modFiles = new[] { "libm.so" } }, ("libm.so", x64)));
    }

    [Fact]
    public void Other_files_are_refused_with_a_reason()
    {
        var path = Path.Combine(_pc.Top, "photo.qmod");
        File.WriteAllText(path, "not a zip");
        Assert.Contains("isn't a .qmod", Assert.Throws<ModException>(() => ModPackage.Read(path)).Message);
        Assert.Throws<ModException>(() => ModPackage.Read(Path.Combine(_pc.Top, "gone.qmod")));
        Refused("{ broken");
        Refused("null");
    }

    [Fact]
    public void Nulls_and_a_byte_order_mark_are_fine()
    {
        var m = ModPackage.Read(_pc.Qmod("\uFEFF{\"id\":\"m\",\"version\":\"1.0.0\",\"modFiles\":null,\"dependencies\":null}")).Manifest;
        Assert.Equal("m", m.Title);
        Assert.Empty(m.AllFiles());
    }

    [Theory]
    [InlineData("^1.2.0", "1.9.0", true)]
    [InlineData("^1.2.0", "2.0.0", false)]
    [InlineData("^0.2.1", "0.2.9", true)]
    [InlineData("^0.2.1", "0.3.0", false)]
    [InlineData("^0.0.3", "0.0.4", false)]
    [InlineData("~1.2.0", "1.3.0", false)]
    [InlineData(">=1.0.0 <2.0.0", "1.10.0", true)]
    [InlineData(">=1.0.0 <2.0.0", "2.0.0", false)]
    [InlineData("^1.0.0 || ^2.0.0", "2.5.0", true)]
    [InlineData(">=1.0.0", "1.0.0-beta.2", false)]
    [InlineData("*", "0.1.0", true)]
    [InlineData(null, "0.1.0", true)]
    [InlineData("soon", "0.1.0", null)]
    public void Version_ranges(string? range, string version, bool? fits) => Assert.Equal(fits, VersionRange.Contains(range, version));

    [Fact]
    public void Versions_are_compared_as_numbers()
    {
        Assert.True(VersionRange.Compare("1.10.0", "1.9.0") > 0);
        Assert.True(VersionRange.Compare("1.0.0-beta.10", "1.0.0-beta.2") > 0);
        Assert.Null(VersionRange.Compare("new", "1.0.0"));
    }
}
