// World baker: recipe → terrain → baked tiles (D11). Run from the repo root:
//   dotnet run -c Release --project tools/WorldBaker [-- <recipe.world.json> <out dir>]
// Defaults: content/world/wierna/wierna.world.json → Game/world/wierna (git-ignored; the game loads it).
using System.Diagnostics;
using Zone.IO;
using Zone.Terrain;
using Zone.World;

var recipePath = args.Length > 0 ? args[0] : Path.Combine("content", "world", "wierna", "wierna.world.json");
var outDir = args.Length > 1 ? args[1] : Path.Combine("Game", "world", "wierna");

var clock = Stopwatch.StartNew();
var recipe = WorldRecipe.Load(recipePath);
var land = LandCover.Load(recipe, Path.GetDirectoryName(Path.GetFullPath(recipePath))!);
var result = new TerrainGenerator(recipe, land).Generate();
Console.WriteLine($"generated {result.Height.Size}² at {result.Height.Cell} m in {clock.Elapsed.TotalSeconds:F1} s");

var manifest = BakedWorld.Write(outDir, recipe.World, result);
Console.WriteLine($"baked {manifest.Tiles}×{manifest.Tiles} tiles of {manifest.Samples}² to {outDir}; " +
                  $"heights {manifest.MinHeight}–{manifest.MaxHeight} m; {manifest.Bridges.Count} bridges");
foreach (var b in manifest.Bridges)
    Console.WriteLine($"  {b.Kind}: {b.RoadId} over {b.RiverId}, deck {b.Deck} m, " +
                      $"span {Math.Sqrt(Math.Pow(b.To[0] - b.From[0], 2) + Math.Pow(b.To[1] - b.From[1], 2)):F0} m");

// What the ground is made of, for the terrain shader (D14).
var surface = SurfaceMap.Build(recipe, land, result.Height, out int surfaceSize);
Png.WriteRgb(Path.Combine(outDir, "surface.png"), surfaceSize, surfaceSize, surface);
// The ground colour: the map art with its painted roads removed (the tracer's colour.webp).
var colour = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(recipePath))!, "colour.webp");
if (File.Exists(colour)) File.Copy(colour, Path.Combine(outDir, "colour.webp"), overwrite: true);
Console.WriteLine($"surface map {surfaceSize}² written");

// Plants (D17): every lattice cell of the basin, by habitat; in parallel by strips, then in a fixed order.
var floraPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(recipePath))!, "..", "..", "vegetation", "flora.json");
if (File.Exists(floraPath))
{
    var species = Zone.Vegetation.FloraScatter.LoadSpecies(floraPath);
    var site = new Zone.Vegetation.BakedFloraSite(result, surface, surfaceSize);
    double half = recipe.SizeM / 2;
    const int strips = 64;
    var parts = new List<Zone.Vegetation.Plant>[strips];
    Parallel.For(0, strips, s =>
    {
        double z0 = -half + s * recipe.SizeM / strips, z1 = z0 + recipe.SizeM / strips;
        parts[s] = Zone.Vegetation.FloraScatter.Scatter(site, species, -half, z0, half, z1, 0x5A0E_F10A);
    });
    // A cell can straddle a strip boundary only once (each strip owns the cells whose start is inside it).
    var plants = parts.SelectMany(p => p).DistinctBy(p => (p.Layer, p.CellX, p.CellZ))
        .OrderBy(p => p.Layer).ThenBy(p => p.CellZ).ThenBy(p => p.CellX).ToList();
    Zone.Vegetation.PlantFile.Write(Path.Combine(outDir, "plants.bin"), plants);
    Console.WriteLine($"plants: {plants.Count:N0} ({string.Join(", ", plants.GroupBy(p => p.Layer).Select(g => $"{g.Count():N0} {g.Key}"))}) in {clock.Elapsed.TotalSeconds:F1} s");
    foreach (var g in plants.GroupBy(p => p.Species).OrderByDescending(g => g.Count()).Take(12))
        Console.WriteLine($"  {species[g.Key].Id}: {g.Count():N0}");
}

Previews.Write(outDir, result, land);
Console.WriteLine($"previews written; total {clock.Elapsed.TotalSeconds:F1} s");

internal static class Previews
{
    /// <summary>hillshade.png (grey relief) and relief.png (land cover tinted relief with water), for checking by eye.</summary>
    public static void Write(string dir, TerrainResult t, LandCover land)
    {
        var h = t.Height;
        int n = h.Size - 1; // drop the last shared row/column: 2048²
        var shade = new byte[n * n * 3];
        var relief = new byte[n * n * 3];
        byte[][] tint =
        [
            [70, 110, 160], [45, 85, 45], [200, 185, 110], [140, 170, 90], [120, 110, 90], [190, 140, 70], [150, 120, 110],
        ];
        var (min, max) = h.Range();
        Parallel.For(0, n, j =>
        {
            for (int i = 0; i < n; i++)
            {
                double dx = (h[Math.Min(i + 1, n), j] - h[Math.Max(i - 1, 0), j]) / (2 * h.Cell);
                double dz = (h[i, Math.Min(j + 1, n)] - h[i, Math.Max(j - 1, 0)]) / (2 * h.Cell);
                // Light from the north-west, 45° up.
                double nx = -dx, ny = 1, nz = -dz, len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                double lit = Math.Clamp((nx * -0.5 + ny * 0.7071 + nz * -0.5) / len, 0, 1);
                byte s = (byte)(40 + 215 * lit);
                int o = (j * n + i) * 3;
                shade[o] = shade[o + 1] = shade[o + 2] = s;

                double elev = (h[i, j] - min) / Math.Max(1, max - min);
                var c = tint[Math.Min(land.At(h.X(i), h.Z(j)), (byte)(tint.Length - 1))];
                double k = (0.55 + 0.6 * lit) * (0.85 + 0.3 * elev);
                bool wet = !float.IsNaN(t.Water[i, j]) && t.Water[i, j] > h[i, j];
                for (int ch = 0; ch < 3; ch++)
                    relief[o + ch] = (byte)Math.Clamp(wet ? new[] { 40, 90, 150 }[ch] * (0.8 + 0.3 * lit) : c[ch] * k, 0, 255);
            }
        });
        Png.WriteRgb(Path.Combine(dir, "hillshade.png"), n, n, shade);
        Png.WriteRgb(Path.Combine(dir, "relief.png"), n, n, relief);
    }
}
