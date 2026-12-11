using System.Text.Json;
using System.Text.RegularExpressions;

namespace Zone.Vegetation;

/// <summary>Plant layers, each on its own lattice (a plant's lattice cell is its id: D17, BadWORLD).</summary>
public enum PlantLayer : byte { Tree = 0, Shrub = 1, Reed = 2 }

/// <summary>A species from content/vegetation/flora.json.</summary>
public sealed record Species(string Id, string Layer, double Autumn, IReadOnlyDictionary<string, double> Habitats)
{
    public PlantLayer PlantLayer => Layer switch { "shrub" => PlantLayer.Shrub, "reed" => PlantLayer.Reed, _ => PlantLayer.Tree };
}

/// <summary>One placed plant. Cell is its lattice cell in its layer: the stable id.</summary>
public readonly record struct Plant(PlantLayer Layer, short CellX, short CellZ, ushort Species, byte Variant,
                                    float X, float Y, float Z, float Yaw, float Scale);

/// <summary>What the ground is like at a point: the questions placement asks.</summary>
public interface IFloraSite
{
    double Height(double x, double z);
    /// <summary>Land-cover class (0 water, 1 forest, 2 field, 3 meadow, 4 marsh, 5 orchard, 6 built).</summary>
    int Class(double x, double z);
    /// <summary>Signed distance to the nearest road's edge (negative on the road).</summary>
    double RoadEdge(double x, double z);
    double RailEdge(double x, double z);
    /// <summary>Water depth here (0 when dry).</summary>
    double WaterDepth(double x, double z);
    double WaterDistance(double x, double z);
    /// <summary>Share of forest around the point (0..1, ~12 m radius): below 1 inside a forest means its edge.</summary>
    double ForestShare(double x, double z);
    /// <summary>Slope as rise over run.</summary>
    double Slope(double x, double z);
}

/// <summary>
/// Where plants grow in the basin (D17). Each lattice cell of each layer rolls its own seeded dice (so one plant
/// changing never moves its neighbours): is there a plant, which species, where in the cell, how big. The odds come
/// from the habitat at that spot.
/// </summary>
public static class FloraScatter
{
    public static readonly IReadOnlyDictionary<PlantLayer, double> Cell = new Dictionary<PlantLayer, double>
    {
        [PlantLayer.Tree] = 6.0, [PlantLayer.Shrub] = 4.0, [PlantLayer.Reed] = 2.2,
    };

    // Chance of a plant per lattice cell, per habitat at full strength.
    private static readonly Dictionary<PlantLayer, Dictionary<string, double>> Density = new()
    {
        [PlantLayer.Tree] = new() { ["forest"] = 0.8, ["conifer"] = 0.8, ["edge"] = 0.45, ["riverbank"] = 0.2, ["marsh"] = 0.05,
                                    ["meadow"] = 0.012, ["orchard"] = 0.85, ["village"] = 0.07 },
        [PlantLayer.Shrub] = new() { ["forest"] = 0.05, ["conifer"] = 0.02, ["edge"] = 0.18, ["meadow"] = 0.025, ["village"] = 0.06,
                                     ["riverbank"] = 0.05, ["marsh"] = 0.02 },
        [PlantLayer.Reed] = new() { ["marsh"] = 0.55, ["shore"] = 0.4 },
    };

    public const double ConiferFrom = 205, ConiferFull = 290;   // conifers take over the higher hills (m)

    /// <summary>How strongly each habitat applies at a point (0..1 each).</summary>
    public static Dictionary<string, double> Habitats(IFloraSite site, double x, double z)
    {
        var h = new Dictionary<string, double>();
        int cls = site.Class(x, z);
        double water = site.WaterDistance(x, z);
        if (cls == 1)
        {
            double share = site.ForestShare(x, z);
            double edge = Math.Clamp((1 - share) * 3, 0, 1);
            double conifer = SmoothStep(ConiferFrom, ConiferFull, site.Height(x, z)) * 0.75 + 0.15;
            h["edge"] = edge;
            h["conifer"] = (1 - edge) * conifer;
            h["forest"] = (1 - edge) * (1 - conifer);
        }
        if (cls == 4) h["marsh"] = 1;
        if (cls == 3) h["meadow"] = 1;
        if (cls == 5) h["orchard"] = 1;
        if (cls == 6) h["village"] = 1;
        if (cls is 3 or 4 or 0 && water is > 2 and < 30) h["riverbank"] = 1 - SmoothStep(12, 30, water);
        if (water < 9 && cls != 6 && cls != 2) h["shore"] = 1 - SmoothStep(4, 9, water);
        return h;
    }

    /// <summary>Every plant in the square [x0, x1) × [z0, z1).</summary>
    public static List<Plant> Scatter(IFloraSite site, IReadOnlyList<Species> species, double x0, double z0, double x1, double z1, ulong seed)
    {
        var plants = new List<Plant>();
        foreach (var layer in new[] { PlantLayer.Tree, PlantLayer.Shrub, PlantLayer.Reed })
        {
            var pool = species.Select((s, i) => (s, i)).Where(t => t.s.PlantLayer == layer).ToList();
            double c = Cell[layer];
            for (int cz = (int)Math.Floor(z0 / c); cz * c < z1; cz++)
            for (int cx = (int)Math.Floor(x0 / c); cx * c < x1; cx++)
                if (TryPlant(site, pool, layer, cx, cz, seed) is { } p) plants.Add(p);
        }
        return plants;
    }

    /// <summary>The plant of one lattice cell, or null. Exposed so a single cell can be asked again (BadWORLD).</summary>
    public static Plant? TryPlant(IFloraSite site, IReadOnlyList<(Species s, int i)> pool, PlantLayer layer, int cx, int cz, ulong seed)
    {
        double c = Cell[layer];
        var rng = new CellRandom(seed, (int)layer, cx, cz);
        // Orchards stand in rows: no jitter there, so the lattice shows.
        double jx = rng.Next(), jz = rng.Next();
        double x = (cx + 0.5) * c, z = (cz + 0.5) * c;
        var habitats = Habitats(site, x, z);
        bool orchard = habitats.ContainsKey("orchard") && layer == PlantLayer.Tree;
        if (!orchard) { x += (jx - 0.5) * c * 0.85; z += (jz - 0.5) * c * 0.85; habitats = Habitats(site, x, z); }

        double chance = 0;
        foreach (var (name, strength) in habitats)
            if (Density[layer].TryGetValue(name, out var d)) chance += strength * d;
        if (rng.Next() >= chance) return null;

        // Never on roads, rail, open water or a cliff.
        double clearance = layer == PlantLayer.Tree ? 3.0 : 1.2;
        if (site.RoadEdge(x, z) < clearance || site.RailEdge(x, z) < clearance + 1) return null;
        double depth = site.WaterDepth(x, z);
        if (depth > (layer == PlantLayer.Reed ? 0.5 : 0.05)) return null;
        if (site.Slope(x, z) > 1.0) return null;

        // Which species: weighted by how well each suits the habitats here.
        double total = 0;
        Span<double> w = stackalloc double[pool.Count];
        for (int k = 0; k < pool.Count; k++)
        {
            foreach (var (name, strength) in habitats)
                if (pool[k].s.Habitats.TryGetValue(name, out var sw)) w[k] += strength * sw;
            total += w[k];
        }
        if (total <= 0) return null;
        double pick = rng.Next() * total;
        int chosen = pool.Count - 1;
        for (int k = 0; k < pool.Count; k++) { pick -= w[k]; if (pick <= 0) { chosen = k; break; } }

        float scale = (float)(layer == PlantLayer.Tree ? 0.78 + rng.Next() * 0.44 : 0.7 + rng.Next() * 0.6);
        return new Plant(layer, (short)cx, (short)cz, (ushort)pool[chosen].i, (byte)(rng.Next() < 0.5 ? 0 : 1),
                         (float)x, (float)site.Height(x, z), (float)z, (float)(rng.Next() * Math.PI * 2), scale);
    }

    public static IReadOnlyList<Species> LoadSpecies(string path)
    {
        // The file allows // comments (it is meant to be edited by hand).
        var json = Regex.Replace(File.ReadAllText(path), @"^\s*//.*$", "", RegexOptions.Multiline);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("species").EnumerateArray().Select(e => new Species(
            e.GetProperty("id").GetString()!, e.GetProperty("layer").GetString()!, e.GetProperty("autumn").GetDouble(),
            e.GetProperty("habitats").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble()))).ToList();
    }

    private static double SmoothStep(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>A tiny seeded stream per lattice cell (SplitMix64).</summary>
    private struct CellRandom(ulong seed, int layer, int cx, int cz)
    {
        private ulong _s = seed ^ ((ulong)(uint)layer << 58) ^ ((ulong)(uint)cx * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)cz * 0xC2B2AE3D27D4EB4FUL);

        public double Next()
        {
            ulong z = _s += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return ((z ^ (z >> 31)) >> 11) * (1.0 / (1UL << 53));
        }
    }
}
