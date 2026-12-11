using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zone.World;

/// <summary>
/// The traced world recipe (<c>content/world/&lt;world&gt;/&lt;world&gt;.world.json</c>, format <c>zone.world/1</c>), written by
/// <c>tools/tracer/trace.py</c> from the map art (D5, D10). All positions are world metres [x, z] (D3, D4).
/// Read-only data: terrain, scatter and settlement generation derive from it.
/// </summary>
public sealed record WorldRecipe
{
    public const string ExpectedFormat = "zone.world/1";

    public required string Format { get; init; }
    public required string World { get; init; }
    public required string Title { get; init; }
    [JsonPropertyName("size_m")] public required double SizeM { get; init; }
    public required LandCoverInfo Landcover { get; init; }
    public required IReadOnlyList<RecipeLandmark> Landmarks { get; init; }
    public required IReadOnlyList<River> Rivers { get; init; }
    public required IReadOnlyList<Lake> Lakes { get; init; }
    public required IReadOnlyList<Road> Roads { get; init; }
    public required IReadOnlyList<Rail> Rail { get; init; }
    public required IReadOnlyList<Place> Places { get; init; }
    /// <summary>Building sites (D19): roofs found in the art, and landmark buildings placed by hand.</summary>
    public IReadOnlyList<RecipeBuilding> Buildings { get; init; } = [];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    public static WorldRecipe Parse(string json)
    {
        var recipe = JsonSerializer.Deserialize<WorldRecipe>(json, Options)
                     ?? throw new InvalidDataException("World recipe is empty.");
        if (recipe.Format != ExpectedFormat)
            throw new InvalidDataException($"World recipe format '{recipe.Format}', expected '{ExpectedFormat}'.");
        return recipe;
    }

    public static WorldRecipe Load(string path) => Parse(File.ReadAllText(path));
}

/// <summary>Land cover: <see cref="Raw"/> is gzipped bytes, one class index per map pixel, row 0 north.</summary>
public sealed record LandCoverInfo(string Image, string Raw, [property: JsonPropertyName("size_px")] int[] SizePx,
                                   IReadOnlyList<string> Classes);

public sealed record RecipeLandmark(string Id, double[] Pos);

/// <summary>A river centreline, listed downstream. Each point is [x, z, width_m].</summary>
public sealed record River(string Id, string Name, string? Joins, IReadOnlyList<double[]> Points);

public sealed record Lake(string Id, [property: JsonPropertyName("area_m2")] double AreaM2, IReadOnlyList<double[]> Outline);

/// <summary>A road centreline in travel order. Class: main, local or track.</summary>
public sealed record Road(string Id, string Name, string Class, [property: JsonPropertyName("width_m")] double WidthM,
                          IReadOnlyList<double[]> Points);

public sealed record Rail(string Id, string Name, int Tracks, [property: JsonPropertyName("width_m")] double WidthM,
                          IReadOnlyList<double[]> Points);

/// <summary>An area where buildings stand. Kind: settlement or farmstead. Id is stable while the place stays put.</summary>
public sealed record Place(string Id, string Kind, double[] Centre, [property: JsonPropertyName("built_m2")] double BuiltM2,
                           IReadOnlyList<double[]> Outline, IReadOnlyList<string>? Landmarks);

/// <summary>
/// A building site (D19). Kind "roof" or "hall": found in the art, with the roof's size as drawn (the art draws
/// buildings ~2.5× too big) and colour (red, grey, dark). Kind "guided": placed by hand in tools/tracer/guides.json,
/// with a real size ([length along <see cref="Angle"/>, width]) and BadBuilding's style. Angle in radians from +X
/// toward +Z. Place is the place it stands in, or null.
/// </summary>
public sealed record RecipeBuilding(string Id, double[] Pos, double Angle, string Kind, string? Place,
                                    double? ArtLengthM = null, double? ArtWidthM = null, string? Roof = null,
                                    double[]? SizeM = null, string? Style = null, int? Levels = null, string? Type = null,
                                    int? StartYear = null, string? Preset = null);
