using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Holster.Tests;

/// <summary>A folder that looks like Venture's, with a copy of the game, thrown away after the test.</summary>
sealed class FakePc : IDisposable
{
    public const string Copy = "200596-29264862279860745";
    public readonly string Top = Directory.CreateTempSubdirectory("holster-test-").FullName;
    public readonly DataFolder Data;
    public readonly ModStore Store;
    public bool GameRuns;

    public FakePc()
    {
        AddGame(Copy, "20261210B", loader: true);
        Data = AddData($"com.rustltd.h3vr2@{Copy}");
        Store = new ModStore(Data, HistoryFolder, () => GameRuns);
    }

    public string Root => Path.Combine(Top, "Venture");
    public string Library => Path.Combine(Top, "Games");
    public string HistoryFolder => Path.Combine(Top, "history");

    public string AddGame(string name, string version, bool loader)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Library, "com.rustltd.h3vr2", name)).FullName;
        File.WriteAllText(Path.Combine(dir, "plan.json"), "{}");
        using (var apk = ZipFile.Open(Path.Combine(dir, "com.rustltd.h3vr2.apk"), ZipArchiveMode.Create))
        {
            using (var main = apk.CreateEntry("lib/arm64-v8a/libmain.so").Open()) main.Write(So("the game's own " + version));
            apk.CreateEntry("AndroidManifest.xml");
            if (loader) apk.CreateEntry("lib/arm64-v8a/libh3mp2loader.so");
        }
        // As Venture writes it, with another file and an odd one in between.
        File.WriteAllText(Path.Combine(dir, "plan.json"), $$"""
            {
              "files": [
                { "name": "com.rustltd.h3vr2.apk", "iap_item": { "name": "x", "size": 1 }, "size": {{new FileInfo(Path.Combine(dir, "com.rustltd.h3vr2.apk")).Length}} },
                { "size": 2783160088, "name": "footlong.base.hdog" }
              ],
              "version": "{{version}}"
            }
            """);
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "settings.json"), JsonSerializer.Serialize(new { libraryFolders = new[] { Library } }));
        return dir;
    }

    public DataFolder AddData(string name)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Root, "data", "users", "abc123", name));
        return new DataFolder(dir.FullName, "abc123");
    }

    /// <summary>A working .so as far as the manager can see, different for each text.</summary>
    public static byte[] So(string text = "")
    {
        var head = new byte[64];
        "\u007fELF"u8.CopyTo(head);
        (head[4], head[18]) = (2, 0xB7);
        return [.. head, .. Encoding.UTF8.GetBytes(text)];
    }

    public string Qmod(object manifest, params (string Name, byte[] Content)[] files)
    {
        var path = Path.Combine(Top, Guid.NewGuid().ToString("N") + ".qmod");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add("mod.json", manifest is string s ? Encoding.UTF8.GetBytes(s) : JsonSerializer.SerializeToUtf8Bytes(manifest));
        foreach (var (name, content) in files) Add(name, content);
        return path;

        void Add(string name, byte[] content)
        {
            using var to = zip.CreateEntry(name).Open();
            to.Write(content);
        }
    }

    /// <summary>An ordinary mod with one file, as all of the known ones are.</summary>
    public ModPackage Mod(string id, string version = "1.0.0", string build = "") => ModPackage.Read(Qmod(
        new { id, name = id.ToUpperInvariant(), version, packageId = "com.rustltd.h3vr2", packageVersion = "20261210B", modloader = "Scotland2", modFiles = new[] { $"lib{id}.so" } },
        ($"lib{id}.so", So(id + version + build))));

    public string PathOf(string path) => Path.Combine(Data.ModData, path);
    public bool Has(string path) => File.Exists(PathOf(path));
    public string Read(string path) => File.ReadAllText(PathOf(path));
    public byte[] Bytes(string path) => File.ReadAllBytes(PathOf(path));

    public void Write(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(path))!);
        File.WriteAllBytes(PathOf(path), content);
    }

    public InstalledMod? Installed(string id) => Store.List().Mods.SingleOrDefault(m => m.Id == id);

    /// <summary>Every file below ModData with its content, to compare before and after.</summary>
    public string Snapshot() => !Directory.Exists(Data.ModData) ? "" : string.Join('\n',
        Directory.GetFiles(Data.ModData, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => $"{Path.GetRelativePath(Data.ModData, f)} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}"));

    public void Dispose()
    {
        foreach (var f in Directory.GetFiles(Top, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(Top, true);
    }
}
