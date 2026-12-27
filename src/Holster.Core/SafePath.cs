namespace Holster;

/// <summary>Names in a mod come from strangers. Only plain names may become paths.</summary>
static class SafePath
{
    static readonly char[] Bad = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    static readonly HashSet<string> Reserved = new(
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })],
        StringComparer.OrdinalIgnoreCase);

    public static bool IsName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 120
        && name.IndexOfAny(Bad) < 0 && !name.Any(char.IsControl)
        && !name.StartsWith(' ') && !name.EndsWith(' ') && !name.EndsWith('.')
        && !Reserved.Contains(name.Split('.')[0].TrimEnd());

    /// <summary>A path of plain names below some folder, with / between them.</summary>
    public static bool IsRelative(string? path) => path != null && path.Split('/').All(IsName);
}
