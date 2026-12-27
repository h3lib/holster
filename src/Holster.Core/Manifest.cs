using System.Text.Json;
using System.Text.Json.Serialization;

namespace Holster;

public sealed record Dependency(string Id, string? Version, string? DownloadIfMissing);

public sealed record FileCopy(string Name, string Destination);

/// <summary>A mod's mod.json.</summary>
public sealed record Manifest
{
    public string Id { get; init; } = "";
    public string? Name { get; init; }
    public string Version { get; init; } = "";
    public string? Author { get; init; }
    public string? Description { get; init; }
    public string? PackageId { get; init; }
    public string? PackageVersion { get; init; }
    public string? Modloader { get; init; }
    public IReadOnlyList<string>? ModFiles { get; init; }
    public IReadOnlyList<string>? LateModFiles { get; init; }
    public IReadOnlyList<string>? LibraryFiles { get; init; }
    public IReadOnlyList<Dependency>? Dependencies { get; init; }
    public IReadOnlyList<FileCopy>? FileCopies { get; init; }

    [JsonIgnore] public string Title => string.IsNullOrWhiteSpace(Name) ? Id : Name;

    /// <summary>Reads and checks a mod.json. Throws a <see cref="ModException"/> if it can't be used.</summary>
    public static Manifest Parse(ReadOnlySpan<byte> json)
    {
        if (json.StartsWith("\uFEFF"u8)) json = json[3..];
        Manifest m;
        try { m = JsonSerializer.Deserialize(json, Json.Default.Manifest) ?? throw new ModException("mod.json is empty."); }
        catch (JsonException e) { throw new ModException("mod.json can't be read: " + e.Message, e); }

        if (!SafePath.IsName(m.Id)) throw new ModException("mod.json has no usable id.");
        if (string.IsNullOrWhiteSpace(m.Version)) throw new ModException("mod.json has no version.");
        m = m with
        {
            ModFiles = m.ModFiles ?? [],
            LateModFiles = m.LateModFiles ?? [],
            LibraryFiles = m.LibraryFiles ?? [],
            Dependencies = m.Dependencies ?? [],
            FileCopies = m.FileCopies ?? [],
        };
        foreach (var name in m.Loaded().Select(f => f.Name))
            if (!SafePath.IsName(name) || !name.EndsWith(".so", StringComparison.OrdinalIgnoreCase))
                throw new ModException($"mod.json names a file that isn't a plain .so: \"{name}\".");
        if (m.Dependencies.Any(d => d is null || !SafePath.IsName(d.Id)))
            throw new ModException("mod.json has a dependency without a usable id.");
        foreach (var c in m.FileCopies)
            if (c is null || !SafePath.IsRelative(c.Name) || ModFolder.CopyTarget(c.Destination) is null)
                throw new ModException($"mod.json wants to copy a file outside the game's mod folder: \"{c?.Destination}\".");
        return m;
    }

    /// <summary>The files the loader reads, with the folder below Modloader each belongs in.</summary>
    public IEnumerable<(string Folder, string Name)> Loaded() =>
        ModFiles!.Select(f => (ModFolder.Early, f))
            .Concat(LateModFiles!.Select(f => (ModFolder.Late, f)))
            .Concat(LibraryFiles!.Select(f => (ModFolder.Libs, f)));

    /// <summary>Every file the mod brings, by its name in the .qmod.</summary>
    public IEnumerable<string> AllFiles() =>
        Loaded().Select(f => f.Name).Concat(FileCopies!.Select(c => c.Name)).Distinct(StringComparer.OrdinalIgnoreCase);
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Manifest))]
[JsonSerializable(typeof(Change))]
[JsonSerializable(typeof(Profile))]
partial class Json : JsonSerializerContext;
