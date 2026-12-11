using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Zone.Characters;

/// <summary>
/// A BadCharacters model's size, read from its GLB without an engine (D7: the player's size is whatever
/// BadCharacters generates). Heights in metres from the feet, bind pose.
/// </summary>
public sealed record CharacterMetrics(double Height, double Neck, double Shoulders, double Hips, double ShoulderHalfWidth,
                                      IReadOnlyList<string> Clips)
{
    /// <summary>The eyes: halfway up the head (chibi heads are big, so lower than on adult proportions).</summary>
    public double Eye => Neck + (Height - Neck) * 0.5;

    /// <summary>The same character drawn at another height (D7): every length scaled, proportions kept.</summary>
    public CharacterMetrics ScaledTo(double height)
    {
        double k = height / Height;
        return this with { Height = height, Neck = Neck * k, Shoulders = Shoulders * k, Hips = Hips * k, ShoulderHalfWidth = ShoulderHalfWidth * k };
    }

    public static CharacterMetrics FromGlb(string path)
    {
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        if (br.ReadUInt32() != 0x46546C67) throw new InvalidDataException($"{path} is not a GLB.");
        br.ReadUInt32(); br.ReadUInt32();
        int jsonLength = br.ReadInt32();
        br.ReadUInt32();
        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(br.ReadBytes(jsonLength)));
        var root = doc.RootElement;

        var nodes = root.GetProperty("nodes").EnumerateArray().ToArray();
        var parent = new Dictionary<int, int>();
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i].TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) parent[c.GetInt32()] = i;
        var byName = new Dictionary<string, int>();
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i].TryGetProperty("name", out var nm)) byName.TryAdd(nm.GetString()!, i);

        Vector3 World(int i)
        {
            var m = Matrix4x4.Identity;
            for (int? n = i; n is int k; n = parent.TryGetValue(k, out var p) ? p : null)
                m *= Local(nodes[k]);
            return m.Translation;
        }
        double? Y(params string[] names) =>
            names.Where(byName.ContainsKey).Select(n => (double?)World(byName[n]).Y).FirstOrDefault();

        // Top of the head: the BadCharacters socket, else the mesh's highest vertex.
        double height = Y("Socket_HeadTop") ?? MeshTop(root);
        double neck = Y("Neck") ?? height * 0.73;
        double shoulders = Y("LeftShoulder", "LeftUpperArm") ?? height * 0.65;
        double hips = Y("Hips") ?? height * 0.4;
        double halfWidth = byName.TryGetValue("LeftShoulder", out var ls) ? Math.Abs(World(ls).X) : height * 0.125;
        var clips = root.TryGetProperty("animations", out var anims)
            ? anims.EnumerateArray().Select(a => a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "").ToList()
            : [];
        return new CharacterMetrics(height, neck, shoulders, hips, halfWidth, clips);
    }

    // glTF stores translation, rotation (quaternion x, y, z, w) and scale; System.Numerics multiplies row vectors,
    // so a child's local matrix comes first: world = local × parent × ...
    private static Matrix4x4 Local(JsonElement node)
    {
        if (node.TryGetProperty("matrix", out var mx))
        {
            var v = mx.EnumerateArray().Select(e => e.GetSingle()).ToArray();
            return new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
        }
        var t = Vec(node, "translation", 0);
        var s = Vec(node, "scale", 1);
        var r = node.TryGetProperty("rotation", out var q)
            ? new Quaternion(q[0].GetSingle(), q[1].GetSingle(), q[2].GetSingle(), q[3].GetSingle())
            : Quaternion.Identity;
        return Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(t);
    }

    private static Vector3 Vec(JsonElement node, string name, float fallback) =>
        node.TryGetProperty(name, out var a) ? new Vector3(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle()) : new Vector3(fallback);

    private static double MeshTop(JsonElement root)
    {
        double top = 0;
        var accessors = root.GetProperty("accessors");
        foreach (var mesh in root.GetProperty("meshes").EnumerateArray())
        foreach (var prim in mesh.GetProperty("primitives").EnumerateArray())
        {
            var acc = accessors[prim.GetProperty("attributes").GetProperty("POSITION").GetInt32()];
            if (acc.TryGetProperty("max", out var max)) top = Math.Max(top, max[1].GetDouble());
        }
        return top;
    }
}

/// <summary>
/// How big the characters are drawn (D7, content/characters/characters.json): BadCharacters makes 1 m chibis; the
/// world is built at real human size, so the game scales them to <see cref="HeightM"/>, chibi proportions kept.
/// </summary>
public sealed record CharacterSettings(double HeightM)
{
    public static CharacterSettings Load(string path)
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, ReadCommentHandling = JsonCommentHandling.Skip };
        return JsonSerializer.Deserialize<CharacterSettings>(File.ReadAllText(path), options) ?? throw new InvalidDataException($"{path} is empty.");
    }
}
