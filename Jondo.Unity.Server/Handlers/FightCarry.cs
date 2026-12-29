using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// How a carry goes on and ends. Whatever ends it -- a throw, the death of either, the carried one
    /// walking or being moved off -- takes the two states off and sets off what waits on their going
    /// (EOFF3 on the carrier, EOFF8 on the carried one), so that nothing the carry gave outlives it.
    /// </summary>
    public static partial class FightHandler
    {
        /// <summary>Whoever this fighter carries goes where he goes. Called after every move.</summary>
        private static void CarriedFollows(FightInstance fight, Fighter carrier)
        {
            if (carrier == null || carrier.Carrying == 0) return;
            if (fight.Buscar(carrier.Carrying) is { } load) load.CellId = carrier.CellId;
            else CarryLink.PutDown(carrier, null);
        }

        /// <summary>
        /// A death told to the board, and the carry it ends. A carrier's load is told dropped (52) on
        /// the cell he fell on right behind his death, as «resto hechizos pandawa-variantes» does when
        /// the bamboo carrying the Pandawa goes. INFERRED: a carried one's own death goes after the
        /// drop, for his carrier's client would be left holding an entity no longer on the board.
        /// </summary>
        private static async Task FallsAsync(NetworkStream stream, FightInstance fight, long author, Fighter dead)
        {
            if (dead.CarriedBy != 0) await SetDownAsync(stream, fight, dead);
            NoteKnockOut(fight, author, dead);
            await ATodosAsync(fight, CombatActions.Death(author, dead.Id));
            if (dead.Carrying == 0) return;
            if (fight.Buscar(dead.Carrying) is { } load) await SetDownAsync(stream, fight, load);
            else CarryLink.PutDown(dead, null);
        }

        /// <summary>A carried fighter off his carrier, on his carrier's cell, by no throw.</summary>
        private static async Task SetDownAsync(NetworkStream stream, FightInstance fight, Fighter load)
        {
            if (load.CarriedBy == 0) return;
            var carrier = fight.Buscar(load.CarriedBy);
            var gone = CarryLink.PutDown(carrier, load);
            if (carrier == null) return;
            await ATodosAsync(fight, CombatActions.Drop(carrier.Id, load.Id, carrier.CellId));
            Program.LogDebug($"[Fight] {load.Id} gets off {carrier.Id} on cell {carrier.CellId}.");
            await CarryRowsGoneAsync(fight, gone);
            await CarryEndedAsync(stream, fight, carrier, load);
        }

        /// <summary>What waits on the end of a carry, on either of the two.</summary>
        private static async Task CarryEndedAsync(NetworkStream stream, FightInstance fight, Fighter carrier, Fighter load)
        {
            var (attacker, carried) = (fight.TriggeringAttacker, fight.CarriedAtCast);
            fight.TriggeringAttacker = carrier;
            // The K of what goes off now is the one who was carried until this moment.
            fight.CarriedAtCast = (carrier.Id, load.Id);
            try
            {
                await DispararAsync(stream, fight, load, Managers.EffectEngine.AlQuitarseElEstado(EffectSupport.CarriedState));
                await DispararAsync(stream, fight, carrier, Managers.EffectEngine.AlQuitarseElEstado(EffectSupport.CarryingState));
            }
            finally { (fight.TriggeringAttacker, fight.CarriedAtCast) = (attacker, carried); }
        }

        /// <summary>The two states of a lift told as the rows they are.</summary>
        private static async Task CarryRowsAsync(FightInstance fight, IEnumerable<(Fighter Who, Buff Row)> rows)
        {
            var (category, boost) = DatabaseManager.EffectFamily(EffectSupport.AddState);
            int family = FightProtocol.FamiliaDelEmbrujo(EffectSupport.AddState, category, boost);
            foreach (var (who, row) in rows)
                await ATodosAsync(fight, CombatActions.Buff(who.Id, row.Quien, row.Numero, row.EffectId, row.EffectUid, row.Estado,
                    0, 0, row.HechizoOrigen, row.Disparador, row.CaducaEnRonda, row.Dispellable, family, row.NivelOrigen));
        }

        private static async Task CarryRowsGoneAsync(FightInstance fight, IEnumerable<(Fighter Who, Buff Row)> rows)
        {
            foreach (var (who, row) in rows)
                await ATodosAsync(fight, new Game.FightEffectRemovedEvent(who.Id, row.Numero));
        }
    }
}
