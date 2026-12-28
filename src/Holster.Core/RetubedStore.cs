using System.Diagnostics;

namespace Holster;

/// <summary>
/// The mods that H3Lib runs in RETUBED, and H3Lib itself. BepInEx reads everything below plugins, and a mod is one .qmod there.
/// Other BepInEx mods are left to RETUBED's own Mods page.
/// </summary>
sealed class RetubedStore(DataFolder data, string historyFolder, Func<bool>? gameIsRunning) : ModStore(data, historyFolder, gameIsRunning)
{
    public const string Library = "h3lib", Plugin = "H3Lib.PC.dll";
    const string On = "plugins/", Off = "holster/off/", TurnedOff = "disabled/";
    /// <summary>The name RETUBED's Mods page gives it too.</summary>
    const string LibraryFolder = "H3Lib-H3Lib";

    /// <param name="Files">Below BepInEx. A mod has one for each copy, the newest first; H3Lib has all of its own.</param>
    sealed record Entry(string Id, Manifest? Manifest, bool IsOn, IReadOnlyList<string> Files, string? Problem);

    private protected override string SettingsPlace => "config/H3Lib/";

    public override ModList List() => new(Scan().Select(e => new InstalledMod(e.Id, e.Manifest,
        e.Problem != null ? ModState.Broken : e.IsOn ? ModState.On : ModState.Off, e.Problem))
        .OrderBy(m => m.Manifest?.Title ?? m.Id, StringComparer.CurrentCultureIgnoreCase).ToList(), []);

    List<Entry> Scan()
    {
        var mods = new[] { On, Off }.SelectMany(place => Below(place).Where(f => f.EndsWith(".qmod", StringComparison.OrdinalIgnoreCase))
            .Select(f => (File: f, IsOn: place == On))).Select(f =>
            {
                try { return (f.File, f.IsOn, Manifest: (Manifest?)ModPackage.ReadManifest(Full(f.File)), Problem: (string?)null); }
                catch (ModException e) { return (f.File, f.IsOn, null, e.Message); }
            });
        var found = mods.GroupBy(m => m.Manifest?.Id ?? Path.GetFileNameWithoutExtension(m.File), StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var all = g.OrderByDescending(m => m.IsOn).ThenByDescending(m => File.GetLastWriteTimeUtc(Full(m.File))).ToList();
            return new Entry(g.Key, all[0].Manifest, all[0].IsOn, all.Select(m => m.File).ToList(), all[0].Problem
                ?? (all[0].Manifest is { } m && !RunsHere(m) ? "It only works in the Quest version, so it does nothing here."
                    : all.Count > 1 ? "It is installed more than once. Repair keeps the newest." : null));
        }).Where(e => !e.Id.Equals(Library, StringComparison.OrdinalIgnoreCase)).ToList();
        if (ReadLibrary() is { } library) found.Add(library);
        return found;
    }

    Entry? ReadLibrary()
    {
        var at = new[] { On, TurnedOff }.SelectMany(place => Below(place).Where(f => Path.GetFileName(f).Equals(Plugin, StringComparison.OrdinalIgnoreCase))).FirstOrDefault();
        if (at == null) return null;
        var folder = at[..^Plugin.Length];
        var files = Below(folder).Where(f => !f.EndsWith(".qmod", StringComparison.OrdinalIgnoreCase)
            // Loose in plugins, only what is surely its own.
            && (folder != On || f[On.Length..].Split('/')[0].ToLowerInvariant() is "h3lib.pc.dll" or "h3lib.dll" or "dotnet")).ToList();
        var missing = new[] { "H3Lib.dll", "dotnet/coreclr.dll" }.Where(f => !File.Exists(Full(folder + f))).ToList();
        var version = missing.Contains("H3Lib.dll") ? "" : FileVersionInfo.GetVersionInfo(Full(folder + "H3Lib.dll")) is { FileVersion: not null } v
            ? $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}" : "";
        return new Entry(Library, LibraryManifest(version), folder.StartsWith(On), files,
            missing.Count == 0 ? null : $"{string.Join(", ", missing)} is missing. Add H3Lib’s .zip again.");
    }

    internal static Manifest LibraryManifest(string version) => new()
    {
        Id = Library, Name = "H3Lib", Version = version, Author = "H3Lib", Description = "Runs the other mods in RETUBED.",
        ModFiles = [], LateModFiles = [], LibraryFiles = [], Dependencies = [], FileCopies = [],
    };

    static bool RunsHere(Manifest m) => m.Dependencies!.Any(d => d.Id.Equals(Library, StringComparison.OrdinalIgnoreCase));

    public override IReadOnlyList<Finding> Check(ModPackage package, string? gameVersion = null)
    {
        var m = package.Manifest;
        if (package.IsForRetubed) return Newer(m).ToList();
        if (m.Id.Equals(Library, StringComparison.OrdinalIgnoreCase))
            return [new(true, "This is H3Lib for the Quest version. RETUBED needs the .zip from the same page, H3Lib-H3Lib-<version>.zip.")];
        if (m.PackageId != null && m.PackageId != ModFolder.Package) return [new(true, $"{m.Title} is for another game ({m.PackageId}).")];
        if (!RunsHere(m)) return [new(true, $"{m.Title} only works in the Quest version. RETUBED runs mods that are made with the shared H3Lib.")];
        var found = Needs(m).Concat(Newer(m)).ToList();
        if (m.FileCopies!.Count > 0) found.Add(new(false, $"{m.Title} brings files of its own, which don’t get to it in RETUBED. It may not work."));
        return found;
    }

    private protected override void PlanInstall(ModPackage package, Dictionary<string, byte[]?> files)
    {
        var old = Scan().FirstOrDefault(e => e.Id.Equals(package.Manifest.Id, StringComparison.OrdinalIgnoreCase));
        foreach (var f in old?.Files ?? []) files[f] = null;
        var on = old?.IsOn ?? true;
        if (package.IsForRetubed)
        {
            var folder = old == null ? "" : old.Files.First(f => f.EndsWith("/" + Plugin, StringComparison.OrdinalIgnoreCase))[..^Plugin.Length];
            if (folder is "" or On) folder = on ? $"{On}{LibraryFolder}/" : $"{TurnedOff}{LibraryFolder}/plugins/{LibraryFolder}/";
            foreach (var (name, content) in package.Files) files[folder + name] = content;
        }
        else files[old?.Files[0] ?? $"{(on ? On : Off)}{package.Manifest.Id}.qmod"] = package.Whole();
    }

    private protected override void Switch(Dictionary<string, byte[]?> files, InstalledMod mod, bool on)
    {
        var e = Scan().First(x => x.Id == mod.Id);
        if (e.Manifest == null) throw new ModException($"{e.Id} can't be switched: {e.Problem}");
        if (on && (e.Id == Library ? e.Problem != null : !RunsHere(e.Manifest))) throw new ModException($"{e.Manifest.Title} can’t be switched on. {e.Problem}");
        foreach (var f in e.Files) files[f] = null;
        foreach (var f in e.Id == Library ? e.Files : e.Files.Take(1)) files[e.IsOn == on ? f : e.Id == Library ? MovedLibrary(f, on) : MovedMod(f, on)] = File.ReadAllBytes(Full(f));
    }

    static string MovedMod(string file, bool on) => on ? On + file[Off.Length..] : Off + file[On.Length..];

    /// <summary>RETUBED's Mods page puts a plugin that is off in disabled\(its name)\plugins, so it sees this one there too.</summary>
    static string MovedLibrary(string file, bool on)
    {
        if (on) return string.Join('/', file.Split('/').Skip(2));
        var parts = file.Split('/');
        return $"{TurnedOff}{(parts.Length > 2 && parts[1] != "dotnet" ? parts[1] : LibraryFolder)}/{file}";
    }

    private protected override void TakeOut(InstalledMod mod, Dictionary<string, byte[]?> files)
    {
        foreach (var f in Scan().First(x => x.Id == mod.Id).Files) files[f] = null;
    }

    /// <summary>The files say it all here.</summary>
    private protected override void SetState(Dictionary<string, byte[]?> files, params (string Id, bool? On)[] changes) { }

    private protected override void KeepVersion(string id)
    {
        if (FileOf(id) is { } file) Kept.Add(id, file);
    }

    public override IReadOnlyList<KeptVersion> Versions(string id) => FileOf(id) is { } file ? Kept.Of(id, file) : [];

    string? FileOf(string id) => id.Equals(Library, StringComparison.OrdinalIgnoreCase) ? null
        : Scan().FirstOrDefault(e => e.Manifest != null && e.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } e ? Full(e.Files[0]) : null;

    IEnumerable<string> Below(string place) => !Directory.Exists(Full(place)) ? []
        : Directory.GetFiles(Full(place), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/'));
}
