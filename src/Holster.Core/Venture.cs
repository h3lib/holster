using System.Diagnostics;
using System.Text.Json;

namespace Holster;

/// <summary>What runs the game. The official PC version gets a line here once it exists.</summary>
public enum Platform { Venture, Retubed }

/// <summary>Installed is Holster's own; Other is that of H3VR2 Mod Manager or RETUBED, which work as well. Off: RETUBED starts without mods.</summary>
public enum LoaderState { Missing, Installed, Outdated, Other, Off, Unknown }

/// <summary>One copy of the game on this PC. Venture keeps a folder for each version.</summary>
public sealed record GameCopy(string Folder, string Version, LoaderState Loader, IReadOnlyList<DataFolder> Data, Platform Platform = Platform.Venture)
{
    public string Title => $"{(Platform == Platform.Retubed ? "RETUBED" : "H3VR2")} {Version}".TrimEnd();
    public string Name => Path.GetFileName(Folder);
    public bool LoadsMods => Loader is LoaderState.Installed or LoaderState.Outdated or LoaderState.Other;
}

/// <summary>What one account has for one copy of the game: its saves, settings and mods.</summary>
public sealed record DataFolder(string Folder, string Account, Platform Platform = Platform.Venture)
{
    public string Name => Path.GetFileName(Folder);
    public string ModData => Platform == Platform.Retubed ? Path.Combine(Folder, "mods", "BepInEx") : Path.Combine(Folder, "external", "ModData", ModFolder.Package);
    /// <summary>Where the mods' .cfg files are.</summary>
    public string Settings => Platform == Platform.Retubed ? Path.Combine(ModData, "config", "H3Lib") : ModData;
    /// <summary>The saves are somewhere below it.</summary>
    public string SaveFolder { get; init; } = Folder;
}

/// <param name="OtherData">Data folders that belong to no copy of the game found here, such as those of a deleted version.</param>
/// <param name="Problems">What couldn't be read, in words for the user.</param>
public sealed record Found(IReadOnlyList<GameCopy> Games, IReadOnlyList<DataFolder> OtherData, IReadOnlyList<string> Problems);

/// <summary>Finds the game's copies and their data in Venture's folders. Only reads.</summary>
public static class Venture
{
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Venture");

    /// <param name="moreLibraries">Folders the user picked, besides those in Venture's settings.</param>
    public static Found Find(string root, IEnumerable<string>? moreLibraries = null)
    {
        var problems = new List<string>();
        var data = DataFolders(root, problems);
        var games = new List<GameCopy>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in Libraries(root, problems).Concat(moreLibraries ?? []))
        {
            foreach (var entry in Folders(Path.Combine(library, ModFolder.Package), problems))
            {
                // Venture can have a second name for a copy, a junction such as 200596 for 200596-29264862279860745.
                var folder = RealPath(entry);
                if (!seen.Add(folder)) continue;
                var apk = Path.Combine(folder, ModFolder.Package + ".apk");
                if (!File.Exists(apk)) continue;   // a download that isn't finished
                var name = Path.GetFileName(folder);
                games.Add(new GameCopy(folder, ReadVersion(folder) ?? name, GameFile.Read(folder),
                    data.Where(d => d.Name.Equals($"{ModFolder.Package}@{name}", StringComparison.OrdinalIgnoreCase)).ToList()));
            }
        }
        return new Found(
            games.OrderByDescending(g => g.Version, StringComparer.Ordinal).ToList(),
            data.Except(games.SelectMany(g => g.Data)).ToList(), problems);
    }

    /// <summary>The library a picked folder is in: itself, or up to two above it. Null if the game isn't there.</summary>
    public static string? LibraryOf(string folder)
    {
        string? at = Path.TrimEndingDirectorySeparator(folder);
        for (var i = 0; i < 3 && at != null; i++, at = Path.GetDirectoryName(at))
            if (Directory.Exists(Path.Combine(at, ModFolder.Package))) return at;
        return null;
    }

    static string Programs => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Venture");

    /// <summary>The program with its window, which starts the games too.</summary>
    public static string Program => Path.Combine(Programs, "venture.exe");

    /// <summary>The program that has the game's network connections.</summary>
    public static string Runtime => Path.Combine(Programs, "venture-runtime.exe");

    /// <summary>Starts this copy of the game, as Venture's own shortcuts do.</summary>
    public static void Start(GameCopy game)
    {
        if (!File.Exists(Program)) throw new ModException("Venture isn’t in its usual folder, so start the game from there yourself.");
        Launch(new ProcessStartInfo(Program) { ArgumentList = { "--launch", LaunchName(game.Folder) }, WorkingDirectory = Programs });
    }

    /// <summary>Venture says nothing on the screen if it can't start a game: it ends within a second, with an error code.</summary>
    internal static void Launch(ProcessStartInfo venture)
    {
        using var started = Process.Start(venture);
        if (started != null && started.WaitForExit(5000) && started.ExitCode != 0)
            throw new ModException("Venture couldn’t start the game. Start it from Venture itself.");
    }

    /// <summary>Venture keeps the newest copy under the package's name, and older or chosen ones under that of their folder too.</summary>
    internal static string LaunchName(string folder)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "plan.json")));
            return json.RootElement.TryGetProperty("pinned", out var p) && p.ValueKind == JsonValueKind.True
                ? $"{ModFolder.Package}@{Path.GetFileName(folder)}" : ModFolder.Package;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            throw new ModException($"This copy of the game can’t be read: {e.Message}", e);
        }
    }

    static IEnumerable<string> Libraries(string root, List<string> problems)
    {
        var found = new List<string> { Path.Combine(root, "games") };
        var settings = Path.Combine(root, "settings.json");
        if (!File.Exists(settings)) return found;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(settings));
            if (json.RootElement.TryGetProperty("gamesDirectory", out var one) && one.ValueKind == JsonValueKind.String)
                found.Add(one.GetString()!);
            if (json.RootElement.TryGetProperty("libraryFolders", out var many) && many.ValueKind == JsonValueKind.Array)
                found.AddRange(many.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.String).Select(f => f.GetString()!));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            problems.Add($"Venture's settings can't be read, so games in other folders may be missing: {e.Message}");
        }
        return found.Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    static List<DataFolder> DataFolders(string root, List<string> problems) =>
        Folders(Path.Combine(root, "data", "users"), problems)
            .SelectMany(account => Folders(account, problems).Select(f => new DataFolder(f, Path.GetFileName(account))))
            .Where(d => d.Name.Equals(ModFolder.Package, StringComparison.OrdinalIgnoreCase)
                || d.Name.StartsWith(ModFolder.Package + "@", StringComparison.OrdinalIgnoreCase))
            .ToList();

    static string[] Folders(string path, List<string> problems)
    {
        try { return Directory.Exists(path) ? Directory.GetDirectories(path) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problems.Add($"{path} can't be read: {e.Message}");
            return [];
        }
    }

    static string RealPath(string folder)
    {
        try { return new DirectoryInfo(folder).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? Path.GetFullPath(folder); }
        catch (IOException) { return folder; }
    }

    static string? ReadVersion(string folder)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "plan.json")));
            return json.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }
}
