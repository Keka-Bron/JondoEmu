using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    [Collection("MapManager")]
    public class ForgelanceTests
    {
        private const long Player = 54000000022;
        // LancePierre packets 20 and 55, including colours, equipment and a follower.
        private const string DisarmedLook = "0a18e8b6960fa9fedc13c182851aaaafa72795ab9e2cbffa8032100318012a0137320c95199218be1a870dd313b1283a0c0a08100318bb0b2a01552001";
        private const string ArmedLook = "0a18e8b6960fa9fedc13c182851aaaafa72795ab9e2cbffa8032100318012a0137320e95199218be1a870dd313b128c21c3a0c0a08100318bb0b2a01552001";

        private static Fighter Person(long id = Player, int breed = 20, int cell = 300) => new()
        {
            Id = id, Breed = breed, CellId = cell, Level = 4, CurrentHP = 1000, MaxHP = 1000,
            MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3,
            IsBot = true, BotLook = Convert.FromHexString(DisarmedLook),
        };

        private static FightInstance Board(Fighter owner, params Fighter[] others)
        {
            var fight = new FightInstance(98765, 0);
            int cell = owner.CellId;
            fight.AddPlayer(owner); owner.CellId = cell;
            foreach (var other in others)
            {
                cell = other.CellId;
                if (other.TeamId == 0) fight.AddPlayer(other); else fight.AddMonster(other);
                other.CellId = cell;
            }
            return fight;
        }

        private static long Value(byte[] body, int field)
            => ProtoMessage.Parse(body).Fields.FirstOrDefault(f => f.FieldNumber == field)?.VarIntValue ?? 0;
        private static byte[] Sub(byte[] body, int field)
            => ProtoMessage.Parse(body).Fields.First(f => f.FieldNumber == field).BytesValue;

        [Theory]
        [InlineData(true, 437, "1896b89a95c90170d01dca010f0801100318b50320e1b60128cea401")]
        [InlineData(false, 411, "1896b89a95c90170d01dca010d1003189b0320e1b60128cea401")]
        public void Script_action_matches_Trident_capture_bytes(bool critical, int cell, string hex)
            => Assert.Equal(Convert.FromHexString(hex), ForgelanceProtocol.Script(Player, 23393, 3, cell, 21070, critical));

        [Fact]
        public void Low_level_script_uses_rank_one_rather_than_the_spell_level_id()
        {
            var body = ForgelanceProtocol.Script(Player, 23754, 1, 300, 21226, false);
            Assert.Equal(3792, Value(body, 14));
            Assert.Equal(1, Value(Sub(body, 25), 2));
            Assert.Equal(300, Value(Sub(body, 25), 3));
        }

        [Fact]
        public void Armed_disarmed_and_guard_looks_preserve_the_rest_of_the_capture()
        {
            var owner = Person();
            var armed = ForgelanceProtocol.Look(Convert.FromHexString(DisarmedLook), owner, 2061);
            // Compare parsed fields: the skin field can be serialized after the follower.
            AssertLook(Convert.FromHexString(ArmedLook), armed);
            var guard = ForgelanceProtocol.Look(armed, owner, 2062);
            Assert.Equal(7156, Value(guard, 3));
            AssertLook(armed, ForgelanceProtocol.Look(guard, owner, 2061));
            owner.Buffs.PonerEstado(3361);
            AssertLook(Convert.FromHexString(DisarmedLook), ForgelanceProtocol.Look(guard, owner, 0));
            AssertLook(armed, ForgelanceProtocol.Look(armed, Person(), 2061));
        }

        private static void AssertLook(byte[] expected, byte[] actual)
        {
            var a = ProtoMessage.Parse(expected).Fields.OrderBy(f => f.FieldNumber).ToList();
            var b = ProtoMessage.Parse(actual).Fields.OrderBy(f => f.FieldNumber).ToList();
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].FieldNumber, b[i].FieldNumber);
                Assert.Equal(a[i].VarIntValue, b[i].VarIntValue);
                Assert.Equal(a[i].BytesValue, b[i].BytesValue);
            }
        }

        [Theory]
        [InlineData(23393, 21070, 21071)]
        [InlineData(23754, 21226, 21227)]
        [InlineData(23741, 21072, 21073)]
        public void Base_spells_produce_scripts_before_damage_and_never_fake_buffs(int spell, int first, int second)
        {
            var owner = Person(); owner.Buffs.PonerEstado(3360);
            var enemy = Person(-1, 0, 314); enemy.IsMonster = true; enemy.TeamId = 1;
            var fight = Board(owner, enemy);
            var outcomes = EffectEngine.Resolver(fight, owner, spell, 1, enemy, EffectEngine.AlLanzar,
                fight.RoundNumber, celdaApuntada: enemy.CellId, orderedForgelance: true);
            var scripts = outcomes.Where(o => o.Marcador && o.Efecto.EffectId == 3792).ToList();
            Assert.Equal(new[] { first, second }, scripts.Select(o => o.Efecto.Value));
            Assert.All(scripts, o => { Assert.Null(o.Buff); Assert.Equal(314, o.CeldaDelLanzamiento); });
            Assert.DoesNotContain(owner.Buffs.Puestos, b => b.EffectId == 3792);
            var damage = outcomes.First(o => o.NestedDamage);
            Assert.True(outcomes.IndexOf(scripts.Last()) < outcomes.IndexOf(damage));
        }

        [Fact]
        public void Effondrement_announces_its_child_once_at_an_empty_aimed_cell()
        {
            var owner = Person(cell: 260); owner.Buffs.PonerEstado(3360);
            var fight = Board(owner);
            var outcomes = EffectEngine.Resolver(fight, owner, 23736, 1, null, EffectEngine.AlLanzar,
                fight.RoundNumber, celdaApuntada: 300, orderedForgelance: true);
            var cast = Assert.Single(outcomes, o => o.ForgelanceCast && o.HechizoOrigen == 30711);
            Assert.Equal(300, cast.CeldaDelLanzamiento);
            Assert.Null(cast.Sobre);
            Assert.DoesNotContain(outcomes, o => o.NestedDamage);
        }

        [Fact]
        public async Task Effondrement_child_on_the_wire_has_no_manual_flag_and_keeps_the_aim()
        {
            var owner = Person(cell: 260); owner.Buffs.PonerEstado(3360);
            var fight = Board(owner);
            await using var wire = await PortalTests.Wire.Open(Player);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23736, 1, null,
                EffectEngine.AlLanzar, 300, orderedForgelance: true);
            var frames = await wire.Drain();
            var cast = Assert.Single(frames, f => f.Op == "jwe" && Value(f.Payload, 14) == 300);
            var detail = Sub(cast.Payload, 7);
            Assert.Equal(300, Value(detail, 6));
            Assert.Equal(30711, Value(Sub(detail, 7), 2));
            Assert.DoesNotContain(ProtoMessage.Parse(detail).Fields, f => f.FieldNumber is 2 or 8);
        }

        [Fact]
        public async Task Lake_lance_announces_its_missing_water_script_on_a_free_aimed_cell()
        {
            // Lance du Lac requires a free cell for the Immortal Lance, not a cell
            // occupied by an enemy (the other base spell tests intentionally aim
            // directly at their victim).
            var owner = Person(cell: 260); owner.Buffs.PonerEstado(3360);
            var enemy = Person(-1, 0, 314); enemy.IsMonster = true; enemy.TeamId = 1;
            var fight = Board(owner, enemy);
            int aimed = Jondo.Unity.World.Maps.MapGeometry.GetNeighbors(314)
                .First(cell => cell != owner.CellId && cell != enemy.CellId);
            await using var wire = await PortalTests.Wire.Open(Player);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23432, 1, null,
                EffectEngine.AlLanzar, aimed, orderedForgelance: true);
            var frames = await wire.Drain();
            var markers = frames.Where(f => f.Op == "jwe" && Value(f.Payload, 14) == 3792)
                .Select(f => Value(Sub(f.Payload, 25), 5)).ToArray();
            Assert.Contains(21067L, markers);
            Assert.Contains(21158L, markers);
            Assert.Contains(21066L, markers);
            Assert.True(Array.IndexOf(markers, 21066L) < Array.IndexOf(markers, 21158L));
        }

        [Fact]
        public async Task Returning_from_guard_is_broadcast_to_both_fighters()
        {
            var owner = KoliseoBots.BuildFighter(new() { Id = Player, Breed = 20 });
            var ally = Person(Player + 1, 9, 314);
            var fight = Board(owner, ally);
            await using var a = await PortalTests.Wire.Open(owner.Id);
            await using var b = await PortalTests.Wire.Open(ally.Id);
            await FightHandler.AnnounceAppearanceAsync(a.Session.Stream, owner, 2061, fight);
            foreach (var wire in new[] { a, b })
            {
                var frame = Assert.Single(await wire.Drain());
                Assert.Equal(149, Value(frame.Payload, 14));
                var normal = KoliseoBots.PlacementLook(owner, onFoot: true)!;
                var expected = normal with { Bones = 1, Skins = normal.Skins.Where(s => s != ForgelanceCombat.LanceSkin).Append(ForgelanceCombat.LanceSkin).ToArray() };
                AssertLook(CharacterLookBuilder.WriteLook(expected).Build(), Sub(Sub(frame.Payload, 26), 3));
            }
        }

        [Fact]
        public async Task Disarmed_icon_switches_near_own_lance_including_diagonals_then_clears()
        {
            var owner = Person(); owner.Buffs.PonerEstado(3361);
            var fight = Board(owner);
            var (x, y) = MapGeometry.CellToPoint(owner.CellId);
            var lance = new Fighter { Id = -20, MonsterId = 7139, IsMonster = true,
                Invocador = owner.Id, CurrentHP = 100, MaxHP = 100, CellId = MapGeometry.PointToCell(x + 1, y + 1) };
            int cell = lance.CellId; fight.Invocar(lance, owner); lance.CellId = cell;
            await using var wire = await PortalTests.Wire.Open(Player);
            await FightHandler.SyncForgelanceProximityAsync(wire.Session.Stream, fight);
            Assert.True(owner.Buffs.TieneEstado(3589));
            var frames = await wire.Drain();
            var icon = Assert.Single(frames, f => f.Op == "jxm" && Value(Sub(f.Payload, 1), 3) == 950);
            var row = Sub(Sub(icon.Payload, 1), 1);
            Assert.Equal(3589, Value(row, 10)); Assert.Equal(2, Value(row, 15));
            owner.CellId = 100;
            await FightHandler.SyncForgelanceProximityAsync(wire.Session.Stream, fight);
            Assert.False(owner.Buffs.TieneEstado(3589));
            Assert.True(owner.Buffs.TieneEstado(3361));
            Assert.Contains(await wire.Drain(), f => f.Op == "jya");
        }

        [Fact]
        public async Task A_heros_lance_answers_him_when_he_walks_back_to_it()
        {
            var master = Person(Player, 3, 100);
            var owner = Person(Player + 1); owner.IsPlayedAlly = true; owner.DrivenBy = Player;
            var enemy = Person(-1, 0, 400); enemy.IsMonster = true; enemy.TeamId = 1;
            var fight = Board(master, owner, enemy);
            await using var wire = await PortalTests.Wire.Open(Player);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 24387, 1, owner,
                EffectEngine.AlLanzar, owner.CellId);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 24390, 3, owner,
                EffectEngine.AlLanzar, owner.CellId);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23719, 1, null,
                EffectEngine.AlLanzar, 314, orderedForgelance: true);
            Assert.NotNull(ForgelanceCombat.OwnLance(fight, owner));
            Assert.True(owner.Buffs.TieneEstado(3361));
            Assert.True(owner.Buffs.TieneEstado(3589));
            owner.CellId = 260;
            await FightHandler.SyncForgelanceProximityAsync(wire.Session.Stream, fight);
            Assert.False(owner.Buffs.TieneEstado(3589));
            await wire.Drain();
            owner.CellId = 300;
            await FightHandler.SyncForgelanceProximityAsync(wire.Session.Stream, fight);
            Assert.True(owner.Buffs.TieneEstado(3589));
            var frames = (await wire.Drain()).ToList();
            int told = frames.FindIndex(f => f.Op == "jxm" && Value(Sub(f.Payload, 1), 3) == 950);
            Assert.True(told >= 0);
            // Walking up to it opens no cast: outside a sequence the client keeps his spells grey.
            Assert.True(frames.Take(told).Count(f => f.Op == "jto") > frames.Take(told).Count(f => f.Op == "jwi"));
            Assert.Equal(frames.Count(f => f.Op == "jto"), frames.Count(f => f.Op == "jwi"));
        }

        [Fact]
        public void Another_players_lance_and_other_classes_do_not_activate_the_forgelance_path()
        {
            var owner = Person(); var other = Person(Player + 1);
            var fight = Board(owner, other);
            var lance = new Fighter { Id = -20, MonsterId = 7139, IsMonster = true, CurrentHP = 100 };
            fight.Invocar(lance, other);
            Assert.Null(ForgelanceCombat.OwnLance(fight, owner));
            var cra = Person(Player + 2, 9);
            var effect = new SpellEffect { EffectId = 3792, Value = 21070, TargetMask = "C", Triggers = "I" };
            var outcomes = EffectEngine.ResolveEffects(fight, cra, 23393, 1, cra, EffectEngine.AlLanzar,
                fight.RoundNumber, new[] { effect });
            Assert.DoesNotContain(outcomes, o => o.Marcador || o.ForgelanceCast || o.NestedDamage);
        }

        [Theory]
        [InlineData(23393, 96, 13, 15)]
        [InlineData(23754, 99, 17, 19)]
        [InlineData(23741, 98, 14, 16)]
        public async Task Base_cast_sends_both_scripts_before_one_damage_line(int spell, int damageAction, int min, int max)
        {
            var owner = Person(); owner.Buffs.PonerEstado(3360);
            var enemy = Person(-1, 0, 314); enemy.IsMonster = true; enemy.TeamId = 1;
            var fight = Board(owner, enemy);
            await using var wire = await PortalTests.Wire.Open(Player);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, spell, 1, enemy,
                EffectEngine.AlLanzar, 314, orderedForgelance: true);
            var frames = await wire.Drain();
            var actions = frames.Where(f => f.Op == "jwe").Select(f => Value(f.Payload, 14)).ToList();
            Assert.Equal(2, actions.Count(a => a == 3792));
            Assert.Equal(1, actions.Count(a => a == damageAction));
            Assert.True(actions.LastIndexOf(3792) < actions.IndexOf(damageAction));
            Assert.InRange(1000 - enemy.CurrentHP, min, max);
        }

        [Theory]
        [InlineData(23393, true)]
        [InlineData(23393, false)]
        [InlineData(23754, true)]
        [InlineData(23754, false)]
        public async Task A_lethal_hit_drops_the_remaining_target_effects_but_survivors_still_move(int spell, bool lethal)
        {
            var owner = Person(); owner.Buffs.PonerEstado(3360);
            var enemy = Person(-1, 0, 327); enemy.IsMonster = true; enemy.TeamId = 1;
            enemy.CurrentHP = lethal ? 1 : 1000;
            var fight = Board(owner, enemy);
            await using var wire = await PortalTests.Wire.Open(Player);

            // Cell 314 is free between caster 300 and target 327, so Trident can pull.
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, spell, 1, enemy,
                EffectEngine.AlLanzar, 327, orderedForgelance: true);
            var frames = await wire.Drain();
            var moves = frames.Where(f => f.Op == "jwe" && Value(f.Payload, 14) == 5
                && Value(Sub(f.Payload, 38), 2) == enemy.Id).ToList();

            Assert.Equal(!lethal, enemy.IsAlive);
            if (!lethal)
            {
                Assert.Single(moves);
                Assert.DoesNotContain(frames, f => f.Op == "jwe" && Value(f.Payload, 14) == 103);
                return;
            }

            Assert.Empty(moves);
            int death = frames.FindIndex(f => f.Op == "jwe" && Value(f.Payload, 14) == 103
                && Value(Sub(f.Payload, 4), 1) == enemy.Id);
            Assert.True(death >= 0);
            Assert.DoesNotContain(frames.Skip(death + 1), f => f.Op == "jxm"
                && Value(Sub(Sub(f.Payload, 1), 1), 2) == enemy.Id);
            if (spell == 23754)
                Assert.False(enemy.Buffs.TieneEstado(6032)); // Estoc's state follows its damage.
        }

        [Fact]
        public async Task An_area_kill_does_not_drop_the_surviving_targets_effects()
        {
            var owner = Person(); owner.Buffs.PonerEstado(3360);
            var dead = Person(-1, 0, 328); dead.IsMonster = true; dead.TeamId = 1; dead.CurrentHP = 1;
            var alive = Person(-2, 0, 329); alive.IsMonster = true; alive.TeamId = 1;
            var fight = Board(owner, dead, alive);
            var effects = new[]
            {
                new SpellEffect { EffectId = 96, DiceNum = 10, DiceSide = 10, TargetMask = "A", Forma = 'C', Tamano = 2 },
                new SpellEffect { EffectId = 950, Value = 6032, Duration = 1, TargetMask = "A", Forma = 'C', Tamano = 2 },
                new SpellEffect { EffectId = 5, DiceNum = 1, Value = 1, TargetMask = "A", Forma = 'C', Tamano = 2 },
            };
            await using var wire = await PortalTests.Wire.Open(Player);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23754, 1, dead,
                EffectEngine.AlLanzar, 328, tirada: effects, orderedForgelance: true);
            var frames = await wire.Drain();

            Assert.False(dead.IsAlive);
            Assert.True(alive.IsAlive);
            Assert.False(dead.Buffs.TieneEstado(6032));
            Assert.True(alive.Buffs.TieneEstado(6032));
            var moved = frames.Where(f => f.Op == "jwe" && Value(f.Payload, 14) == 5)
                .Select(f => Value(Sub(f.Payload, 38), 2)).ToList();
            Assert.DoesNotContain(dead.Id, moved);
            Assert.Contains(alive.Id, moved);
        }

        [Fact]
        public async Task A_child_cast_keeps_its_cell_without_naming_a_target_killed_by_the_parent()
        {
            var owner = Person(); owner.Buffs.PonerEstado(3360);
            var enemy = Person(-1, 0, 328); enemy.IsMonster = true; enemy.TeamId = 1; enemy.CurrentHP = 1;
            var fight = Board(owner, enemy);
            var effects = new[]
            {
                new SpellEffect { EffectId = 96, DiceNum = 10, DiceSide = 10, TargetMask = "A" },
                new SpellEffect { EffectId = 2960, DiceNum = 30711, DiceSide = 1, TargetMask = "A" },
            };
            await using var wire = await PortalTests.Wire.Open(Player);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23736, 1, enemy,
                EffectEngine.AlLanzar, 328, tirada: effects, orderedForgelance: true);
            var frames = await wire.Drain();

            Assert.False(enemy.IsAlive);
            var cast = Assert.Single(frames, f => f.Op == "jwe" && Value(f.Payload, 14) == 300);
            var detail = Sub(cast.Payload, 7);
            Assert.Equal(30711, Value(Sub(detail, 7), 2));
            Assert.Equal(328, Value(detail, 6));
            Assert.DoesNotContain(ProtoMessage.Parse(detail).Fields, f => f.FieldNumber == 2);
        }

        [Fact]
        public async Task Eclipse_uses_its_original_empty_cell_after_the_caster_moves()
        {
            var owner = Person(cell: 303);
            var enemy = Person(-1, 0, 260); enemy.IsMonster = true; enemy.TeamId = 1;
            var fight = Board(owner, enemy);
            fight.StartFight();
            await using var wire = await PortalTests.Wire.Open(Player);

            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23834, 2, null,
                EffectEngine.AlLanzar, 246, critico: true, orderedForgelance: true);
            Assert.Null(ForgelanceCombat.OwnLance(fight, owner));
            Assert.Equal(1000, enemy.CurrentHP);
            await wire.Drain();

            owner.CellId = 330;
            Assert.NotNull(fight.NextTurn());
            Assert.NotNull(fight.NextTurn());
            Assert.Equal(2, fight.RoundNumber);
            await FightHandler.ApplyDuePendingAsync(wire.Session.Stream, fight);

            Assert.Equal(246, ForgelanceCombat.OwnLance(fight, owner)?.CellId);
            Assert.InRange(enemy.CurrentHP, 1, 999);
            var frames = await wire.Drain();
            var impact = frames.Where(f => f.Op == "jwe" && Value(f.Payload, 14) == 300)
                .Select(f => Sub(f.Payload, 7))
                .Where(f => Value(Sub(f, 7), 2) is 23835 or 23836).ToArray();
            Assert.Equal(new long[] { 61895, 61893, 61973, 61974 }, impact.Select(f => Value(Sub(f, 7), 3)));
            Assert.All(impact, f => Assert.Equal(246, Value(f, 6)));
            Assert.Equal(new long[] { 0, 0, 0, 1 }, impact.Select(f => Value(f, 8)));
        }

        [Fact]
        public async Task Holmgang_applies_its_first_aura_before_the_second_is_announced()
        {
            var owner = Person(cell: 425); owner.Buffs.PonerEstado(ForgelanceCombat.Armed);
            var enemy = Person(-1, 0, 410); enemy.IsMonster = true; enemy.TeamId = 1;
            var fight = Board(owner, enemy);
            await using var wire = await PortalTests.Wire.Open(Player);

            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23846, 1, owner,
                EffectEngine.AlLanzar, owner.CellId, orderedForgelance: true);

            Assert.True(enemy.Buffs.TieneEstado(5736));
            Assert.True(enemy.Buffs.TieneEstado(5744));
            Assert.All(fight.Glifos, g => Assert.Equal(Disparo.AlPonerse, g.Cuando));
            var actions = (await wire.Drain()).Where(f => f.Op == "jwe").Select(f => f.Payload).ToList();
            int first = actions.FindIndex(f => Value(f, 14) == 1091 && Value(Sub(Sub(f, 32), 1), 3) == 30131);
            int cast = actions.FindIndex(f => Value(f, 14) == 300 && Value(Sub(Sub(f, 7), 7), 3) == 80100);
            int second = actions.FindIndex(f => Value(f, 14) == 1091 && Value(Sub(Sub(f, 32), 1), 3) == 23847);
            Assert.True(first >= 0 && first < cast && cast < second);
            Assert.Equal(410, Value(Sub(actions[cast], 7), 6));
        }

        [Fact]
        public async Task A_second_lance_requires_the_first_to_be_recalled()
        {
            var owner = Person(); owner.Buffs.PonerActitud(24387);
            var ally = Person(Player + 1, 9, 302);
            var fight = Board(owner, ally);
            await using var wire = await PortalTests.Wire.Open(Player);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 24387, 1, owner,
                EffectEngine.AlLanzar, owner.CellId);

            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23719, 1, null,
                EffectEngine.AlLanzar, 344, orderedForgelance: true);
            var first = ForgelanceCombat.OwnLance(fight, owner);
            Assert.NotNull(first);
            Assert.False(ForgelanceCombat.IsNear(owner, first));

            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23719, 1, null,
                EffectEngine.AlLanzar, 316, orderedForgelance: true);
            Assert.Same(first, Assert.Single(fight.Todos, f => f.IsAlive && f.MonsterId == 7139));
            Assert.Equal(2, fight.Glifos.Count);

            owner.CellId = 330;
            await FightHandler.SyncForgelanceProximityAsync(wire.Session.Stream, fight);
            Assert.True(owner.Buffs.TieneEstado(3589));
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23719, 1, null,
                EffectEngine.AlLanzar, 316, orderedForgelance: true);
            Assert.False(first.IsAlive);
            var replacement = Assert.Single(fight.Todos, f => f.IsAlive && f.MonsterId == 7139);
            Assert.Equal(316, replacement.CellId);
            Assert.DoesNotContain(fight.Glifos, g => g.Dueno == first.Id);
            Assert.Contains(ally.Buffs.Puestos, b => b.Quien == replacement.Id && b.EffectId == 1163);

            owner.CurrentHP = 0;
            await FightHandler.CaenSusInvocadosAsync(wire.Session.Stream, fight, owner);
            Assert.False(replacement.IsAlive);
            Assert.Empty(fight.Glifos);
            Assert.DoesNotContain(ally.Buffs.Puestos, b => b.Quien == replacement.Id && b.EffectId == 1163);
        }

        [Fact]
        public async Task Throwing_and_retrieving_own_lance_restore_the_armed_state_and_power()
        {
            var owner = Person(); owner.Buffs.PonerActitud(24387);
            var enemy = Person(-1, 0, 400); enemy.IsMonster = true; enemy.TeamId = 1;
            var fight = Board(owner, enemy);
            await using var wire = await PortalTests.Wire.Open(Player);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 24387, 1, owner,
                EffectEngine.AlLanzar, owner.CellId);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 24390, 3, owner,
                EffectEngine.AlLanzar, owner.CellId);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23719, 1, null,
                EffectEngine.AlLanzar, 314, orderedForgelance: true);
            var lance = ForgelanceCombat.OwnLance(fight, owner);
            Assert.NotNull(lance);
            Assert.True(owner.Buffs.TieneEstado(3361));
            Assert.False(owner.Buffs.TieneEstado(3360));
            Assert.True(owner.Buffs.TieneEstado(3589));
            var marks = fight.Glifos.Where(g => g.Dueno == lance.Id).ToArray();
            Assert.Equal(new[] { 1, 9 }, marks.Select(g => g.Casillas.Count).OrderBy(count => count));
            Assert.All(marks, mark => Assert.Equal(Disparo.AlPonerse, mark.Cuando));
            Assert.True(lance.Buffs.TieneEstado(4071));
            var protection = Assert.Single(owner.Buffs.Puestos, b => b.HechizoOrigen == 24391 && b.EffectId == 1163);
            Assert.Equal(90, protection.Cuanto);
            Assert.Equal(-1, protection.CaducaEnRonda);

            var laid = (await wire.Drain()).Where(f => f.Op == "jwe" && Value(f.Payload, 14) == 1091)
                .Select(f => Sub(Sub(f.Payload, 32), 1)).ToArray();
            Assert.Equal(new long[] { 2, 3 }, laid.Select(f => Value(f, 2)));
            Assert.Equal(9, ProtoMessage.Parse(laid[0]).Fields.Count(f => f.FieldNumber == 1));
            Assert.DoesNotContain(ProtoMessage.Parse(laid[1]).Fields, f => f.FieldNumber == 1);
            Assert.All(laid, f => Assert.Equal(314, Value(f, 10)));

            owner.CellId = 260;
            await FightHandler.SyncForgelanceProximityAsync(wire.Session.Stream, fight);
            Assert.DoesNotContain(protection, owner.Buffs.Puestos);
            Assert.False(owner.Buffs.TieneEstado(3589));
            owner.CellId = 300;
            await FightHandler.SyncForgelanceProximityAsync(wire.Session.Stream, fight);
            await FightHandler.SyncForgelanceProximityAsync(wire.Session.Stream, fight);
            Assert.True(owner.Buffs.TieneEstado(3589));
            Assert.Single(owner.Buffs.Puestos, b => b.HechizoOrigen == 24391 && b.EffectId == 1163);
            Assert.DoesNotContain(await wire.Drain(), f => f.Op == "jwe" && Value(f.Payload, 14) is 306 or 307);

            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, owner, 23393, 1, enemy,
                EffectEngine.AlLanzar, enemy.CellId, orderedForgelance: true);
            Assert.False(lance.IsAlive);
            Assert.DoesNotContain(fight.Glifos, g => g.Dueno == lance.Id);
            var frames = await wire.Drain();
            foreach (var mark in marks)
            {
                var removal = CombatRecordingCodec.MappedCapture("jwe", FightProtocol.BuildGlyphGone(lance.Id, mark.Id));
                Assert.Single(frames, f => f.Op == "jwe" && f.Payload.SequenceEqual(removal));
            }
            Assert.True(owner.Buffs.TieneEstado(3360));
            Assert.False(owner.Buffs.TieneEstado(3361));
            Assert.False(owner.Buffs.TieneEstado(3589));
            Assert.Contains(owner.Buffs.Puestos, b => b.HechizoOrigen == 30736 && b.Cuanto == 30);
        }
    }
}
