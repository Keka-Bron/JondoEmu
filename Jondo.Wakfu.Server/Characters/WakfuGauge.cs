namespace Jondo.Wakfu.Server.Characters;

/// <summary>
/// Whether somebody makes life or puts an end to it, as the client counts it (fEn): above zero is wakfu, below it stasis. A book of the
/// client says what moves it: planting and bringing species back one way, killing monsters and destroying resources the other.
/// </summary>
public static class WakfuGauge
{
    /// <summary>The client's: the most it counts, and with how much the gauge is half full; the nearer to the end, the slower it goes.</summary>
    public const int Most = 10_000;
    private const int Half = 500;

    /// <summary>The client's: past the half, who goes the other way comes back so much faster.</summary>
    private const double Back = 4, From = 0.5;

    /// <summary>Ours: each act counts one. The client calls it the value of the actions, and does not say that of each.</summary>
    public const int Creates = 1, Destroys = -1;

    /// <summary>How full it is, from -1 to 1.</summary>
    public static double Of(int value) => -Math.Sign(value) * double.ExpM1(-Math.Abs(value) * Math.Log(2) / Half);

    public static int After(int value, int change)
    {
        double full = Of(value);
        double by = change * full > 0 ? 1 : 1 + Math.Max(0, Back * (Math.Abs(full) - From));
        return Math.Clamp(value + (int)(by * change), -Most, Most);
    }
}
