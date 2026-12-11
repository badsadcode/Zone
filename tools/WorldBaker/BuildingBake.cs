// Settlements (D19): the recipe's building sites → BadBuilding → merged meshes per 256 m cell (buildings.bin) and an
// index of every building (buildings.json), for the game.
using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json;
using BadBuilding.Generation;
using BadBuilding.Model;
using Zone.Buildings;
using Zone.Vegetation;
using Zone.World;

internal static class BuildingBake
{
    public const double CellSize = 256;

    public static List<BuildingSpec> Run(WorldRecipe recipe, IFloraSite site, string outDir)
    {
        var specs = SettlementPlanner.Plan(recipe, site, out var rep);
        Console.WriteLine($"buildings: {rep.Planned} of {rep.Sites} sites ({rep.Moved} moved off roads; dropped: {rep.DroppedWater} water, " +
                          $"{rep.DroppedRoad} road/rail, {rep.DroppedSlope} slope, {rep.DroppedOverlap} overlap)");
        foreach (var g in rep.GuidedDropped) Console.WriteLine($"  hand-placed building dropped: {g}");

        // Neighbours for party walls and gaps: footprints within 25 m.
        var near = new Dictionary<(int, int), List<BuildingSpec>>();
        foreach (var s in specs)
        {
            var k = ((int)Math.Floor(s.X / 50), (int)Math.Floor(s.Z / 50));
            if (!near.TryGetValue(k, out var l)) near[k] = l = [];
            l.Add(s);
        }

        var built = new Building?[specs.Count];
        var failures = new ConcurrentBag<string>();
        Parallel.For(0, specs.Count, n =>
        {
            var s = specs[n];
            try { built[n] = BadBuilding.Generation.BuildingGenerator.Generate(Request(s, near)); }
            catch (Exception e) { failures.Add($"{s.Id}: {e.Message}"); }
        });
        foreach (var f in failures.OrderBy(f => f).Take(5)) Console.WriteLine($"  failed {f}");
        if (!failures.IsEmpty) Console.WriteLine($"  {failures.Count} buildings failed");

        // Merge into cells, in id order so the file is the same every bake.
        var cells = new SortedDictionary<(int, int), CellMesh[]>();
        var index = new List<object>();
        long[] tris = new long[2];
        for (int n = 0; n < specs.Count; n++)
        {
            if (built[n] is not { } b) continue;
            var s = specs[n];
            var key = ((int)Math.Floor(s.X / CellSize), (int)Math.Floor(s.Z / CellSize));
            if (!cells.TryGetValue(key, out var lods)) cells[key] = lods = [new(), new()];
            float baseY = (float)s.Ground.Min();
            // Two levels: the detailed building (BadBuilding's LOD0; its LOD1 is the same today) and the bare mass
            // (LOD2), which is also the collision shape.
            for (int lod = 0; lod < 2; lod++)
                foreach (var m in b.Modules.Where(m => (m.Lods & (lod == 0 ? 1 : 4)) != 0))
                    tris[lod] += Append(lods[lod], m.Mesh, b, (float)s.X, baseY, (float)s.Z);
            index.Add(new
            {
                id = s.Id, place = s.Place, pos = new[] { Math.Round(s.X, 2), Math.Round(s.Z, 2) }, angle = Math.Round(s.Angle, 4),
                size = new[] { Math.Round(s.Length, 1), Math.Round(s.Width, 1) }, style = b.Plan?.Style ?? s.Style, type = s.Type,
                levels = b.Plan?.Levels.Value, height = b.Plan is { } p ? Math.Round(p.Height.Value, 1) : 0,
                cell = new[] { key.Item1, key.Item2 },
            });
        }
        BuildingMeshFile.Write(Path.Combine(outDir, "buildings.bin"), CellSize,
            cells.Select(c => new BuildingCell(c.Key.Item1, c.Key.Item2, c.Value)).ToList());
        File.WriteAllText(Path.Combine(outDir, "buildings.json"), JsonSerializer.Serialize(new { cell_size = CellSize, buildings = index }));
        Console.WriteLine($"  {index.Count} built in {cells.Count} cells; triangles {tris[0]:N0} detailed, {tris[1]:N0} mass; " +
                          string.Join(", ", specs.GroupBy(s => s.Type ?? s.Style).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key}")));
        return specs;
    }

    private static BuildingRequest Request(BuildingSpec s, Dictionary<(int, int), List<BuildingSpec>> near)
    {
        float baseY = (float)s.Ground.Min();
        Vector2 Local(double x, double z) => new((float)(x - s.X), (float)(z - s.Z));
        var neighbours = new List<Ring>();
        int ci = (int)Math.Floor(s.X / 50), cj = (int)Math.Floor(s.Z / 50);
        for (int i = ci - 1; i <= ci + 1; i++)
        for (int j = cj - 1; j <= cj + 1; j++)
            if (near.TryGetValue((i, j), out var l))
                foreach (var o in l)
                    if (!ReferenceEquals(o, s) && Math.Abs(o.X - s.X) < 25 + o.Length && Math.Abs(o.Z - s.Z) < 25 + o.Length)
                        neighbours.Add(new Ring(o.Corners.Select(c => Local(c.X, c.Z)).ToList()));
        return new BuildingRequest
        {
            Id = s.Id,
            Seed = s.Seed,
            Outer = new Ring(s.Corners.Select(c => Local(c.X, c.Z)).ToList()),
            Ground = s.Ground.Select(g => (float)g - baseY).ToList(),
            Style = s.Style,
            Type = s.Type,
            Levels = s.Levels,
            Preset = s.Preset,
            StartYear = s.StartYear,
            FromOsm = false,
            Neighbours = neighbours,
            Streets = s.Street is { } st ? [new StreetLine(st.Select(p => Local(p.X, p.Z)).ToList(), (float)s.StreetHalfWidth)] : [],
        };
    }

    /// <summary>Appends a module's mesh, coloured by its materials, moved to the building's place. Returns triangles.</summary>
    private static long Append(CellMesh into, BadBuilding.Geometry.Mesh mesh, Building b, float ox, float oy, float oz)
    {
        int first = into.VertexCount;
        for (int v = 0; v < mesh.Positions.Count; v++)
        {
            var p = mesh.Positions[v];
            into.Positions.Add(p.X + ox); into.Positions.Add(p.Y + oy); into.Positions.Add(p.Z + oz);
            var q = mesh.Normals[v].LengthSquared() > 0 ? Vector3.Normalize(mesh.Normals[v]) : Vector3.UnitY;
            into.Normals.Add((sbyte)Math.Round(q.X * 127)); into.Normals.Add((sbyte)Math.Round(q.Y * 127)); into.Normals.Add((sbyte)Math.Round(q.Z * 127));
            into.Uvs.Add(mesh.Uvs[v].X); into.Uvs.Add(mesh.Uvs[v].Y);
            into.Colours.Add(0);
        }
        long tris = 0;
        foreach (var (role, idx) in mesh.Groups)
        {
            var d = b.Materials.TryGetValue(role, out var md) ? md : new MaterialDef(role, new Vector3(0.8f), 0.9f, 0f);
            uint colour = Pack(d);
            foreach (int k in idx)
            {
                into.Indices.Add(first + k);
                into.Colours[first + k] = colour;   // a vertex belongs to one material's polygon (Mesh.AddPolygon)
            }
            tris += idx.Count / 3;
        }
        return tris;
    }

    private static uint Pack(MaterialDef d)
    {
        static uint Srgb(float linear)
        {
            float c = Math.Clamp(linear, 0, 1);
            float s = c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;
            return (uint)Math.Round(s * 255);
        }
        uint rough = (uint)Math.Round(Math.Clamp(d.Roughness, 0, 1) * 127) | (d.Metallic > 0.5f ? 128u : 0u);
        // Glass (BadBuilding gives it alpha < 1) is drawn opaque, dark and smooth.
        if (d.Alpha < 1f) rough = 8;
        return Srgb(d.Color.X) | Srgb(d.Color.Y) << 8 | Srgb(d.Color.Z) << 16 | rough << 24;
    }
}
