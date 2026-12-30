using System.Text.Json;

namespace Holster.Ui;

/// <summary>What the user chose in Holster itself. Everything else is found anew at each start.</summary>
/// <param name="Libraries">The game folders that were picked by hand.</param>
sealed record Settings(IReadOnlyList<string> Libraries, bool LooksForUpdates = true)
{
    public static Settings Load(string file)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(file));
            var all = json.RootElement;
            return new(all.TryGetProperty("libraries", out var l) ? l.EnumerateArray().Select(x => x.GetString()!).ToList() : [],
                !all.TryGetProperty("looksForUpdates", out var u) || u.GetBoolean());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return new([]); }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var to = File.Create(file);
        using var json = new Utf8JsonWriter(to, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteStartArray("libraries");
        foreach (var l in Libraries) json.WriteStringValue(l);
        json.WriteEndArray();
        json.WriteBoolean("looksForUpdates", LooksForUpdates);
        json.WriteEndObject();
    }
}
