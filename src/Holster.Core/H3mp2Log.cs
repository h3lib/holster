using System.Text;
using System.Text.RegularExpressions;

namespace Holster;

/// <param name="Connected">In a session: joined someone's, or hosting one.</param>
/// <param name="Players">Everybody, with yourself.</param>
/// <param name="Others">The names of the others, as far as the log has them.</param>
public sealed record SessionStatus(bool Connected, int Players, IReadOnlyList<string> Others);

/// <summary>Who is in the session, from the line H3MP2 writes into the game's log every ten seconds. Seen with 1.0.1.</summary>
public static partial class H3mp2Log
{
    const int Enough = 256 * 1024;

    /// <summary>Null if the newest log says nothing about it.</summary>
    public static SessionStatus? Read(string ventureRoot)
    {
        try
        {
            var logs = new DirectoryInfo(Path.Combine(ventureRoot, "logs"));
            if (!logs.Exists || logs.GetFiles($"runtime-{ModFolder.Package}*.log").Where(f => !f.Name.Contains(".prev.") && !f.Name.Contains(".console."))
                .MaxBy(f => f.LastWriteTimeUtc) is not { } newest) return null;
            using var from = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (from.Length > Enough) from.Seek(-Enough, SeekOrigin.End);
            using var reader = new StreamReader(from, Encoding.UTF8);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static SessionStatus? Parse(string log)
    {
        if (Status().Matches(log).LastOrDefault() is not { } last) return null;
        var others = Player().Matches(log, last.Index).Select(m => m.Groups[1].Value).Distinct().ToList();
        return new SessionStatus(last.Groups["state"].Value == "подключён", int.TryParse(last.Groups["count"].Value, out var n) ? n : 0, others);
    }

    [GeneratedRegex(@"\[H3MP2\] статус: (?<state>[^,\n]+),(?: я=\d+, игроков (?<count>\d{1,4}))?")]
    private static partial Regex Status();

    [GeneratedRegex(@"\[H3MP2\]\s+игрок \d+ «([^»\n]{1,64})»: голова")]
    private static partial Regex Player();
}
