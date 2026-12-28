namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// What a character learns more for fighting below its own level, so that it is worth its while. The client says only that
/// it goes by the gap between the two levels; the square of how many times one is the other is what players have measured,
/// against the highest level that anybody of the side plays at.
/// </summary>
internal static class ModulatedExperience
{
    public static long Of(long earned, int own, int played, int highest)
    {
        int against = Math.Max(played, highest);
        return played >= own || against >= own || against < 1 ? earned : (long)((decimal)earned * own * own / (against * against));
    }
}
