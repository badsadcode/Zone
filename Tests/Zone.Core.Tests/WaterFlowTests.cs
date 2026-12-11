using Zone.Terrain;
using Zone.World;

namespace Zone.Tests;

/// <summary>The water field: rivers flow downstream, fastest mid-channel; lakes are still (D22).</summary>
public class WaterFlowTests
{
    /// <summary>A 40 m wide river running east along z = 0 and a lake around (0, 200).</summary>
    private static (WorldRecipe Recipe, Grid Water) World()
    {
        var water = new Grid(129, 4, -256, float.NaN);
        for (int j = 0; j < water.Size; j++)
        for (int i = 0; i < water.Size; i++)
        {
            double x = water.X(i), z = water.Z(j);
            if (Math.Abs(z) <= 20 || x * x + (z - 200) * (z - 200) <= 40 * 40) water[i, j] = 190;
        }
        var recipe = new WorldRecipe
        {
            Format = WorldRecipe.ExpectedFormat, World = "test", Title = "test", SizeM = 512,
            Landcover = new LandCoverInfo("", "", [1, 1], []), Landmarks = [], Roads = [], Rail = [], Places = [],
            Rivers = [new River("river", "river", null, [[-300, 0, 40], [300, 0, 40]])],
            Lakes = [new Lake("lake", 5000, [[-45, 155], [45, 155], [45, 245], [-45, 245]])],
        };
        return (recipe, water);
    }

    private static int At(Grid g, double x, double z) =>
        (int)Math.Round((z - g.Origin) / g.Cell) * g.Size + (int)Math.Round((x - g.Origin) / g.Cell);

    [Fact]
    public void Rivers_flow_downstream_fastest_in_the_middle()
    {
        var (recipe, water) = World();
        var f = WaterFlow.Build(recipe, water);
        int mid = At(water, 0, 0), bank = At(water, 0, 16);
        Assert.True(f.VelX[mid] > 0.5, $"mid-channel {f.VelX[mid]:F2} m/s east");
        Assert.True(Math.Abs(f.VelZ[mid]) < 0.05);
        Assert.True(f.VelX[bank] < f.VelX[mid] * 0.6, $"bank {f.VelX[bank]:F2} vs mid {f.VelX[mid]:F2}");
        Assert.True(f.Shore[mid] < -15 && f.Shore[At(water, 0, 40)] > 15, "shore distance is signed");
    }

    [Fact]
    public void Lakes_are_still_and_the_file_keeps_it_all()
    {
        var (recipe, water) = World();
        var f = WaterFlow.Build(recipe, water);
        int lake = At(water, 0, 200);
        Assert.Equal((0f, 0f, 1f), (f.VelX[lake], f.VelZ[lake], f.Calm[lake]));

        var path = Path.GetTempFileName();
        try
        {
            f.Write(path);
            var g = WaterFlow.Read(path);
            int mid = At(water, 0, 0);
            Assert.Equal(f.Size, g.Size);
            Assert.Equal(f.VelX[mid], g.VelX[mid], 0.011);
            Assert.Equal(f.Shore[mid], g.Shore[mid], 0.26);
            Assert.Equal(1f, g.Calm[lake], 0.01);
        }
        finally { File.Delete(path); }
    }
}
