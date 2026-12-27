using System.Text.Json;

namespace Holster.Ui;

/// <summary>The game folders the user picked by hand. Everything else is found anew at each start.</summary>
static class Settings
{
    public static List<string> Load(string file)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(file));
            return json.RootElement.GetProperty("libraries").EnumerateArray().Select(l => l.GetString()!).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) { return []; }
    }

    public static void Save(string file, IEnumerable<string> libraries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var to = File.Create(file);
        using var json = new Utf8JsonWriter(to, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteStartArray("libraries");
        foreach (var l in libraries) json.WriteStringValue(l);
        json.WriteEndArray();
        json.WriteEndObject();
    }
}
