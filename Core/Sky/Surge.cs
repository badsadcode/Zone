using System.Text.Json;

namespace Zone.Sky;

/// <summary>The surge's phases (D16). Other systems (factions, anomalies) will react to these.</summary>
public enum SurgePhase { None, Warning, Peak, Fade }

/// <summary>
/// How a surge plays out (D16): timings, lightning and colours, from <c>content/atmosphere/surge.json</c>.
/// Colours are hex; how a surge looks is Tom's call.
/// </summary>
public sealed record SurgeSettings
{
    public double WarningSeconds { get; init; } = 60;
    public double PeakSeconds { get; init; } = 40;
    public double FadeSeconds { get; init; } = 30;
    public double WarningLightning { get; init; } = 3;    // strikes per minute at the end of the warning
    public double PeakLightning { get; init; } = 25;
    public string SkyColour { get; init; } = "#6b2a2a";   // what the sky turns toward
    public string HorizonColour { get; init; } = "#c8642c";
    public string VeinColour { get; init; } = "#ffb070";  // the glowing veins in the clouds
    public double Pulse { get; init; } = 0.35;            // how hard the peak throbs (0..1)

    public static SurgeSettings Load(string path) =>
        JsonSerializer.Deserialize<SurgeSettings>(File.ReadAllText(path), new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        }) ?? new SurgeSettings();

    public double TotalSeconds => WarningSeconds + PeakSeconds + FadeSeconds;

    /// <summary>
    /// The surge at <paramref name="t"/> seconds after it began: its phase, how strong it is (0..1, throbbing at
    /// the peak) and the lightning rate.
    /// </summary>
    public (SurgePhase Phase, double Amount, double LightningPerMinute) At(double t)
    {
        if (t < 0 || t >= TotalSeconds) return (SurgePhase.None, 0, 0);
        if (t < WarningSeconds)
        {
            double u = t / WarningSeconds;
            double s = u * u * (3 - 2 * u);
            return (SurgePhase.Warning, 0.6 * s, WarningLightning * s);
        }
        if (t < WarningSeconds + PeakSeconds)
        {
            double u = (t - WarningSeconds) / PeakSeconds;
            double rise = Math.Min(1, u * 4);   // reaches full strength in the first quarter of the peak
            double throb = Pulse * 0.5 * (1 + Math.Sin(t * Math.PI * 0.9));
            return (SurgePhase.Peak, Math.Clamp(0.6 + 0.4 * rise - throb * 0.4, 0, 1), PeakLightning);
        }
        double f = (t - WarningSeconds - PeakSeconds) / FadeSeconds;
        double down = 1 - f * f * (3 - 2 * f);
        return (SurgePhase.Fade, down * 0.9, PeakLightning * down * 0.3);
    }
}
