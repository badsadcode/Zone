using Zone.Terrain;
using Zone.World;

namespace Zone.Tests;

/// <summary>The derived terrain keeps the drawn world's promises (D11).</summary>
public class TerrainTests
{
    private static readonly Lazy<(WorldRecipe Recipe, TerrainResult Result)> World = new(() =>
    {
        var dir = Path.Combine(Repo.Root, "content", "world", "wierna");
        var recipe = WorldRecipe.Load(Path.Combine(dir, "wierna.world.json"));
        var land = LandCover.Load(recipe, dir);
        return (recipe, new TerrainGenerator(recipe, land).Generate());
    });

    private static WorldRecipe R => World.Value.Recipe;
    private static TerrainResult T => World.Value.Result;

    [Fact]
    public void Distance_field_matches_brute_force()
    {
        const int n = 37;
        var rng = new Random(5);
        var feature = new bool[n * n];
        for (int k = 0; k < 12; k++) feature[rng.Next(n * n)] = true;
        var (dist, nearest) = DistanceField.Compute(feature, n);
        for (int k = 0; k < n * n; k++)
        {
            double best = double.MaxValue;
            for (int f = 0; f < n * n; f++)
                if (feature[f]) best = Math.Min(best, Math.Sqrt(Sq(f % n - k % n) + Sq(f / n - k / n)));
            Assert.Equal(best, dist[k], 3);
            Assert.True(feature[nearest[k]]);
            Assert.Equal(best, Math.Sqrt(Sq(nearest[k] % n - k % n) + Sq(nearest[k] / n - k / n)), 3);
        }
    }

    [Fact]
    public void Generation_is_deterministic()
    {
        var dir = Path.Combine(Repo.Root, "content", "world", "wierna");
        var again = new TerrainGenerator(R, LandCover.Load(R, dir)).Generate();
        Assert.Equal(T.Height.Data, again.Height.Data);
    }

    [Fact]
    public void The_Wierna_runs_downhill_in_a_channel_below_its_banks()
    {
        var wierna = R.Rivers.Single(r => r.Id == "wierna");
        double previous = double.MaxValue;
        foreach (var p in wierna.Points.Where((_, i) => i % 5 == 0))
        {
            float water = T.Water.Sample(p[0], p[1]);
            Assert.False(float.IsNaN(water), $"no water at ({p[0]:F0}, {p[1]:F0})");
            Assert.True(water <= previous + 0.01, "water level rises downstream");
            previous = water;
            Assert.True(T.Height.Sample(p[0], p[1]) < water - 0.5, "river bed not below the water");
        }
    }

    [Fact]
    public void The_valley_is_low_and_the_hills_are_high()
    {
        var (min, max) = T.Height.Range();
        Assert.InRange(min, 170, 195);       // river bed near the mouth
        Assert.InRange(max, 260, 420);       // forested hills
        var village = R.Landmarks.Single(l => l.Id == "central_village").Pos;
        Assert.InRange(T.Height.Sample(village[0], village[1]), 185, 230);
    }

    [Fact]
    public void Rail_keeps_its_grade_and_roads_stay_drivable()
    {
        Assert.All(R.Rail, rail => Assert.True(MaxGrade(rail.Points) <= 0.02, $"rail grade {MaxGrade(rail.Points):P1}"));
        Assert.All(R.Roads, road => Assert.True(MaxGrade(road.Points) <= 0.15, $"{road.Id} grade {MaxGrade(road.Points):P1}"));
    }

    [Fact]
    public void The_valley_road_bridges_the_Wierna()
    {
        var bridge = Assert.Single(T.Bridges, b => b.RoadId == "valley_road" && b.RiverId == "wierna" && b.Kind == "bridge");
        double span = Math.Sqrt(Sq(bridge.To[0] - bridge.From[0]) + Sq(bridge.To[1] - bridge.From[1]));
        Assert.InRange(span, 60, 260);
        // Mid-span is over the water (the ends are bank cells, where sampling mixes in "no water").
        float water = T.Water.Sample((bridge.From[0] + bridge.To[0]) / 2, (bridge.From[1] + bridge.To[1]) / 2);
        Assert.False(float.IsNaN(water), "no water under mid-span");
        Assert.True(bridge.Deck > water + 3, $"deck {bridge.Deck} too close to the water {water}");
    }

    [Fact]
    public void Baked_tiles_round_trip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "zone-bake-test-" + Environment.ProcessId);
        try
        {
            var m = BakedWorld.Write(dir, "wierna", T);
            Assert.Equal(8, m.Tiles);
            Assert.Equal(257, m.Samples);
            var tile = BakedWorld.ReadTile(Path.Combine(dir, BakedManifest.HeightFile(3, 5)), m.Samples, water: false);
            for (int j = 0; j < m.Samples; j += 17)
            for (int i = 0; i < m.Samples; i += 13)
                Assert.Equal(T.Height[3 * 256 + i, 5 * 256 + j], tile[j * m.Samples + i], 0.026);
            Assert.Single(BakedWorld.ReadManifest(dir).Bridges, b => b.Kind == "bridge");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Steepest grade along a line's ground, over 20 m steps (finer than that is noise from the 4 m grid). Bridges and
    /// their ramps are skipped: traffic is on the deck there, the ground under it is the carved river channel.
    /// </summary>
    private static double MaxGrade(IReadOnlyList<double[]> pts)
    {
        double worst = 0;
        double[]? last = null;
        float lastH = 0;
        foreach (var p in Walk(pts, 20))
        {
            if (T.Bridges.Any(b => DistanceToSegment(p, b.From, b.To) < 25)) { last = null; continue; }
            float h = T.Height.Sample(p[0], p[1]);
            if (last is not null) worst = Math.Max(worst, Math.Abs(h - lastH) / 20);
            last = p; lastH = h;
        }
        return worst;
    }

    private static IEnumerable<double[]> Walk(IReadOnlyList<double[]> pts, double step)
    {
        double carry = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            double[] a = pts[i - 1], b = pts[i];
            double len = Math.Sqrt(Sq(b[0] - a[0]) + Sq(b[1] - a[1]));
            for (double s = carry; s < len; s += step)
                yield return [a[0] + (b[0] - a[0]) * s / len, a[1] + (b[1] - a[1]) * s / len];
            carry = (carry - len) % step;
            if (carry < 0) carry += step;
        }
    }

    private static double DistanceToSegment(double[] p, double[] a, double[] b)
    {
        double bx = b[0] - a[0], bz = b[1] - a[1], len2 = bx * bx + bz * bz;
        double t = len2 > 0 ? Math.Clamp(((p[0] - a[0]) * bx + (p[1] - a[1]) * bz) / len2, 0, 1) : 0;
        return Math.Sqrt(Sq(p[0] - a[0] - t * bx) + Sq(p[1] - a[1] - t * bz));
    }

    private static double Sq(double v) => v * v;
}
