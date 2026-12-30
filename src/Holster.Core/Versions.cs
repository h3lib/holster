using System.IO.Compression;
using System.Security.Cryptography;

namespace Holster;

/// <summary>A build of a mod that was installed once and can be put back.</summary>
public sealed record KeptVersion(string File, string Version, DateTime Time, bool IsInstalled);

/// <summary>Keeps the last builds of each mod as .qmod files.</summary>
sealed class VersionFolder(string folder, string modsFolder)
{
    const int Keep = 6;

    public void Add(Manifest m)
    {
        var own = Path.Combine(modsFolder, m.Id);
        var names = m.AllFiles().Prepend("mod.json").ToList();
        if (names.Any(n => !File.Exists(Path.Combine(own, n)))) return;   // damaged, so nothing to go back to
        var to = FileOf(m);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (!File.Exists(to))
        {
            File.Delete(to + ".new");
            using (var zip = ZipFile.Open(to + ".new", ZipArchiveMode.Create))
                foreach (var n in names)
                {
                    using var from = File.OpenRead(Path.Combine(own, n));
                    using var entry = zip.CreateEntry(n).Open();
                    BigFile.Copy(from, entry, from.Length, Saving(m.Title, m.Version));
                }
            File.Move(to + ".new", to);
        }
        File.SetLastWriteTimeUtc(to, DateTime.UtcNow);
        foreach (var old in Files(m.Id).Skip(Keep)) File.Delete(old);
    }

    static string Saving(string title, string version) => $"Saving {title} {version}".TrimEnd() + " to go back to";

    /// <summary>A mod that is kept as the .qmod it came in.</summary>
    public void Add(string id, string qmod)
    {
        var to = FileOf(id, qmod);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (!File.Exists(to))
        {
            using (var from = File.OpenRead(qmod))
            using (var copy = File.Create(to + ".new")) BigFile.Copy(from, copy, from.Length, Saving(id, ""));
            File.Move(to + ".new", to);
        }
        File.SetLastWriteTimeUtc(to, DateTime.UtcNow);
        foreach (var old in Files(id).Skip(Keep)) File.Delete(old);
    }

    public IReadOnlyList<KeptVersion> Of(Manifest m) => Kept(m.Id, FileOf(m));

    public IReadOnlyList<KeptVersion> Of(string id, string qmod) => Kept(id, FileOf(id, qmod));

    List<KeptVersion> Kept(string id, string now)
    {
        var found = new List<KeptVersion>();
        foreach (var f in Files(id))
        {
            try
            {
                using var zip = ZipFile.OpenRead(f);
                using var json = zip.GetEntry("mod.json")!.Open();
                using var all = new MemoryStream();
                json.CopyTo(all);
                found.Add(new KeptVersion(f, Manifest.Parse(all.ToArray()).Version, File.GetLastWriteTime(f), f.Equals(now, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ModException or NullReferenceException) { }   // can't be put back
        }
        return found;
    }

    public IEnumerable<FileInfo> All() => !Directory.Exists(folder) ? [] : new DirectoryInfo(folder).GetFiles("*.qmod", SearchOption.AllDirectories);

    IEnumerable<string> Files(string id) => !Directory.Exists(Path.Combine(folder, id)) ? []
        : Directory.GetFiles(Path.Combine(folder, id), "*.qmod").OrderByDescending(File.GetLastWriteTimeUtc);

    string FileOf(string id, string qmod) => Path.Combine(folder, id, Convert.ToHexStringLower(BigFile.Hash(qmod))[..16] + ".qmod");

    /// <summary>Named after the content, since builds under test often have the same version.</summary>
    string FileOf(Manifest m)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var n in m.AllFiles().Prepend("mod.json"))
            if (File.Exists(Path.Combine(modsFolder, m.Id, n))) hash.AppendData(BigFile.Hash(Path.Combine(modsFolder, m.Id, n)));
        return Path.Combine(folder, m.Id, Convert.ToHexStringLower(hash.GetHashAndReset())[..16] + ".qmod");
    }
}
