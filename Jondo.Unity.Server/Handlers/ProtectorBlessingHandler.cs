using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Quest 2488: four distinct season prayers after crafting the shield.
/// Independent of the daily Almanax offering and its historical altar clicks.</summary>
public static class ProtectorBlessingHandler
{
    public const string Criterion = "Qa=2488&Qo>18967&Qo<18968&PO=29110&Ue=-2488092";

    public static int SeasonMark(long map) => map switch
    {
        101450241 or 101450243 or 101450245 or 101450247 => -2488093,
        101451265 or 101451267 or 101451269 or 101451271 => -2488094,
        101452289 or 101452291 or 101452293 or 101452295 => -2488095,
        101453313 or 101453315 or 101453317 or 101453319 => -2488096,
        _ => 0
    };

    public static bool CanPray(long map)
        => SeasonMark(map) != 0 && AlmanaxTemple.AltarOf(map) != 0 && ItemCriteria.Holds(Criterion);

    public static async Task<bool> TryRecordAsync(GameSession session, long map, int element)
    {
        if (session.MapId != map || element == 0 || element != AlmanaxTemple.AltarOf(map) || !CanPray(map))
            return false;
        // Track the conditional appearance of Mahiya for this character alone.
        await using var changes = CriterionActors.TrackQuestNpcs(session);
        var mark = SeasonMark(map);
        if (session.State.ElementsUsed.Add(mark))
            DatabaseManager.RememberElement(session.CharacterId, mark);
        return true;
    }
}
