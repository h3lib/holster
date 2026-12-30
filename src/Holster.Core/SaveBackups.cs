using System.Globalization;
using System.IO.Compression;

namespace Holster;

public sealed record Backup(string File, DateTime Time, bool Automatic, long Size);

/// <summary>Copies of the game's progress, vault and preferences, as zips with the same paths as in the data folder.</summary>
public sealed class SaveBackups(DataFolder data, string folder, Func<bool> gameIsRunning)
{
    const int KeepAutomatic = 10;
    const string TimeFormat = "yyyy-MM-dd_HH-mm-ss";
    static readonly string[] OfVenture = ["external-data/files/SaveData", "external-data/files/Vault", "shared_prefs"], OfRetubed = ["SaveData", "Vault"];

    string[] Parts => data.Platform == Platform.Retubed ? OfRetubed : OfVenture;

    readonly string _zips = Path.Combine(folder, "saves");
    readonly History _history = new(data.SaveFolder, Path.Combine(folder, "saves", "restoring"), gameIsRunning);

    public IReadOnlyList<Backup> All() => !Directory.Exists(_zips) ? [] : Directory.GetFiles(_zips, "*.zip").Select(f =>
        {
            var name = Path.GetFileNameWithoutExtension(f);
            return name.Length >= 19 && DateTime.TryParseExact(name[..19], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                ? new Backup(f, time, name.EndsWith("_auto"), new FileInfo(f).Length) : null;
        }).OfType<Backup>().OrderByDescending(b => b.Time).ToList();

    /// <summary>Gives null if there is nothing to save, or if the newest backup is the same already.</summary>
    public Backup? Make(bool automatic)
    {
        if (gameIsRunning()) throw new ModException("H3VR2 is running, and may be saving right now. Close it first.");
        Steps.Say("Backing up your saves");
        var now = Current().ToDictionary(f => f, f => File.ReadAllBytes(Full(f)));
        if (now.Count == 0) return null;
        if (All().FirstOrDefault() is { } last && SameAs(last.File, now)) return null;

        Directory.CreateDirectory(_zips);
        // Always after the last one, also if both are made within a second.
        var time = DateTime.Now;
        if (All().FirstOrDefault() is { } newest && newest.Time.AddSeconds(1) > time) time = newest.Time.AddSeconds(1);
        var to = Path.Combine(_zips, time.ToString(TimeFormat, CultureInfo.InvariantCulture) + (automatic ? "_auto" : "") + ".zip");
        File.Delete(to + ".new");
        using (var zip = ZipFile.Open(to + ".new", ZipArchiveMode.Create))
            foreach (var (name, content) in now)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        File.Move(to + ".new", to);
        foreach (var old in All().Where(b => b.Automatic).Skip(KeepAutomatic)) File.Delete(old.File);
        return All().First(b => b.File == to);
    }

    /// <summary>Puts a backup back. What is there now is backed up first.</summary>
    public void Restore(Backup backup)
    {
        Dictionary<string, byte[]> saved;
        // Before the new backup, which may push this one out.
        try { saved = Read(backup.File); }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { throw new ModException("This backup can’t be read: " + e.Message, e); }
        if (saved.Count == 0) throw new ModException("This backup is empty.");
        Make(automatic: true);
        _history.Run("Restore a save", () =>
        {
            var files = Current().ToDictionary(f => f, _ => (byte[]?)null, StringComparer.OrdinalIgnoreCase);
            foreach (var (name, content) in saved) files[name] = content;
            return files;
        }, "Putting the save back");
    }

    public string? Recover() => _history.Recover();

    public void Delete(Backup backup) => File.Delete(backup.File);

    IEnumerable<string> Current() => Parts.Where(p => Directory.Exists(Full(p)))
        .SelectMany(p => Directory.GetFiles(Full(p), "*", SearchOption.AllDirectories))
        .Select(f => Path.GetRelativePath(data.SaveFolder, f).Replace('\\', '/')).Where(f => !f.EndsWith(".holster-new"));

    bool SameAs(string zip, Dictionary<string, byte[]> now)
    {
        try
        {
            var then = Read(zip);
            return then.Count == now.Count && now.All(f => then.TryGetValue(f.Key, out var old) && old.AsSpan().SequenceEqual(f.Value));
        }
        catch (Exception e) when (e is InvalidDataException or IOException) { return false; }
    }

    Dictionary<string, byte[]> Read(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        var found = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in zip.Entries.Where(e => e.Name.Length > 0))
        {
            // Nothing but saves may come out of it, whatever it says.
            if (!Parts.Any(p => e.FullName.StartsWith(p + "/")) || e.FullName.Split('/').Any(n => n is "" or "." or "..") || e.FullName.AsSpan().IndexOfAny('\\', ':') >= 0) continue;
            using var from = e.Open();
            using var to = new MemoryStream();
            from.CopyTo(to);
            found[e.FullName] = to.ToArray();
        }
        return found;
    }

    string Full(string path) => Path.Combine(data.SaveFolder, path.Replace('/', Path.DirectorySeparatorChar));
}
