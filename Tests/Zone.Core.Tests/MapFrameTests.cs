using Zone.Design;
using Zone.World;

namespace Zone.Tests;

public class MapFrameTests
{
    private const double Eps = 1e-9;

    [Fact]
    public void Corners_map_to_the_basin_edges()
    {
        // North-west corner of the art is -X (west), -Z (north).
        Assert.Equal((-4096.0, -4096.0), MapFrame.UvToWorld(0, 0));
        Assert.Equal((4096.0, 4096.0), MapFrame.UvToWorld(1, 1));
        Assert.Equal((0.0, 0.0), MapFrame.UvToWorld(0.5, 0.5));
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.123, 0.987)]
    [InlineData(0.776, 0.204)]
    public void Uv_round_trips(double u, double v)
    {
        var (x, z) = MapFrame.UvToWorld(u, v);
        var (u2, v2) = MapFrame.WorldToUv(x, z);
        Assert.Equal(u, u2, Eps);
        Assert.Equal(v, v2, Eps);
    }

    [Fact]
    public void Pixels_round_trip_and_scale_matches_D3()
    {
        var frame = new MapFrame(2088, 2088);
        Assert.Equal(8192.0 / 2088.0, frame.MetresPerPixelX, Eps); // 3.923 m/px

        var (x, z) = frame.PixelToWorld(1000, 1500);
        var (c, r) = frame.WorldToPixel(x, z);
        Assert.Equal(1000, c, 1e-6);
        Assert.Equal(1500, r, 1e-6);
    }

    [Fact]
    public void Map_pack_layout_parses_with_its_landmarks()
    {
        var layout = MapLayout.Parse(File.ReadAllText(LayoutPath()));

        Assert.Equal(2, layout.Version);
        Assert.Equal(2088, layout.Frame.PixelsX);
        Assert.Equal(5, layout.Landmarks.Count);

        var works = layout.Get("works_and_freight_siding");
        var village = layout.Get("central_village");
        var bridge = layout.Get("southwestern_bridge");

        // The works lie north-east of the village, the bridge south-west of it (as drawn).
        Assert.True(works.X > village.X && works.Z < village.Z);
        Assert.True(bridge.X < village.X && bridge.Z > village.Z);
        Assert.All(layout.Landmarks, l => Assert.True(MapFrame.Contains(l.X, l.Z)));
    }

    private static string LayoutPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Zone.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "design", "wierna-basin-v2", "layout.json");
    }
}
