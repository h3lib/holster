using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Holster.Tests;

/// <summary>Answers as GitHub does, with the releases a test gives it.</summary>
sealed class FakeGitHub : HttpMessageHandler
{
    readonly Dictionary<string, (byte[] Setup, string Hash)> _releases = [];

    /// <summary>What each version says is new.</summary>
    public Dictionary<string, string> Notes { get; } = [];

    public int Asked { get; private set; }
    public bool Fails { get; set; }
    /// <summary>If there is one, each piece of a download waits for it.</summary>
    public SemaphoreSlim? Gate { get; set; }

    public void Add(string version, byte[] setup, string? hash = null) => _releases[version] = (setup, hash ?? Convert.ToHexString(SHA256.HashData(setup)).ToLowerInvariant());

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage ask, CancellationToken stop)
    {
        Asked++;
        Assert.Equal("Holster", ask.Headers.UserAgent.ToString());
        if (Fails) throw new HttpRequestException("no network");
        if (ask.RequestUri!.Host == "api.github.com")
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(JsonSerializer.Serialize(_releases.Select(r => new
            {
                tag_name = "v" + r.Key, draft = false, prerelease = true, body = Notes.GetValueOrDefault(r.Key), published_at = "2026-12-30T12:00:00Z",
                assets = new[] { new { name = $"Holster-{r.Key}-setup.exe", digest = "sha256:" + r.Value.Hash, browser_download_url = $"https://github.com/h3lib/holster/releases/download/v{r.Key}/Holster-{r.Key}-setup.exe" } },
            }))) });
        var setup = _releases[ask.RequestUri.Segments[^2].Trim('/', 'v')].Setup;
        var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Slow(setup, Gate)) };
        answer.Content.Headers.ContentLength = setup.Length;
        return Task.FromResult(answer);
    }

    sealed class Slow(byte[] all, SemaphoreSlim? gate) : MemoryStream(all)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> to, CancellationToken stop = default)
        {
            if (gate != null) await gate.WaitAsync(stop);
            return await base.ReadAsync(to, stop);
        }
    }
}
