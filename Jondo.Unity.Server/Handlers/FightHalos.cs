using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Who stands in the halos the fighters carry (client 3.8; a Beliade's belaura) and what that does
    /// to him. Each halo has a spell its caster casts on whoever comes in, whose rows last while he
    /// stays, and another on whoever goes out (datos/spell_halos.json). "A zone that follows the
    /// Beliade" (Dofus pour les noobs): nobody has to walk for somebody to come in or go out, so it is
    /// looked at after every cast, every step, every death and as the rows of a turn fall.
    /// </summary>
    public static partial class FightHandler
    {
        /// <summary>How many rounds of comings and goings one change may set off before it is a loop.</summary>
        private const int HaloRounds = 8;

        /// <summary>Brings everybody's halos up to date with where they all stand.</summary>
        internal static async Task SyncHalosAsync(NetworkStream stream, FightInstance fight)
        {
            if (!fight.HasHalosOrCounters || fight.CastsUnderWay > 0) return;
            fight.CastsUnderWay++;
            try
            {
                for (int round = 0; round < HaloRounds; round++)
                {
                    var standing = StandingInHalos(fight);
                    var gone = fight.InsideHalos.Where(one => !standing.Contains(one)).ToList();
                    var come = standing.Where(one => !fight.InsideHalos.Contains(one)).ToList();
                    if (gone.Count == 0 && come.Count == 0) return;
                    foreach (var one in gone) await OutOfTheHaloAsync(stream, fight, one);
                    foreach (var one in come)
                    {
                        // What the one before him set off may have moved the halo or him.
                        if (StandingInHalos(fight).Contains(one)) await IntoTheHaloAsync(stream, fight, one);
                    }
                }
            }
            finally
            {
                fight.CastsUnderWay--;
            }
        }

        /// <summary>Everybody alive in a halo that is on, its bearer and its caster alive too.</summary>
        internal static List<(int Halo, long Caster, long Inside)> StandingInHalos(FightInstance fight)
        {
            var inside = new List<(int, long, long)>();
            foreach (var (bearer, halo) in SpellHalos.Now(fight).All)
            {
                if (!bearer.IsAlive || fight.Buscar(halo.Caster) is not { IsAlive: true }) continue;
                foreach (var fighter in fight.Todos)
                {
                    if (!fighter.IsAlive || !SpellHalos.Covers(halo, bearer.CellId, fighter.CellId)) continue;
                    var one = (halo.Id, halo.Caster, fighter.Id);
                    if (!inside.Contains(one)) inside.Add(one);
                }
            }
            return inside;
        }

        private static async Task IntoTheHaloAsync(NetworkStream stream, FightInstance fight, (int Halo, long Caster, long Inside) one)
        {
            fight.InsideHalos.Add(one);
            var (spell, grade) = SpellHalos.Of(one.Halo)?.Enter ?? default;
            var caster = fight.Buscar(one.Caster);
            var who = fight.Buscar(one.Inside);
            if (spell == 0 || caster == null || who == null) return;

            var effects = EffectEngine.Resolver(fight, caster, spell, grade, who, EffectEngine.AlLanzar,
                                                fight.RoundNumber, celdaApuntada: who.CellId);
            // What the halo gives has no end of its own -- or is read by the blows, with none written:
            // it goes as he goes out.
            foreach (var effect in effects)
                if (effect.Buff is { Pendiente: false } row && effect.HechizoOrigen == spell && effect.Efecto.Duration <= 0)
                    row.CaducaEnRonda = -1;
            await DentroDeUnaSecuenciaAsync(fight, caster, () =>
                AplicarEfectosAsync(stream, fight, caster, spell, grade, who, EffectEngine.AlLanzar, who.CellId,
                                    preparedEffects: effects));
            foreach (var hook in who.Buffs.ActiveSpells)
                if (hook.Hechizo == spell && hook.Lanzador == caster.Id) hook.CaducaEnRonda = -1;
            Program.LogDebug($"[Halo] {who.Id} comes into halo {one.Halo} of {caster.Id}: {effects.Count} effect(s) of {spell}.");
        }

        private static async Task OutOfTheHaloAsync(NetworkStream stream, FightInstance fight, (int Halo, long Caster, long Inside) one)
        {
            fight.InsideHalos.Remove(one);
            var info = SpellHalos.Of(one.Halo);
            var caster = fight.Buscar(one.Caster);
            var who = fight.Buscar(one.Inside);
            if (info == null || caster == null || who is not { IsAlive: true }) return;

            await DentroDeUnaSecuenciaAsync(fight, caster, async () =>
            {
                await TakeBackAsync(stream, fight, caster, who, info.Enter.Spell, info.Enter.Grade);
                if (info.Leave.Spell != 0 && caster.IsAlive && who.IsAlive)
                    await AplicarEfectosAsync(stream, fight, caster, info.Leave.Spell, info.Leave.Grade, who,
                                              EffectEngine.AlLanzar, who.CellId);
            });
            Program.LogDebug($"[Halo] {who.Id} goes out of halo {one.Halo} of {caster.Id}.");
        }

        /// <summary>What a halo's spell gave somebody, taken back: its rows with no end and its hooks.</summary>
        private static async Task TakeBackAsync(NetworkStream stream, FightInstance fight, Fighter caster, Fighter who, int spell, int grade)
        {
            if (spell == 0) return;
            who.Buffs.ActiveSpells.RemoveAll(hook => hook.Hechizo == spell && hook.Lanzador == caster.Id);
            var rows = who.Buffs.Puestos.Where(row => row.HechizoOrigen == spell && row.Quien == caster.Id && row.CaducaEnRonda < 0).ToList();
            foreach (var row in rows) who.Buffs.QuitarFila(row);
            if (rows.Count == 0) return;

            await AplicarEfectosAsync(stream, fight, caster, spell, grade, who, EffectEngine.AlLanzar, who.CellId, preparedEffects:
            [
                new Outcome
                {
                    Sobre = who, Caster = caster, HechizoOrigen = spell, NivelOrigen = grade, BuffsQuitados = rows,
                    Efecto = new SpellEffect { EffectId = EffectEngine.RetiraElEfecto },
                },
            ]);

            // The points it gave go with it, out of those he has in hand if he is playing: in and out
            // of a belaura that gives one AP would otherwise leave him one more each time.
            foreach (var points in rows.Where(row => row.Caracteristica is ActionPointsCharacteristic or MovementPointsCharacteristic)
                                       .GroupBy(row => row.Caracteristica))
            {
                bool playing = fight.CurrentFighter == who;
                int given = points.Sum(row => row.Cuanto);
                if (playing && points.Key == ActionPointsCharacteristic) who.CurrentAP = System.Math.Max(0, who.CurrentAP - given);
                else if (playing) who.CurrentMP = System.Math.Max(0, who.CurrentMP - given);
                await FichaATodosAsync(fight, who.Id, Refresco(who, points.Key, fight.RoundNumber, playing));
            }
        }

        /// <summary>
        /// Somebody about to fall leaves the halos he stood in, while he can still be counted: their
        /// counters ("enemies in the belaura") lose him. Only the counters: what else a halo does to
        /// whoever goes out of it is not for one who dies inside.
        /// </summary>
        private static async Task DyingInAHaloAsync(NetworkStream stream, FightInstance fight, Fighter dying)
        {
            foreach (var one in fight.InsideHalos.Where(one => one.Inside == dying.Id).ToList())
            {
                fight.InsideHalos.Remove(one);
                var (spell, grade) = SpellHalos.Of(one.Halo)?.Leave ?? default;
                if (spell == 0 || fight.Buscar(one.Caster) is not { IsAlive: true } caster || caster == dying) continue;
                var counted = EffectEngine.Resolver(fight, caster, spell, grade, dying, EffectEngine.AlLanzar,
                                                    fight.RoundNumber, celdaApuntada: dying.CellId)
                                          .Where(effect => effect.Efecto != null && Counters.IsRow(effect.Efecto.EffectId)).ToList();
                if (counted.Count == 0) continue;
                await DentroDeUnaSecuenciaAsync(fight, caster, () =>
                    AplicarEfectosAsync(stream, fight, caster, spell, grade, dying, EffectEngine.AlLanzar, dying.CellId,
                                        preparedEffects: counted));
            }
        }

        /// <summary>A walk seen by the halos, cell by cell: one can come in and go out on the way.</summary>
        private static async Task WalkThroughTheHalosAsync(NetworkStream stream, FightInstance fight, Fighter walker, IReadOnlyList<int> path)
        {
            if (!fight.HasHalosOrCounters) return;
            int arrived = walker.CellId;
            foreach (int cell in path.Skip(1))
            {
                if (!walker.IsAlive || walker.CellId != arrived) break;
                walker.CellId = cell;
                try { await SyncHalosAsync(stream, fight); }
                finally { if (walker.CellId == cell) walker.CellId = arrived; }
            }
        }
    }
}
