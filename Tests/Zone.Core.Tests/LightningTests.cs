using System.Numerics;
using Zone.Sky;

namespace Zone.Tests;

public class LightningTests
{
    [Fact]
    public void A_bolt_runs_from_the_cloud_to_the_ground_and_stays_between()
    {
        var top = new Vector3(100, 1500, -200);
        var ground = new Vector3(140, 190, -160);
        var bolt = Lightning.MakeBolt(42, top, ground);
        var main = bolt.Segments.Where(s => s.Width == 1f).ToList();
        Assert.Equal(top, main[0].A);
        Assert.Equal(ground, main[^1].B);
        Assert.All(bolt.Segments, s =>
        {
            Assert.InRange(s.A.Y, ground.Y - 0.01f, top.Y + 0.01f);
            Assert.InRange(s.B.Y, ground.Y - 0.01f, top.Y + 0.01f);
        });
        Assert.True(bolt.Length > Vector3.Distance(top, ground), "a bolt zigzags: longer than the straight line");
        Assert.Contains(bolt.Segments, s => s.Width < 1f);   // it branches
    }

    [Fact]
    public void Bolts_are_deterministic()
    {
        var a = Lightning.MakeBolt(7, new Vector3(0, 1500, 0), new Vector3(0, 200, 0));
        var b = Lightning.MakeBolt(7, new Vector3(0, 1500, 0), new Vector3(0, 200, 0));
        Assert.Equal(a.Segments, b.Segments);
    }

    [Fact]
    public void Strikes_come_at_the_asked_rate_and_land_in_the_ring()
    {
        var rng = new Random(3);
        double total = 0;
        for (int i = 0; i < 4000; i++) total += Lightning.NextDelay(rng, 6);
        Assert.InRange(total / 4000, 9, 11);   // 6 per minute: one every 10 s on average
        for (int i = 0; i < 1000; i++)
        {
            var (x, z) = Lightning.StrikeOffset(rng, 400, 3000);
            Assert.InRange(Math.Sqrt(x * x + z * z), 399.9, 3000.1);
        }
        Assert.True(double.IsPositiveInfinity(Lightning.NextDelay(rng, 0)));
    }

    [Fact]
    public void A_surge_warns_peaks_and_fades()
    {
        var s = SurgeSettings.Load(Path.Combine(Repo.Root, "content", "atmosphere", "surge.json"));
        Assert.Equal(SurgePhase.None, s.At(-1).Phase);
        Assert.Equal(SurgePhase.Warning, s.At(1).Phase);
        Assert.True(s.At(1).Amount < s.At(s.WarningSeconds - 1).Amount, "the warning builds");
        var peak = s.At(s.WarningSeconds + s.PeakSeconds / 2);
        Assert.Equal(SurgePhase.Peak, peak.Phase);
        Assert.True(peak.Amount > 0.6 && peak.LightningPerMinute == s.PeakLightning);
        Assert.Equal(SurgePhase.Fade, s.At(s.TotalSeconds - 1).Phase);
        Assert.True(s.At(s.TotalSeconds - 1).Amount < 0.05, "it fades out");
        Assert.Equal(SurgePhase.None, s.At(s.TotalSeconds).Phase);
    }
}
