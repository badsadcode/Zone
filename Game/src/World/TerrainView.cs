using System;
using System.Collections.Generic;
using BadWorld.Bridge;
using Godot;
using Zone.Terrain;

namespace Zone.Game.World;

/// <summary>
/// M1 terrain lab view: every baked tile as a mesh at a fixed step, plus water surfaces, with the map art as colour.
/// Not the streamer (that is TECH_PLAN §2.3, next): it loads the whole 8 km at once, which a lab can afford.
/// </summary>
public partial class TerrainView : Node3D
{
    public BakedManifest? Manifest { get; private set; }
    public int TileCount { get; private set; }
    private readonly Dictionary<(int, int), float[]> _heights = new();

    /// <param name="dir">Absolute path of the baked world (Game/world/&lt;name&gt;).</param>
    /// <param name="step">Use every step-th sample (2 → 8 m between vertices).</param>
    /// <param name="edits">Tom's height changes from BadWORLD for this terrain (D12), or null: added to every tile.</param>
    /// <param name="meshes">False: heights only (the BadWORLD export needs no drawing).</param>
    public void Load(string dir, Texture2D colour, int step = 2, Func<BakedManifest, HeightEdits?>? edits = null, bool meshes = true)
    {
        Manifest = BakedWorld.ReadManifest(dir);
        var m = Manifest;
        var heightEdits = edits?.Invoke(m);
        var ground = new StandardMaterial3D { AlbedoTexture = colour, Roughness = 0.95f };
        var water = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.10f, 0.16f, 0.17f),
            Roughness = 0.08f,
            Metallic = 0.1f,
        };
        for (int tz = 0; tz < m.Tiles; tz++)
        for (int tx = 0; tx < m.Tiles; tx++)
        {
            var h = BakedWorld.ReadTile(System.IO.Path.Combine(dir, BakedManifest.HeightFile(tx, tz)), m.Samples, water: false);
            var w = BakedWorld.ReadTile(System.IO.Path.Combine(dir, BakedManifest.WaterFile(tx, tz)), m.Samples, water: true);
            heightEdits?.AddTo(h, tx, tz, m.Samples);
            _heights[(tx, tz)] = h;
            TileCount++;
            if (!meshes) continue;
            var origin = new Vector3((float)(-m.SizeM / 2 + tx * m.TileM), 0, (float)(-m.SizeM / 2 + tz * m.TileM));
            AddChild(new MeshInstance3D { Name = $"Ground_{tx}_{tz}", Mesh = GroundMesh(h, m, step, tx, tz), Position = origin, MaterialOverride = ground });
            if (WaterMesh(w, h, m, step) is { } wm)
                AddChild(new MeshInstance3D { Name = $"Water_{tx}_{tz}", Mesh = wm, Position = origin, MaterialOverride = water });
        }
    }

    /// <summary>Ground height at world (x, z) from the loaded tiles (bilinear), for placing things and tests.</summary>
    public float HeightAt(double x, double z)
    {
        var m = Manifest ?? throw new InvalidOperationException("Not loaded.");
        double fx = (x + m.SizeM / 2) / m.Spacing, fz = (z + m.SizeM / 2) / m.Spacing;
        int cells = m.Samples - 1;
        int tx = Math.Clamp((int)(fx / cells), 0, m.Tiles - 1), tz = Math.Clamp((int)(fz / cells), 0, m.Tiles - 1);
        double lx = Math.Clamp(fx - tx * cells, 0, cells - 1e-6), lz = Math.Clamp(fz - tz * cells, 0, cells - 1e-6);
        int i = (int)lx, j = (int)lz;
        double ax = lx - i, az = lz - j;
        var h = _heights[(tx, tz)];
        int s = m.Samples;
        double a = h[j * s + i] + (h[j * s + i + 1] - h[j * s + i]) * ax;
        double b = h[(j + 1) * s + i] + (h[(j + 1) * s + i + 1] - h[(j + 1) * s + i]) * ax;
        return (float)(a + (b - a) * az);
    }

    private static ArrayMesh GroundMesh(float[] h, BakedManifest m, int step, int tx, int tz)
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
            // Normal from central differences on the full-resolution samples (edges one-sided).
            float hl = h[sj * s + Math.Max(si - 1, 0)], hr = h[sj * s + Math.Min(si + 1, s - 1)];
            float hd = h[Math.Max(sj - 1, 0) * s + si], hu = h[Math.Min(sj + 1, s - 1) * s + si];
            normals[j * n + i] = new Vector3(hl - hr, 2f * (float)m.Spacing, hd - hu).Normalized();
            // Map art UV: the whole basin is 0..1 (D4).
            uvs[j * n + i] = new Vector2((float)((tx * m.TileM + i * sp) / m.SizeM), (float)((tz * m.TileM + j * sp) / m.SizeM));
        }
        return Build(verts, normals, uvs, Indices(n, _ => true));
    }

    private static ArrayMesh? WaterMesh(float[] w, float[] h, BakedManifest m, int step)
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
        if (!any) return null;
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
        var uvs = new Vector2[n * n];
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            verts[j * n + i] = new Vector3(i * sp, level[j * n + i], j * sp);
            normals[j * n + i] = Vector3.Up;
        }
        var idx = Indices(n, q => wet[q.A] || wet[q.B] || wet[q.C] || wet[q.D]);
        return idx.Length == 0 ? null : Build(verts, normals, uvs, idx);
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

    private static ArrayMesh Build(Vector3[] verts, Vector3[] normals, Vector2[] uvs, int[] indices)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
