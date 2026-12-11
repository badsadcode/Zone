using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Zone.Vegetation;

namespace Zone.Game.World;

/// <summary>
/// The baked plants (D17) on screen: 128 m cells built on workers as the camera comes near and freed behind it;
/// per cell one MultiMesh per species and specimen, its mesh switched between three LODs by distance. Trees to
/// 800 m, shrubs to 300 m, reeds to 160 m. Only the near LODs cast shadows.
/// </summary>
public partial class VegetationView : Node3D
{
    public const double CellSize = 256;   // 128 m cells meant ~3000 draw calls (D17)

    // Per layer: draw range, LOD0/LOD1 limits, and the distance within which it casts shadows.
    private static readonly (double Range, double Lod0, double Lod1, double Shadow)[] LayerRanges =
    [
        (750, 70, 220, 120),    // trees: shadows only close (each caster is drawn once per shadow split)
        (300, 40, 120, 60),     // shrubs
        (160, 30, 80, 0),       // reeds
    ];

    public int PlantCount => _plants.Length;
    public int ActiveCells => _active.Count;
    public int VisibleInstances { get; private set; }
    public ImpostorField? Impostors { get; private set; }

    private Plant[] _plants = [];
    private SpeciesAssets[] _species = [];
    private readonly Dictionary<(int, int), int[]> _cells = new();   // cell → plant indices
    private readonly Dictionary<(int, int), Cell> _active = new();
    private readonly HashSet<(int, int)> _building = new();
    private readonly ConcurrentQueue<((int, int) Key, List<Batch> Batches)> _ready = new();
    private int _cellsPerSide;
    private double _origin;

    private sealed record SpeciesAssets(string Id, PlantLayer Layer, float Autumn, Mesh[][] Lods, Vector3[] Trunks);   // [variant][lod]; trunk x, z, radius per variant
    private sealed record Batch(int Species, int Variant, PlantLayer Layer, float[] Buffer, int Count, Vector3 Centre);
    private sealed class Cell { public readonly List<(MultiMeshInstance3D Node, Batch Batch, int Lod)> Parts = new(); }

    /// <param name="bakedDir">The baked world (plants.bin).</param>
    /// <param name="macro">The map's colour, for autumn tints.</param>
    public void Load(string bakedDir, Texture2D macro, double worldSize)
    {
        var path = System.IO.Path.Combine(bakedDir, "plants.bin");
        if (!System.IO.File.Exists(path)) { GD.PushWarning("[flora] no plants.bin: bake the world"); return; }
        _plants = PlantFile.Read(path);
        _origin = -worldSize / 2;
        _cellsPerSide = (int)Math.Ceiling(worldSize / CellSize);
        var lists = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < _plants.Length; i++)
        {
            var key = CellOf(_plants[i].X, _plants[i].Z);
            if (!lists.TryGetValue(key, out var l)) lists[key] = l = new List<int>();
            l.Add(i);
        }
        foreach (var (k, l) in lists) _cells[k] = l.ToArray();
        _species = LoadSpecies(macro);
        GD.Print($"[flora] {_plants.Length:N0} plants, {_species.Length} species, {_cells.Count} cells");
        // Every tree as a far card (D18), where the 3D trees end.
        Impostors = new ImpostorField { Name = "Impostors" };
        AddChild(Impostors);
        Impostors.Build(_plants, _species.Select(sp => (sp.Id, sp.Layer, sp.Autumn)).ToList(), macro, worldSize);
    }

    // ---------------------------------------------------------------- trunk collision (D25)

    /// <summary>Trees get a solid trunk within this of the body; shrubs and reeds you push through.</summary>
    public const float TrunkRange = 40f;
    public int TrunkColliders => _trunks.Count;
    private readonly Dictionary<int, CollisionShape3D> _trunks = new();
    private StaticBody3D? _trunkBody;
    private Vector3 _trunkAt = new(float.MaxValue, 0, 0);

    /// <summary>
    /// Keeps a cylinder at every tree trunk near <paramref name="body"/> (the player): added as trees come within
    /// <see cref="TrunkRange"/>, dropped beyond it plus 10 m. Rechecked every 3 m of movement.
    /// </summary>
    public void FocusBody(Vector3 body)
    {
        if (_species.Length == 0 || (body - _trunkAt).LengthSquared() < 9) return;
        _trunkAt = body;
        if (_trunkBody is null)
        {
            _trunkBody = new StaticBody3D { Name = "Trunks" };
            AddChild(_trunkBody);
        }
        var want = new HashSet<int>();
        int ci = Math.Clamp((int)((body.X - _origin) / CellSize), 0, _cellsPerSide - 1);
        int cj = Math.Clamp((int)((body.Z - _origin) / CellSize), 0, _cellsPerSide - 1);
        for (int dj = -1; dj <= 1; dj++)
        for (int di = -1; di <= 1; di++)
        {
            if (!_cells.TryGetValue((ci + di, cj + dj), out var list)) continue;
            foreach (int i in list)
            {
                var p = _plants[i];
                if (p.Layer != PlantLayer.Tree) continue;
                float dx = p.X - body.X, dz = p.Z - body.Z;
                if (dx * dx + dz * dz < TrunkRange * TrunkRange) want.Add(i);
                else if (_trunks.ContainsKey(i) && dx * dx + dz * dz < (TrunkRange + 10) * (TrunkRange + 10)) want.Add(i);
            }
        }
        foreach (var gone in _trunks.Keys.Where(k => !want.Contains(k)).ToList())
        {
            _trunks[gone].QueueFree();
            _trunks.Remove(gone);
        }
        foreach (int i in want)
        {
            if (_trunks.ContainsKey(i)) continue;
            var p = _plants[i];
            var t = _species[p.Species].Trunks[Math.Min((int)p.Variant, 1)];
            if (t.Z <= 0.01f) continue;
            // The trunk's centre turns and scales with the plant (as its mesh does); 3 m tall, sunk 0.5 m.
            var offset = new Basis(Vector3.Up, p.Yaw) * new Vector3(t.X, 0, t.Y) * p.Scale;
            var shape = new CollisionShape3D
            {
                Shape = new CylinderShape3D { Radius = t.Z * p.Scale, Height = 3f },
                Position = new Vector3(p.X, p.Y + 1f, p.Z) + offset,
            };
            _trunkBody.AddChild(shape);
            _trunks[i] = shape;
        }
    }

    /// <summary>A tree's trunk: its centre on the ground and radius (as the colliders place it).</summary>
    public (Vector3 Centre, float Radius) Trunk(int i)
    {
        var p = _plants[i];
        var t = _species[p.Species].Trunks[Math.Min((int)p.Variant, 1)];
        var offset = new Basis(Vector3.Up, p.Yaw) * new Vector3(t.X, 0, t.Y) * p.Scale;
        return (new Vector3(p.X, p.Y, p.Z) + offset, t.Z * p.Scale);
    }

    /// <summary>The thickest tree within <paramref name="reach"/> of a point that stands alone (nothing else within
    /// <paramref name="clear"/>): for tests. -1 if none.</summary>
    public int LoneTree(Vector3 near, float reach, float clear)
    {
        var trees = new List<int>();
        int ci = Math.Clamp((int)((near.X - _origin) / CellSize), 0, _cellsPerSide - 1);
        int cj = Math.Clamp((int)((near.Z - _origin) / CellSize), 0, _cellsPerSide - 1);
        for (int dj = -3; dj <= 3; dj++)
        for (int di = -3; di <= 3; di++)
            if (_cells.TryGetValue((ci + di, cj + dj), out var list))
                trees.AddRange(list.Where(i => _plants[i].Layer == PlantLayer.Tree
                    && new Vector2(_plants[i].X - near.X, _plants[i].Z - near.Z).Length() < reach));
        int best = -1; float bestR = 0.2f;
        foreach (int i in trees)
        {
            var (c, r) = Trunk(i);
            if (r <= bestR) continue;
            bool alone = !_cells[CellOf(c.X, c.Z)].Any(j => j != i && new Vector2(_plants[j].X - c.X, _plants[j].Z - c.Z).Length() < clear);
            if (alone) { best = i; bestR = r; }
        }
        return best;
    }

    private (int, int) CellOf(double x, double z) =>
        (Math.Clamp((int)((x - _origin) / CellSize), 0, _cellsPerSide - 1), Math.Clamp((int)((z - _origin) / CellSize), 0, _cellsPerSide - 1));

    private Vector3 CellCentre((int X, int Z) c) =>
        new((float)(_origin + (c.X + 0.5) * CellSize), 0, (float)(_origin + (c.Z + 0.5) * CellSize));

    /// <summary>Every species' two specimens, three LODs each, with the foliage shader on their materials.</summary>
    private static SpeciesAssets[] LoadSpecies(Texture2D macro)
    {
        using var doc = JsonDocument.Parse(FileAccess.GetFileAsString("res://assets/flora/flora.json"));
        var shader = GD.Load<Shader>("res://shaders/foliage.gdshader");
        var result = new List<SpeciesAssets>();
        foreach (var e in doc.RootElement.GetProperty("species").EnumerateArray())
        {
            string id = e.GetProperty("id").GetString()!;
            var layer = e.GetProperty("layer").GetString() switch { "shrub" => PlantLayer.Shrub, "reed" => PlantLayer.Reed, _ => PlantLayer.Tree };
            float autumn = e.GetProperty("autumn").GetSingle();
            var heights = e.GetProperty("height_m").EnumerateArray().Select(h => h.GetSingle()).ToArray();
            var trunks = e.TryGetProperty("trunk_m", out var tm)
                ? tm.EnumerateArray().Select(t => new Vector3(t[0].GetSingle(), t[1].GetSingle(), t[2].GetSingle())).ToArray()
                : new[] { Vector3.Zero, Vector3.Zero };
            var variants = new Mesh[2][];
            for (int v = 0; v < 2; v++)
            {
                var scene = GD.Load<PackedScene>($"res://assets/flora/{id}_{(v == 0 ? "A" : "B")}.glb").Instantiate();
                var lods = new Mesh[3];
                for (int lod = 0; lod < 3; lod++)
                {
                    var mi = scene.FindChild($"LOD{lod}", true, false) as MeshInstance3D
                             ?? throw new InvalidOperationException($"{id}: no LOD{lod} in the packed GLB (run tools/flora/pack_flora.py)");
                    var mesh = (Mesh)mi.Mesh.Duplicate();
                    for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                    {
                        var src = mesh.SurfaceGetMaterial(s) as BaseMaterial3D;
                        bool foliage = src?.Transparency != BaseMaterial3D.TransparencyEnum.Disabled || s == 1;
                        var m = new ShaderMaterial { Shader = shader };
                        m.SetShaderParameter("albedo_tex", src?.AlbedoTexture);
                        m.SetShaderParameter("macro_colour", macro);
                        m.SetShaderParameter("is_foliage", foliage);
                        m.SetShaderParameter("autumn", autumn);
                        m.SetShaderParameter("height", heights[v]);
                        m.SetShaderParameter("wind", layer == PlantLayer.Reed ? 1.6f : 1.0f);
                        mesh.SurfaceSetMaterial(s, m);
                    }
                    // Far away the trunk hides in the crown: LOD2 keeps the foliage only (half the draws).
                    if (lod == 2 && layer == PlantLayer.Tree && mesh.GetSurfaceCount() > 1 && mesh is ArrayMesh am)
                    {
                        var leaves = new ArrayMesh();
                        leaves.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, am.SurfaceGetArrays(1));
                        leaves.SurfaceSetMaterial(0, am.SurfaceGetMaterial(1));
                        mesh = leaves;
                    }
                    lods[lod] = mesh;
                }
                variants[v] = lods;
                scene.Free();
            }
            result.Add(new SpeciesAssets(id, layer, autumn, variants, trunks));
        }
        return result.ToArray();
    }

    /// <summary>Call every frame with the camera's position: builds, frees and re-LODs cells.</summary>
    public void Focus(Vector3 camera)
    {
        if (_plants.Length == 0) return;
        double maxRange = LayerRanges[0].Range;
        var (ccx, ccz) = CellOf(camera.X, camera.Z);
        int reach = (int)Math.Ceiling(maxRange / CellSize) + 1;
        for (int dz = -reach; dz <= reach; dz++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            var key = (ccx + dx, ccz + dz);
            if (!_cells.ContainsKey(key) || _active.ContainsKey(key) || _building.Contains(key)) continue;
            if (DistanceToCell(key, camera) > maxRange) continue;
            _building.Add(key);
            var indices = _cells[key];
            var centre = CellCentre(key);
            Task.Run(() => _ready.Enqueue((key, Batches(indices, centre))));
        }

        // Commit finished cells, a few per frame (uploading instance buffers is the main-thread cost).
        for (int n = 0; n < 4 && _ready.TryDequeue(out var r); n++)
        {
            _building.Remove(r.Key);
            if (DistanceToCell(r.Key, camera) > maxRange + CellSize) continue;
            var cell = new Cell();
            foreach (var b in r.Batches)
            {
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = _species[b.Species].Lods[b.Variant][2] };
                mm.InstanceCount = b.Count;
                mm.Buffer = b.Buffer;
                var node = new MultiMeshInstance3D { Multimesh = mm, Position = b.Centre, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(node);
                cell.Parts.Add((node, b, 2));
            }
            _active[r.Key] = cell;
        }

        // Free far cells; pick each part's LOD and shadows by distance.
        VisibleInstances = 0;
        foreach (var key in _active.Keys.ToList())
        {
            double d = DistanceToCell(key, camera);
            if (d > maxRange + 2 * CellSize)
            {
                foreach (var p in _active[key].Parts) p.Node.QueueFree();
                _active.Remove(key);
                continue;
            }
            var parts = _active[key].Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var (node, b, lod) = parts[i];
                var lr = LayerRanges[(int)b.Layer];
                bool visible = d < lr.Range;
                node.Visible = visible;
                if (!visible) continue;
                VisibleInstances += b.Count;
                int want = d < lr.Lod0 ? 0 : d < lr.Lod1 ? 1 : 2;
                if (want != lod)
                {
                    node.Multimesh.Mesh = _species[b.Species].Lods[b.Variant][want];
                    parts[i] = (node, b, want);
                }
                node.CastShadow = d < lr.Shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            }
        }
    }

    /// <summary>Groups a cell's plants by species and specimen into MultiMesh buffers (worker thread).</summary>
    private List<Batch> Batches(int[] indices, Vector3 centre)
    {
        var batches = new List<Batch>();
        foreach (var g in indices.GroupBy(i => (_plants[i].Species, _plants[i].Variant)))
        {
            var list = g.ToArray();
            var buffer = new float[list.Length * 12];
            for (int k = 0; k < list.Length; k++)
            {
                var p = _plants[list[k]];
                var basis = new Basis(Vector3.Up, p.Yaw).Scaled(new Vector3(p.Scale, p.Scale, p.Scale));
                var o = new Vector3(p.X, p.Y - 0.05f, p.Z) - centre;   // sink a little: no floating trunks on slopes
                int b = k * 12;
                buffer[b + 0] = basis.Row0.X; buffer[b + 1] = basis.Row0.Y; buffer[b + 2] = basis.Row0.Z; buffer[b + 3] = o.X;
                buffer[b + 4] = basis.Row1.X; buffer[b + 5] = basis.Row1.Y; buffer[b + 6] = basis.Row1.Z; buffer[b + 7] = o.Y;
                buffer[b + 8] = basis.Row2.X; buffer[b + 9] = basis.Row2.Y; buffer[b + 10] = basis.Row2.Z; buffer[b + 11] = o.Z;
            }
            batches.Add(new Batch(g.Key.Species, g.Key.Variant, _species[g.Key.Species].Layer, buffer, list.Length, centre));
        }
        return batches;
    }

    private double DistanceToCell((int X, int Z) c, Vector3 p)
    {
        double x0 = _origin + c.X * CellSize, z0 = _origin + c.Z * CellSize;
        double dx = Math.Max(0, Math.Max(x0 - p.X, p.X - (x0 + CellSize)));
        double dz = Math.Max(0, Math.Max(z0 - p.Z, p.Z - (z0 + CellSize)));
        return Math.Sqrt(dx * dx + dz * dz);
    }
}
