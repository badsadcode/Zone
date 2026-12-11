using System.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using BadWorld.Bridge;
using Godot;
using Zone.Terrain;

namespace Zone.Game.World;

/// <summary>
/// The baked terrain (D11) on screen and under foot. Every tile is drawn at 8 m; tiles near the focus get a 4 m mesh,
/// built on a worker and committed one per frame, and a heightmap collider. Water surfaces are drawn at 8 m.
/// A stand-in for the real streamer (TECH_PLAN §2.3): the whole 8 km is in memory, which the basin can afford.
/// </summary>
public partial class TerrainView : Node3D
{
    public const double DetailRange = 700;      // 4 m meshes for tiles closer than this to the focus
    public const double CollisionRange = 350;   // colliders for tiles closer than this...
    public const double CollisionKeep = 800;    // ...kept until this far

    public BakedManifest? Manifest { get; private set; }
    public int TileCount { get; private set; }
    public int DetailTiles => _detail.Count;
    public int ColliderTiles => _colliders.Count;

    private readonly Dictionary<(int, int), float[]> _heights = new();
    private readonly Dictionary<(int, int), float[]> _water = new();
    // The brooks at 1 m (D23): the ground before them per tile (the heights where no brook runs), the split quads.
    private readonly Dictionary<(int, int), float[]> _banks = new();
    private readonly Dictionary<(int, int), bool[]> _brookZones = new();
    private BrookDetail? _brookDetail;
    private Brooks? _brooks;
    public int BrookTiles => _brookZones.Count;

    /// <summary>A point on a brook's centreline (the middle of the longest), its water level and bed: for tests.</summary>
    public (Vector3 Point, float Level, float Bed)? BrookProbe()
    {
        if (_brookDetail is null || _brooks is null || _brooks.Lines.Count == 0) return null;
        var line = _brooks.Lines.MaxBy(l => l.Count)!;
        var p = line[line.Count / 2];
        return (new Vector3((float)p.X, (float)p.Level, (float)p.Z), (float)p.Level, (float)_brookDetail.Ground(p.X, p.Z));
    }
    private readonly Dictionary<(int, int), MeshInstance3D> _coarse = new();
    private readonly Dictionary<(int, int), MeshInstance3D> _detail = new();
    private readonly Dictionary<(int, int), StaticBody3D> _colliders = new();
    private readonly HashSet<(int, int)> _building = new();
    private readonly ConcurrentQueue<((int, int) Tile, MeshArrays Arrays)> _ready = new();
    private Material? _ground;
    private readonly List<ShaderMaterial> _waterMaterials = new();

    /// <summary>The river shader's wave clock (it would be the physics clock of anything floating).</summary>
    public override void _Process(double delta)
    {
        float t = Time.GetTicksMsec() / 1000f;
        var sky = Zone.Game.Atmosphere.AtmosphereController.SkyReflection;
        foreach (var w in _waterMaterials)
        {
            w.SetShaderParameter("wave_time", t);
            w.SetShaderParameter("sky_reflection", sky);
        }
    }

    /// <param name="dir">Absolute path of the baked world (Game/world/&lt;name&gt;).</param>
    /// <param name="edits">Tom's height changes from BadWORLD for this terrain (D12), or null: added to every tile.</param>
    /// <param name="meshes">False: heights only (the BadWORLD export needs no drawing).</param>
    public void Load(string dir, Texture2D colour, Func<BakedManifest, HeightEdits?>? edits = null, bool meshes = true)
    {
        Manifest = BakedWorld.ReadManifest(dir);
        var m = Manifest;
        var heightEdits = edits?.Invoke(m);
        // D14: the terrain shader; the flat map-art material only if its textures are missing.
        try { _ground = meshes ? GroundMaterial.Build(dir, colour) : null; }
        catch (Exception ex)
        {
            GD.PushWarning($"[terrain] ground shader unavailable ({ex.Message}); drawing the map art alone");
            _ground = new StandardMaterial3D { AlbedoTexture = colour, Roughness = 0.95f };
        }
        // Water (D22): Tom's River shader, one field per tile (current, depth, shore) from the baked water flow.
        WaterLook? look = null;
        var lookPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "content", "water", "water.json"));
        if (meshes && System.IO.File.Exists(lookPath))
        {
            // -- --water=<id> picks a preset for this run (for comparing looks).
            var choice = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--water="))?["--water=".Length..];
            look = WaterLook.Load(lookPath, choice).Use;
            GD.Print($"[water] look: {look.Id}");
        }
        var waterBase = meshes ? WaterField.Base(look) : null;
        var flowPath = System.IO.Path.Combine(dir, "water_flow.bin");
        var flow = meshes && System.IO.File.Exists(flowPath) ? WaterFlow.Read(flowPath) : null;
        if (meshes && flow is null) GD.PushWarning("[terrain] no water_flow.bin: the rivers stand still (run tools/WorldBaker)");
        // Brooks (D23): the ground before them, and their lines; the split quads are found per tile below.
        var brooksPath = System.IO.Path.Combine(dir, BakedManifest.BrooksFile);
        if (meshes && System.IO.File.Exists(brooksPath))
        {
            _brooks = Brooks.Read(brooksPath);
            _brookDetail = new BrookDetail(_brooks, (x, z) => Bilinear(_banks, x, z), m);
        }
        for (int tz = 0; tz < m.Tiles; tz++)
        for (int tx = 0; tx < m.Tiles; tx++)
        {
            var h0 = BakedWorld.ReadTile(System.IO.Path.Combine(dir, BakedManifest.HeightFile(tx, tz)), m.Samples, water: false);
            heightEdits?.AddTo(h0, tx, tz, m.Samples);
            _heights[(tx, tz)] = h0;
            _water[(tx, tz)] = BakedWorld.ReadTile(System.IO.Path.Combine(dir, BakedManifest.WaterFile(tx, tz)), m.Samples, water: true);
            var bankPath = System.IO.Path.Combine(dir, BakedManifest.BankFile(tx, tz));
            if (System.IO.File.Exists(bankPath))
            {
                var b = BakedWorld.ReadTile(bankPath, m.Samples, water: false);
                heightEdits?.AddTo(b, tx, tz, m.Samples);
                _banks[(tx, tz)] = b;
            }
            else _banks[(tx, tz)] = h0;
        }
        for (int tz = 0; tz < m.Tiles; tz++)
        for (int tx = 0; tx < m.Tiles; tx++)
        {
            var h = _heights[(tx, tz)];
            var w = _water[(tx, tz)];
            TileCount++;
            if (!meshes) continue;
            var coarse = new MeshInstance3D { Name = $"Ground_{tx}_{tz}", Mesh = GroundArrays(h, m, 2, tx, tz).ToMesh(), Position = TileOrigin(tx, tz), MaterialOverride = _ground };
            AddChild(coarse);
            _coarse[(tx, tz)] = coarse;
            if (WaterMesh(w, h, m, 1, BrookZone(tx, tz), tx, tz) is { } wm)   // 4 m, like the ground near you: 8 m left a sawtooth shore
            {
                var water = (ShaderMaterial)waterBase!.Duplicate();
                WaterField.Apply(water, wm.Level, h, flow, tx, tz, m.Samples, (float)m.Spacing);
                _waterMaterials.Add(water);
                // Water never casts shadows (a flat sheet at a grazing sun shadows itself into stripes).
                AddChild(new MeshInstance3D { Name = $"Water_{tx}_{tz}", Mesh = wm.Mesh, Position = TileOrigin(tx, tz), MaterialOverride = water,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            }
        }
    }

    /// <summary>The tile's quads split for a brook, or null (D23). Needs the bank tiles loaded around it.</summary>
    private bool[]? BrookZone(int tx, int tz)
    {
        if (_brookDetail is null) return null;
        if (_brookZones.TryGetValue((tx, tz), out var z)) return z;
        bool near = false;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
            near |= _banks.TryGetValue((tx + dx, tz + dz), out var b) && !ReferenceEquals(b, _heightsOrNull(tx + dx, tz + dz));
        if (!near) return null;
        z = _brookDetail.Zone(tx, tz);
        if (z is not null) _brookZones[(tx, tz)] = z;
        return z;
    }

    private float[]? _heightsOrNull(int tx, int tz) => _heights.TryGetValue((tx, tz), out var h) ? h : null;

    private Vector3 TileOrigin(int tx, int tz) =>
        new((float)(-Manifest!.SizeM / 2 + tx * Manifest.TileM), 0, (float)(-Manifest.SizeM / 2 + tz * Manifest.TileM));

    private double DistanceToTile(int tx, int tz, Vector3 p)
    {
        var o = TileOrigin(tx, tz);
        double dx = Math.Max(0, Math.Max(o.X - p.X, p.X - (o.X + Manifest!.TileM)));
        double dz = Math.Max(0, Math.Max(o.Z - p.Z, p.Z - (o.Z + Manifest.TileM)));
        return Math.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// Call every frame with what the camera sees from (<paramref name="view"/>) and where physics happens
    /// (<paramref name="body"/>): swaps detail meshes in and out and keeps colliders around the body.
    /// </summary>
    public void Focus(Vector3 view, Vector3 body)
    {
        var m = Manifest;
        if (m is null) return;
        for (int tz = 0; tz < m.Tiles; tz++)
        for (int tx = 0; tx < m.Tiles; tx++)
        {
            var key = (tx, tz);
            double dv = DistanceToTile(tx, tz, view);
            if (_coarse.ContainsKey(key))
            {
                if (dv < DetailRange && !_detail.ContainsKey(key) && _building.Add(key))
                {
                    var h = _heights[key];
                    var zone = BrookZone(key.Item1, key.Item2);
                    var detail = _brookDetail;
                    Task.Run(() =>
                    {
                        // A failed build must say so (a silent one leaves the far mesh up forever).
                        try { _ready.Enqueue((key, GroundArrays(h, m, 1, key.Item1, key.Item2, zone, detail))); }
                        catch (Exception ex) { GD.PushError($"[terrain] detail tile {key} failed: {ex.Message}"); }
                    });
                }
                else if (dv > DetailRange + 300 && _detail.Remove(key, out var gone))
                {
                    gone.QueueFree();
                    _coarse[key].Visible = true;
                }
            }
            double db = DistanceToTile(tx, tz, body);
            if (db < CollisionRange && !_colliders.ContainsKey(key)) _colliders[key] = BuildCollider(tx, tz);
            else if (db > CollisionKeep && _colliders.Remove(key, out var body0)) body0.QueueFree();
        }
        // One detail mesh per frame: uploading 66k vertices is the only main-thread cost.
        if (_ready.TryDequeue(out var r))
        {
            _building.Remove(r.Tile);
            if (DistanceToTile(r.Tile.Item1, r.Tile.Item2, view) < DetailRange + 300)
            {
                var mi = new MeshInstance3D { Name = $"Detail_{r.Tile.Item1}_{r.Tile.Item2}", Mesh = r.Arrays.ToMesh(), Position = TileOrigin(r.Tile.Item1, r.Tile.Item2), MaterialOverride = _ground };
                AddChild(mi);
                _detail[r.Tile] = mi;
                _coarse[r.Tile].Visible = false;
            }
        }
    }

    /// <summary>True when the ground under (x, z) has its collider: bodies there may move.</summary>
    public bool HasCollision(double x, double z)
    {
        var m = Manifest;
        if (m is null) return false;
        int tx = (int)Math.Floor((x + m.SizeM / 2) / m.TileM), tz = (int)Math.Floor((z + m.SizeM / 2) / m.TileM);
        return _colliders.ContainsKey((Math.Clamp(tx, 0, m.Tiles - 1), Math.Clamp(tz, 0, m.Tiles - 1)));
    }

    /// <summary>Jolt heightmap for one tile. Scaled uniformly (heights ÷ spacing, node × spacing): physics engines
    /// don't like non-uniform scale.</summary>
    private StaticBody3D BuildCollider(int tx, int tz)
    {
        var m = Manifest!;
        var h = _heights[(tx, tz)];
        float sp = (float)m.Spacing;
        var data = new float[h.Length];
        for (int k = 0; k < h.Length; k++) data[k] = h[k] / sp;
        var zone = BrookZone(tx, tz);
        if (zone is not null)
        {
            // Near a brook the 4 m heightmap would float over a channel narrower than its cells: a hole there (NaN)
            // wherever every quad around a sample is split, and the 1 m ground as a mesh instead (D23).
            int s = m.Samples, q = s - 1;
            for (int j = 1; j < q; j++)
            for (int i = 1; i < q; i++)
                if (zone[(j - 1) * q + i - 1] && zone[(j - 1) * q + i] && zone[j * q + i - 1] && zone[j * q + i])
                    data[j * s + i] = float.NaN;
        }
        var shape = new HeightMapShape3D { MapWidth = m.Samples, MapDepth = m.Samples, MapData = data };
        var body = new StaticBody3D { Name = $"Collider_{tx}_{tz}" };
        if (zone is not null && _brookDetail is not null)
            body.AddChild(new CollisionShape3D { Name = "Brooks", Shape = new ConcavePolygonShape3D { Data = _brookDetail.Faces(zone, h, tx, tz) } });
        // A heightmap is centred on its node.
        float half = (float)(m.TileM / 2);
        body.AddChild(new CollisionShape3D { Shape = shape, Position = TileOrigin(tx, tz) + new Vector3(half, 0, half), Scale = new Vector3(sp, sp, sp) });
        AddChild(body);
        return body;
    }

    /// <summary>Ground height at world (x, z) from the loaded tiles (bilinear), for placing things and tests.</summary>
    public float HeightAt(double x, double z) => Bilinear(_heights, x, z);

    /// <summary>Water surface at world (x, z), or NaN where dry (nearest sample: water edges are hard).</summary>
    public float WaterAt(double x, double z)
    {
        var m = Manifest ?? throw new InvalidOperationException("Not loaded.");
        var (tx, tz, i, j) = Cell(x, z);
        int s = m.Samples;
        return _water[(tx, tz)][Math.Min((int)Math.Round(j), s - 1) * s + Math.Min((int)Math.Round(i), s - 1)];
    }

    private (int Tx, int Tz, double I, double J) Cell(double x, double z)
    {
        var m = Manifest!;
        double fx = (x + m.SizeM / 2) / m.Spacing, fz = (z + m.SizeM / 2) / m.Spacing;
        int cells = m.Samples - 1;
        int tx = Math.Clamp((int)(fx / cells), 0, m.Tiles - 1), tz = Math.Clamp((int)(fz / cells), 0, m.Tiles - 1);
        return (tx, tz, Math.Clamp(fx - tx * cells, 0, cells - 1e-6), Math.Clamp(fz - tz * cells, 0, cells - 1e-6));
    }

    private float Bilinear(Dictionary<(int, int), float[]> tiles, double x, double z)
    {
        if (Manifest is null) throw new InvalidOperationException("Not loaded.");
        var (tx, tz, lx, lz) = Cell(x, z);
        int i = (int)lx, j = (int)lz, s = Manifest.Samples;
        double ax = lx - i, az = lz - j;
        var h = tiles[(tx, tz)];
        double a = h[j * s + i] + (h[j * s + i + 1] - h[j * s + i]) * ax;
        double b = h[(j + 1) * s + i] + (h[(j + 1) * s + i + 1] - h[(j + 1) * s + i]) * ax;
        return (float)(a + (b - a) * az);
    }

    /// <summary>Mesh data built off the main thread; only <see cref="ToMesh"/> touches Godot.</summary>
    private sealed record MeshArrays(Vector3[] Verts, Vector3[] Normals, Vector2[] Uvs, int[] Indices)
    {
        public ArrayMesh ToMesh()
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = Verts;
            arrays[(int)Mesh.ArrayType.Normal] = Normals;
            arrays[(int)Mesh.ArrayType.TexUV] = Uvs;
            arrays[(int)Mesh.ArrayType.Index] = Indices;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }

    private static MeshArrays GroundArrays(float[] h, BakedManifest m, int step, int tx, int tz, bool[]? brookZone = null, BrookDetail? brooks = null)
    {
        int s = m.Samples, n = (s - 1) / step + 1;
        float sp = (float)(m.Spacing * step);
        var verts = new Vector3[n * n];
        var normals = new Vector3[n * n];
        var uvs = new Vector2[n * n];
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int si = i * step, sj = j * step;
            verts[j * n + i] = new Vector3(i * sp, h[sj * s + si], j * sp);
            float hl = h[sj * s + Math.Max(si - 1, 0)], hr = h[sj * s + Math.Min(si + 1, s - 1)];
            float hd = h[Math.Max(sj - 1, 0) * s + si], hu = h[Math.Min(sj + 1, s - 1) * s + si];
            normals[j * n + i] = new Vector3(hl - hr, 2f * (float)m.Spacing, hd - hu).Normalized();
            // Map art UV: the whole basin is 0..1 (D4).
            uvs[j * n + i] = new Vector2((float)((tx * m.TileM + i * sp) / m.SizeM), (float)((tz * m.TileM + j * sp) / m.SizeM));
        }
        if (brookZone is null || brooks is null || step != 1) return new MeshArrays(verts, normals, uvs, Indices(n, _ => true));
        // Near the brooks: the 4 m quads give way to 1 m ones (D23).
        int q = n - 1;
        var idx = new List<int>(Indices(n, k => !brookZone[(k.A / n) * q + k.A % n]));
        var vl = new List<Vector3>(verts); var nr = new List<Vector3>(normals); var uv = new List<Vector2>(uvs);
        brooks.AppendGround(brookZone, h, tx, tz, vl, nr, uv, idx);
        return new MeshArrays(vl.ToArray(), nr.ToArray(), uv.ToArray(), idx.ToArray());
    }

    private (ArrayMesh Mesh, float[] Level)? WaterMesh(float[] w, float[] h, BakedManifest m, int step, bool[]? brookZone, int tx, int tz)
    {
        int s = m.Samples, n = (s - 1) / step + 1;
        float sp = (float)(m.Spacing * step);
        var level = new float[n * n];
        var wet = new bool[n * n];
        bool any = false;
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            float v = w[j * step * s + i * step];
            wet[j * n + i] = !float.IsNaN(v);
            level[j * n + i] = v;
            any |= wet[j * n + i];
        }
        if (!any && brookZone is null) return null;
        // Dry corners of a wet quad borrow a wet neighbour's level; the bank hides the edge.
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            if (wet[j * n + i]) continue;
            float best = float.NaN;
            for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
            {
                int ii = i + di, jj = j + dj;
                if ((uint)ii < (uint)n && (uint)jj < (uint)n && wet[jj * n + ii]) best = level[jj * n + ii];
            }
            level[j * n + i] = float.IsNaN(best) ? h[j * step * s + i * step] - 5 : best;
        }
        var verts = new Vector3[n * n];
        var normals = new Vector3[n * n];
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            verts[j * n + i] = new Vector3(i * sp, level[j * n + i], j * sp);
            normals[j * n + i] = Vector3.Up;
        }
        if (brookZone is null || _brookDetail is null || step != 1)
        {
            var idx0 = Indices(n, q => wet[q.A] || wet[q.B] || wet[q.C] || wet[q.D]);
            return idx0.Length == 0 ? null : (new MeshArrays(verts, normals, new Vector2[n * n], idx0).ToMesh(), level);
        }
        // The brooks' own water at 1 m (D23); their 4 m quads are left out.
        var wv = new List<Vector3>(verts);
        var fine = new List<int>();
        var taken = _brookDetail.AppendWater(brookZone, w, tx, tz, wv, fine);
        int qn = n - 1;
        var idx = new List<int>(Indices(n, q => (wet[q.A] || wet[q.B] || wet[q.C] || wet[q.D]) && !taken[(q.A / n) * qn + q.A % n]));
        idx.AddRange(fine);
        if (idx.Count == 0) return null;
        var nrm = new Vector3[wv.Count];
        Array.Fill(nrm, Vector3.Up);
        return (new MeshArrays(wv.ToArray(), nrm, new Vector2[wv.Count], idx.ToArray()).ToMesh(), level);
    }

    private readonly record struct Quad(int A, int B, int C, int D);

    private static int[] Indices(int n, Func<Quad, bool> keep)
    {
        var list = new List<int>((n - 1) * (n - 1) * 6);
        for (int j = 0; j < n - 1; j++)
        for (int i = 0; i < n - 1; i++)
        {
            int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
            if (!keep(new Quad(a, b, c, d))) continue;
            list.AddRange([a, b, c, b, d, c]);
        }
        return list.ToArray();
    }
}
