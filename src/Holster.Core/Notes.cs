using System.Text.RegularExpressions;

namespace Holster;

/// <param name="Level">0 for a point, 1 for one below it, and so on. -1 for a line that is no point.</param>
public sealed record NoteLine(string Text, bool IsHeading = false, int Level = -1);

/// <summary>What changed in a version, from the text of its release on GitHub. Only the simple marks those use.</summary>
public static class Notes
{
    /// <summary>These are for the page on GitHub, where someone decides whether to get it.</summary>
    static readonly string[] LeftOut = ["Install", "Tested", "Not tried yet", "SHA-256"];

    public static IReadOnlyList<NoteLine> Read(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd()).ToList();
        // The first few had no headings, and began with what changed.
        if (!lines.Any(IsHeading)) return lines.TakeWhile(l => l != "").Select(Line).ToList();

        var shown = new List<NoteLine>();
        var skips = false;
        foreach (var line in lines.Where(l => l != ""))
        {
            if (IsHeading(line) || line.StartsWith("SHA-256")) skips = LeftOut.Any(Plain(line).StartsWith);
            if (!skips) shown.Add(Line(line));
        }
        return shown;
    }

    static bool IsHeading(string line) => line.StartsWith('#') || line.Length > 4 && line.StartsWith("**") && line.IndexOf("**", 2) == line.Length - 2;

    static NoteLine Line(string line)
    {
        if (IsHeading(line)) return new(Plain(line), IsHeading: true);
        var text = line.TrimStart();
        return text.StartsWith("- ") ? new(Plain(text[2..]), Level: (line.Length - text.Length) / 2) : new(Plain(text));
    }

    /// <summary>Of a link, only its text stays.</summary>
    static string Plain(string text) => Regex.Replace(text, @"\[([^\]]+)\]\([^)]+\)", "$1").TrimStart('#').Replace("**", "").Replace("`", "").Trim();
}
