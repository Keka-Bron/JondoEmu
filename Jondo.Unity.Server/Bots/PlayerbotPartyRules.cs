using System;

namespace Jondo.Unity.Server.Bots;

/// <summary>Pure policy decisions, shared by invitation and dungeon-reserve selection.</summary>
internal static class PlayerbotPartyRules
{
    // This is the player's rule: +4 is allowed, +5 is not a tunable power-level bonus.
    internal static bool CanAcceptInvitation(int botLevel, int inviterLevel)
        => botLevel > 0 && inviterLevel > 0 && (long)botLevel < (long)inviterLevel + 5;

    internal static bool DungeonLevelFits(int botLevel, int humanLevel, int dungeonMinimum)
        => CanAcceptInvitation(botLevel, humanLevel)
            && botLevel >= Math.Max(Math.Max(1, dungeonMinimum), humanLevel - 20);

    internal static int ReserveSize(int population, int percent)
        => population <= 0 || percent <= 0 ? 0
            : (int)Math.Min(population, ((long)population * Math.Clamp(percent, 0, 100) + 99) / 100);

    internal static int MissingPlaces(int groupSize, int present, int reserved)
        => (int)Math.Max(0L, (long)Math.Max(0, groupSize) - Math.Max(0, present) - Math.Max(0, reserved));

    // Warm standby is a floor for responsiveness. Recruitment may use every free bot,
    // including those outside that standby set, and never creates extra population.
    internal static int RecruitCount(int groupSize, int present, int reserved, int available)
        => Math.Min(MissingPlaces(groupSize, present, reserved), Math.Max(0, available));
}
