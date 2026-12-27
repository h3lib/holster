using System.Text.Json;

namespace Holster;

/// <summary>Which mods are on, and all their settings.</summary>
/// <param name="Settings">The .cfg files by name, with their content.</param>
public sealed record Profile(string Name, IReadOnlyList<string> On, IReadOnlyDictionary<string, byte[]> Settings);

sealed class ProfileFolder(string folder)
{
    public IReadOnlyList<Profile> All() => !Directory.Exists(folder) ? []
        : Directory.GetFiles(folder, "*.json").Select(Load).OfType<Profile>().OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public Profile Get(string name) => All().FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ModException($"There is no profile called {name}.");

    public void Save(Profile p)
    {
        if (!SafePath.IsName(p.Name) || p.Name.Length > 60) throw new ModException("A profile’s name can’t have any of < > : \" / \\ | ? * in it, or be longer than 60 characters.");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(FileOf(p.Name) + ".new", JsonSerializer.SerializeToUtf8Bytes(p, Json.Default.Profile));
        File.Move(FileOf(p.Name) + ".new", FileOf(p.Name), overwrite: true);
    }

    public void Delete(string name) => File.Delete(FileOf(Get(name).Name));

    string FileOf(string name) => Path.Combine(folder, name + ".json");

    static Profile? Load(string file)
    {
        try { return JsonSerializer.Deserialize(File.ReadAllBytes(file), Json.Default.Profile) is { Name: not null, On: not null, Settings: not null } p ? p : null; }
        catch (JsonException) { return null; }
    }
}
