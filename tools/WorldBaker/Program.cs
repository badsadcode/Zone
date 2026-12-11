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

// What the water does (D22): current, shore distance, calm, for the river shader.
var flow = WaterFlow.Build(recipe, result.Water, result.Brooks);
flow.Write(Path.Combine(outDir, "water_flow.bin"));
Console.WriteLine($"water flow written; fastest {Math.Sqrt(flow.VelX.Zip(flow.VelZ, (a, b) => a * a + b * b).Max()):F2} m/s");

// What the ground is made of, for the terrain shader (D14).
var surface = SurfaceMap.Build(recipe, land, result.Height, out int surfaceSize);
Png.WriteRgb(Path.Combine(outDir, "surface.png"), surfaceSize, surfaceSize, surface);
// The ground colour: the map art with its painted roads removed (the tracer's colour.webp).
var colour = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(recipePath))!, "colour.webp");
if (File.Exists(colour)) File.Copy(colour, Path.Combine(outDir, "colour.webp"), overwrite: true);
Console.WriteLine($"surface map {surfaceSize}² written");

// Settlements (D19): BadBuilding on the recipe's building sites.
var site = new Zone.Vegetation.BakedFloraSite(result, surface, surfaceSize);
var buildings = BuildingBake.Run(recipe, site, outDir);
var footprints = new Zone.Buildings.FootprintIndex(buildings, 60);
Console.WriteLine($"buildings done in {clock.Elapsed.TotalSeconds:F1} s");

// The ways squads walk between settlements (D31): water only where a road crosses it (bridges), roads easy, forest and
// slopes harder, cliffs not at all.
var routeNodes = recipe.Places.Where(p => p.Kind == "settlement")
    .Select(p => new Zone.Factions.RouteNode(p.Id, p.Centre[0], p.Centre[1], p.Landmarks?.FirstOrDefault())).ToList();
double TravelCost(double x, double z)
{
    // within 24 m: the routes' grid samples 32 m cells at their centres; this counts every cell a road passes through,
    // so a bridge is an unbroken chain (Routes snaps the way back onto the road)
    bool road = site.RoadEdge(x, z) < 24;
    if (!road && site.WaterDepth(x, z) > 0.3) return double.PositiveInfinity;
    double slope = site.Slope(x, z);
    if (!road && slope > 0.8) return double.PositiveInfinity;
    return (road ? 0.6 : 1 + 0.5 * site.ForestShare(x, z)) * (1 + 2 * slope);
}
(double X, double Z)? OnRoad(double x, double z)
{
    (double X, double Z)? best = null; double bestD = 30;
    foreach (var rd in recipe.Roads)
        for (int i = 1; i < rd.Points.Count; i++)
        {
            double ax = rd.Points[i - 1][0], az = rd.Points[i - 1][1], dx = rd.Points[i][0] - ax, dz = rd.Points[i][1] - az;
            double t = Math.Clamp(((x - ax) * dx + (z - az) * dz) / Math.Max(1e-9, dx * dx + dz * dz), 0, 1);
            double px = ax + t * dx, pz = az + t * dz, d = Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
            if (d < bestD) { bestD = d; best = (px, pz); }
        }
    return best;
}
var routes = Zone.Factions.Routes.Build(routeNodes, TravelCost, recipe.SizeM, snap: OnRoad);
routes.Write(Path.Combine(outDir, "routes.json"));
var pieces = Zone.Factions.Routes.Piece(routes.Nodes, routes.Edges).Distinct().Count();
Console.WriteLine($"routes: {routes.Nodes.Count} places, {routes.Edges.Count} ways, {routes.Edges.Sum(e => e.LengthM) / 1000:F1} km, " +
                  $"{(pieces == 1 ? "all connected" : $"{pieces} separate pieces")} in {clock.Elapsed.TotalSeconds:F1} s");

// Plants (D17): every lattice cell of the basin, by habitat; in parallel by strips, then in a fixed order.
var floraPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(recipePath))!, "..", "..", "vegetation", "flora.json");
if (File.Exists(floraPath))
{
    var species = Zone.Vegetation.FloraScatter.LoadSpecies(floraPath);
    double half = recipe.SizeM / 2;
    const int strips = 64;
    var parts = new List<Zone.Vegetation.Plant>[strips];
    Parallel.For(0, strips, s =>
    {
        double z0 = -half + s * recipe.SizeM / strips, z1 = z0 + recipe.SizeM / strips;
        parts[s] = Zone.Vegetation.FloraScatter.Scatter(new SettledSite(site, footprints), species, -half, z0, half, z1, 0x5A0E_F10A);
    });
    // A cell can straddle a strip boundary only once (each strip owns the cells whose start is inside it).
    // Nothing grows in a building; trees keep a few metres off its walls (D19).
    var plants = parts.SelectMany(p => p).DistinctBy(p => (p.Layer, p.CellX, p.CellZ))
        .Where(p => !footprints.Covers(p.X, p.Z, p.Layer switch { Zone.Vegetation.PlantLayer.Tree => 4, Zone.Vegetation.PlantLayer.Shrub => 1.5, _ => 0.5 }))
        .OrderBy(p => p.Layer).ThenBy(p => p.CellZ).ThenBy(p => p.CellX).ToList();
    Zone.Vegetation.PlantFile.Write(Path.Combine(outDir, "plants.bin"), plants);
    Console.WriteLine($"plants: {plants.Count:N0} ({string.Join(", ", plants.GroupBy(p => p.Layer).Select(g => $"{g.Count():N0} {g.Key}"))}) in {clock.Elapsed.TotalSeconds:F1} s");
    foreach (var g in plants.GroupBy(p => p.Species).OrderByDescending(g => g.Count()).Take(12))
        Console.WriteLine($"  {species[g.Key].Id}: {g.Count():N0}");
}

Previews.Write(outDir, result, land);
Console.WriteLine($"previews written; total {clock.Elapsed.TotalSeconds:F1} s");

/// <summary>
/// The land cover reads the gardens around houses as orchard, which grows trees as thick as a forest. Near a building
/// (60 m) an orchard is a village garden (D19).
/// </summary>
internal sealed class SettledSite(Zone.Vegetation.IFloraSite inner, Zone.Buildings.FootprintIndex buildings) : Zone.Vegetation.IFloraSite
{
    public double Height(double x, double z) => inner.Height(x, z);
    public int Class(double x, double z) => inner.Class(x, z) is var c && c == 5 && buildings.Covers(x, z, 60) ? 6 : c;
    public double RoadEdge(double x, double z) => inner.RoadEdge(x, z);
    public double RailEdge(double x, double z) => inner.RailEdge(x, z);
    public double WaterDepth(double x, double z) => inner.WaterDepth(x, z);
    public double WaterDistance(double x, double z) => inner.WaterDistance(x, z);
    public double ForestShare(double x, double z) => inner.ForestShare(x, z);
    public double Slope(double x, double z) => inner.Slope(x, z);
}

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
