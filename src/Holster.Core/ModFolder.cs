namespace Holster;

/// <summary>Where things are below the game's ModData folder. All paths here use / and are relative to it.</summary>
static class ModFolder
{
    public const string Package = "com.rustltd.h3vr2";
    public const string Early = "early_mods", Late = "mods", Libs = "libs";
    public const string State = "Mods/state.json";

    public static string Kept(string id, string file) => $"Mods/{id}/{file}";
    public static string Live(string folder, string file) => $"Modloader/{folder}/{file}";

    /// <summary>Where MODR, the vendo app, puts the files of a mod that is off. The loader doesn't look there.</summary>
    public static string Off(string folder, string file) => $"Modloader/off/{folder}/{file}";

    static readonly string[] Roots =
        [$"/sdcard/ModData/{Package}/", $"/storage/emulated/0/ModData/{Package}/"];

    /// <summary>A file copy's place below ModData, or null if it isn't allowed: outside it, or among the mods themselves.</summary>
    public static string? CopyTarget(string? destination)
    {
        var root = Roots.FirstOrDefault(r => destination?.StartsWith(r, StringComparison.Ordinal) == true);
        if (root == null) return null;
        var path = destination![root.Length..];
        if (!SafePath.IsRelative(path)) return null;
        var first = path.Split('/')[0];
        return first.Equals("Mods", StringComparison.OrdinalIgnoreCase) || first.Equals("Modloader", StringComparison.OrdinalIgnoreCase)
            ? null : path;
    }
}
