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

        // Neighbours for party walls and gaps: footprints within 25 m (the game rebuilds houses the same way, D28).
        var near = BuildingRequests.Near(specs);
        var built = new Building?[specs.Count];
        var failures = new ConcurrentBag<string>();
        Parallel.For(0, specs.Count, n =>
        {
            var s = specs[n];
            try { built[n] = BadBuilding.Generation.BuildingGenerator.Generate(BuildingRequests.For(s, near)); }
            catch (Exception e) { failures.Add($"{s.Id}: {e.Message}"); }
        });
        foreach (var f in failures.OrderBy(f => f).Take(5)) Console.WriteLine($"  failed {f}");
        if (!failures.IsEmpty) Console.WriteLine($"  {failures.Count} buildings failed");

        // Merge into cells, in id order so the file is the same every bake; each vertex knows its building's slot.
        var cells = new SortedDictionary<(int, int), (CellMesh[] Lods, List<string> Ids)>();
        var index = new List<object>();
        long[] tris = new long[2];
        for (int n = 0; n < specs.Count; n++)
        {
            if (built[n] is not { } b) continue;
            var s = specs[n];
            var key = ((int)Math.Floor(s.X / CellSize), (int)Math.Floor(s.Z / CellSize));
            if (!cells.TryGetValue(key, out var cell)) cells[key] = cell = ([new(), new()], []);
            float slot = cell.Ids.Count;
            cell.Ids.Add(s.Id);
            var at = new Vector3((float)s.X, (float)s.Ground.Min(), (float)s.Z);
            // Two levels: the detailed building (BadBuilding's LOD0; its LOD1 is the same today) and the bare mass
            // (LOD2), which is also the collision shape.
            for (int lod = 0; lod < 2; lod++)
                foreach (var m in b.Modules.Where(m => (m.Lods & (lod == 0 ? 1 : 4)) != 0))
                    tris[lod] += BuildingMeshes.Append(cell.Lods[lod], m.Mesh, b.Materials, at, slot);
            index.Add(BuildingIndex.Row(s, b.Plan?.Style ?? s.Style, b.Plan?.Levels.Value ?? 1, b.Plan?.Height.Value ?? 0, key));
        }
        BuildingMeshFile.Write(Path.Combine(outDir, "buildings.bin"), CellSize,
            cells.Select(c => new BuildingCell(c.Key.Item1, c.Key.Item2, c.Value.Lods) { Ids = c.Value.Ids }).ToList());
        File.WriteAllText(Path.Combine(outDir, "buildings.json"), JsonSerializer.Serialize(new { cell_size = CellSize, buildings = index }));
        Console.WriteLine($"  {index.Count} built in {cells.Count} cells; triangles {tris[0]:N0} detailed, {tris[1]:N0} mass; " +
                          string.Join(", ", specs.GroupBy(s => s.Type ?? s.Style).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key}")));
        return specs;
    }

}
