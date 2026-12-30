using System.IO.Compression;
using System.Text.Json;

namespace Holster;

/// <summary>A .qmod file, or H3Lib for RETUBED in its .zip, read into memory and checked.</summary>
public sealed class ModPackage
{
    const int MaxFile = 1024 * 1024 * 1024;

    readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

    readonly string _path;

    ModPackage(string path, Manifest manifest, byte[] manifestJson) => (_path, Manifest, ManifestJson) = (path, manifest, manifestJson);

    public Manifest Manifest { get; }
    internal byte[] ManifestJson { get; }
    internal byte[] this[string file] => _files[file];
    internal IReadOnlyDictionary<string, byte[]> Files => _files;
    /// <summary>H3Lib for RETUBED, a BepInEx plugin.</summary>
    public bool IsForRetubed { get; private init; }
    /// <summary>The .qmod as it is.</summary>
    internal byte[] Whole() => File.ReadAllBytes(_path);

    public static ModPackage Read(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return ReadLibrary(zip, path);
            var json = Extract(zip, "mod.json");
            var package = new ModPackage(path, Manifest.Parse(json), json);
            foreach (var file in package.Manifest.AllFiles()) package._files[file] = Extract(zip, file);
            foreach (var (_, name) in package.Manifest.Loaded())
                if (!IsArm64Library(package[name]))
                    throw new ModException($"{name} isn't an arm64 Android library, so the game can't load it.");
            return package;
        }
        catch (InvalidDataException e) { throw new ModException($"{Path.GetFileName(path)} is damaged or isn't a .qmod file.", e); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModException($"{Path.GetFileName(path)} can't be opened: {e.Message}", e);
        }
    }

    /// <summary>Only what a .qmod says about itself.</summary>
    internal static Manifest ReadManifest(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return Manifest.Parse(Extract(zip, "mod.json"));
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new ModException($"{Path.GetFileName(path)} can't be read: {e.Message}", e);
        }
    }

    static ModPackage ReadLibrary(ZipArchive zip, string path)
    {
        var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).Where(n => !n.EndsWith('/')).ToList();
        if (new[] { RetubedStore.Plugin, "H3Lib.dll", "manifest.json", "dotnet/coreclr.dll" }.Except(names, StringComparer.OrdinalIgnoreCase).Any())
            throw new ModException($"{Path.GetFileName(path)} isn’t H3Lib for RETUBED. Add mods as .qmod files, and other BepInEx mods on RETUBED’s own Mods page.");
        if (names.FirstOrDefault(n => !SafePath.IsRelative(n)) is { } bad) throw new ModException($"{Path.GetFileName(path)} has a file with a name that isn’t allowed: \"{bad}\".");
        string? version;
        try
        {
            using var json = JsonDocument.Parse(Extract(zip, "manifest.json"));
            version = json.RootElement.GetProperty("version_number").GetString();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { throw new ModException($"{Path.GetFileName(path)} doesn’t say which version it is.", e); }
        var package = new ModPackage(path, RetubedStore.LibraryManifest(version ?? ""), []) { IsForRetubed = true };
        foreach (var name in names) package._files[name] = Extract(zip, name);
        return package;
    }

    static byte[] Extract(ZipArchive zip, string name)
    {
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ModException($"This isn't a complete mod: {name} is missing.");
        using var from = entry.Open();
        using var to = new MemoryStream((int)Math.Clamp(entry.Length, 0, MaxFile));
        var buffer = new byte[81920];
        // The size in the zip's own list can lie, so count what really comes out.
        for (int n; (n = from.Read(buffer)) > 0;)
        {
            if (to.Length + n > MaxFile) throw new ModException($"{name} is bigger than 1 GB, which is too big for a mod file.");
            to.Write(buffer, 0, n);
            if (entry.Length > BigFile.Big) Steps.Say("Unpacking " + name, to.Length, entry.Length);
        }
        // Big mods have hundreds of MB, so no second copy if it isn't needed.
        return to.GetBuffer().Length == to.Length ? to.GetBuffer() : to.ToArray();
    }

    static bool IsArm64Library(byte[] f) =>
        f.Length > 20 && f.AsSpan(0, 4).SequenceEqual("\u007fELF"u8) && f[4] == 2 && f[18] == 0xB7 && f[19] == 0;
}
