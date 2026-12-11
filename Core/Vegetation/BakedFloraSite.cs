using Zone.Terrain;

namespace Zone.Vegetation;

/// <summary>
/// The basin as placement sees it (D17): heights and water from the generated terrain, land class and road/rail
/// distances from the surface map (D14), plus distance to water and forest share computed once here.
/// </summary>
public sealed class BakedFloraSite : IFloraSite
{
    private readonly Grid _h, _w;
    private readonly byte[] _surface;
    private readonly int _s;
    private readonly float[] _waterDist, _forestShare;

    public BakedFloraSite(TerrainResult terrain, byte[] surface, int surfaceSize)
    {
        _h = terrain.Height;
        _w = terrain.Water;
        _surface = surface;
        _s = surfaceSize;
        int n = _h.Size;

        var wet = new bool[n * n];
        for (int k = 0; k < wet.Length; k++) wet[k] = !float.IsNaN(_w.Data[k]);
        (_waterDist, _) = DistanceField.Compute(wet, n);
        for (int k = 0; k < _waterDist.Length; k++) _waterDist[k] *= (float)_h.Cell;

        var forest = new float[_s * _s];
        for (int k = 0; k < forest.Length; k++) forest[k] = (_surface[k * 3] & 15) == 1 ? 1f : 0f;
        _forestShare = Blur.Gaussian(forest, _s, 3);   // ~12 m
    }

    private int Index(double x, double z, int size, double cell)
    {
        int i = Math.Clamp((int)Math.Round((x - _h.Origin) / cell), 0, size - 1);
        int j = Math.Clamp((int)Math.Round((z - _h.Origin) / cell), 0, size - 1);
        return j * size + i;
    }

    public double Height(double x, double z) => _h.Sample(x, z);
    public int Class(double x, double z) => _surface[Index(x, z, _s, _h.Cell) * 3] & 15;
    public double RoadEdge(double x, double z) => Decode(_surface[Index(x, z, _s, _h.Cell) * 3 + 1]);
    public double RailEdge(double x, double z) => Decode(_surface[Index(x, z, _s, _h.Cell) * 3 + 2]);
    public double WaterDistance(double x, double z) => _waterDist[Index(x, z, _h.Size, _h.Cell)];
    public double ForestShare(double x, double z) => _forestShare[Index(x, z, _s, _h.Cell)];

    public double WaterDepth(double x, double z)
    {
        float w = _w.Data[Index(x, z, _h.Size, _h.Cell)];
        return float.IsNaN(w) ? 0 : Math.Max(0, w - _h.Sample(x, z));
    }

    public double Slope(double x, double z)
    {
        double e = _h.Cell;
        double dx = (_h.Sample(x + e, z) - _h.Sample(x - e, z)) / (2 * e);
        double dz = (_h.Sample(x, z + e) - _h.Sample(x, z - e)) / (2 * e);
        return Math.Sqrt(dx * dx + dz * dz);
    }

    private static double Decode(byte v) => (v - SurfaceMap.DistanceZero) / SurfaceMap.DistanceScale;
}
