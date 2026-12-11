using System.IO.Compression;

namespace Zone.Buildings;

/// <summary>
/// One merged mesh: every building of a cell at one level of detail (D19). Positions are world metres; normals are
/// signed bytes; colour is sRGB bytes with the roughness in alpha (its top bit: metallic); uv is BadBuilding's
/// (1 unit = 4 m). Triangles index into the vertices, counter-clockwise from outside (glTF).
/// </summary>
public sealed class CellMesh
{
    public List<float> Positions { get; } = [];
    public List<sbyte> Normals { get; } = [];
    public List<uint> Colours { get; } = [];
    public List<float> Uvs { get; } = [];
    /// <summary>Which building of the cell each vertex belongs to (its index in <see cref="BuildingCell.Ids"/>): the game
    /// hides one building when it draws it live (D28).</summary>
    public List<float> Slots { get; } = [];
    public List<int> Indices { get; } = [];
    public int VertexCount => Positions.Count / 3;
}

/// <summary>A cell of the building grid: its level-of-detail meshes, index 0 the most detailed; the last one also
/// serves as the collision shape (BadBuilding's bare mass, D19).</summary>
public sealed record BuildingCell(int I, int J, IReadOnlyList<CellMesh> Lods)
{
    /// <summary>The buildings in the cell, by slot (D28).</summary>
    public IReadOnlyList<string> Ids { get; init; } = [];
}

/// <summary>
/// <c>buildings.bin</c> (D19): every building cell of the world, gzipped. Header "ZBLD", version, cell size, count;
/// then per cell i, j, the number of levels and each level's vertices and indices.
/// </summary>
public static class BuildingMeshFile
{
    private const uint Magic = 0x444C425A;   // "ZBLD"
    private const int Version = 2;   // 2: building slots (D28)

    public static void Write(string path, double cellSize, IReadOnlyList<BuildingCell> cells)
    {
        using var file = File.Create(path);
        using var gz = new GZipStream(file, CompressionLevel.Fastest);
        using var w = new BinaryWriter(gz);
        w.Write(Magic); w.Write(Version); w.Write(cellSize); w.Write(cells.Count);
        foreach (var c in cells)
        {
            w.Write(c.I); w.Write(c.J);
            w.Write(c.Ids.Count);
            foreach (var id in c.Ids) w.Write(id);
            w.Write(c.Lods.Count);
            foreach (var m in c.Lods)
            {
                w.Write(m.VertexCount); w.Write(m.Indices.Count);
                foreach (var f in m.Positions) w.Write(f);
                foreach (var n in m.Normals) w.Write(n);
                foreach (var col in m.Colours) w.Write(col);
                foreach (var f in m.Uvs) w.Write(f);
                for (int k = 0; k < m.VertexCount; k++) w.Write((ushort)(k < m.Slots.Count ? m.Slots[k] : 0));   // slot 0 if none given
                foreach (var i in m.Indices) w.Write(i);
            }
        }
    }

    public static (double CellSize, List<BuildingCell> Cells) Read(string path)
    {
        using var file = File.OpenRead(path);
        using var gz = new GZipStream(file, CompressionMode.Decompress);
        using var r = new BinaryReader(new BufferedStream(gz, 1 << 20));
        if (r.ReadUInt32() != Magic) throw new InvalidDataException($"{path}: not a buildings file.");
        if (r.ReadInt32() is var v && v != Version) throw new InvalidDataException($"{path}: version {v}, expected {Version}.");
        double cellSize = r.ReadDouble();
        int count = r.ReadInt32();
        var cells = new List<BuildingCell>(count);
        for (int c = 0; c < count; c++)
        {
            int i = r.ReadInt32(), j = r.ReadInt32();
            var ids = new string[r.ReadInt32()];
            for (int k = 0; k < ids.Length; k++) ids[k] = r.ReadString();
            int lods = r.ReadInt32();
            var meshes = new List<CellMesh>(lods);
            for (int l = 0; l < lods; l++)
            {
                int nv = r.ReadInt32(), ni = r.ReadInt32();
                var m = new CellMesh();
                for (int k = 0; k < nv * 3; k++) m.Positions.Add(r.ReadSingle());
                for (int k = 0; k < nv * 3; k++) m.Normals.Add(r.ReadSByte());
                for (int k = 0; k < nv; k++) m.Colours.Add(r.ReadUInt32());
                for (int k = 0; k < nv * 2; k++) m.Uvs.Add(r.ReadSingle());
                for (int k = 0; k < nv; k++) m.Slots.Add(r.ReadUInt16());
                for (int k = 0; k < ni; k++) m.Indices.Add(r.ReadInt32());
                meshes.Add(m);
            }
            cells.Add(new BuildingCell(i, j, meshes) { Ids = ids });
        }
        return (cellSize, cells);
    }
}
