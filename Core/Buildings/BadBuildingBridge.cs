using System.Numerics;
using System.Text.Json;
using BadBuilding.Model;

namespace Zone.Buildings;

/// <summary>
/// A planned building as BadBuilding's request (D19), the same in the baker and in the game: the game rebuilds a house
/// to walk into (D28) and must get the very building that was baked. Plan coordinates are relative to the building's
/// centre (x, z), heights to its lowest ground.
/// </summary>
public static class BuildingRequests
{
    /// <summary>Buildings by 50 m bucket, for finding a building's neighbours.</summary>
    public static Dictionary<(int, int), List<BuildingSpec>> Near(IEnumerable<BuildingSpec> specs)
    {
        var near = new Dictionary<(int, int), List<BuildingSpec>>();
        foreach (var s in specs)
        {
            var k = ((int)Math.Floor(s.X / 50), (int)Math.Floor(s.Z / 50));
            if (!near.TryGetValue(k, out var l)) near[k] = l = [];
            l.Add(s);
        }
        return near;
    }

    public static BuildingRequest For(BuildingSpec s, Dictionary<(int, int), List<BuildingSpec>> near)
    {
        float baseY = (float)s.Ground.Min();
        Vector2 Local(double x, double z) => new((float)(x - s.X), (float)(z - s.Z));
        var neighbours = new List<Ring>();
        int ci = (int)Math.Floor(s.X / 50), cj = (int)Math.Floor(s.Z / 50);
        for (int i = ci - 1; i <= ci + 1; i++)
        for (int j = cj - 1; j <= cj + 1; j++)
            if (near.TryGetValue((i, j), out var l))
                foreach (var o in l)
                    if (o.Id != s.Id && Math.Abs(o.X - s.X) < 25 + o.Length && Math.Abs(o.Z - s.Z) < 25 + o.Length)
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
            Decay = (float)s.Decay,
            FromOsm = false,
            Neighbours = neighbours,
            Streets = s.Street is { } st ? [new StreetLine(st.Select(p => Local(p.X, p.Z)).ToList(), (float)s.StreetHalfWidth)] : [],
        };
    }
}

/// <summary>BadBuilding meshes into the game's vertex-coloured form (D19): colour and roughness packed per vertex.</summary>
public static class BuildingMeshes
{
    /// <summary>
    /// Appends a mesh, coloured by <paramref name="materials"/>, moved by <paramref name="offset"/>, its vertices tagged
    /// with <paramref name="slot"/>. <paramref name="keep"/> (role, triangle's centre) leaves triangles out when false.
    /// Returns the triangles appended.
    /// </summary>
    public static long Append(CellMesh into, BadBuilding.Geometry.Mesh mesh, IReadOnlyDictionary<string, MaterialDef> materials,
                              Vector3 offset, float slot = 0, Func<string, Vector3, bool>? keep = null)
    {
        int first = into.VertexCount;
        for (int v = 0; v < mesh.Positions.Count; v++)
        {
            var p = mesh.Positions[v] + offset;
            into.Positions.Add(p.X); into.Positions.Add(p.Y); into.Positions.Add(p.Z);
            var q = mesh.Normals[v].LengthSquared() > 0 ? Vector3.Normalize(mesh.Normals[v]) : Vector3.UnitY;
            into.Normals.Add((sbyte)Math.Round(q.X * 127)); into.Normals.Add((sbyte)Math.Round(q.Y * 127)); into.Normals.Add((sbyte)Math.Round(q.Z * 127));
            into.Uvs.Add(0); into.Uvs.Add(0);   // UV.x: the surface texture (BuildingSurfaces.Layer), set per material below
            into.Colours.Add(0);
            into.Slots.Add(slot);
        }
        long tris = 0;
        foreach (var (role, idx) in mesh.Groups)
        {
            var d = materials.TryGetValue(role, out var md) ? md : new MaterialDef(role, new Vector3(0.8f), 0.9f, 0f);
            uint colour = Pack(d);
            string surface = BadBuilding.Model.Surfaces.Of(d);
            for (int t = 0; t + 2 < idx.Count; t += 3)
            {
                if (keep is not null && !keep(role, (mesh.Positions[idx[t]] + mesh.Positions[idx[t + 1]] + mesh.Positions[idx[t + 2]]) / 3)) continue;
                for (int c = 0; c < 3; c++)
                {
                    into.Indices.Add(first + idx[t + c]);
                    into.Colours[first + idx[t + c]] = colour;   // a vertex belongs to one material's polygon (Mesh.AddPolygon)
                    into.Uvs[(first + idx[t + c]) * 2] = BuildingSurfaces.Layer(role, surface, mesh.Normals[idx[t + c]]);
                }
                tris++;
            }
        }
        return tris;
    }

    /// <summary>sRGB colour bytes and, in alpha, roughness (low 7 bits) and metallic (top bit). Glass is drawn opaque,
    /// dark and smooth in the baked cells.</summary>
    public static uint Pack(MaterialDef d)
    {
        static uint Srgb(float linear)
        {
            float c = Math.Clamp(linear, 0, 1);
            float s = c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;
            return (uint)Math.Round(s * 255);
        }
        uint rough = (uint)Math.Round(Math.Clamp(d.Roughness, 0, 1) * 127) | (d.Metallic > 0.5f ? 128u : 0u);
        if (d.Alpha < 1f) rough = 8;
        return Srgb(d.Color.X) | Srgb(d.Color.Y) << 8 | Srgb(d.Color.Z) << 16 | rough << 24;
    }
}

/// <summary>
/// The surface textures buildings are drawn with (D30): BadBuilding says what each material is made of
/// (<see cref="BadBuilding.Model.Surfaces"/>, its D47), the game has one texture per surface
/// (<c>Game/assets/building</c>, made by tools/groundgen from Tom's pack). A vertex carries its layer + 1 in UV.x (0: no
/// texture).
/// </summary>
public static class BuildingSurfaces
{
    /// <summary>The texture layers, in the order of the game's texture array.</summary>
    public static IReadOnlyList<string> Layers => BadBuilding.Model.Surfaces.All;

    /// <summary>A vertex's UV.x: its surface's layer + 1, or 0. Flat roofs are felt, whatever their colour says.</summary>
    public static float Layer(string role, string surface, Vector3 normal)
    {
        if (role == "roof" && normal.Y > 0.97f * normal.Length()) surface = BadBuilding.Model.Surfaces.Felt;
        int i = Array.IndexOf(BadBuilding.Model.Surfaces.All, surface);
        return i + 1;
    }
}

/// <summary>
/// <c>buildings.json</c> (D19, D28): every building the bake built, with the plan it was built from (so the game can
/// rebuild it exactly) and what BadBuilding made of it (style, levels, height).
/// </summary>
public static class BuildingIndex
{
    public sealed record Entry(BuildingSpec Spec, string Style, int Levels, double Height, int CellI, int CellJ);

    public static object Row(BuildingSpec s, string style, int levels, double height, (int I, int J) cell) => new
    {
        id = s.Id, place = s.Place, x = s.X, z = s.Z, angle = s.Angle, length = s.Length, width = s.Width,
        spec_style = s.Style, type = s.Type, spec_levels = s.Levels, preset = s.Preset, start_year = s.StartYear,
        corners = s.Corners.Select(c => new[] { c.X, c.Z }), ground = s.Ground,
        street = s.Street?.Select(p => new[] { p.X, p.Z }), street_half = s.StreetHalfWidth, decay = s.Decay,
        style, levels, height = Math.Round(height, 1), cell = new[] { cell.I, cell.J },
    };

    public static List<Entry> Read(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var list = new List<Entry>();
        foreach (var b in doc.RootElement.GetProperty("buildings").EnumerateArray())
        {
            static string? Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            static int? Int(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
            static List<(double X, double Z)> Pts(JsonElement a) => a.EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble())).ToList();
            string id = b.GetProperty("id").GetString()!;
            var spec = new BuildingSpec(id, SettlementPlanner.Seed(id), Str(b, "place"), b.GetProperty("x").GetDouble(), b.GetProperty("z").GetDouble(),
                b.GetProperty("angle").GetDouble(), b.GetProperty("length").GetDouble(), b.GetProperty("width").GetDouble(),
                Str(b, "spec_style")!, Str(b, "type"), Int(b, "spec_levels"), Str(b, "preset"), Int(b, "start_year"),
                Pts(b.GetProperty("corners")), b.GetProperty("ground").EnumerateArray().Select(g => g.GetDouble()).ToList(),
                b.TryGetProperty("street", out var st) && st.ValueKind == JsonValueKind.Array ? Pts(st) : null, b.GetProperty("street_half").GetDouble(),
                b.TryGetProperty("decay", out var dc) ? dc.GetDouble() : 0);
            var cell = b.GetProperty("cell");
            list.Add(new Entry(spec, Str(b, "style") ?? spec.Style, Int(b, "levels") ?? 1, b.GetProperty("height").GetDouble(), cell[0].GetInt32(), cell[1].GetInt32()));
        }
        return list;
    }
}
