using System.Text;
using System.Text.RegularExpressions;

namespace Holster;

/// <summary>A mod's .cfg file. It is read again before every change, since the mod may write it too, and only the value
/// is replaced: comments, spacing and line ends stay as they are. This works while the game runs.</summary>
/// <param name="ModId">The mod it belongs to, or null if none of the installed ones fits.</param>
public sealed partial record SettingsFile(string Path, string? ModId)
{
    static readonly UTF8Encoding Utf8 = new(false, throwOnInvalidBytes: true);

    public string Name => System.IO.Path.GetFileName(Path);
    string BaseName => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>Whether the mod is known to notice a change while the game runs.</summary>
    public bool IsLive => KnownSettings.All.ContainsKey(BaseName);

    /// <param name="modVersion">Settings that a known mod has only since a later version are left out.</param>
    public IReadOnlyList<Setting> Read(string? modVersion = null)
    {
        var known = KnownSettings.All.GetValueOrDefault(BaseName) ?? [];
        var found = new Dictionary<string, Setting>();
        foreach (var line in Lines(out _))
            if (LinePattern().Match(line) is { Success: true } m)
                // The last line wins when a key is there twice.
                found[m.Groups["key"].Value] = Setting.Of(m.Groups["key"].Value, m.Groups["value"].Value,
                    m.Groups["comment"].Value.TrimStart(' ', '\t', '#').TrimEnd(), known.FirstOrDefault(k => k.Key == m.Groups["key"].Value));
        // The known ones in their own order, also those the file doesn't have.
        var ordered = new List<Setting>();
        foreach (var k in known)
            if (found.Remove(k.Key, out var s)) ordered.Add(s);
            else if (k.Default != null && (k.Since == null || modVersion != null && VersionRange.Compare(modVersion, k.Since) >= 0))
                ordered.Add(Setting.Of(k.Key, k.Default, "", k) with { InFile = false });
        return [.. ordered, .. found.Values];
    }

    public void Set(string key, string value)
    {
        try
        {
            var lines = Lines(out var encoding);
            var at = Array.FindLastIndex(lines, l => LinePattern().Match(l) is { Success: true } m && m.Groups["key"].Value == key);
            if (at >= 0)
            {
                var old = LinePattern().Match(lines[at]).Groups["value"];
                lines[at] = lines[at][..old.Index] + value + lines[at][(old.Index + old.Length)..];
            }
            else
            {
                var end = lines.Length > 1 && lines[0].EndsWith('\r') ? "\r" : "";
                // The text after the last line end is empty if the file ends as it should.
                lines = lines[^1].Length == 0 ? [.. lines[..^1], $"{key}={value}{end}", ""] : [.. lines[..^1], lines[^1] + end, $"{key}={value}{end}", ""];
            }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            // Written beside it first, so that a crash can't leave half a file.
            File.WriteAllBytes(Path + ".holster-new", encoding.GetBytes(string.Join('\n', lines)));
            File.Move(Path + ".holster-new", Path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModException($"{Name} can't be changed: {e.Message}", e);
        }
    }

    string[] Lines(out Encoding encoding)
    {
        encoding = Utf8;
        if (!File.Exists(Path)) return [""];
        var bytes = File.ReadAllBytes(Path);
        try { return Utf8.GetString(bytes).Split('\n'); }
        catch (DecoderFallbackException)
        {
            // Some old encoding. This one gives every byte back as it was.
            encoding = Encoding.Latin1;
            return encoding.GetString(bytes).Split('\n');
        }
    }

    /// <summary>Which mod a file is for: the one with its name, or with the longest name that one of them begins with,
    /// as in testr-app.cfg for testr and modr.cfg for modrcs.</summary>
    internal static string? Owner(string file, IEnumerable<string> ids)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(file);
        const StringComparison any = StringComparison.OrdinalIgnoreCase;
        return ids.Where(id => id.Equals(name, any) || id.Length >= 3 && name.StartsWith(id, any) && !char.IsLetterOrDigit(name[id.Length])
                || name.Length >= 3 && id.StartsWith(name, any))
            .OrderByDescending(id => id.Equals(name, any)).ThenByDescending(id => id.Length).FirstOrDefault();
    }

    // key = value   # comment
    [GeneratedRegex(@"^[\s\uFEFF]*(?<key>[^\s#;=\[][^=]*?)\s*=[ \t]*(?<value>.*?)(?<comment>[ \t]+#.*)?\s*$")]
    private static partial Regex LinePattern();
}
