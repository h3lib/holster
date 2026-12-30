using System.Diagnostics;
using System.Text.Json;

namespace Holster;

/// <summary>Finds RETUBED, H3VR2 rebuilt for Windows. It can be in any folder, so the user picks it or has it open once. Only reads.</summary>
public static class Retubed
{
    /// <summary>Where every RETUBED on this PC keeps its saves.</summary>
    public static string DefaultSaves => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "AppData", "LocalLow", "RETUBED", "RETUBED");

    /// <summary>What Venture has, and RETUBED in those of the folders where it is.</summary>
    public static Found AddTo(Found venture, IEnumerable<string> folders, string? saves = null)
    {
        var games = folders.Where(IsHere).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).Select(f => Read(f, saves ?? DefaultSaves));
        return venture with { Games = [.. venture.Games, .. games] };
    }

    /// <summary>RETUBED's folder that a picked one belongs to: itself, the one in it, or up to three above it. Null if it isn't there.</summary>
    public static string? FolderOf(string folder)
    {
        string? at = Path.TrimEndingDirectorySeparator(folder);
        if (IsHere(Path.Combine(at, "app"))) return Path.Combine(at, "app");
        for (var i = 0; i < 4 && at != null; i++, at = Path.GetDirectoryName(at))
            if (IsHere(at)) return at;
        return null;
    }

    /// <summary>The folders of those that are open now.</summary>
    public static IReadOnlyList<string> Open() => Paths().Select(p => FolderOf(Path.GetDirectoryName(p)!)).OfType<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The game's program has the same name as the window that starts it.</summary>
    public static bool GameIsRunning() => Paths().Any(IsGame);

    static bool IsGame(string path) => Path.GetFileName(Path.GetDirectoryName(path)) == "game";

    internal static bool IsGame(Process p) => PathOf(p) is { } path && IsGame(path);

    /// <summary>The program with its window.</summary>
    public static string Program(GameCopy game) => Path.Combine(game.Folder, "RETUBED.exe");

    /// <summary>Opens its window. Play there looks for the headset before it starts the game, so Holster leaves that to it.</summary>
    public static void OpenWindow(GameCopy game) => Programs.Start(Program(game), [], game.Folder);

    static bool IsHere(string folder) => File.Exists(Path.Combine(folder, "RETUBED.exe")) && File.Exists(Path.Combine(folder, "app", "release.json"));

    static GameCopy Read(string folder, string saves)
    {
        var data = Path.Combine(folder, "recompdata");
        var hasMods = Directory.Exists(Path.Combine(data, "mods", "BepInEx", "core"));
        var on = Property(Path.Combine(data, "mods", "mods.json"), "on") is { ValueKind: JsonValueKind.True };
        var version = Property(Path.Combine(folder, "app", "release.json"), "version") is { ValueKind: JsonValueKind.String } v ? v.GetString()! : "";
        return new GameCopy(folder, version, hasMods && on ? LoaderState.Other : LoaderState.Off,
            hasMods ? [new DataFolder(data, "", Platform.Retubed) { SaveFolder = saves }] : [], Platform.Retubed);
    }

    static JsonElement? Property(string file, string name)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(file));
            return json.RootElement.TryGetProperty(name, out var p) ? p.Clone() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    static List<string> Paths()
    {
        var found = new List<string>();
        foreach (var p in Process.GetProcessesByName("RETUBED"))
            using (p)
                if (PathOf(p) is { } file) found.Add(file);
        return found;
    }

    static string? PathOf(Process p)
    {
        try { return p.MainModule?.FileName; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }   // it just ended, or isn't ours to see
    }
}
