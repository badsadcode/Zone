using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zone.Terrain;

/// <summary>How the water looks (D22, D23): the River shader's colour knobs, from content/water/water.json.</summary>
public sealed record WaterLook(
    string Id, string Name, double[] Absorption, double[] Scatter, double Density, double Turbidity)
{
    private sealed record File(string Use, IReadOnlyList<WaterLook> Presets);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>All presets, and the one in use (<paramref name="choice"/> if given and known, else the file's).</summary>
    public static (IReadOnlyList<WaterLook> All, WaterLook Use) Load(string path, string? choice = null)
    {
        var f = JsonSerializer.Deserialize<File>(System.IO.File.ReadAllText(path), Options)
                ?? throw new InvalidDataException($"{path} is empty.");
        var use = f.Presets.FirstOrDefault(p => p.Id == choice) ?? f.Presets.FirstOrDefault(p => p.Id == f.Use)
                  ?? throw new InvalidDataException($"{path}: preset '{f.Use}' not found.");
        return (f.Presets, use);
    }
}
