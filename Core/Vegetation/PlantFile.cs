namespace Zone.Vegetation;

/// <summary>
/// Baked plants (<c>plants.bin</c>, D17): a header ("ZPL1", count) and 28 bytes per plant:
/// layer u8, variant u8, species u16, cell x i16, cell z i16, x y z f32, yaw f32, scale f32.
/// </summary>
public static class PlantFile
{
    private const uint Magic = 0x314C505A;   // "ZPL1"

    public static void Write(string path, IReadOnlyList<Plant> plants)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write(Magic);
        w.Write(plants.Count);
        foreach (var p in plants)
        {
            w.Write((byte)p.Layer); w.Write(p.Variant); w.Write(p.Species);
            w.Write(p.CellX); w.Write(p.CellZ);
            w.Write(p.X); w.Write(p.Y); w.Write(p.Z); w.Write(p.Yaw); w.Write(p.Scale);
        }
    }

    public static Plant[] Read(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (r.ReadUInt32() != Magic) throw new InvalidDataException($"{path} is not a plant file.");
        var plants = new Plant[r.ReadInt32()];
        for (int i = 0; i < plants.Length; i++)
        {
            // Same order as Write.
            var layer = (PlantLayer)r.ReadByte();
            byte variant = r.ReadByte();
            ushort species = r.ReadUInt16();
            short cx = r.ReadInt16(), cz = r.ReadInt16();
            float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle(), yaw = r.ReadSingle(), scale = r.ReadSingle();
            plants[i] = new Plant(layer, cx, cz, species, variant, x, y, z, yaw, scale);
        }
        return plants;
    }
}
