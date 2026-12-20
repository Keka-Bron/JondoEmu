using System;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Handlers;

public static partial class FightHandler
{
    // Bonta 76, Tuck's cave. The client gives the pull (6204), the yellow line
    // (6202/6325) and the four distinct occupants (6203 grade 5). DPLN, Esprit,
    // es-tu là ? The exact layout and order of resolution are inferred.
    internal static class Coffiot
    {
        internal const int Map = 26084352, Clock = 4252, Shovel = 4253, Chest = 4254;
        internal const int DangerY = 3;
        // The grade 5 chest is the only one whose death effect clears the room
        // (6320 -> 6315 grade 5). Spell 6198 chooses the permutation.
        internal const int TreasureSpell = 6320;
        internal enum Result { Wait, Empty, Found, Destroyed, Lost }

        internal static bool Still(FightInstance fight, Fighter who)
            => fight.RoleplayMapId == Map && who.MonsterId is Clock or Shovel or Chest;

        private static bool Player(Fighter who)
            => who.IsAlive && who.IsCharacter && !who.IsCompanion && !who.EsInvocado;

        internal static bool EnoughPlayers(FightInstance fight)
            => fight.Azul.Count(Player) >= 4;

        internal static bool IsPuzzle(FightInstance fight)
            => fight.RoleplayMapId == Map && fight.Rojo.Any(f => f.MonsterId == Clock);

        // Reserve only the cells used by 6198. A placement on one of those
        // cells otherwise cancels that summon, including the winning chest.
        internal static bool Reserved(int cell)
        {
            var (x,y) = MapGeometry.CellToPoint(cell);
            return y == 4 || (y == -3 && x is 11 or 14 or 17 or 20 or 23);
        }

        internal static async Task ClearSpawnCellsAsync(FightInstance fight)
        {
            foreach (var actor in fight.Todos.Where(f => Reserved(f.CellId)))
            {
                var cell = Enumerable.Range(0, MapGeometry.MaxCells)
                    .Where(c => !Reserved(c) && !Occupied(fight,c) && PisableEnCombate(fight,c))
                    .OrderBy(c => MapGeometry.Distance(actor.CellId,c)).FirstOrDefault(-1);
                if (cell >= 0) await TeleportNearAsync(fight,actor,cell);
            }
        }

        internal static Result Evaluate(FightInstance fight, Fighter chest)
        {
            bool correct = chest.HechizoPropio == TreasureSpell;
            if (!chest.IsAlive || MapGeometry.CellToPoint(chest.CellId).Y >= DangerY)
                return correct ? Result.Lost : Result.Destroyed;
            var adjacent = MapGeometry.GetNeighbors(chest.CellId).ToHashSet();
            if (fight.Azul.Where(Player).Where(f => adjacent.Contains(f.CellId))
                    .Select(f => f.CellId).Distinct().Count() < 4) return Result.Wait;
            return correct ? Result.Found : Result.Empty;
        }

        internal static async Task<bool> ResolveAsync(NetworkStream stream, FightInstance fight)
        {
            if (!IsPuzzle(fight)) return false;
            if (!EnoughPlayers(fight) || !fight.Rojo.Any(c => c.MonsterId == Chest && c.HechizoPropio == TreasureSpell && c.IsAlive))
            {
                await LoseAtOnceAsync(stream, fight);
                return true;
            }
            var clock = fight.Rojo.First(f => f.MonsterId == Clock);
            foreach (var chest in fight.Rojo.Where(f => f.MonsterId == Chest && f.IsAlive).ToList())
            {
                var result = Evaluate(fight, chest);
                if (result == Result.Wait) continue;
                if (result is Result.Lost or Result.Found)
                {
                    await SideFallsAsync(stream, fight, players: result == Result.Lost);
                    return true;
                }
                await UnaParteDelGolpeAsync(stream, fight, clock, NeutralDamageEffect, 0,
                    chest, chest.CurrentHP, throughInvulnerability: true);
            }
            return false;
        }
    }
}
