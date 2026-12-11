using System;
using System.Collections.Generic;
using Godot;
using Zone.Terrain;

namespace Zone.Game.World;

/// <summary>
/// The brooks at 1 m (D23). The terrain is 4 m; a brook is 4–12 m wide. Near a brook each 4 m quad is split into 4×4
/// quads of 1 m whose heights come from the same carve the generator used (<see cref="Brooks"/>), on the ground as
/// it was before the brooks. The generator's 4 m samples are that function sampled, so corners agree; along an edge
/// shared with an unsplit quad the split side follows the straight edge, so there are no cracks. The water is split
/// the same way with the brook's own level.
/// </summary>
public sealed class BrookDetail
{
    public const int Split = 4;   // 4 m / 4 = 1 m
    private readonly Brooks _brooks;
    private readonly Func<double, double, double> _bank;
    private readonly BakedManifest _m;

    /// <param name="bank">The ground before the brooks at world (x, z).</param>
    public BrookDetail(Brooks brooks, Func<double, double, double> bank, BakedManifest m)
    {
        _brooks = brooks; _bank = bank; _m = m;
    }

    public double Ground(double x, double z) => _brooks.Carve(_bank(x, z), x, z);

    /// <summary>Which 4 m quads of a tile are split: those with a corner on a brook's reshaped ground. Null: none.</summary>
    public bool[]? Zone(int tx, int tz)
    {
        int s = _m.Samples, q = s - 1;
        var near = new bool[s * s];
        bool any = false;
        for (int j = 0; j < s; j++)
        for (int i = 0; i < s; i++)
        {
            var (x, z) = World(tx, tz, i, j);
            near[j * s + i] = _brooks.Nearest(x, z, out _, out _, out _, out _, out _);
            any |= near[j * s + i];
        }
        if (!any) return null;
        // Also the quads touching the channel between samples: a 4 m brook can slip between them.
        var zone = new bool[q * q];
        for (int j = 0; j < q; j++)
        for (int i = 0; i < q; i++)
        {
            var (x, z) = World(tx, tz, i + 0.5, j + 0.5);
            zone[j * q + i] = near[j * s + i] || near[j * s + i + 1] || near[(j + 1) * s + i] || near[(j + 1) * s + i + 1]
                              || _brooks.Nearest(x, z, out _, out _, out _, out _, out _);
        }
        return zone;
    }

    private (double X, double Z) World(int tx, int tz, double i, double j) =>
        (-_m.SizeM / 2 + tx * _m.TileM + i * _m.Spacing, -_m.SizeM / 2 + tz * _m.TileM + j * _m.Spacing);

    /// <summary>
    /// Appends the split ground quads of a tile (tile-local positions). <paramref name="h"/> is the tile's 4 m
    /// heights; UVs map the whole basin to 0..1 like the rest of the ground.
    /// </summary>
    public void AppendGround(bool[] zone, float[] h, int tx, int tz, List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<int> idx)
    {
        int s = _m.Samples, q = s - 1;
        float sp = (float)_m.Spacing, sub = sp / Split;
        for (int j = 0; j < q; j++)
        for (int i = 0; i < q; i++)
        {
            if (!zone[j * q + i]) continue;
            // Edges shared with an unsplit quad (or the tile's edge) follow the straight 4 m edge.
            bool west = i == 0 || !zone[j * q + i - 1], east = i == q - 1 || !zone[j * q + i + 1];
            bool north = j == 0 || !zone[(j - 1) * q + i], south = j == q - 1 || !zone[(j + 1) * q + i];
            float h00 = h[j * s + i], h10 = h[j * s + i + 1], h01 = h[(j + 1) * s + i], h11 = h[(j + 1) * s + i + 1];
            int first = verts.Count;
            for (int b = 0; b <= Split; b++)
            for (int a = 0; a <= Split; a++)
            {
                float lx = i * sp + a * sub, lz = j * sp + b * sub;
                var (x, z) = World(tx, tz, i + (double)a / Split, j + (double)b / Split);
                float u = (float)a / Split, v = (float)b / Split;
                float y;
                if ((a == 0 && west) || (a == Split && east) || (b == 0 && north) || (b == Split && south))
                    y = (a == 0 || a == Split) && (b == 0 || b == Split)
                        ? (a == 0 ? (b == 0 ? h00 : h01) : (b == 0 ? h10 : h11))
                        : a == 0 || a == Split
                            ? Mathf.Lerp(a == 0 ? h00 : h10, a == 0 ? h01 : h11, v)
                            : Mathf.Lerp(b == 0 ? h00 : h01, b == 0 ? h10 : h11, u);
                else y = (float)Ground(x, z);
                verts.Add(new Vector3(lx, y, lz));
                const double e = 0.5;
                double gl = Ground(x - e, z), gr = Ground(x + e, z), gd = Ground(x, z - e), gu = Ground(x, z + e);
                normals.Add(new Vector3((float)(gl - gr), (float)(2 * e), (float)(gd - gu)).Normalized());
                uvs.Add(new Vector2((float)((x + _m.SizeM / 2) / _m.SizeM), (float)((z + _m.SizeM / 2) / _m.SizeM)));
            }
            AddGrid(idx, first);
        }
    }

    /// <summary>
    /// Appends the split water of a tile: in the split quads where the water is the brook's own (not a lake's or the
    /// Wierna's), sub-quads where the brook's level stands above the 1 m ground. Returns the quads it took over, whose
    /// 4 m water quads must be left out.
    /// </summary>
    public bool[] AppendWater(bool[] zone, float[] w, int tx, int tz, List<Vector3> verts, List<int> idx)
    {
        int s = _m.Samples, q = s - 1;
        float sp = (float)_m.Spacing, sub = sp / Split;
        var taken = new bool[q * q];
        var level = new float[(Split + 1) * (Split + 1)];
        var wet = new bool[(Split + 1) * (Split + 1)];
        for (int j = 0; j < q; j++)
        for (int i = 0; i < q; i++)
        {
            if (!zone[j * q + i]) continue;
            // Only where any 4 m water here is the brook's: a lake or the Wierna keeps its own surface.
            bool own = true;
            foreach (var (ci, cj) in new[] { (i, j), (i + 1, j), (i, j + 1), (i + 1, j + 1) })
            {
                float lv = w[cj * s + ci];
                if (float.IsNaN(lv)) continue;
                var (x, z) = World(tx, tz, ci, cj);
                if (!_brooks.Nearest(x, z, out double d, out double bl, out double half, out _, out _) || d > half + 2 || Math.Abs(bl - lv) > 0.25)
                    own = false;
            }
            if (!own) continue;
            taken[j * q + i] = true;
            bool anyWet = false;
            for (int b = 0; b <= Split; b++)
            for (int a = 0; a <= Split; a++)
            {
                var (x, z) = World(tx, tz, i + (double)a / Split, j + (double)b / Split);
                int k = b * (Split + 1) + a;
                if (_brooks.Nearest(x, z, out _, out double bl, out _, out _, out _))
                {
                    level[k] = (float)bl;
                    wet[k] = Ground(x, z) < bl;
                }
                else { level[k] = float.NaN; wet[k] = false; }
                anyWet |= wet[k];
            }
            if (!anyWet) continue;
            // Corners off the brook borrow a neighbour's level (the bank hides the edge, as on the 4 m water).
            for (int k = 0; k < level.Length; k++)
                if (float.IsNaN(level[k]))
                    for (int o = 0; o < level.Length && float.IsNaN(level[k]); o++)
                        if (!float.IsNaN(level[o])) level[k] = level[o];
            int first = verts.Count;
            for (int b = 0; b <= Split; b++)
            for (int a = 0; a <= Split; a++)
                verts.Add(new Vector3(i * sp + a * sub, level[b * (Split + 1) + a], j * sp + b * sub));
            for (int b = 0; b < Split; b++)
            for (int a = 0; a < Split; a++)
            {
                int k00 = b * (Split + 1) + a, k10 = k00 + 1, k01 = k00 + Split + 1, k11 = k01 + 1;
                if (!(wet[k00] || wet[k10] || wet[k01] || wet[k11])) continue;
                idx.AddRange([first + k00, first + k10, first + k01, first + k10, first + k11, first + k01]);
            }
        }
        return taken;
    }

    /// <summary>The split ground of a tile as collision faces (world positions), for the player near a brook.</summary>
    public Vector3[] Faces(bool[] zone, float[] h, int tx, int tz)
    {
        var verts = new List<Vector3>(); var normals = new List<Vector3>(); var uvs = new List<Vector2>(); var idx = new List<int>();
        AppendGround(zone, h, tx, tz, verts, normals, uvs, idx);
        var origin = new Vector3((float)(-_m.SizeM / 2 + tx * _m.TileM), 0, (float)(-_m.SizeM / 2 + tz * _m.TileM));
        var faces = new Vector3[idx.Count];
        for (int k = 0; k < idx.Count; k++) faces[k] = verts[idx[k]] + origin;
        return faces;
    }

    private static void AddGrid(List<int> idx, int first)
    {
        for (int b = 0; b < Split; b++)
        for (int a = 0; a < Split; a++)
        {
            int k00 = first + b * (Split + 1) + a, k10 = k00 + 1, k01 = k00 + Split + 1, k11 = k01 + 1;
            idx.AddRange([k00, k10, k01, k10, k11, k01]);
        }
    }
}
