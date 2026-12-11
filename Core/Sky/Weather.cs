using System.Text.Json;

namespace Zone.Sky;

/// <summary>
/// A weather look (D15): numbers the atmosphere turns into sky, light and fog. Presets live in
/// <c>content/atmosphere/weather.json</c> so they can be tuned without code. Densities are Godot's units.
/// </summary>
public sealed record Weather
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public double CloudCover { get; init; } = 0.3;       // 0 clear .. 1 overcast
    public double CloudDarkness { get; init; } = 0.2;    // 0 white clouds .. 1 storm clouds
    public double Sun { get; init; } = 1.0;              // sunlight strength multiplier (clouds dim it)
    public double Haze { get; init; } = 0.3;             // aerial haze: 0 crisp .. 1 milky distance
    public double FogDensity { get; init; } = 0.0004;    // distance fog
    public double ValleyMist { get; init; } = 0.0;       // ground mist pooling in the valley (volume density)
    public double Volumetric { get; init; } = 0.006;     // volumetric fog around the camera (sun shafts)
    public double Wind { get; init; } = 1.0;             // cloud drift speed
    public double Lightning { get; init; } = 0;          // strikes per minute (D16)

    public static IReadOnlyList<Weather> LoadAll(string path) =>
        JsonSerializer.Deserialize<List<Weather>>(File.ReadAllText(path), new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        }) ?? throw new InvalidDataException($"No weather presets in {path}.");
}
