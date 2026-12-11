using Zone.Terrain;

namespace Zone.Tests;

/// <summary>The brooks as continuous lines (D23) and the water looks file.</summary>
public class BrookTests
{
    /// <summary>A 6 m wide brook running east along z = 0, water at 190 m, on flat ground at 192 m.</summary>
    private static Brooks Straight() =>
        new([Enumerable.Range(0, 51).Select(i => new BrookPoint(-50 + i * 2, 0, 190, 3)).ToList()]);

    [Fact]
    public void The_channel_is_smooth_and_has_no_step_at_the_waterline()
    {
        var b = Straight();
        double prev = b.Carve(192, 0, 0);
        Assert.True(prev < 190 - 0.5, $"bed {prev:F2} below the water");
        // Walk out from the middle in 5 cm steps: never a jump of more than 6 cm, and it rises steadily.
        for (double z = 0.05; z <= 14; z += 0.05)
        {
            double h = b.Carve(192, 0, z);
            Assert.True(Math.Abs(h - prev) < 0.06, $"step of {h - prev:F2} m at {z:F2} m from the middle");
            Assert.True(h >= prev - 1e-9, $"dips at {z:F2} m");
            prev = h;
        }
        Assert.Equal(192, b.Carve(192, 0, 14), 6);   // beyond its reach the ground is untouched
    }

    [Fact]
    public void Nearest_knows_where_it_is_on_the_brook_and_the_file_keeps_it()
    {
        var b = Straight();
        Assert.True(b.Nearest(10, 2, out double d, out double level, out double half, out double dx, out double dz));
        Assert.Equal((2.0, 190.0, 3.0, 1.0, 0.0), (Math.Round(d, 6), level, half, dx, dz));
        Assert.False(b.Nearest(10, 30, out _, out _, out _, out _, out _));

        var path = Path.GetTempFileName();
        try
        {
            b.Write(path);
            var r = Brooks.Read(path);
            Assert.Equal(b.Carve(192, 3, 1.7), r.Carve(192, 3, 1.7), 3);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_water_looks_file_loads_and_a_choice_wins()
    {
        var path = Path.Combine(Repo.Root, "content", "water", "water.json");
        var (all, use) = WaterLook.Load(path);
        Assert.True(all.Count >= 2);
        Assert.All(all, l => Assert.Equal(3, l.Absorption.Length));
        Assert.Equal(all[^1].Id, WaterLook.Load(path, all[^1].Id).Use.Id);
        Assert.Equal(use.Id, WaterLook.Load(path, "no-such-look").Use.Id);
    }
}
