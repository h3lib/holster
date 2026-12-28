using System.IO.Compression;
using System.Text;

namespace Holster.Tests;

/// <summary>A folder that looks like RETUBED's, below that of a <see cref="FakePc"/>.</summary>
sealed class FakeRetubed
{
    readonly FakePc _pc;

    public FakeRetubed(FakePc pc, bool modsOn = true)
    {
        _pc = pc;
        Write("RETUBED.exe", "");
        Write("app/release.json", """{ "name": "RETUBED", "version": "0.3.4" }""");
        Write("recompdata/game/RETUBED.exe", "");
        if (!modsOn) return;
        Write("recompdata/mods/mods.json", """{ "on": true }""");
        Write("recompdata/mods/BepInEx/core/BepInEx.dll", "");
        Write("recompdata/mods/BepInEx/plugins/Someone-Else/Else.dll", "another mod");
    }

    public string Folder => Path.Combine(_pc.Top, "RETUBED", "app");
    public string Saves => Path.Combine(_pc.Top, "retubed-saves");
    public string HistoryFolder => Path.Combine(_pc.Top, "retubed-history");
    public GameCopy Game => Retubed.AddTo(new Found([], [], []), [Folder], Saves).Games.Single();
    public ModStore Store => ModStore.Of(Game.Data[0], HistoryFolder, () => _pc.GameRuns);

    public string PathOf(string path) => Path.Combine(Folder, "recompdata", "mods", "BepInEx", path);
    public bool Has(string path) => File.Exists(PathOf(path));

    public void Write(string path, string content)
    {
        var full = Path.Combine(Folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    /// <summary>H3Lib as it is published for RETUBED.</summary>
    public string Library(string version = "0.16.0", string? extra = null)
    {
        var path = Path.Combine(_pc.Top, $"H3Lib-H3Lib-{version}-{Guid.NewGuid():N}.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in new[] { ("manifest.json", $$"""{ "name": "H3Lib", "version_number": "{{version}}" }"""),
            ("H3Lib.PC.dll", "plugin " + version), ("H3Lib.dll", "library " + version), ("dotnet/coreclr.dll", "net"), (extra ?? "README.md", "read me") })
        {
            using var to = zip.CreateEntry(name).Open();
            to.Write(Encoding.UTF8.GetBytes(content));
        }
        return path;
    }

    /// <summary>A mod that uses the shared H3Lib, so that it runs here too.</summary>
    public string Shared(string id, string version = "1.0.0") => _pc.Qmod(
        new { id, name = id.ToUpperInvariant(), version, packageId = "com.rustltd.h3vr2", packageVersion = "20261221A", modloader = "Scotland2", modFiles = new[] { $"lib{id}.so" }, dependencies = new[] { new { id = "h3lib", version = ">=0.15.0" } } },
        ($"lib{id}.so", FakePc.So(id + version)));

    public Change? Install(string file) => Store.Install(ModPackage.Read(file));

    /// <summary>Everything below BepInEx, to compare before and after.</summary>
    public string Snapshot() => string.Join('\n', Directory.GetFiles(PathOf(""), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(f => $"{Path.GetRelativePath(PathOf(""), f).Replace('\\', '/')} {Convert.ToHexString(File.ReadAllBytes(f))}"));
}
