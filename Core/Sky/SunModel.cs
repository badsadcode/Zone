using System.Numerics;

namespace Zone.Sky;

/// <summary>
/// Where the sun is (D15): the standard declination / hour-angle model for the basin's latitude and the time of
/// year. Directions point toward the sun, in world axes (+X east, +Y up, -Z north; D4). No refraction, no equation of
/// time: a game sky, not an almanac.
/// </summary>
public static class SunModel
{
    public const double Latitude = 49.5;     // the Wierna Basin: a Carpathian foothill valley
    public const int DayOfYear = 290;        // mid-October: low sun, long shadows, autumn

    /// <summary>Unit vector toward the sun at <paramref name="hour"/> (local solar time, 0–24).</summary>
    public static Vector3 SunDirection(double hour, double latitude = Latitude, int dayOfYear = DayOfYear)
    {
        double decl = Rad(23.44) * Math.Sin(2 * Math.PI * (284 + dayOfYear) / 365.0);
        double h = Rad(15 * (hour - 12));        // hour angle: positive in the afternoon (sun in the west)
        double lat = Rad(latitude);
        double east = -Math.Cos(decl) * Math.Sin(h);
        double north = Math.Cos(lat) * Math.Sin(decl) - Math.Sin(lat) * Math.Cos(decl) * Math.Cos(h);
        double up = Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(h);
        return Vector3.Normalize(new Vector3((float)east, (float)up, (float)-north));
    }

    /// <summary>
    /// The moon, simply: rising as the sun sets, a little higher in the sky than the sun was, so nights have light
    /// and shadows. (No phases or orbit.)
    /// </summary>
    public static Vector3 MoonDirection(double hour)
    {
        var m = SunDirection(hour + 12);
        return Vector3.Normalize(new Vector3(m.X, m.Y + 0.25f, m.Z));
    }

    /// <summary>Sun elevation in degrees.</summary>
    public static double Elevation(double hour) => Math.Asin(Math.Clamp(SunDirection(hour).Y, -1, 1)) * 180 / Math.PI;

    private static double Rad(double deg) => deg * Math.PI / 180;
}
