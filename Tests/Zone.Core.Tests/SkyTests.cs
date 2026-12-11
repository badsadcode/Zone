using Zone.Sky;

namespace Zone.Tests;

public class SkyTests
{
    [Fact]
    public void Noon_sun_is_due_south_at_the_right_height()
    {
        var s = SunModel.SunDirection(12);
        // Mid-October at 49.5° N: declination about -9.6°, so noon elevation about 31°.
        Assert.InRange(SunModel.Elevation(12), 29, 33);
        Assert.True(s.Z > 0, "south is +Z");
        Assert.InRange(s.X, -0.01f, 0.01f);
    }

    [Fact]
    public void The_sun_rises_in_the_east_and_sets_in_the_west()
    {
        Assert.True(SunModel.SunDirection(8).X > 0, "morning sun in the east (+X)");
        Assert.True(SunModel.SunDirection(16).X < 0, "afternoon sun in the west (-X)");
        Assert.True(SunModel.Elevation(0) < -30, "midnight is dark");
        // October day length at this latitude is about 10.5 h: up before 7, down after 17.
        Assert.True(SunModel.Elevation(6.5) < 0 && SunModel.Elevation(7.5) > 0);
        Assert.True(SunModel.Elevation(16.5) > 0 && SunModel.Elevation(17.5) < 0);
    }

    [Fact]
    public void The_moon_is_up_at_night()
    {
        Assert.True(SunModel.MoonDirection(0).Y > 0.3f);
        Assert.True(SunModel.MoonDirection(22).Y > 0);
    }

    [Fact]
    public void Weather_presets_load_and_make_sense()
    {
        var all = Weather.LoadAll(Path.Combine(Repo.Root, "content", "atmosphere", "weather.json"));
        Assert.Contains(all, w => w.Id == "clear_autumn");
        Assert.Equal(all.Count, all.Select(w => w.Id).Distinct().Count());
        Assert.All(all, w =>
        {
            Assert.InRange(w.CloudCover, 0, 1);
            Assert.InRange(w.Sun, 0, 2);
            Assert.InRange(w.FogDensity, 0, 0.05);
        });
    }
}
