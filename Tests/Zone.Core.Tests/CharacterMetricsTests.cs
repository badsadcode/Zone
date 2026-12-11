using Zone.Characters;

namespace Zone.Tests;

/// <summary>Tom's BadCharacters models are measured the same way the game sizes the player (D7).</summary>
public class CharacterMetricsTests
{
    // The models may not be in the repository (Tom's call): with none, one empty row that passes.
    public static IEnumerable<object[]> Models()
    {
        var files = Directory.Exists(Dir) ? Directory.GetFiles(Dir, "*.glb") : [];
        return files.Length > 0 ? files.Select(f => new object[] { Path.GetFileName(f) }) : [[""]];
    }

    private static string Dir => Path.Combine(Repo.Root, "content", "characters");

    [Theory]
    [MemberData(nameof(Models))]
    public void A_model_measures_as_a_standing_humanoid(string file)
    {
        if (file == "") return;
        var m = CharacterMetrics.FromGlb(Path.Combine(Dir, file));
        Assert.InRange(m.Height, 0.5, 2.5);
        // (Neck and shoulders aren't ordered: on a chunky chibi the auto-rigged neck can sit just below the shoulders.)
        Assert.True(m.Hips < m.Shoulders && m.Hips < m.Neck && m.Neck < m.Eye && m.Eye < m.Height,
            $"proportions out of order: hips {m.Hips:F2}, shoulders {m.Shoulders:F2}, neck {m.Neck:F2}, eye {m.Eye:F2}, top {m.Height:F2}");
        Assert.Contains("Walk", m.Clips);
        Assert.Contains("Idle", m.Clips);
    }

    [Fact]
    public void Characters_are_drawn_at_the_set_height_with_their_proportions()
    {
        var settings = CharacterSettings.Load(Path.Combine(Dir, "characters.json"));
        Assert.InRange(settings.HeightM, 1.2, 2.2);
        var m = CharacterMetrics.FromGlb(Directory.GetFiles(Dir, "*.glb").OrderBy(f => f).First());
        var big = m.ScaledTo(settings.HeightM);
        Assert.Equal(settings.HeightM, big.Height, 6);
        Assert.Equal(m.Eye / m.Height, big.Eye / big.Height, 6);
        Assert.Equal(m.ShoulderHalfWidth / m.Height, big.ShoulderHalfWidth / big.Height, 6);
    }
}
