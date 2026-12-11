using Zone.Factions;
using Zone.World;

namespace Zone.Tests;

/// <summary>The living world (D31): ways between places, the Zone pack and setup, squads out on them.</summary>
public class FactionTests
{
    [Fact]
    public void A_way_over_a_river_crosses_on_the_bridge()
    {
        // a river along z = 0, 60 m wide, with one bridge at x = 600
        static double Cost(double x, double z) => Math.Abs(z) < 30 && Math.Abs(x - 600) > 20 ? double.PositiveInfinity : 1;
        var nodes = new[] { new RouteNode("north", -300, -500, null), new RouteNode("south", -300, 500, null) };
        var map = Routes.Build(nodes, Cost, 2048);
        var e = Assert.Single(map.Edges);
        var crossing = e.Points.Zip(e.Points.Skip(1)).First(p => Math.Sign(p.First[1]) != Math.Sign(p.Second[1]) || p.First[1] == 0);
        Assert.InRange((crossing.First[0] + crossing.Second[0]) / 2, 560, 640);
        Assert.True(e.LengthM > 1800, $"length {e.LengthM}");                 // the detour, not the straight 1000 m
        Assert.Equal(e.LengthM * 1.0 / Routes.WalkMetresPerHour, e.Hours, 2);
    }

    [Fact]
    public void Places_nobody_can_reach_stay_apart()
    {
        static double Cost(double x, double z) => Math.Abs(z) < 30 ? double.PositiveInfinity : 1;
        var map = Routes.Build([new RouteNode("a", 0, -400, null), new RouteNode("b", 0, 400, null)], Cost, 2048);
        Assert.Empty(map.Edges);
        Assert.Equal(2, Routes.Piece(map.Nodes, map.Edges).Distinct().Count());
    }

    private static (BadFactions.ThemePack, FactionSetup, RouteMap) Wierna()
    {
        var recipe = WorldRecipe.Load(Path.Combine(Repo.Root, "content", "world", "wierna", "wierna.world.json"));
        var nodes = recipe.Places.Where(p => p.Kind == "settlement")
            .Select(p => new RouteNode(p.Id, p.Centre[0], p.Centre[1], p.Landmarks?.FirstOrDefault())).ToList();
        var routes = Routes.Build(nodes, (_, _) => 1, recipe.SizeM, cell: 64);   // open ground: quick, and enough here
        var dir = Path.Combine(Repo.Root, "content", "factions");
        var setup = FactionSetup.Load(Path.Combine(dir, "wierna.factions.json"));
        return (ZoneFactions.LoadPack(Path.Combine(dir, setup.Pack)), setup, routes);
    }

    [Fact]
    public void The_basin_comes_alive_with_both_factions_patrolling()
    {
        var (pack, setup, routes) = Wierna();
        var sim = ZoneFactions.Start(pack, setup, routes);
        var kinds = new List<string>();
        for (int h = 0; h < 48; h++)
        {
            sim.Advance(1);
            foreach (var g in sim.State.Groups) kinds.Add($"{g.Kind}:{g.Faction}");
            foreach (var g in sim.State.Groups)
            {
                var spot = Squads.Where(sim, routes, g, 0.5);
                Assert.NotNull(spot);
                Assert.InRange(spot!.Value.X, -4096, 4096);
                Assert.InRange(spot.Value.Z, -4096, 4096);
            }
        }
        Assert.Contains("patrol:scav", kinds);
        Assert.Contains("patrol:cordon", kinds);
        Assert.Equal(8, sim.State.Settlements.Count);
        Assert.Contains(sim.State.Settlements, s => s.Name == "Wierna");
        Assert.Equal("war", sim.Stance("scav", "cordon"));
    }

    [Fact]
    public void The_same_world_every_time()
    {
        var (pack, setup, routes) = Wierna();
        var a = ZoneFactions.Start(pack, setup, routes);
        var b = ZoneFactions.Start(pack, setup, routes);
        a.Advance(30); b.Advance(30);
        Assert.Equal(a.SaveJson(), b.SaveJson());
    }

    [Fact]
    public void Along_a_way_and_back()
    {
        double[][] way = [[0, 0], [100, 0], [100, 50]];
        Assert.Equal(150, Squads.Length(way), 6);
        var s = Squads.Along(way, 120);
        Assert.Equal(100, s.X, 6);
        Assert.Equal(20, s.Z, 6);
        Assert.Equal(Math.PI / 2, s.Heading, 6);
    }
}
