using System.Linq;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers;

// DPLN, Le pouvoir des fleurs (2025 update): the two players need to be on
// step 1335. Either player may take either plate, regardless of sex.
internal static class SainBallotin
{
    internal const long Cellar = 150733824;
    internal static int Opposite(int cell, bool chest) => (cell, chest) switch
    {
        (397, false) => 426, (426, false) => 397,
        (234, true) => 263, (263, true) => 234,
        _ => -1
    };

    internal static bool AtStep(SessionState player) =>
        player.MapId == Cellar && !player.IsInFight && player.Quests?.Run(714)?.StepId == 1335;

    internal static bool Paired(SessionState player, bool chest)
    {
        int opposite = Opposite(player.CellId, chest);
        if (opposite < 0 || !AtStep(player)) return false;
        foreach (var other in SessionRegistry.OnMap(Cellar).Select(s => s.State))
        {
            if (other.CharacterId == player.CharacterId || other.CellId != opposite || other.IsInFight) continue;
            if (!chest && AtStep(other)) return true;
            if (!chest) continue;
            // Each opens the chest. Let the second player collect too, even
            // though the first player's journal has just closed.
            if (AtStep(other) && other.Quests!.ObjectiveDone(4627))
            {
                player.BallotinPartner = other.CharacterId;
                return true;
            }
            if (other.Quests?.Finished(714) == true && other.BallotinPartner == player.CharacterId)
                return true;
        }
        return false;
    }

    internal static int Amulet(int sex) => sex == 1 ? 12238 : 12237;
}
