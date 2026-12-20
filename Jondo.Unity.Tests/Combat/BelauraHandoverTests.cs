using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Discordia (client 3.8's 33236) hands a Beliade's belaura to an ally: its 1160 casts the class
    /// passive's grade 3 (33268) at him, which switches hers off (404 on "C,HCH{14}") and gives it to
    /// him with the shape of her size ("403 14 on a,A,*HCH14,*Ct33276=2"), each row judged against
    /// the halos the cast found. Both ends have to read the same thing: the server's rows, and the
    /// rows it tells the client, in force (not the hidden family, which the client skips).
    /// </summary>
    /// <remarks>
    /// The rows are 3.8's own (SpellLevels, 33236 grade 1 and 33268 grades 3 and 5) without what does
    /// not touch the belaura: Discordia's backstep (1041), the passive's script marker (3793) and its
    /// "on death" hook (1160 33268 grade 4 under X). Discordia's own 403 of halo 0 is a row for the
    /// client only (m_flags 95) and never runs.
    /// </remarks>
    [Collection(WrittenSpellRows.Name)]
    public class BelauraHandoverTests
    {
        private const int Discordia = 33236;
        private const int BeliadePassive = 33268;
        private const int IgnemikhalBelaura = 33264;
        private const int BelauraSize = 33276;
        private const int Belaura = 14;
        private const int ForClientOnly = 95;
        private const long Beliade = 54_000_023_601, Puch = -3, Foe = -4;

        /// <summary>The halos a 3.8 Beliade can carry, in the order the passive writes them.</summary>
        private static readonly int[] AllHalos = [11, 12, 13, 14, 15, 16, 32, 33, 34, 35];

        private static int _uid;

        private static string RowJson(int effect, string mask, int dice = 0, int side = 0, int value = 0,
                                      int duration = 0, int flags = 0, string trigger = "I")
            => $"{{\"m_flags\":{flags},\"effectUid\":{990_236_000 + ++_uid},\"effectId\":{effect},\"targetMask\":\"{mask}\","
               + $"\"duration\":{duration},\"dispellable\":2,\"delay\":0,\"triggers\":\"{trigger}\",\"effectElement\":-1,"
               + "\"zoneDescr\":{\"shape\":80,\"param1\":1,\"param2\":0,\"forcedDirection\":-1},"
               + $"\"value\":{value},\"diceNum\":{dice},\"diceSide\":{side}}}";

        private static string Rows(IEnumerable<string> rows) => "[" + string.Join(",", rows) + "]";

        /// <summary>Discordia grade 1: halo 0 for the client only, and the passive's grade 3 at the target.</summary>
        private static string DiscordiaRows() => Rows(
        [
            RowJson(Halos.Shape, "g,A", duration: 1, flags: ForClientOnly),
            RowJson(1160, "g,A", BeliadePassive, 3, flags: 8),
        ]);

        /// <summary>The passive's grade 3: hers off, the state 7277, grade 5 on a foe, and the belaura to the target by her size.</summary>
        private static string HandoverRows()
        {
            var rows = new List<string>();
            foreach (int halo in AllHalos) rows.Add(RowJson(Halos.Off, $"C,HCH{{{halo}}}", halo, duration: 1));
            rows.Add(RowJson(1160, "A", BeliadePassive, 5));
            rows.Add(RowJson(950, "C", value: 7277, duration: 1));
            foreach (int halo in AllHalos)
                for (int size = 1; size <= 4; size++)
                    rows.Add(RowJson(Halos.Shape, $"a,A,*HCH{halo},*Ct{BelauraSize}={size}", halo, size - 1, duration: 1,
                                     flags: halo < 32 ? 75 : 64));
            return Rows(rows);
        }

        private static Fighter Person(long id, int cell) => new()
        {
            Id = id, CellId = cell, MaxHP = 3000, CurrentHP = 3000, Level = 200,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, IsMonster = id < 0, MonsterId = id < 0 ? 494 : 0,
        };

        private static Buff Row(Fighter on, int effect, int spell, long caster, int dice = 0, int side = 0, int value = 0)
            => on.Buffs.Poner(new Buff
            {
                EffectId = effect, EffectUid = 990_236_500 + ++_uid, MaxStacks = -1, Quien = caster, HechizoOrigen = spell, NivelOrigen = 1,
                CaducaEnRonda = -1, Dado = dice, Cara = side, Valor = value,
            }, () => 990_236_500 + ++_uid);

        private static int Cell(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        [Fact]
        public async Task Discordia_switches_her_belaura_off_and_gives_it_to_the_ally_and_tells_both_in_force()
        {
            SpellEffects.Write(Discordia, 1, DiscordiaRows());
            SpellEffects.Write(BeliadePassive, 3, HandoverRows());
            SpellEffects.Write(BeliadePassive, 5, Rows([RowJson(950, "C", value: 7434, duration: 1)]));
            try
            {
                var fight = new FightInstance(236, 990_023_236);
                var beliade = Person(Beliade, 300);
                var puch = Person(Puch, Cell(300, 2, 0));
                var foe = Person(Foe, Cell(300, 0, 5));
                fight.AddPlayer(beliade);
                fight.AddPlayer(puch);
                fight.AddOpponent(foe);
                // The fight start: the lineage's belaura on her (halo 14, shape 1 = C2) and her size at 2.
                Row(beliade, Halos.Shape, IgnemikhalBelaura, beliade.Id, Belaura, 1);
                Row(beliade, Counters.Open, BelauraSize, beliade.Id, 2, 1, 4);
                fight.HasHalosOrCounters = true;
                await using var wire = await PortalTests.Wire.Open(Beliade);

                await FightHandler.InASequenceAsync(fight, Beliade, () => FightHandler.CastEffectsAsync(null, fight, beliade, Discordia, 1,
                    puch, puch.CellId, false, EffectEngine.EfectosSorteados(Discordia, 1, false)));
                var told = (await wire.DrainEvents()).OfType<Game.FightEffectAddedEvent>()
                    .Select(e => e.Effect).Where(e => Halos.IsRow(e.ActionId)).ToList();

                // The server: hers off, his on with her size's shape, in her name.
                Assert.Empty(Halos.Of(beliade.Buffs, fight.RoundNumber));
                Assert.Equal(new Halos.Halo(Belaura, Beliade, 1), Assert.Single(Halos.Of(puch.Buffs, fight.RoundNumber)));
                Assert.Contains(beliade.Buffs.Puestos, r => r.Estado == 7277);
                Assert.DoesNotContain(beliade.Buffs.Puestos, r => r.Estado == 7434);

                // The client is told just that: one 404 of the halo she carries, on her, and one 403
                // of it on the ally, of shape 1; nothing of the halos she does not carry.
                var off = Assert.Single(told, e => e.ActionId == Halos.Off);
                Assert.Equal((Belaura, Beliade, Beliade), (off.Effect.Param1, off.Effect.TargetId, off.SourceId));
                var given = Assert.Single(told, e => e.ActionId == Halos.Shape);
                Assert.Equal((Belaura, 1, Puch, Beliade), (given.Effect.Param1, given.Effect.Param2, given.Effect.TargetId, given.SourceId));
                Assert.Equal(BeliadePassive, given.Effect.SpellId);

                // In force: the client builds no halo off a row of the hidden family (Triggered,
                // its "waiting for a trigger"), and so it would not switch hers off nor draw his.
                Assert.All(told, e => Assert.NotEqual(Game.FightEffectKind.Triggered, e.Effect.Kind));

                // Both ends read the same: the rows told, read the way the client reads them, give
                // every fighter the halos the server has.
                foreach (var fighter in new[] { beliade, puch, foe })
                    Assert.Equal(Halos.Of(fighter.Buffs, fight.RoundNumber), ClientReading(told, fighter, beliade, fight.RoundNumber));
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        /// <summary>
        /// What the client would read on a fighter: the halo rows it was told at the fight start
        /// (her belaura) and since, laid on a fresh set of buffs in the order they came.
        /// </summary>
        private static List<Halos.Halo> ClientReading(List<Game.FightRemovableEffectExtendedInformation> told, Fighter fighter,
                                                     Fighter beliade, int round)
        {
            var client = new Fighter { Id = fighter.Id };
            if (fighter == beliade) Row(client, Halos.Shape, IgnemikhalBelaura, beliade.Id, Belaura, 1);
            foreach (var e in told.Where(e => e.Effect.TargetId == fighter.Id))
                Row(client, e.ActionId, e.Effect.SpellId, e.SourceId, e.Effect.Param1, e.Effect.Param2, e.Effect.Param3);
            return Halos.Of(client.Buffs, round);
        }
    }
}
