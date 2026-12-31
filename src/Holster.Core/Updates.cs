using System.Security.Cryptography;
using System.Text.Json;

namespace Holster;

/// <param name="Setup">Where its installer is, or null if it has none that can be checked.</param>
/// <param name="Sha256">What GitHub says the installer's hash is.</param>
public sealed record Release(string Version, string Page, string? Setup = null, string? Sha256 = null)
{
    public string Notes { get; init; } = "";
    public DateTimeOffset? Date { get; init; }
}

/// <summary>Newer versions of Holster, from its page on GitHub. Sends nothing but the question.</summary>
public static class Updates
{
    public const string Page = "https://github.com/h3lib/holster";
    const string List = "https://api.github.com/repos/h3lib/holster/releases?per_page=20";
    const int MaxSetup = 200 << 20;
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>The newest one, or null if there is none newer than this.</summary>
    public static Release? Newest(IEnumerable<Release> all, string current) => all.FirstOrDefault(r => VersionRange.Compare(r.Version, current) > 0);

    /// <summary>The last versions, the newest first.</summary>
    public static async Task<IReadOnlyList<Release>> All(HttpClient http)
    {
        try
        {
            using var stop = new CancellationTokenSource(Patience);
            using var answer = await Get(http, List, stop.Token);
            using var json = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(stop.Token));
            var all = new List<Release>();
            foreach (var r in json.RootElement.EnumerateArray())
            {
                var version = r.GetProperty("tag_name").GetString()!.TrimStart('v');
                // All of Holster's are marked as early ones so far, so that mark says nothing. A dash in the version does.
                if (r.GetProperty("draft").GetBoolean() || version.Contains('-')) continue;
                all.Add(Read(r, version) with
                {
                    Notes = r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                    Date = r.TryGetProperty("published_at", out var d) && d.TryGetDateTimeOffset(out var date) ? date : null,
                });
            }
            all.Sort((a, b) => VersionRange.Compare(b.Version, a.Version) ?? 0);
            return all;
        }
        catch (Exception e) when (IsTrouble(e)) { throw new ModException($"GitHub can’t be reached: {e.Message}", e); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { throw new ModException("GitHub’s answer can’t be read.", e); }
    }

    static Release Read(JsonElement r, string version)
    {
        var page = $"{Page}/releases/tag/v{version}";
        foreach (var a in r.GetProperty("assets").EnumerateArray())
        {
            if (a.GetProperty("name").GetString() != $"Holster-{version}-setup.exe") continue;
            var from = a.GetProperty("browser_download_url").GetString()!;
            if (from.StartsWith($"{Page}/releases/download/", StringComparison.Ordinal) && a.TryGetProperty("digest", out var d) && d.GetString() is { } digest && digest.StartsWith("sha256:"))
                return new(version, page, from, digest[7..]);
        }
        return new(version, page);
    }

    /// <summary>Gets the installer, and gives its path if it is what GitHub says it is.</summary>
    public static async Task<string> Download(HttpClient http, Release release, string folder)
    {
        var what = $"Downloading Holster {release.Version}";
        Steps.Say(what);
        Directory.CreateDirectory(folder);
        CleanUp(folder);
        var to = Path.Combine(folder, $"Holster-{release.Version}-setup.exe");
        try
        {
            using var stop = new CancellationTokenSource(Patience);
            using var answer = await Get(http, release.Setup!, stop.Token);
            var all = answer.Content.Headers.ContentLength ?? 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var from = await answer.Content.ReadAsStreamAsync(stop.Token))
            await using (var file = File.Create(to))
            {
                var buffer = new byte[81920];
                long done = 0;
                for (int n; (n = await from.ReadAsync(buffer, stop.Token)) > 0;)
                {
                    // It may take long, as long as something comes.
                    stop.CancelAfter(Patience);
                    if ((done += n) > MaxSetup) throw new ModException("The download is much bigger than Holster. Nothing was installed.");
                    hash.AppendData(buffer, 0, n);
                    file.Write(buffer, 0, n);
                    Steps.Say(what, done, all);
                }
            }
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new ModException("The download is damaged, so nothing was installed. Try again.");
            return to;
        }
        catch (Exception e) when (IsTrouble(e)) { CleanUp(folder); throw new ModException($"The download stopped: {e.Message}", e); }
        catch (ModException) { CleanUp(folder); throw; }
    }

    /// <summary>Deletes installers from before.</summary>
    public static void CleanUp(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var f in Directory.GetFiles(folder, "Holster-*-setup.exe"))
            try { File.Delete(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // it may still be closing
    }

    static async Task<HttpResponseMessage> Get(HttpClient http, string url, CancellationToken stop)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, url);
        ask.Headers.UserAgent.ParseAdd("Holster");   // GitHub wants a name
        var answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop);
        try { return answer.EnsureSuccessStatusCode(); }
        catch { answer.Dispose(); throw; }
    }

    static bool IsTrouble(Exception e) => e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException;
}
