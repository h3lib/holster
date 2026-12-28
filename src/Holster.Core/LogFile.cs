using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Holster;

/// <summary>Puts the logs into one zip to give to a mod's author. It stays on this PC; names and addresses are taken out.</summary>
public static partial class LogFile
{
    const int Most = 8 * 1024 * 1024;

    /// <returns>The names of the files in it.</returns>
    public static IReadOnlyList<string> Write(string to, string ventureRoot, DataFolder data, GameCopy? game, ModList mods)
    {
        var secrets = Secrets(data);
        var files = data.Platform == Platform.Retubed
            ? Newest(data.ModData, "LogOutput.log", 1).Concat(Newest(Path.Combine(data.Folder, "game", "logs"), "player_*.log", 3)).ToList()
            : Newest(Path.Combine(data.Folder, "external-data", "files", "h3mp2"), "*.log", 2)
            .Concat(Newest(Path.Combine(data.Folder, "external-data", "files", "holster"), "*.log", 1))
            .Concat(Newest(Path.Combine(data.Folder, "external-data", "files", "Logs"), "*.txt", 3))
            .Concat(Newest(Path.Combine(data.Folder, "external-data", "files"), "tombstone_??", 3))
            .Concat(Newest(Path.Combine(ventureRoot, "logs"), "runtime-" + ModFolder.Package + "*.log", 4)).ToList();
        try
        {
            var texts = files.Select(f => (Name: Path.GetFileName(f), Text: Tail(f))).ToList();
            // The game logs account numbers next to their name once, and maybe without it elsewhere.
            secrets.AddRange(texts.SelectMany(t => AccountNumber().Matches(t.Text)).Select(m => m.Groups[1].Value).Distinct());
            using var zip = new ZipArchive(File.Create(to), ZipArchiveMode.Create);
            Add("mods.txt", Overview(game, mods));
            foreach (var (name, text) in texts) Add(name, Clean(text, secrets));
            return texts.Select(t => t.Name).Prepend("mods.txt").ToList();

            void Add(string name, string text)
            {
                using var entry = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                entry.Write(text);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModException("The logs can’t be collected: " + e.Message, e);
        }
    }

    static string Overview(GameCopy? game, ModList mods)
    {
        var text = new StringBuilder($"Game {game?.Title ?? "unknown"} ({game?.Name}), loader {game?.Loader.ToString() ?? "unknown"}\n\n");
        foreach (var m in mods.Mods) text.Append($"{m.State,-7} {m.Id} {m.Manifest?.Version} {m.Problem}\n");
        foreach (var f in mods.LooseFiles) text.Append($"no mod  {f}\n");
        return text.ToString();
    }

    static IEnumerable<string> Newest(string folder, string pattern, int count) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, pattern).OrderByDescending(File.GetLastWriteTimeUtc).Take(count) : [];

    /// <summary>The end is where it went wrong.</summary>
    static string Tail(string file)
    {
        using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (from.Length > Most) from.Seek(-Most, SeekOrigin.End);
        using var reader = new StreamReader(from, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    static List<string> Secrets(DataFolder data)
    {
        var found = new List<string> { data.Account, Environment.UserName, Environment.MachineName };
        if (Directory.Exists(data.Settings))
            foreach (var f in Directory.GetFiles(data.Settings, "*.cfg"))
                found.AddRange(new SettingsFile(f, null).Read().Where(s => PrivateKey().IsMatch(s.Key)).Select(s => s.Value));
        // A very short one would be found everywhere.
        return found.Where(s => s.Length >= 3).Distinct().OrderByDescending(s => s.Length).ToList();
    }

    internal static string Clean(string text, IEnumerable<string> secrets)
    {
        foreach (var s in secrets) text = Regex.Replace(text, $@"(?<![\p{{L}}\d]){Regex.Escape(s)}(?![\p{{L}}\d])", "<private>", RegexOptions.IgnoreCase);
        text = Email().Replace(text, "<email>");
        text = Token().Replace(text, "$1<secret>");
        return Address().Replace(text, "<address>");
    }

    [GeneratedRegex("^(nick|name|nickname|callsign|user|username|player|ip|host|address|server|password|pass|token|key)$", RegexOptions.IgnoreCase)]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"(?:user|oculus|meta|account|player|profile|org(?:_?scoped)?)_?-?id[""']?\s*[:=]\s*[""']?([\w-]{6,})", RegexOptions.IgnoreCase)]
    private static partial Regex AccountNumber();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)*\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"((?:token|secret|password|authorization|bearer|api[_-]?key)[""']?\s*[:= ]\s*[""']?(?:bearer\s+)?)[\w.~+/=-]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex Token();

    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b|\b(?:[0-9a-f]{1,4}:){4,7}[0-9a-f]{1,4}\b|\b[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*::[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*\b", RegexOptions.IgnoreCase)]
    private static partial Regex Address();
}
