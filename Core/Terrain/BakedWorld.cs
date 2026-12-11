using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zone.Terrain;

/// <summary>
/// The baked world on disk (format <c>zone.baked/1</c>, D11): square tiles of uint16 heights and water levels with
/// shared edges, plus a manifest. The game loads these and never regenerates terrain (DeadRecon's model).
/// Encoding: value = round((h - Base) / Step); water 0 means "no water here".
/// </summary>
public sealed record BakedManifest
{
    public const string ExpectedFormat = "zone.baked/1";
    public const double Base = -100.0;
    public const double Step = 0.05;

    public string Format { get; init; } = ExpectedFormat;
    public required string World { get; init; }
    public required double SizeM { get; init; }
    public required double TileM { get; init; }
    public required int Tiles { get; init; }           // per side
    public required int Samples { get; init; }         // per tile side (shared edges)
    public required double Spacing { get; init; }
    public required double MinHeight { get; init; }
    public required double MaxHeight { get; init; }
    public required IReadOnlyList<Bridge> Bridges { get; init; }
    public double EncodeBase { get; init; } = Base;
    public double EncodeStep { get; init; } = Step;

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string HeightFile(int tx, int tz) => $"tiles/h_{tx}_{tz}.r16";
    public static string WaterFile(int tx, int tz) => $"tiles/w_{tx}_{tz}.r16";
    /// <summary>The ground before the brooks (D23), only for tiles a brook crosses.</summary>
    public static string BankFile(int tx, int tz) => $"tiles/b_{tx}_{tz}.r16";
    public const string BrooksFile = "brooks.json";
}

public static class BakedWorld
{
    /// <summary>Writes the manifest and every tile of <paramref name="t"/> into <paramref name="dir"/>.</summary>
    public static BakedManifest Write(string dir, string world, TerrainResult t, double tileM = 1024)
    {
        var g = t.Height;
        int tiles = (int)Math.Round((g.Size - 1) * g.Cell / tileM);
        int cellsPerTile = (g.Size - 1) / tiles;
        Directory.CreateDirectory(Path.Combine(dir, "tiles"));
        for (int tz = 0; tz < tiles; tz++)
        for (int tx = 0; tx < tiles; tx++)
        {
            WriteTile(Path.Combine(dir, BakedManifest.HeightFile(tx, tz)), g, tx, tz, cellsPerTile, water: false);
            WriteTile(Path.Combine(dir, BakedManifest.WaterFile(tx, tz)), t.Water, tx, tz, cellsPerTile, water: true);
            var bank = Path.Combine(dir, BakedManifest.BankFile(tx, tz));
            if (t.Banks is { } banks && Differs(banks, g, tx, tz, cellsPerTile)) WriteTile(bank, banks, tx, tz, cellsPerTile, water: false);
            else if (File.Exists(bank)) File.Delete(bank);
        }
        t.Brooks?.Write(Path.Combine(dir, BakedManifest.BrooksFile));
        var (min, max) = g.Range();
        var manifest = new BakedManifest
        {
            World = world, SizeM = (g.Size - 1) * g.Cell, TileM = tileM, Tiles = tiles, Samples = cellsPerTile + 1,
            Spacing = g.Cell, MinHeight = Math.Round(min, 2), MaxHeight = Math.Round(max, 2), Bridges = t.Bridges,
        };
        File.WriteAllText(Path.Combine(dir, "world.json"), JsonSerializer.Serialize(manifest, BakedManifest.Json));
        return manifest;
    }

    private static bool Differs(Grid a, Grid b, int tx, int tz, int cells)
    {
        for (int j = tz * cells; j <= (tz + 1) * cells; j++)
        for (int i = tx * cells; i <= (tx + 1) * cells; i++)
            if (a[i, j] != b[i, j]) return true;
        return false;
    }

    private static void WriteTile(string path, Grid g, int tx, int tz, int cells, bool water)
    {
        int s = cells + 1;
        var bytes = new byte[s * s * 2];
        for (int j = 0; j < s; j++)
        for (int i = 0; i < s; i++)
        {
            float v = g[tx * cells + i, tz * cells + j];
            ushort e = water && float.IsNaN(v) ? (ushort)0 : Encode(v);
            int o = (j * s + i) * 2;
            bytes[o] = (byte)e;
            bytes[o + 1] = (byte)(e >> 8);
        }
        File.WriteAllBytes(path, bytes);
    }

    public static ushort Encode(double h) =>
        (ushort)Math.Clamp(Math.Round((h - BakedManifest.Base) / BakedManifest.Step), 1, ushort.MaxValue);

    public static float Decode(ushort v) => (float)(BakedManifest.Base + v * BakedManifest.Step);

    public static BakedManifest ReadManifest(string dir) =>
        JsonSerializer.Deserialize<BakedManifest>(File.ReadAllText(Path.Combine(dir, "world.json")), BakedManifest.Json)
        ?? throw new InvalidDataException("Empty baked manifest.");

    /// <summary>Reads one tile: heights, or water levels with NaN where there is no water.</summary>
    public static float[] ReadTile(string path, int samples, bool water)
    {
        var bytes = File.ReadAllBytes(path);
        var outp = new float[samples * samples];
        for (int k = 0; k < outp.Length; k++)
        {
            ushort e = (ushort)(bytes[2 * k] | bytes[2 * k + 1] << 8);
            outp[k] = water && e == 0 ? float.NaN : Decode(e);
        }
        return outp;
    }
}
