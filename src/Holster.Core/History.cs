using System.Security.Cryptography;
using System.Text.Json;

namespace Holster;

public enum ChangeState { Unfinished, Done, Undone }

/// <param name="Before">The file's SHA-256 before the change, or null if there was no file.</param>
/// <param name="After">The same after it.</param>
public sealed record ChangedFile(string Path, string? Before, string? After);

/// <summary>One thing the user did, such as installing a mod.</summary>
public sealed record Change(string What, DateTimeOffset Time, ChangeState State, IReadOnlyList<ChangedFile> Files);

/// <summary>
/// Changes files so that all of a change happens or none of it, and it can be undone.
/// The old files and a list of what will change are on the disk before the first file is touched. If the PC loses
/// power halfway, the list is still marked unfinished at the next start, and the old files go back.
/// </summary>
sealed class History(string root, string folder, Func<bool> gameIsRunning)
{
    const int Keep = 20;
    /// <summary>Folders below these go once nothing is in them. RETUBED takes an empty one in disabled for a mod that is off.</summary>
    static readonly string[] Emptied = ["Mods/", "plugins/", "disabled/", "holster/"];
    const string ListName = "change.json", TempEnding = ".holster-new";

    /// <summary>Works out the new files and puts them in place. A null content deletes the file. Nothing to do gives null.</summary>
    /// <param name="doing">What the user reads while the files are written.</param>
    public Change? Run(string what, Func<Dictionary<string, byte[]?>> plan, string doing = "Copying into the game")
    {
        using var _ = Lock();
        PutBackUnfinished();
        var files = plan().Where(f => Hash(f.Key) != Hash(f.Value)).OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
        if (files.Count == 0) return null;

        var dir = Path.Combine(folder, (Entries().Select(Number).DefaultIfEmpty().Max() + 1).ToString("D6"));
        Directory.CreateDirectory(dir);
        var change = new Change(what, DateTimeOffset.Now, ChangeState.Unfinished,
            files.Select(f => new ChangedFile(f.Key, Hash(f.Key), Hash(f.Value))).ToList());
        try
        {
            var keep = Enumerable.Range(0, files.Count).Where(i => change.Files[i].Before != null && First(change, i) == i).ToList();
            var keeping = new Bytes("Keeping the old files for undo", keep.Sum(i => new FileInfo(Full(files[i].Key)).Length));
            foreach (var i in keep) Write(Old(dir, i), File.ReadAllBytes(Full(files[i].Key)), keeping);
            Save(dir, change);
            var copying = new Bytes(doing, files.Sum(f => f.Value?.LongLength ?? 0));
            foreach (var (path, content) in files) Put(path, content, copying);
            change = change with { State = ChangeState.Done };
            Save(dir, change);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { PutBack(dir, change with { State = ChangeState.Unfinished }); Directory.Delete(dir, true); }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException or ModException)
            {
                throw new ModException($"{e.Message} Not everything could be put back yet; that is tried again the next time.", e);
            }
            throw new ModException($"{e.Message} Nothing was changed.", e);
        }
        foreach (var old in Entries().SkipLast(Keep)) TryDelete(old);
        return change;
    }

    /// <summary>Takes back the last change that isn't undone yet.</summary>
    public Change Undo()
    {
        using var _ = Lock();
        PutBackUnfinished();
        var (dir, change) = Read().LastOrDefault(e => e.Change.State == ChangeState.Done);
        if (change == null) throw new ModException("There is nothing to undo.");
        foreach (var f in change.Files)
            // Settings change all the time, and those changed since then stay as they are.
            if (Hash(f.Path) != f.After && !f.Path.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
                throw new ModException($"\"{change.What}\" can't be undone: {f.Path} was changed by something else since.");
        try
        {
            Save(dir, change with { State = ChangeState.Unfinished });
            PutBack(dir, change);
            change = change with { State = ChangeState.Undone };
            Save(dir, change);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModException($"{e.Message} The undo isn't finished; it goes on the next time.", e);
        }
        for (var i = 0; i < change.Files.Count; i++) TryDelete(Old(dir, i));
        return change;
    }

    /// <summary>Puts the old files back after a change that was cut off. Gives its name, or null if there was none.</summary>
    public string? Recover()
    {
        if (!Directory.Exists(folder)) return null;
        using var _ = Lock();
        return PutBackUnfinished();
    }

    /// <summary>How much room the old files and versions take.</summary>
    public long Size(VersionFolder versions) => Entries().Sum(SizeOf) + versions.All().Sum(v => v.Length);

    /// <summary>
    /// Throws the oldest things away until the rest fits. The newest change can always be undone, however big it is.
    /// Of the versions, those of the mod that takes the most room go first, so that one big mod doesn't push out the others.
    /// </summary>
    public void Trim(VersionFolder versions, long limit)
    {
        if (!Directory.Exists(folder)) return;
        Steps.Say("Cleaning up old copies");
        using var _ = Lock();
        PutBackUnfinished();
        var changes = Read().ToList();
        foreach (var (dir, change) in changes) DropDoubles(dir, change);

        // Undo goes step by step, so only the first ones can go.
        var last = changes.FindLastIndex(c => c.Change.State == ChangeState.Done);
        var undo = new Queue<(string Dir, Change Change)>(changes.Take(Math.Max(last, 0)));
        var kept = versions.All().ToList();
        for (var size = Size(versions); size > limit;)
        {
            var version = kept.GroupBy(v => v.DirectoryName).MaxBy(g => g.Sum(v => v.Length))?.MinBy(v => v.LastWriteTimeUtc);
            if (undo.TryPeek(out var oldest) && (version == null || oldest.Change.Time.UtcDateTime <= version.LastWriteTimeUtc))
            {
                size -= SizeOf(oldest.Dir);
                TryDelete(undo.Dequeue().Dir);
            }
            else if (version != null)
            {
                size -= version.Length;
                TryDelete(version.FullName);
                kept.Remove(version);
            }
            else break;
        }
    }

    /// <summary>Throws all of it away. Nothing can be undone after this.</summary>
    public void Clear(VersionFolder versions)
    {
        using var _ = Lock();
        PutBackUnfinished();
        foreach (var dir in Entries()) TryDelete(dir);
        foreach (var v in versions.All()) TryDelete(v.FullName);
    }

    /// <summary>Until 0.3.0 the same old file was kept twice.</summary>
    static void DropDoubles(string dir, Change change)
    {
        for (var i = 0; i < change.Files.Count; i++)
            if (First(change, i) is var first && first != i && File.Exists(Old(dir, i)) && File.Exists(Old(dir, first)) && BigFile.Same(Old(dir, first), Old(dir, i)))
                TryDelete(Old(dir, i));
    }

    static long SizeOf(string dir) => new DirectoryInfo(dir).EnumerateFiles().Sum(f => f.Length);

    /// <summary>What was done, the newest first.</summary>
    public IReadOnlyList<Change> Changes() => Read().Select(e => e.Change).Reverse().ToList();

    string? PutBackUnfinished()
    {
        string? what = null;
        foreach (var dir in Entries().Reverse())
        {
            // Without its list, a change was cut off before it touched anything.
            if (!File.Exists(Path.Combine(dir, ListName))) { TryDelete(dir); continue; }
            if (Load(dir) is not { State: ChangeState.Unfinished } change) continue;
            try { PutBack(dir, change); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ModException($"\"{change.What}\" was cut off, and its files can't be put back yet: {e.Message}", e);
            }
            Save(dir, change with { State = ChangeState.Undone });
            what = change.What;
        }
        return what;
    }

    void PutBack(string dir, Change change)
    {
        Bytes back = new("Putting the old files back", Enumerable.Range(0, change.Files.Count).Select(i => new FileInfo(OldOf(dir, change, i))).Sum(f => f.Exists ? f.Length : 0));
        for (var i = 0; i < change.Files.Count; i++)
        {
            var f = change.Files[i];
            // File.Delete throws if the folder is gone, as it is after a removal.
            if (File.Exists(Full(f.Path) + TempEnding)) File.Delete(Full(f.Path) + TempEnding);
            // A file that is neither old nor new was changed by something else, so it isn't ours to put back.
            if (f.Before == f.After || Hash(f.Path) != f.After) continue;
            byte[]? old = null;
            if (f.Before != null)
            {
                old = File.ReadAllBytes(OldOf(dir, change, i));
                if (Hash(old) != f.Before) throw new ModException($"The saved copy of {f.Path} is damaged.");
            }
            Put(f.Path, old, back);
        }
    }

    void Put(string path, byte[]? content, Bytes progress)
    {
        var full = Full(path);
        if (File.Exists(full)) File.SetAttributes(full, FileAttributes.Normal);
        if (content == null)
        {
            File.Delete(full);
            // Don't leave a removed mod's empty folder behind.
            for (var dir = Path.GetDirectoryName(path)!.Replace('\\', '/'); Emptied.Any(dir.StartsWith); dir = Path.GetDirectoryName(dir)!.Replace('\\', '/'))
            {
                if (!Directory.Exists(Full(dir)) || Directory.EnumerateFileSystemEntries(Full(dir)).Any()) break;
                Directory.Delete(Full(dir));
            }
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        Write(full + TempEnding, content, progress);
        File.Move(full + TempEnding, full, overwrite: true);
    }

    /// <summary>How many of the bytes of one step are written.</summary>
    sealed class Bytes(string what, long all)
    {
        long _done;
        public void Add(int n) { _done += n; if (all > BigFile.Big) Steps.Say(what, _done, all); }
    }

    static void Write(string full, byte[] content, Bytes? progress = null)
    {
        const int Piece = 32 << 20;
        using var file = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None);
        // Each piece goes to the disk before the next. Otherwise Windows takes all of it at once, and the wait comes after the last one.
        for (var at = 0; at < content.Length; at += Piece)
        {
            var n = Math.Min(Piece, content.Length - at);
            file.Write(content, at, n);
            file.Flush(flushToDisk: true);
            progress?.Add(n);
        }
    }

    static void Save(string dir, Change change)
    {
        var list = Path.Combine(dir, ListName);
        Write(list + TempEnding, JsonSerializer.SerializeToUtf8Bytes(change, Json.Default.Change));
        File.Move(list + TempEnding, list, overwrite: true);
    }

    static Change Load(string dir)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(dir, ListName)), Json.Default.Change)
                ?? throw new JsonException("it is empty");
        }
        catch (JsonException e) { throw new ModException($"The list of changes in {dir} is damaged: {e.Message}", e); }
    }

    IEnumerable<(string Dir, Change Change)> Read() =>
        Entries().Where(d => File.Exists(Path.Combine(d, ListName))).Select(d => (d, Load(d)));

    IReadOnlyList<string> Entries() => !Directory.Exists(folder) ? []
        : Directory.GetDirectories(folder).Where(d => Number(d) > 0).OrderBy(Number).ToList();

    static int Number(string dir) => int.TryParse(Path.GetFileName(dir), out var n) ? n : 0;

    /// <summary>The first file that had the same content. A mod's file is in two places, and its old copy is kept only once.</summary>
    static int First(Change change, int i) => change.Files.TakeWhile(f => f.Before != change.Files[i].Before).Count();

    static string OldOf(string dir, Change change, int i) => File.Exists(Old(dir, i)) ? Old(dir, i) : Old(dir, First(change, i));

    static string Old(string dir, int i) => Path.Combine(dir, i + ".old");

    string Full(string path) => Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));

    string? Hash(string path) => File.Exists(Full(path)) ? Convert.ToHexStringLower(BigFile.Hash(Full(path))) : null;

    static string? Hash(byte[]? content) => content == null ? null : Convert.ToHexStringLower(SHA256.HashData(content));

    static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // only takes up space
    }

    FileStream Lock()
    {
        if (gameIsRunning()) throw new ModException("H3VR2 is running. Close it first.");
        try
        {
            Directory.CreateDirectory(folder);
            return new FileStream(Path.Combine(folder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModException("Another Holster is changing these mods, or its folder can't be written to: " + e.Message, e);
        }
    }
}
