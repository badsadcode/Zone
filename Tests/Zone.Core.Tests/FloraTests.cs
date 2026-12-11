using Zone.Vegetation;

namespace Zone.Tests;

/// <summary>Placement keeps its promises on a small made-up world (D17).</summary>
public class FloraTests
{
    /// <summary>
    /// A 600 m test strip, west to east: forest (rising from 190 to 320 m) | meadow | orchard | marsh and a river,
    /// with a road along z = 0.
    /// </summary>
    private sealed class Strip : IFloraSite
    {
        public double Height(double x, double z) => x < 0 ? 190 + Math.Min(130, -x * 0.6) : 190;
        public int Class(double x, double z) => x < 0 ? 1 : x < 150 ? 3 : x < 300 ? 5 : x < 480 ? 4 : 0;
        public double RoadEdge(double x, double z) => Math.Abs(z) - 3.5;
        public double RailEdge(double x, double z) => 1000;
        public double WaterDepth(double x, double z) => x >= 480 ? 1.5 : 0;
        public double WaterDistance(double x, double z) => Math.Max(0, 480 - x);
        public double ForestShare(double x, double z) => x < -30 ? 1 : x < 0 ? 0.7 : 0;
        public double Slope(double x, double z) => 0.1;
    }

    private static readonly IReadOnlyList<Species> All =
        FloraScatter.LoadSpecies(Path.Combine(Repo.Root, "content", "vegetation", "flora.json"));

    private static List<Plant> Plants => FloraScatter.Scatter(new Strip(), All, -300, -100, 600, 100, 99);

    private static string Name(Plant p) => All[p.Species].Id;

    [Fact]
    public void Nothing_grows_on_the_road_or_in_deep_water()
    {
        var site = new Strip();
        Assert.All(Plants, p => Assert.True(site.RoadEdge(p.X, p.Z) >= 1.2, $"{Name(p)} on the road at z={p.Z:F1}"));
        Assert.All(Plants, p => Assert.True(site.WaterDepth(p.X, p.Z) <= 0.5, $"{Name(p)} in deep water"));
    }

    [Fact]
    public void Forest_is_dense_and_conifers_take_the_high_ground()
    {
        var forest = Plants.Where(p => p.Layer == PlantLayer.Tree && p.X < -40).ToList();
        Assert.InRange(forest.Count / (260.0 * 200 / 36), 0.6, 0.95);   // ~0.8 of the 6 m cells
        bool Conifer(Plant p) => Name(p) is "scots_pine" or "norway_spruce" or "european_larch";
        double low = forest.Where(p => p.X > -120).Average(p => Conifer(p) ? 1.0 : 0);
        double high = forest.Where(p => p.X < -220).Average(p => Conifer(p) ? 1.0 : 0);
        Assert.True(high > low + 0.3, $"conifer share low {low:P0}, high {high:P0}");
    }

    [Fact]
    public void Orchards_stand_in_rows_of_fruit_trees()
    {
        var orchard = Plants.Where(p => p.Layer == PlantLayer.Tree && p.X is > 150 and < 300).ToList();
        Assert.NotEmpty(orchard);
        Assert.All(orchard, p =>
        {
            Assert.Contains(Name(p), new[] { "domestic_apple", "common_pear", "european_plum", "sour_cherry", "white_willow", "small-leaved_lime", "english_oak", "silver_birch" });
            Assert.Equal(3.0, Math.Abs(p.X % 6.0), 3);   // on the lattice: cell centres
        });
        Assert.True(orchard.Count(p => Name(p) is "domestic_apple" or "common_pear" or "european_plum" or "sour_cherry") > orchard.Count * 0.9);
    }

    [Fact]
    public void Reeds_grow_in_the_marsh_and_at_the_shore()
    {
        var reeds = Plants.Where(p => p.Layer == PlantLayer.Reed).ToList();
        Assert.NotEmpty(reeds);
        Assert.All(reeds, p => Assert.True(p.X > 300, $"reed at x={p.X:F0}, outside the marsh"));
    }

    [Fact]
    public void Placement_is_deterministic_and_round_trips()
    {
        Assert.Equal(Plants, Plants);
        var path = Path.Combine(Path.GetTempPath(), $"zone-plants-{Environment.ProcessId}.bin");
        try
        {
            PlantFile.Write(path, Plants);
            Assert.Equal(Plants, PlantFile.Read(path));
        }
        finally { File.Delete(path); }
    }
}
