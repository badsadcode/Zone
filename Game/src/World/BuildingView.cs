using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Zone.Buildings;

namespace Zone.Game.World;

/// <summary>
/// The settlements (D19): BadBuilding's buildings, baked by tools/WorldBaker into merged meshes per 256 m cell
/// (buildings.bin). Each cell is two draws: the detailed buildings near the camera and the bare masses beyond.
/// The masses are also the collision. Colours and roughness ride on the vertices (building.gdshader).
/// </summary>
public partial class BuildingView : Node3D
{
    /// <summary>Where the detailed buildings give way to their masses.</summary>
    public const float DetailRange = 550f;

    public int Buildings { get; private set; }
    public int Cells { get; private set; }
    /// <summary>How abandoned the buildings are on average (D29: BadBuilding's decay).</summary>
    public double MeanDecay { get; private set; }
    /// <summary>A building's centre and id: something solid to probe.</summary>
    public (float X, float Z, string Id) Probe { get; private set; }

    /// <summary>The height where a ray straight down onto <see cref="Probe"/> first hits something solid.</summary>
    public float? ProbeHit()
    {
        var from = new Vector3(Probe.X, 2000, Probe.Z);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + Vector3.Down * 3000));
        return hit.Count > 0 ? ((Vector3)hit["position"]).Y : null;
    }

    public void Load(string bakedDir)
    {
        var path = System.IO.Path.Combine(bakedDir, "buildings.bin");
        if (!System.IO.File.Exists(path))
        {
            GD.PushWarning("[buildings] none baked: run tools/WorldBaker");
            return;
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (_, cells) = BuildingMeshFile.Read(path);
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/building.gdshader") };
        BuildingTextures.Apply(material);

        // Arrays on workers, meshes here (the rendering server wants them made on the main thread).
        var arrays = new Godot.Collections.Array[cells.Count][];
        Parallel.For(0, cells.Count, c => arrays[c] = cells[c].Lods.Select(Arrays).ToArray());
        for (int c = 0; c < cells.Count; c++)
        {
            var cell = new Node3D { Name = $"Cell_{cells[c].I}_{cells[c].J}" };
            AddChild(cell);
            for (int l = 0; l < arrays[c].Length; l++)
            {
                if (cells[c].Lods[l].Indices.Count == 0) continue;
                var mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays[c][l]);
                mesh.SurfaceSetMaterial(0, material);
                bool detailed = l == 0;
                cell.AddChild(new MeshInstance3D
                {
                    Name = detailed ? "Detail" : "Mass",
                    Mesh = mesh,
                    VisibilityRangeBegin = detailed ? 0 : DetailRange,
                    VisibilityRangeEnd = detailed ? DetailRange : 0,
                    VisibilityRangeBeginMargin = detailed ? 0 : 20,
                    VisibilityRangeEndMargin = detailed ? 20 : 0,
                });
                var inst = (MeshInstance3D)cell.GetChild(cell.GetChildCount() - 1);
                for (int s = 0; s < cells[c].Ids.Count; s++)
                {
                    if (!_where.TryGetValue(cells[c].Ids[s], out var w)) _where[cells[c].Ids[s]] = w = new Place(s, new List<MeshInstance3D>(), null);
                    w.Meshes.Add(inst);
                }
                if (!detailed)
                {
                    // The mass is the collision, one shape per building so one can be switched off (D28: walking in).
                    var body = new StaticBody3D { Name = "Collision" };
                    foreach (var (s, faces) in FacesBySlot(cells[c].Lods[l]))
                    {
                        var shape = new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = faces } };
                        body.AddChild(shape);
                        if (s < cells[c].Ids.Count) _where[cells[c].Ids[s]] = _where[cells[c].Ids[s]] with { Collision = shape };
                    }
                    cell.AddChild(body);
                }
            }
        }
        var index = Zone.Buildings.BuildingIndex.Read(System.IO.Path.Combine(bakedDir, "buildings.json"));
        Buildings = index.Count;
        MeanDecay = index.Count > 0 ? index.Average(e => e.Spec.Decay) : 0;
        // The biggest one, for the smoke test's collision probe.
        var big = index.MaxBy(b => b.Spec.Length * b.Spec.Width)!.Spec;
        Probe = ((float)big.X, (float)big.Z, big.Id);
        Cells = cells.Count;
        GD.Print($"[buildings] {Buildings} buildings in {cells.Count} cells, {cells.Sum(c => c.Lods[0].Indices.Count / 3):N0} triangles, loaded in {clock.ElapsedMilliseconds} ms");
    }

    /// <summary>A vertex-coloured mesh as a Godot mesh with one material (shared with the live houses, D28).</summary>
    public static ArrayMesh ToMesh(CellMesh m, Material material)
    {
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, Arrays(m));
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    private static Godot.Collections.Array Arrays(CellMesh m)
    {
        int n = m.VertexCount;
        var pos = new Vector3[n];
        var nor = new Vector3[n];
        var col = new Color[n];
        var uv = new Vector2[n];
        var slot = new Vector2[n];
        for (int v = 0; v < n; v++)
        {
            slot[v] = new Vector2(m.Slots.Count > v ? m.Slots[v] : 0, 0);
            pos[v] = new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
            nor[v] = new Vector3(m.Normals[v * 3], m.Normals[v * 3 + 1], m.Normals[v * 3 + 2]) / 127f;
            uint c = m.Colours[v];
            col[v] = new Color((c & 255) / 255f, (c >> 8 & 255) / 255f, (c >> 16 & 255) / 255f, (c >> 24) / 255f);
            uv[v] = new Vector2(m.Uvs[v * 2], m.Uvs[v * 2 + 1]);
        }
        // glTF winds front faces counter-clockwise, Godot clockwise: swap two corners of every triangle.
        var idx = new int[m.Indices.Count];
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            idx[t] = m.Indices[t];
            idx[t + 1] = m.Indices[t + 2];
            idx[t + 2] = m.Indices[t + 1];
        }
        var a = new Godot.Collections.Array();
        a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = pos;
        a[(int)Mesh.ArrayType.Normal] = nor;
        a[(int)Mesh.ArrayType.Color] = col;
        a[(int)Mesh.ArrayType.TexUV] = uv;
        a[(int)Mesh.ArrayType.TexUV2] = slot;
        a[(int)Mesh.ArrayType.Index] = idx;
        return a;
    }

    /// <summary>The mass's triangles grouped by building slot, wound clockwise like the drawn mesh (see Arrays):
    /// Godot's collision faces are one-sided too.</summary>
    private static IEnumerable<(int Slot, Vector3[] Faces)> FacesBySlot(CellMesh m)
    {
        var groups = new SortedDictionary<int, List<Vector3>>();
        for (int t = 0; t + 2 < m.Indices.Count; t += 3)
        {
            int s = m.Slots.Count > 0 ? (int)m.Slots[m.Indices[t]] : 0;
            if (!groups.TryGetValue(s, out var l)) groups[s] = l = new List<Vector3>();
            foreach (int k in new[] { 0, 2, 1 })
            {
                int v = m.Indices[t + k];
                l.Add(new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]));
            }
        }
        foreach (var (s, l) in groups) yield return (s, l.ToArray());
    }

    /// <summary>Where a building is in the baked cells: its slot, the meshes it is drawn in, its collision.</summary>
    private sealed record Place(int Slot, List<MeshInstance3D> Meshes, CollisionShape3D? Collision);
    private readonly Dictionary<string, Place> _where = new();

    /// <summary>Hides a building's baked copy (drawing and collision) while the game draws it live (D28), or shows it again.</summary>
    public void SetLive(string id, bool live)
    {
        if (!_where.TryGetValue(id, out var w)) return;
        foreach (var mi in w.Meshes) mi.SetInstanceShaderParameter("hidden_slot", live ? w.Slot : -1f);
        if (w.Collision is not null) w.Collision.Disabled = live;
    }
}
