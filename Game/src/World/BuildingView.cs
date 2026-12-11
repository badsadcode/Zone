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
                if (!detailed)
                {
                    // The mass is the collision: walls and roofs, no doors yet (interiors are later, D7).
                    var faces = Faces(cells[c].Lods[l]);
                    var body = new StaticBody3D { Name = "Collision" };
                    body.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = faces } });
                    cell.AddChild(body);
                }
            }
        }
        var index = System.IO.Path.Combine(bakedDir, "buildings.json");
        using (var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(index)))
        {
            var list = doc.RootElement.GetProperty("buildings");
            Buildings = list.GetArrayLength();
            // The biggest one, for the smoke test's collision probe.
            var big = list.EnumerateArray().MaxBy(b => b.GetProperty("size")[0].GetDouble() * b.GetProperty("size")[1].GetDouble());
            Probe = (big.GetProperty("pos")[0].GetSingle(), big.GetProperty("pos")[1].GetSingle(), big.GetProperty("id").GetString() ?? "");
        }
        Cells = cells.Count;
        GD.Print($"[buildings] {Buildings} buildings in {cells.Count} cells, {cells.Sum(c => c.Lods[0].Indices.Count / 3):N0} triangles, loaded in {clock.ElapsedMilliseconds} ms");
    }

    private static Godot.Collections.Array Arrays(CellMesh m)
    {
        int n = m.VertexCount;
        var pos = new Vector3[n];
        var nor = new Vector3[n];
        var col = new Color[n];
        var uv = new Vector2[n];
        for (int v = 0; v < n; v++)
        {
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
        a[(int)Mesh.ArrayType.Index] = idx;
        return a;
    }

    private static Vector3[] Faces(CellMesh m)
    {
        // Clockwise like the drawn mesh (see Arrays): Godot's collision faces are one-sided too.
        var f = new Vector3[m.Indices.Count];
        for (int k = 0; k < f.Length; k++)
        {
            int v = m.Indices[k - k % 3 + (k % 3 == 0 ? 0 : 3 - k % 3)];
            f[k] = new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
        }
        return f;
    }
}
