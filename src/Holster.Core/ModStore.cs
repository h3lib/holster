using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Holster;

public enum ModState { On, Off, Broken }

/// <param name="Manifest">Null if the mod's mod.json can't be read.</param>
/// <param name="Problem">What is wrong, in words for the user.</param>
public sealed record InstalledMod(string Id, Manifest? Manifest, ModState State, string? Problem);

/// <param name="LooseFiles">Files the loader starts that belong to no mod in the list.</param>
public sealed record ModList(IReadOnlyList<InstalledMod> Mods, IReadOnlyList<string> LooseFiles);

/// <param name="Blocks">The mod can't be installed like this. Otherwise it is only a warning.</param>
public sealed record Finding(bool Blocks, string Text);

/// <summary>The mods in one data folder. Every change can be undone.</summary>
public class ModStore
{
    private protected string Root { get; }
    private protected VersionFolder Kept => _versions;
    readonly History _history;
    readonly VersionFolder _versions;
    readonly ProfileFolder _profiles;

    /// <param name="historyFolder">Where the old files are kept. Each data folder needs its own.</param>
    public ModStore(DataFolder data, string historyFolder, Func<bool>? gameIsRunning = null)
    {
        Root = data.ModData;
        _history = new History(Root, historyFolder, gameIsRunning ?? GameIsRunning);
        _versions = new VersionFolder(Path.Combine(historyFolder, "versions"), Path.Combine(Root, "Mods"));
        _profiles = new ProfileFolder(Path.Combine(historyFolder, "profiles"));
    }

    /// <summary>The right one for what runs the game.</summary>
    public static ModStore Of(DataFolder data, string historyFolder, Func<bool>? gameIsRunning = null) => data.Platform == Platform.Retubed
        ? new RetubedStore(data, historyFolder, gameIsRunning) : new ModStore(data, historyFolder, gameIsRunning);

    /// <summary>The usual place for the old files. The end of its name keeps a copy of Venture's folder apart from the real one.</summary>
    public static string DefaultHistory(DataFolder data)
    {
        var place = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(data.Folder).ToLowerInvariant()));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Holster", "history",
            $"{data.Name}-{Convert.ToHexStringLower(place)[..8]}");
    }

    public static bool GameIsRunning()
    {
        var found = Process.GetProcessesByName("venture-runtime");
        foreach (var p in found) p.Dispose();
        return found.Length > 0 || Retubed.GameIsRunning();
    }

    public IReadOnlyList<Change> Changes() => _history.Changes();
    public Change Undo() => _history.Undo();

    /// <summary>Call this at the start. Gives the name of a change that was cut off and is now taken back, or null.</summary>
    public string? Recover()
    {
        var what = _history.Recover();
        Trim();
        return what;
    }

    /// <summary>How big the old files and versions may get together, for this data folder.</summary>
    internal long Limit { get; init; } = 2L << 30;

    /// <summary>What undo and the earlier versions take on the disk.</summary>
    public long KeptSize() => _history.Size(_versions);

    /// <summary>Deletes what undo needs and the earlier versions. The mods stay as they are.</summary>
    public void ClearKept() => _history.Clear(_versions);

    Change? Run(string what, Func<Dictionary<string, byte[]?>> plan, string doing = "Copying into the game")
    {
        var change = _history.Run(what, plan, doing);
        Trim();
        return change;
    }

    void Trim()
    {
        try { _history.Trim(_versions, Limit); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ModException) { }   // the next change tries again
    }

    public virtual ModList List()
    {
        var mods = Folders("Mods").Where(id => File.Exists(Full(ModFolder.Kept(id, "mod.json"))))
            .Select(ReadMod).OrderBy(m => m.Manifest?.Title ?? m.Id, StringComparer.CurrentCultureIgnoreCase).ToList();
        var owned = mods.SelectMany(m => m.Manifest?.Loaded() ?? []).Select(f => ModFolder.Live(f.Folder, f.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var loose = new[] { ModFolder.Early, ModFolder.Late }
            .SelectMany(folder => Files($"Modloader/{folder}").Where(f => f.EndsWith(".so", StringComparison.OrdinalIgnoreCase))
                .Select(f => ModFolder.Live(folder, f)))
            .Where(f => !owned.Contains(f)).ToList();
        return new ModList(mods, loose);
    }

    /// <summary>What speaks against installing a mod here.</summary>
    /// <param name="gameVersion">The version of the game these mods are for, if known.</param>
    public virtual IReadOnlyList<Finding> Check(ModPackage package, string? gameVersion = null)
    {
        var m = package.Manifest;
        if (package.IsForRetubed) return [new(true, "This is H3Lib for RETUBED. This copy of the game needs h3lib.qmod from the same page.")];
        var found = new List<Finding>();
        var others = List().Mods.Where(o => !Same(o.Id, m.Id)).ToList();

        if (m.PackageId != null && m.PackageId != ModFolder.Package)
            found.Add(new(true, $"{m.Title} is for another game ({m.PackageId})."));
        if (m.Modloader != null && !Same(m.Modloader, "Scotland2"))
            found.Add(new(true, $"{m.Title} needs another mod loader ({m.Modloader})."));
        if (m.PackageVersion != null && gameVersion != null && m.PackageVersion != gameVersion)
            found.Add(new(false, $"{m.Title} was made for game version {m.PackageVersion}; this is {gameVersion}. It may not work."));

        foreach (var other in others.Where(o => o.Manifest != null))
        {
            foreach (var (folder, name) in m.Loaded().Where(f => other.Manifest!.Loaded().Any(o => o.Folder == f.Folder && Same(o.Name, f.Name))))
                // Mods may share a library, as long as it is the same one.
                if (folder != ModFolder.Libs || Bytes(ModFolder.Live(folder, name))?.AsSpan().SequenceEqual(package[name]) == false)
                    found.Add(new(true, $"{other.Manifest!.Title} already has a different {name}. Remove that mod first."));
            foreach (var c in m.FileCopies!.Where(c => other.Manifest!.FileCopies!.Any(o => Same(o.Destination, c.Destination))))
                found.Add(new(true, $"{other.Manifest!.Title} already puts a file at {ModFolder.CopyTarget(c.Destination)}. Remove that mod first."));
        }

        found.AddRange(Needs(m));
        found.AddRange(Newer(m));
        return found;
    }

    private protected IEnumerable<Finding> Needs(Manifest m)
    {
        var others = List().Mods.Where(o => !Same(o.Id, m.Id)).ToList();
        foreach (var d in m.Dependencies!)
        {
            var needs = $"{m.Title} needs {d.Id}{(string.IsNullOrWhiteSpace(d.Version) ? "" : " " + d.Version)}";
            var have = others.FirstOrDefault(o => Same(o.Id, d.Id));
            if (have?.Manifest == null) yield return new(false, needs + ", which isn't installed.");
            else if (VersionRange.Contains(d.Version, have.Manifest.Version) == false)
                yield return new(false, $"{needs}; {have.Manifest.Version} is installed.");
            else if (have.State != ModState.On) yield return new(false, needs + ", which isn't on.");
        }
    }

    private protected IEnumerable<Finding> Newer(Manifest m) => Installed(m.Id) is { Manifest: { } now } && VersionRange.Compare(m.Version, now.Version) < 0
        ? [new(false, $"{m.Title} {now.Version} is installed, which is newer than {m.Version}.")] : [];

    /// <summary>The installed mods that need this one.</summary>
    public IReadOnlyList<InstalledMod> NeededBy(string id) =>
        List().Mods.Where(m => m.Manifest?.Dependencies!.Any(d => Same(d.Id, id)) == true).ToList();

    /// <summary>Installs or updates a mod. A new one is on; one that was off stays off.</summary>
    public Change? Install(ModPackage package)
    {
        var m = package.Manifest;
        KeepVersion(m.Id);
        var change = Run($"Install {m.Title} {m.Version}", () =>
        {
            if (Check(package).FirstOrDefault(f => f.Blocks) is { } no) throw new ModException(no.Text);
            var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            PlanInstall(package, files);
            return files;
        });
        KeepVersion(m.Id);
        Trim();
        return change;
    }

    private protected virtual void PlanInstall(ModPackage package, Dictionary<string, byte[]?> files)
    {
        var m = package.Manifest;
        var old = Installed(m.Id);
        var on = old?.State != ModState.Off;

        // A file the user changed since the last version, such as a settings file, stays theirs.
        var changed = (old?.Manifest?.FileCopies ?? []).Where(c => IsChanged(m.Id, c)).Select(c => ModFolder.CopyTarget(c.Destination)!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (old != null) TakeOut(old, files);

        files[ModFolder.Kept(m.Id, "mod.json")] = package.ManifestJson;
        foreach (var name in m.AllFiles()) files[ModFolder.Kept(m.Id, name)] = package[name];
        foreach (var (folder, name) in m.Loaded()) Place(files, folder, name, package[name], on);
        foreach (var c in m.FileCopies!)
        {
            var to = ModFolder.CopyTarget(c.Destination)!;
            if (!changed.Contains(to)) files[to] = package[c.Name];
        }
        SetState(files, (m.Id, on));
    }

    private protected virtual void KeepVersion(string id)
    {
        try { if (Installed(id)?.Manifest is { } m) _versions.Add(m); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // no reason to stop an installation
    }

    /// <summary>The builds of a mod that can be put back with <see cref="Install"/>, the newest first.</summary>
    public virtual IReadOnlyList<KeptVersion> Versions(string id) => Installed(id)?.Manifest is { } m ? _versions.Of(m) : [];

    /// <summary>The mods' settings files, also one that a known mod hasn't made yet.</summary>
    public IReadOnlyList<SettingsFile> SettingsFiles()
    {
        var ids = List().Mods.Select(m => m.Id).ToList();
        return Files(SettingsPlace).Where(IsSettings).Union(ids.Where(KnownSettings.All.ContainsKey).Select(id => id + ".cfg"), StringComparer.OrdinalIgnoreCase)
            .Select(f => new SettingsFile(Full(SettingsPlace + f), SettingsFile.Owner(f, ids))).ToList();
    }

    /// <summary>The folder of the .cfg files, with a / at the end.</summary>
    private protected virtual string SettingsPlace => "";

    static bool IsSettings(string file) => file.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<Profile> Profiles() => _profiles.All();

    /// <summary>Keeps which mods are on now, and their settings. A profile with the same name is replaced.</summary>
    public void SaveProfile(string name) => _profiles.Save(Now(name.Trim()));

    public void DeleteProfile(string name) => _profiles.Delete(name);

    Profile Now(string name) => new(name, List().Mods.Where(m => m.State != ModState.Off).Select(m => m.Id).ToList(),
        Files(SettingsPlace).Where(IsSettings).ToDictionary(f => f, f => Bytes(SettingsPlace + f)!));

    /// <summary>Switches every mod as it was in the profile, and puts the settings back. Mods it doesn't know go off.</summary>
    public Change? UseProfile(string name)
    {
        var p = _profiles.Get(name);
        return Run($"Use profile {p.Name}", () =>
        {
            var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            var states = new List<(string, bool?)>();
            foreach (var m in List().Mods.Where(m => m.Manifest != null))
            {
                var on = p.On.Contains(m.Id, StringComparer.OrdinalIgnoreCase);
                // One that is as it should be is left alone.
                if (m.State != (on ? ModState.On : ModState.Off)) Switch(files, m, on);
                states.Add((m.Id, on));
            }
            SetState(files, [.. states]);
            foreach (var (file, content) in p.Settings)
                if (SafePath.IsName(file) && IsSettings(file)) files[SettingsPlace + file] = content;
            return files;
        }, "Switching the mods and settings");
    }

    /// <summary>The mods a profile wants on that aren't installed.</summary>
    public IReadOnlyList<string> MissingFrom(Profile p) => p.On.Except(List().Mods.Select(m => m.Id), StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Whether the same mods are on, and whether the settings are the same too.</summary>
    public (bool Mods, bool Settings) Matches(Profile p)
    {
        var now = Now(p.Name);
        return (now.On.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(p.On),
            p.Settings.All(s => now.Settings.TryGetValue(s.Key, out var c) && c.AsSpan().SequenceEqual(s.Value)));
    }

    /// <summary>Switches a mod on or off. Switching on a broken mod also puts its missing files back.</summary>
    public Change? SetOn(string id, bool on)
    {
        var title = Installed(id)?.Manifest?.Title ?? id;
        return Run($"Switch {title} {(on ? "on" : "off")}", () =>
        {
            var m = Need(id);
            var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            Switch(files, m, on);
            SetState(files, (m.Id, on));
            return files;
        }, on ? "Moving it back into the game" : "Moving it out of the game");
    }

    private protected virtual void Switch(Dictionary<string, byte[]?> files, InstalledMod m, bool on)
    {
        var manifest = m.Manifest ?? throw new ModException($"{m.Id} can't be switched: {m.Problem}");
        foreach (var (folder, name) in manifest.Loaded())
        {
            var content = Bytes(ModFolder.Kept(m.Id, name)) ?? Bytes(ModFolder.Live(folder, name)) ?? Bytes(ModFolder.Off(folder, name));
            if (content != null) Place(files, folder, name, content, on);
            else if (on) throw new ModException($"{manifest.Title} can't be switched on: {name} is gone. Install the mod again.");
        }
    }

    /// <summary>Removes a mod. Its settings and what it keeps in its folder stay.</summary>
    public Change? Remove(string id)
    {
        var title = Installed(id)?.Manifest?.Title ?? id;
        return Run($"Remove {title}", () =>
        {
            var m = Need(id);
            var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            TakeOut(m, files);
            SetState(files, (m.Id, null));
            return files;
        });
    }

    private protected virtual void TakeOut(InstalledMod m, Dictionary<string, byte[]?> files)
    {
        var kept = Directory.GetFiles(Full("Mods/" + m.Id), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).ToList();
        // What else is there the mod made itself, such as Toppings' list of a player's items. It stays, like settings.
        var brought = (m.Manifest?.AllFiles() ?? kept.Select(f => Path.GetFileName(f)).Where(f => f.EndsWith(".so", StringComparison.OrdinalIgnoreCase)))
            .Append("mod.json").Select(f => ModFolder.Kept(m.Id, f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in kept.Where(brought.Contains)) files[file] = null;

        // Without a readable mod.json, the libraries in the mod's own folder tell which files it has in the loader's.
        var loaded = m.Manifest?.Loaded() ?? kept.Select(f => Path.GetFileName(f)).Where(f => f.EndsWith(".so", StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => new[] { (Folder: ModFolder.Early, Name: f), (Folder: ModFolder.Late, Name: f) });
        var others = List().Mods.Where(o => !Same(o.Id, m.Id)).SelectMany(o => o.Manifest?.Loaded() ?? []).ToList();
        foreach (var (folder, name) in loaded)
        {
            if (others.Any(o => o.Folder == folder && Same(o.Name, name))) continue;
            files[ModFolder.Live(folder, name)] = null;
            files[ModFolder.Off(folder, name)] = null;
        }
        foreach (var c in m.Manifest?.FileCopies ?? [])
            if (!IsChanged(m.Id, c)) files[ModFolder.CopyTarget(c.Destination)!] = null;
    }

    static void Place(Dictionary<string, byte[]?> files, string folder, string name, byte[] content, bool on)
    {
        // Libraries do nothing by themselves and another mod may use them, so they stay where they are.
        var live = on || folder == ModFolder.Libs;
        files[ModFolder.Live(folder, name)] = live ? content : null;
        files[ModFolder.Off(folder, name)] = live ? null : content;
    }

    /// <summary>Whether a file the mod brought is different now, so that it is the user's.</summary>
    bool IsChanged(string id, FileCopy c) =>
        Bytes(ModFolder.CopyTarget(c.Destination)!) is { } now
        && Bytes(ModFolder.Kept(id, c.Name)) is { } own && !now.AsSpan().SequenceEqual(own);

    InstalledMod Need(string id) => Installed(id) ?? throw new ModException($"{id} isn't installed.");

    InstalledMod? Installed(string id) => List().Mods.FirstOrDefault(m => Same(m.Id, id));

    InstalledMod ReadMod(string id)
    {
        Manifest m;
        try { m = Manifest.Parse(File.ReadAllBytes(Full(ModFolder.Kept(id, "mod.json")))); }
        catch (Exception e) when (e is ModException or IOException or UnauthorizedAccessException)
        {
            return new InstalledMod(id, null, ModState.Broken, e.Message);
        }
        var libraries = m.LibraryFiles!.Select(f => (Folder: ModFolder.Libs, Name: f)).ToList();
        var own = m.Loaded().Except(libraries).ToList();
        if (own.Count == 0) own = libraries;
        var missing = own.Where(f => !File.Exists(Full(ModFolder.Live(f.Folder, f.Name)))).ToList();
        if (own.Count > 0 && missing.Count == own.Count) return new InstalledMod(id, m, ModState.Off, null);

        missing.AddRange(libraries.Except(own).Where(f => !File.Exists(Full(ModFolder.Live(f.Folder, f.Name)))));
        if (missing.Count > 0)
            return new InstalledMod(id, m, ModState.Broken, $"{string.Join(", ", missing.Select(f => f.Name))} is missing.");
        var different = own.FirstOrDefault(f => File.Exists(Full(ModFolder.Kept(id, f.Name)))
            && !BigFile.Same(Full(ModFolder.Kept(id, f.Name)), Full(ModFolder.Live(f.Folder, f.Name))));
        return different.Name == null ? new InstalledMod(id, m, ModState.On, null)
            : new InstalledMod(id, m, ModState.Broken, $"The game loads a different build of {different.Name} than the installed one.");
    }

    private protected virtual void SetState(Dictionary<string, byte[]?> files, params (string Id, bool? On)[] changes) => files[ModFolder.State] = NewState(changes);

    /// <summary>state.json with some mods changed, or taken out if on is null. H3VR2 Mod Manager keeps this file too.</summary>
    byte[] NewState((string Id, bool? On)[] changes)
    {
        JsonObject state;
        // A damaged one is started anew. The old one is in the history.
        try { state = Bytes(ModFolder.State) is { } old ? JsonNode.Parse(old) as JsonObject ?? [] : []; }
        catch (JsonException) { state = []; }
        if (state["mods"] is not JsonObject mods) state["mods"] = mods = [];
        foreach (var (id, on) in changes)
        {
            if (on == null) { mods.Remove(id); continue; }
            if (mods[id] is not JsonObject mod) mods[id] = mod = new JsonObject { ["dependency"] = false };
            mod["enabled"] = on.Value;
        }
        using var to = new MemoryStream();
        using (var json = new Utf8JsonWriter(to, new JsonWriterOptions { Indented = true })) state.WriteTo(json);
        return to.ToArray();
    }

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private protected string Full(string path) => Path.Combine(Root, path.Replace('/', Path.DirectorySeparatorChar));

    byte[]? Bytes(string path) => File.Exists(Full(path)) ? File.ReadAllBytes(Full(path)) : null;

    IEnumerable<string> Folders(string path) =>
        Directory.Exists(Full(path)) ? Directory.GetDirectories(Full(path)).Select(f => Path.GetFileName(f)) : [];

    IEnumerable<string> Files(string path) =>
        Directory.Exists(Full(path)) ? Directory.GetFiles(Full(path)).Select(f => Path.GetFileName(f)) : [];
}
