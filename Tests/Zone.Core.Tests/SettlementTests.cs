using Zone.Buildings;
using Zone.Vegetation;
using Zone.World;

namespace Zone.Tests;

/// <summary>Settlement planning keeps buildings off roads, water and each other (D19).</summary>
public class SettlementTests
{
    /// <summary>Flat ground at 200 m; a road along z = 0 (7 m wide); a river south of z = 150; a hill east of x = 400.</summary>
    private sealed class Site : IFloraSite
    {
        public double Height(double x, double z) => x > 400 ? 200 + (x - 400) * 0.5 : 200;
        public int Class(double x, double z) => z > 150 ? 0 : 6;
        public double RoadEdge(double x, double z) => Math.Abs(z) - 3.5;
        public double RailEdge(double x, double z) => 1000;
        public double WaterDepth(double x, double z) => z > 150 ? 1 : 0;
        public double WaterDistance(double x, double z) => Math.Max(0, 150 - z);
        public double ForestShare(double x, double z) => 0;
        public double Slope(double x, double z) => x > 400 ? 0.5 : 0;
    }

    private static RecipeBuilding Roof(double x, double z, string roof = "red", double angle = 0.3) =>
        new($"building@{x:0},{z:0}", [x, z], angle, "roof", "settlement@0,0", ArtLengthM: 30, ArtWidthM: 22, Roof: roof);

    private static WorldRecipe Recipe(params RecipeBuilding[] buildings) => new()
    {
        Format = WorldRecipe.ExpectedFormat, World = "test", Title = "test", SizeM = 2000,
        Landcover = new LandCoverInfo("", "", [1, 1], []),
        Landmarks = [], Rivers = [], Lakes = [], Rail = [],
        Roads = [new Road("road", "road", "local", 7, [[-1000, 0], [1000, 0]])],
        Places = [new Place("settlement@0,0", "settlement", [0, 0], 1000, [[-500, -500], [500, -500], [500, 500], [-500, 500]], null)],
        Buildings = buildings,
    };

    [Fact]
    public void Houses_get_scaled_real_sizes_and_turn_square_to_the_road()
    {
        var plan = SettlementPlanner.Plan(Recipe(Roof(0, 30)), new Site(), out _);
        var house = Assert.Single(plan);
        Assert.Equal("house", house.Style);
        double k = SettlementPlanner.Upscale;
        Assert.InRange(house.Length, 8 * k, 14 * k);
        Assert.InRange(house.Width, 7 * k, 11 * k);
        // The road runs along x: the house's angle is a multiple of 90°.
        Assert.True(Math.Abs(Math.IEEERemainder(house.Angle, Math.PI / 2)) < 1e-9, $"angle {house.Angle}");
        Assert.NotNull(house.Street);
    }

    [Fact]
    public void A_building_on_the_road_is_moved_off_it()
    {
        var plan = SettlementPlanner.Plan(Recipe(Roof(0, 6)), new Site(), out var report);
        var house = Assert.Single(plan);
        Assert.Equal(1, report.Moved);
        Assert.All(house.Corners, c => Assert.True(Math.Abs(c.Z) - 3.5 >= SettlementPlanner.RoadClearance - 1e-6, $"corner at z={c.Z:F2}"));
    }

    [Fact]
    public void Nothing_stands_in_water_on_a_steep_slope_or_on_another_building()
    {
        var plan = SettlementPlanner.Plan(Recipe(Roof(0, 160), Roof(600, 50), Roof(-200, 60), Roof(-198, 62)), new Site(), out var report);
        Assert.Single(plan);
        Assert.Equal((1, 1, 1), (report.DroppedWater, report.DroppedSlope, report.DroppedOverlap));
    }

    [Fact]
    public void Big_grey_roofs_are_barns_small_ones_sheds_and_seeds_follow_ids()
    {
        var big = new RecipeBuilding("building@100,60", [100, 60], 0, "roof", "settlement@0,0", ArtLengthM: 60, ArtWidthM: 40, Roof: "grey");
        var small = new RecipeBuilding("building@-100,60", [-100, 60], 0, "roof", "settlement@0,0", ArtLengthM: 14, ArtWidthM: 10, Roof: "dark");
        var plan = SettlementPlanner.Plan(Recipe(big, small), new Site(), out _);
        Assert.All(plan, b => Assert.Equal("farm", b.Style));
        Assert.InRange(plan.Single(b => b.X > 0).Length, 12 * SettlementPlanner.Upscale, 26 * SettlementPlanner.Upscale);
        Assert.InRange(plan.Single(b => b.X < 0).Length, 4, 7);
        Assert.Equal(SettlementPlanner.Seed("building@100,60"), plan.Single(b => b.X > 0).Seed);
        Assert.NotEqual(plan[0].Seed, plan[1].Seed);
    }

    [Fact]
    public void Footprint_index_knows_what_is_built_on()
    {
        var plan = SettlementPlanner.Plan(Recipe(Roof(0, 40, angle: 0)), new Site(), out _);
        var index = new FootprintIndex(plan, 5);
        var b = plan[0];
        Assert.True(index.Covers(b.X, b.Z, 0));
        Assert.False(index.Covers(b.X + b.Length / 2 + 3, b.Z, 0));
        Assert.True(index.Covers(b.X + b.Length / 2 + 3, b.Z, 4));
    }

    [Fact]
    public void Building_meshes_survive_the_file()
    {
        var m = new CellMesh();
        m.Positions.AddRange([0, 1, 2, 3, 4, 5, 6, 7, 8]);
        m.Normals.AddRange([0, 127, 0, 0, 127, 0, -127, 0, 0]);
        m.Colours.AddRange([0xFF102030u, 1, 2]);
        m.Uvs.AddRange([0, 0, 1, 0, 0, 1]);
        m.Slots.AddRange([0, 1, 1]);
        m.Indices.AddRange([0, 1, 2]);
        var path = Path.GetTempFileName();
        try
        {
            BuildingMeshFile.Write(path, 256, [new BuildingCell(-3, 7, [m, new CellMesh()]) { Ids = ["a", "b"] }]);
            var (size, cells) = BuildingMeshFile.Read(path);
            Assert.Equal(256, size);
            var c = Assert.Single(cells);
            Assert.Equal((-3, 7, 2), (c.I, c.J, c.Lods.Count));
            Assert.Equal(m.Positions, c.Lods[0].Positions);
            Assert.Equal(m.Normals, c.Lods[0].Normals);
            Assert.Equal(m.Colours, c.Lods[0].Colours);
            Assert.Equal(m.Indices, c.Lods[0].Indices);
            Assert.Equal(m.Slots, c.Lods[0].Slots);
            Assert.Equal(["a", "b"], c.Ids);
            Assert.Empty(c.Lods[1].Indices);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_traced_recipe_has_its_landmark_buildings()
    {
        var recipe = WorldRecipe.Load(Path.Combine(Repo.Root, "content", "world", "wierna", "wierna.world.json"));
        Assert.True(recipe.Buildings.Count > 1200, $"{recipe.Buildings.Count} sites");
        Assert.Contains(recipe.Buildings, b => b is { Id: "works_central_hall", Style: "industrial" });
        Assert.Equal(66, recipe.Buildings.Count(b => b.Type == "greenhouse"));
        Assert.Equal(recipe.Buildings.Count, recipe.Buildings.Select(b => b.Id).Distinct().Count());
    }
}
