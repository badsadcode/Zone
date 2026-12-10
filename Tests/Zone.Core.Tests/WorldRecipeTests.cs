using Zone.Design;
using Zone.World;

namespace Zone.Tests;

/// <summary>Sanity of the traced recipe: right format, inside the basin, and the drawn world's facts hold.</summary>
public class WorldRecipeTests
{
    private static readonly Lazy<WorldRecipe> Recipe = new(() =>
        WorldRecipe.Load(Path.Combine(Repo.Root, "content", "world", "wierna", "wierna.world.json")));

    private static WorldRecipe R => Recipe.Value;

    [Fact]
    public void Recipe_loads_with_every_layer()
    {
        Assert.Equal("wierna", R.World);
        Assert.Equal(WorldConst.Size, R.SizeM);
        Assert.Contains("water", R.Landcover.Classes);
        Assert.NotEmpty(R.Rivers);
        Assert.NotEmpty(R.Lakes);
        Assert.NotEmpty(R.Roads);
        Assert.NotEmpty(R.Rail);
        Assert.Contains(R.Places, p => p.Kind == "settlement");
    }

    [Fact]
    public void Everything_lies_inside_the_basin()
    {
        var all = R.Rivers.SelectMany(r => r.Points)
            .Concat(R.Lakes.SelectMany(l => l.Outline))
            .Concat(R.Roads.SelectMany(r => r.Points))
            .Concat(R.Rail.SelectMany(r => r.Points))
            .Concat(R.Places.SelectMany(p => p.Outline));
        Assert.All(all, p => Assert.True(MapFrame.Contains(p[0], p[1]), $"({p[0]}, {p[1]}) outside"));
    }

    [Fact]
    public void The_Wierna_enters_in_the_north_and_leaves_in_the_east()
    {
        var wierna = R.Rivers.Single(r => r.Id == "wierna");
        double[] source = wierna.Points[0], mouth = wierna.Points[^1];
        Assert.True(source[1] < -WorldConst.HalfSize + 50, "source on the north edge");
        Assert.True(mouth[0] > WorldConst.HalfSize - 50, "mouth on the east edge");
        Assert.All(wierna.Points, p => Assert.InRange(p[2], 1, 400)); // widths in metres
    }

    [Fact]
    public void Tributaries_join_rivers_that_exist()
    {
        var ids = R.Rivers.Select(r => r.Id).ToHashSet();
        Assert.All(R.Rivers.Where(r => r.Joins is not null), r => Assert.Contains(r.Joins!, ids));
    }

    [Fact]
    public void Ids_are_unique()
    {
        var ids = R.Rivers.Select(r => r.Id).Concat(R.Lakes.Select(l => l.Id)).Concat(R.Roads.Select(r => r.Id))
            .Concat(R.Rail.Select(r => r.Id)).Concat(R.Places.Select(p => p.Id)).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void Landmarks_match_the_map_pack_and_sit_in_places()
    {
        var layout = MapLayout.Parse(File.ReadAllText(Path.Combine(Repo.Root, "design", "wierna-basin-v2", "layout.json")));
        foreach (var lm in layout.Landmarks)
        {
            var traced = R.Landmarks.Single(l => l.Id == lm.Id);
            Assert.Equal(lm.X, traced.Pos[0], 1.0);
            Assert.Equal(lm.Z, traced.Pos[1], 1.0);
        }
        Assert.Contains(R.Places, p => p.Landmarks?.Contains("central_village") == true);
        Assert.Contains(R.Places, p => p.Landmarks?.Contains("works_and_freight_siding") == true);
    }
}

internal static class Repo
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Zone.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Zone.sln not found above the test binaries.");
    }
}
