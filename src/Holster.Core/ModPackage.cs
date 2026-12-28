using System.IO.Compression;

namespace Holster;

/// <summary>A .qmod file, read into memory and checked.</summary>
public sealed class ModPackage
{
    const int MaxFile = 1024 * 1024 * 1024;

    readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

    ModPackage(Manifest manifest, byte[] manifestJson) => (Manifest, ManifestJson) = (manifest, manifestJson);

    public Manifest Manifest { get; }
    internal byte[] ManifestJson { get; }
    internal byte[] this[string file] => _files[file];

    public static ModPackage Read(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var json = Extract(zip, "mod.json");
            var package = new ModPackage(Manifest.Parse(json), json);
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
        }
        // Big mods have hundreds of MB, so no second copy if it isn't needed.
        return to.GetBuffer().Length == to.Length ? to.GetBuffer() : to.ToArray();
    }

    static bool IsArm64Library(byte[] f) =>
        f.Length > 20 && f.AsSpan(0, 4).SequenceEqual("\u007fELF"u8) && f[4] == 2 && f[18] == 0xB7 && f[19] == 0;
}
