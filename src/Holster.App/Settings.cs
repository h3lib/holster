using System.Text.Json;

namespace Holster.Ui;

/// <summary>What the user chose in Holster itself. Everything else is found anew at each start.</summary>
/// <param name="Libraries">The game folders that were picked by hand.</param>
sealed record Settings(IReadOnlyList<string> Libraries, bool LooksForUpdates = true)
{
    /// <summary>Copies of the game that were taken off the list. They would be found again otherwise.</summary>
    public IReadOnlyList<RemovedCopy> Removed { get; init; } = [];

    public static Settings Load(string file)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(file));
            var all = json.RootElement;
            return new(all.TryGetProperty("libraries", out var l) ? l.EnumerateArray().Select(x => x.GetString()!).ToList() : [],
                !all.TryGetProperty("looksForUpdates", out var u) || u.GetBoolean())
            {
                Removed = all.TryGetProperty("removed", out var r) ? r.EnumerateArray().Select(x => new RemovedCopy(x.GetProperty("folder").GetString()!, x.GetProperty("name").GetString()!)).ToList() : [],
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) { return new([]); }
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
        json.WriteStartArray("removed");
        foreach (var r in Removed)
        {
            json.WriteStartObject();
            json.WriteString("folder", r.Folder);
            json.WriteString("name", r.Name);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }
}

/// <param name="Name">What it was called in the list.</param>
sealed record RemovedCopy(string Folder, string Name)
{
    public bool Is(string? folder) => Folder.Equals(folder, StringComparison.OrdinalIgnoreCase);

    public bool IsIn(string folder) => (Folder + Path.DirectorySeparatorChar).StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
