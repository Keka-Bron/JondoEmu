using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Four of the generic challenges, by their descriptions: «Manos limpias» (no direct damage),
    /// «Cada uno con su monstruo» (nobody else's enemy), «Espejo» (an ally behind the one who falls)
    /// and how «El dos por uno» and the others are offered at all.
    /// </summary>
    [Collection("Challenges table")]   // Challenges.Initialize reloads a static table
    public class ChallengeRulesTests
    {
        [Theory]
        [InlineData(1004, 1051, 4308)]
        [InlineData(1047, 1046, 4273)]
        [InlineData(1082, 4447, 394)]
        public async Task Required_mark_and_shell_link(int challenge, int template, int mark)
        {
            if (!Available) return;
            Load();
            foreach (bool marked in new[] { true, false })
            {
                var (fight, a, _, foe) = Fight(challenge, 812000 + challenge + (marked ? 0 : 500));
                foe.MonsterId = template;
                if (marked || challenge == 1082) foe.Buffs.PonerEstado(mark);
                if (challenge == 1082) a.Buffs.PonerEstado(marked ? mark : mark + 1);
                if (challenge == 1004) await ChallengeWatcher.DiedAsync(fight, foe, false, a);
                else await ChallengeWatcher.DamagedAsync(fight, foe, 1, a, 2);
                Assert.Equal(!marked, fight.ChallengesBroken.Contains(challenge));
            }
        }

        [Theory]
        [InlineData(2726, 2)]
        [InlineData(2727, 3)]
        [InlineData(2728, 4)]
        [InlineData(2729, 1)]
        public async Task Hell_Mina_target_and_element_are_per_player(int state, int element)
        {
            if (!Available) return;
            Load();
            var (fight, a, b, boss) = Fight(1046, 826000 + state);
            boss.MonsterId = 107;
            foreach (var actor in new[] { a, b })
                await ChallengeWatcher.LateSpecialStateAddedAsync(fight, actor, state);
            ChallengeWatcher.MinaHit(fight, a, boss, element);
            ChallengeWatcher.MinaHit(fight, b, boss, 0);
            await ChallengeWatcher.TurnEndedAsync(fight, a);
            Assert.DoesNotContain(1046, fight.ChallengesBroken);
            await ChallengeWatcher.TurnEndedAsync(fight, b);
            Assert.Contains(1046, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Elementary_keeps_each_fighter_to_their_own_element()
        {
            if (!Available) return;
            Load();
            var (fight, a, b, foe) = Fight(ChallengeWatcher.Elemental, 843020);
            await ChallengeWatcher.DamagedAsync(fight, foe, 1, a, 2);
            await ChallengeWatcher.DamagedAsync(fight, foe, 1, b, 3);
            await ChallengeWatcher.DamagedAsync(fight, foe, 1, a, 2);
            Assert.DoesNotContain(ChallengeWatcher.Elemental, fight.ChallengesBroken);
            await ChallengeWatcher.DamagedAsync(fight, foe, 1, b, 2);
            Assert.Contains(ChallengeWatcher.Elemental, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Altar_only_accepts_the_boss_and_pirate_gets_two_turns()
        {
            if (!Available) return;
            Load();
            var (fight, _, _, boss) = Fight(2086, 842086);
            boss.MonsterId = 8037;
            await ChallengeWatcher.LateSpecialStateAddedAsync(fight, boss, 6311);
            Assert.DoesNotContain(2086, fight.ChallengesBroken);
            await ChallengeWatcher.LateSpecialStateAddedAsync(fight, fight.Buscar(-2), 6311);
            Assert.Contains(2086, fight.ChallengesBroken);
            var (pirates, _, _, enemy) = Fight(1009, 841009);
            pirates.StartFight();
            await ChallengeWatcher.LateSpecialStateAddedAsync(pirates, enemy, 4258);
            for (int i = 0; i < pirates.TurnOrder.Count; ++i) pirates.NextTurn();
            await ChallengeWatcher.EnemyTurnStartedAsync(pirates, enemy);
            Assert.DoesNotContain(1009, pirates.ChallengesBroken);
            for (int i = 0; i < pirates.TurnOrder.Count; ++i) pirates.NextTurn();
            await ChallengeWatcher.EnemyTurnStartedAsync(pirates, enemy);
            Assert.Contains(1009, pirates.ChallengesBroken);
        }

        [Fact]
        public async Task Nowel_protects_the_separated_parent_until_the_half_dies()
        {
            if (!Available) return;
            Load();
            var (fight, a, _, parent) = Fight(1279, 841279);
            parent.MonsterId = 872;
            await ChallengeWatcher.DamagedAsync(fight, parent, 12, a, 1);
            await ChallengeWatcher.LateSpecialStateAddedAsync(fight, parent, 17);
            Assert.DoesNotContain(1279, fight.ChallengesBroken);
            await ChallengeWatcher.DamagedAsync(fight, parent, 12, a, 1);
            Assert.Contains(1279, fight.ChallengesBroken);
            var (other, b, _, early) = Fight(1279, 841280);
            early.MonsterId = 872;
            await ChallengeWatcher.DiedAsync(other, early, false, b);
            Assert.Contains(1279, other.ChallengesBroken);
        }

        [Fact]
        public async Task Vortex_compares_the_clock_not_the_round()
        {
            if (!Available) return;
            Load();
            var (fight, a, _, foe) = Fight(1078, 841078);
            var clock = fight.Buscar(-2);
            clock.MonsterId = 3833;
            clock.Buffs.PonerEstado(221);
            await ChallengeWatcher.DiedAsync(fight, foe, false, a);
            await ChallengeWatcher.DiedAsync(fight, foe, false, a);
            Assert.DoesNotContain(1078, fight.ChallengesBroken);
            clock.Buffs.QuitarEstado(221);
            clock.Buffs.PonerEstado(232);
            await ChallengeWatcher.DiedAsync(fight, foe, false, a);
            Assert.Contains(1078, fight.ChallengesBroken);
        }

        private static bool Available => File.Exists(Paths.Resolve("retos_3.6.10.10.json"));

        [Theory]
        [InlineData(467, 6215, 6217)]
        [InlineData(468, 2398, 2412)]
        [InlineData(469, 6215, 6212)]
        [InlineData(471, 6215, 6213)]
        [InlineData(472, 6215, 6216)]
        [InlineData(478, 6217, 6214)]
        [InlineData(481, 6323, 6321)]
        [InlineData(483, 6320, 6321)]
        [InlineData(484, 6321, 6323)]
        [InlineData(485, 6252, 6253)]
        [InlineData(486, 6252, 6253)]
        [InlineData(512, 6384, 6383)]
        [InlineData(514, 6386, 6387)]
        [InlineData(525, 6473, 6474)]
        [InlineData(526, 6473, 6474)]
        [InlineData(527, 6467, 6468)]
        [InlineData(528, 6467, 6468)]
        public void Area_challenges_use_the_ordinary_pool(int id, int first, int second)
        {
            if (!Available) return;
            Load();
            int[] templates = { first, second, first };
            var empty = System.Array.Empty<int>();
            var candidates = Challenges.Candidates(600, (2, 3), empty, templates);
            var match = Assert.Single(candidates, c => c.Id == id);
            Assert.True(match.Percent > 0);
            Assert.False(match.CarriesAchievement);
            Assert.DoesNotContain(Challenges.Candidates(600, (2, 3), new[] { id }, templates), c => c.Id == id);
            Assert.DoesNotContain(Challenges.Candidates(600, (2, 3), empty, new[] { 1, 2, 3 }), c => c.Id == id);
            Assert.DoesNotContain(Challenges.Imposed(templates, empty, 2, 3), c => c.Id == id);
        }

        [Theory]
        [InlineData(467, 6215, 6215, 2, 0)]
        [InlineData(468, 6217, 6212, 2, 0)]
        [InlineData(467, 6217, 6215, 2, 468)]
        [InlineData(486, 6251, 6252, 1, 0)]
        [InlineData(525, 6473, 6478, 1, 0)]
        [InlineData(528, 6467, 6472, 1, 0)]
        public void Area_challenges_respect_activation_groups_and_incompatibilities(int id, int a, int b, int players, int other)
        {
            if (!Available) return;
            Load();
            Assert.DoesNotContain(Challenges.Candidates(600, (players, 2), new[] { other }, new[] { a, b }), c => c.Id == id);
        }

        [Theory]
        [InlineData(467, 6215, 6217)]
        [InlineData(468, 6217, 6215)]
        public async Task Both_schools_have_a_distinct_order(int id, int first, int last)
        {
            if (!Available) return;
            Load();
            var (fight, a, _, target) = Fight(id, 867000 + id);
            target.MonsterId = last;
            fight.Rojo.Last().MonsterId = first;
            await ChallengeWatcher.DiedAsync(fight, target, false, a);
            Assert.Contains(id, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(469, 6215, 1958)]
        [InlineData(472, 6216, 1960)]
        [InlineData(478, 6214, 1965)]
        public async Task Dojo_checks_the_victims_marker(int id, int monster, int marker)
        {
            if (!Available) return;
            Load();
            var (fight, a, _, target) = Fight(id, 868000 + id);
            target.MonsterId = monster;
            target.Buffs.PonerEstado(marker);
            await ChallengeWatcher.DiedAsync(fight, target, false, a);
            Assert.DoesNotContain(id, fight.ChallengesBroken);
            var other = fight.Rojo.Last();
            other.MonsterId = monster;
            await ChallengeWatcher.DiedAsync(fight, other, false, a);
            Assert.Contains(id, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Elemental_wounds_are_tracked_per_enemy()
        {
            if (!Available) return;
            Load();
            var (fight, a, _, target) = Fight(484, 869484);
            for (int i = 1; i <= 4; i++)
                await ChallengeWatcher.DamagedAsync(fight, target, 1, a, i);
            await ChallengeWatcher.DiedAsync(fight, target, false, a);
            Assert.DoesNotContain(484, fight.ChallengesBroken);
            await ChallengeWatcher.DiedAsync(fight, fight.Rojo.Last(), false, a);
            Assert.Contains(484, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(1, 1989)]
        [InlineData(2, 1991)]
        [InlineData(3, 1992)]
        [InlineData(4, 1990)]
        public async Task Memory_belongs_to_the_attacker(int element, int marker)
        {
            if (!Available) return;
            Load();
            var (fight, a, b, target) = Fight(483, 869483 + element);
            a.Buffs.PonerEstado(marker);
            await ChallengeWatcher.DamagedAsync(fight, target, 1, a, element);
            Assert.DoesNotContain(483, fight.ChallengesBroken);
            await ChallengeWatcher.DamagedAsync(fight, target, 1, b, element);
            Assert.Contains(483, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(452, 6203)]
        [InlineData(457, 2590)]
        [InlineData(458, 2592)]
        [InlineData(459, 2591)]
        [InlineData(460, 2510)]
        public void Mutiny_requires_reverence(int challenge, int template)
        {
            if (!Available) return;
            Load();
            var pack = new[] { template, 6247, 6247 };
            var empty = System.Array.Empty<int>();
            Assert.DoesNotContain(Challenges.Candidates(400, (1, 3), empty, pack), c => c.Id == challenge);
            Assert.Contains(Challenges.Candidates(400, (1, 3), empty, pack, new[] { 16740 }), c => c.Id == challenge);
            if (challenge != 452)
                Assert.DoesNotContain(Challenges.Candidates(400, (1, 2), empty, new[] { template, 6247 }, new[] { 16740 }),
                                      c => c.Id == challenge);
        }

        [Theory]
        [InlineData(451, 6233)]
        [InlineData(457, 2590)]
        [InlineData(458, 6229)]
        [InlineData(459, 6230)]
        [InlineData(460, 2510)]
        public async Task Required_killer_only_applies_to_Kwapas(int challenge, int template)
        {
            if (!Available) return;
            Load();
            var (fight, a, _, target) = Fight(challenge, 890000 + challenge);
            var killer = fight.Rojo.Last();
            killer.MonsterId = template;
            target.MonsterId = 6256;
            await ChallengeWatcher.DiedAsync(fight, target, false, a);
            target.MonsterId = 6247;
            await ChallengeWatcher.DiedAsync(fight, target, false, killer);
            Assert.DoesNotContain(challenge, fight.ChallengesBroken);
            await ChallengeWatcher.DiedAsync(fight, target, false, a);
            Assert.Contains(challenge, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(452)]
        [InlineData(461)]
        [InlineData(474)]
        [InlineData(480)]
        public async Task Positive_field_challenges_require_a_real_event(int id)
        {
            if (!Available) return;
            Load();
            var (fight, ally, _, target) = Fight(id, 891000 + id);
            var source = fight.Rojo.Last();
            source.MonsterId = id == 452 ? 6203 : 6233;
            int template = id switch { 474 => 6225, 480 => 6220, _ => 6247 };
            target.MonsterId = template;
            int count = id switch { 474 => 10, 452 => 1, _ => 2 };
            for (int i = 0; i < count; i++)
            {
                Assert.Equal(0, ChallengeWatcher.EndBonus(fight, true));
                var victim = new Fighter { Id = -50 - i, MonsterId = template, TeamId = 1, IsMonster = true };
                await ChallengeWatcher.DiedAsync(fight, victim, false, id is 474 or 480 ? ally : source);
                await ChallengeWatcher.DiedAsync(fight, victim, false, id is 474 or 480 ? ally : source);
            }
            Assert.Contains(id, fight.ChallengesMet);
            Assert.Equal(50, ChallengeWatcher.EndBonus(fight, true));
            Assert.Equal(0, ChallengeWatcher.EndBonus(fight, false));
        }

        [Theory]
        [InlineData(475, 6222, 6221)]
        [InlineData(482, 6321, 6323)]
        [InlineData(487, 6251, 6252)]
        [InlineData(497, 6389, 6391)]
        [InlineData(498, 6389, 6390)]
        [InlineData(499, 6390, 6392)]
        [InlineData(500, 6390, 6391)]
        [InlineData(502, 6391, 6390)]
        [InlineData(503, 6392, 6390)]
        [InlineData(504, 6392, 6390)]
        [InlineData(506, 6391, 6392)]
        [InlineData(507, 6383, 6385)]
        [InlineData(511, 6383, 6385)]
        [InlineData(513, 6385, 6383)]
        [InlineData(515, 6387, 6385)]
        [InlineData(534, 6650, 6651)]
        public void Area_offer_checks_the_lantern_and_templates(int id, int first, int second)
        {
            if (!Available) return;
            Load();
            var pack = new[] { first, second };
            var empty = System.Array.Empty<int>();
            var eligible = Challenges.Candidates(600, (1, 2), empty, pack, new[] { 17295 });
            Assert.Contains(eligible, c => c.Id == id);
            Assert.Equal(id is not (497 or 498 or 499 or 506 or 507),
                         Challenges.Candidates(600, (1, 2), empty, pack).Any(c => c.Id == id));
            Assert.DoesNotContain(Challenges.Candidates(600, (1, 2), empty, new[] { 1, 2 }, new[] { 17295 }),
                                  c => c.Id == id);
        }

        [Theory]
        [InlineData(482, 6321, 1988, false)]
        [InlineData(498, 6389, 2024, true)]
        [InlineData(498, 6389, 2025, true)]
        [InlineData(499, 6396, 2020, false)]
        [InlineData(503, 6392, 2042, false)]
        [InlineData(511, 6383, 2084, false)]
        public async Task Area_death_reads_the_mark_on_the_right_fighter(int id, int template, int state, bool forbidden)
        {
            if (!Available) return;
            Load();
            foreach (bool marked in new[] { false, true })
            {
                var (fight, a, _, target) = Fight(id, 895000 + id + (marked ? 1000 : 0));
                target.MonsterId = template;
                if (id == 499) target.Invocador = -2;
                (marked ? target : a).Buffs.PonerEstado(state);
                await ChallengeWatcher.DiedAsync(fight, target, false, a);
                Assert.Equal(marked == forbidden, fight.ChallengesBroken.Contains(id));
            }
        }

        [Fact]
        public async Task Copies_count_once_and_per_summoner()
        {
            if (!Available) return;
            Load();
            var (fight, _, _, first) = Fight(500, 895500);
            var second = fight.Rojo.Last();
            first.MonsterId = second.MonsterId = 6390;
            for (int i = 0; i < 8; i++)
            {
                var copy = new Fighter { Id = -50 - i, MonsterId = 6396 };
                Assert.Equal(0, ChallengeWatcher.EndBonus(fight, true));
                if (i < 7) await ChallengeWatcher.AreaSummonedAsync(fight, second, copy);
                await ChallengeWatcher.AreaSummonedAsync(fight, first, copy);
                await ChallengeWatcher.AreaSummonedAsync(fight, first, copy);
            }
            Assert.Equal(50, ChallengeWatcher.EndBonus(fight, true));
        }

        [Theory]
        [InlineData(470, 6214, 6215)]
        [InlineData(473, 6220, 6223)]
        [InlineData(476, 6220, 6221)]
        [InlineData(477, 6221, 6223)]
        [InlineData(479, 6219, 6222)]
        [InlineData(488, 6251, 6252)]
        [InlineData(501, 6391, 6393)]
        [InlineData(505, 6393, 6390)]
        [InlineData(522, 6473, 6474)]
        [InlineData(523, 6467, 6468)]
        [InlineData(524, 6473, 6474)]
        [InlineData(529, 6467, 6467)]
        [InlineData(537, 6650, 6651)]
        public void Special_area_conditions(int id, int first, int second)
        {
            if (!Available) return;
            Load();
            var pack = new[] { first, second };
            var empty = System.Array.Empty<int>();
            var skills = new[] { 17295 };
            Assert.Contains(Challenges.Candidates(600, (1, 2), empty, pack, skills, 8), c => c.Id == id);
            Assert.DoesNotContain(Challenges.Candidates(600, (1, 2), empty, new[] { 1, 2 }, skills, 8), c => c.Id == id);
            if (id == 488) Assert.DoesNotContain(Challenges.Candidates(600, (1, 2), empty, pack, skills, 9), c => c.Id == id);
            if (id == 529) Assert.DoesNotContain(Challenges.Candidates(600, (1, 2), empty, new[] { 6467, 6468 }), c => c.Id == id);
        }

        [Theory]
        [InlineData(522, 6473)]
        [InlineData(529, 6467)]
        public async Task Lotus_checks_other_living_members_at_next_turn(int id, int monster)
        {
            if (!Available) return;
            Load();
            foreach (bool all in new[] { false, true })
            {
                var (fight, _, _, actor) = Fight(id, 870000 + id + (all ? 1000 : 0));
                var other = fight.Rojo.Last();
                actor.MonsterId = other.MonsterId = monster;
                await ChallengeWatcher.MidSpecialStateAddedAsync(fight, actor, 2114);
                if (all) other.Buffs.PonerEstado(2114);
                Assert.DoesNotContain(id, fight.ChallengesBroken);
                await ChallengeWatcher.EnemyTurnStartedAsync(fight, actor);
                Assert.Equal(!all, fight.ChallengesBroken.Contains(id));
            }
        }

        [Theory]
        [InlineData(523, 99, true)]
        [InlineData(523, 100, false)]
        [InlineData(524, 99, true)]
        [InlineData(524, 100, true)]
        public async Task Lotus_regeneration_distinguishes_full_and_partial(int id, int hp, bool failed)
        {
            if (!Available) return;
            Load();
            var (fight, ally, _, target) = Fight(id, 876000 + id);
            target.MonsterId = 6473;
            target.CurrentHP = hp;
            target.Buffs.PonerEstado(2114);
            await ChallengeWatcher.HealedAsync(fight, target, target);
            await ChallengeWatcher.DiedAsync(fight, target, false, ally);
            Assert.Equal(failed, fight.ChallengesBroken.Contains(id));
        }

        [Theory]
        [InlineData(214, true)]
        [InlineData(229, false)]
        [InlineData(272, false)]
        [InlineData(287, true)]
        public async Task Safe_distance_checks_the_nearest_enemy(int cell, bool failed)
        {
            if (!Available) return;
            Load();
            var (fight, ally, _, target) = Fight(488, 878488 + cell);
            target.CellId = cell;
            await ChallengeWatcher.TurnEndedAsync(fight, ally);
            Assert.Equal(failed, fight.ChallengesBroken.Contains(488));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Hitting_the_mirror_caster_cancels_the_deadline(bool hit)
        {
            if (!Available) return;
            Load();
            var (fight, ally, _, target) = Fight(479, 879479);
            target.MonsterId = 6219;
            await ChallengeWatcher.MidSpecialStateAddedAsync(fight, target, 1977);
            if (hit) await ChallengeWatcher.DamagedAsync(fight, target, 1, ally, 1);
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, target);
            Assert.Equal(!hit, fight.ChallengesBroken.Contains(479));
        }

        private static readonly object _once = new object();
        private static bool _loaded;

        private static void Load()
        {
            lock (_once)
            {
                if (_loaded) return;
                // Loaded once for the whole run: reloading it under another class's feet empties it.
                // Not KindOf: with the table empty it answers the id itself, and nothing got loaded.
                if (Challenges.Get(ChallengeWatcher.Zombi)?.Kind != ChallengeWatcher.Zombi)
                {
                    Challenges.Initialize();
                    Challenges.OnlyOffer(ChallengeWatcher.Watched);
                }
                _loaded = true;
            }
        }

        [Theory]
        [InlineData(225)]
        [InlineData(296)]
        [InlineData(395)]
        public async Task Mystique_counts_only_the_active_ally_weapon(int challenge)
        {
            if (!Available) return;
            Load();
            var (fight, a, b, enemy) = Fight(challenge, 960000 + challenge);
            a.Initiative = 2000;
            fight.StartFight();
            Assert.Same(a, fight.CurrentFighter);
            await ChallengeWatcher.WeaponEffectAsync(fight, b);
            await ChallengeWatcher.WeaponEffectAsync(fight, enemy);
            await ChallengeWatcher.DamagedAsync(fight, enemy, 15, a, 1);
            await ChallengeWatcher.HealedAsync(fight, a, b);
            Assert.DoesNotContain(challenge, fight.ChallengesBroken);
            await ChallengeWatcher.WeaponEffectAsync(fight, a);
            Assert.Contains(challenge, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(956, 959)]
        [InlineData(957, 958)]
        public async Task Julith_charge_checks_states_on_one_target(int first, int next)
        {
            if (!Available) return;
            Load();
            var (fight, a, b, boss) = Fight(763, 980000 + first);
            boss.MonsterId = 5663;
            a.Buffs.PonerEstado(first);
            b.Buffs.PonerEstado(next);
            await ChallengeWatcher.JulithChargeAsync(fight, boss, a);
            Assert.DoesNotContain(763, fight.ChallengesBroken);
            a.Buffs.PonerEstado(next);
            await ChallengeWatcher.JulithChargeAsync(fight, boss, a);
            Assert.Contains(763, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(2, 0)]
        [InlineData(4, 3)]
        public async Task Julith_tracks_each_ally_separately(int first, int next)
        {
            if (!Available) return;
            Load();
            var (fight, a, b, enemy) = Fight(763, 970000 + first);
            await ChallengeWatcher.DamagedAsync(fight, enemy, 10, a, first);
            await ChallengeWatcher.DamagedAsync(fight, enemy, 10, b, next);
            await ChallengeWatcher.DamagedAsync(fight, enemy, 10, a, -1);
            await ChallengeWatcher.DamagedAsync(fight, enemy, 0, a, next);
            await ChallengeWatcher.DamagedAsync(fight, a, 10, enemy, next);
            await ChallengeWatcher.DamagedAsync(fight, enemy, 10, a, first);
            Assert.DoesNotContain(763, fight.ChallengesBroken);
            await ChallengeWatcher.DamagedAsync(fight, enemy, 10, a, next);
            Assert.Contains(763, fight.ChallengesBroken);
        }

        private static (FightInstance Fight, Fighter A, Fighter B, Fighter Enemy) Fight(int challenge, long id)
        {
            var fight = new FightInstance(id, 191105026);
            var a = new Fighter { Id = id + 1, TeamId = 0, CellId = 200, MaxHP = 100, CurrentHP = 100, Name = "Uno" };
            var b = new Fighter { Id = id + 2, TeamId = 0, CellId = 300, MaxHP = 100, CurrentHP = 100, Name = "Dos" };
            var enemy = new Fighter { Id = -1, TeamId = 1, CellId = 228, MaxHP = 100, CurrentHP = 100, IsMonster = true, Name = "Bicho" };
            fight.AddPlayer(a);
            fight.AddPlayer(b);
            fight.AddMonster(enemy);
            fight.AddMonster(new Fighter { Id = -2, TeamId = 1, CellId = 400, MaxHP = 100, CurrentHP = 100, IsMonster = true, Name = "Otro" });
            fight.ChallengesFixed.Add((challenge, 50));
            return (fight, a, b, enemy);
        }

        [Theory]
        [InlineData(1039, 1, false)]
        [InlineData(1039, 23, true)]
        [InlineData(1039, 19, false)]
        [InlineData(1058, 1, true)]
        [InlineData(1058, 23, true)]
        [InlineData(1058, 19, true)]
        [InlineData(1064, 1, true)]
        [InlineData(1064, 19, true)]
        [InlineData(1064, 23, true)]
        [InlineData(1064, 10, false)]
        public async Task Restraint_checks_removal_attempts(int id, int stat, bool fails)
        {
            if (!Available) return;
            Load();
            var (fight, ally, _, enemy) = Fight(id, 853000 + id);
            Assert.True(Challenges.Get(id)!.Judged);
            await ChallengeWatcher.RemovalAsync(fight, ally, enemy, stat, 1, 0);
            await ChallengeWatcher.RemovalAsync(fight, enemy, ally, stat, -2, 0);
            Assert.DoesNotContain(id, fight.ChallengesBroken);
            await ChallengeWatcher.RemovalAsync(fight, ally, enemy, stat, stat == 19 ? -1 : 0, stat == 19 ? 0 : 1);
            Assert.Equal(fails, fight.ChallengesBroken.Contains(id));
        }

        [Theory]
        [InlineData(1039, false, false)]
        [InlineData(1039, true, true)]
        [InlineData(1058, false, true)]
        [InlineData(1058, true, true)]
        [InlineData(1064, false, true)]
        [InlineData(1064, true, true)]
        public async Task Restraint_checks_blocked_moves(int id, bool moved, bool fails)
        {
            if (!Available) return;
            Load();
            var (fight, ally, _, enemy) = Fight(id, 854000 + id);
            await ChallengeWatcher.ForcedMoveAsync(fight, enemy, ally, moved);
            Assert.DoesNotContain(id, fight.ChallengesBroken);
            await ChallengeWatcher.ForcedMoveAsync(fight, ally, enemy, moved);
            Assert.Equal(fails, fight.ChallengesBroken.Contains(id));
        }

        [Theory]
        [InlineData(1039, false)]
        [InlineData(1058, true)]
        [InlineData(1064, false)]
        public async Task Only_fair_brawl_observes_enemy_casters(int id, bool fails)
        {
            if (!Available) return;
            Load();
            var (fight, _, _, enemy) = Fight(id, 855000 + id);
            await ChallengeWatcher.ForcedMoveAsync(fight, fight.Rojo.Last(), enemy, true);
            Assert.Equal(fails, fight.ChallengesBroken.Contains(id));
        }

        [Theory]
        [InlineData(213, 23)]
        [InlineData(219, 23)]
        [InlineData(312, 23)]
        [InlineData(324, 23)]
        [InlineData(405, 23)]
        [InlineData(417, 23)]
        [InlineData(207, 19)]
        [InlineData(310, 19)]
        [InlineData(356, 19)]
        [InlineData(380, 19)]
        [InlineData(389, 19)]
        [InlineData(399, 19)]
        [InlineData(408, 19)]
        [InlineData(434, 19)]
        [InlineData(182, 1)]
        public async Task Removal_rules_apply_only_to_the_right_stat_and_side(int challenge, int stat)
        {
            if (!Available) return;
            Load();
            var (fight, a, b, enemy) = Fight(challenge, 940000 + challenge);
            Assert.True(Challenges.Get(challenge)!.Judged);
            await ChallengeWatcher.RemovalAsync(fight, a, b, stat, -1, 0);
            await ChallengeWatcher.RemovalAsync(fight, enemy, a, stat, -1, 0);
            await ChallengeWatcher.RemovalAsync(fight, a, enemy, stat, 1, 0);
            await ChallengeWatcher.RemovalAsync(fight, a, enemy, stat == 19 ? 1 : 19, -1, 0);
            if (stat == 1) await ChallengeWatcher.RemovalAsync(fight, a, enemy, 1, 0, 1);
            Assert.DoesNotContain(challenge, fight.ChallengesBroken);
            await ChallengeWatcher.RemovalAsync(fight, a, enemy, stat, stat == 23 ? 0 : -1, stat == 23 ? 1 : 0);
            Assert.Contains(challenge, fight.ChallengesBroken);
            if (stat != 19) return;
            var (second, ally, _, foe) = Fight(challenge, 950000 + challenge);
            await ChallengeWatcher.RemovalAsync(second, ally, foe, 23, 0, 1);
            Assert.Contains(challenge, second.ChallengesBroken);
        }

        [Fact]
        public async Task Ronin_checks_only_surviving_copies_of_the_boss()
        {
            if (!Available) return;
            Load();
            var (fight, _, _, boss) = Fight(983, 991983);
            boss.MonsterId = 3238;
            var copy = fight.Buscar(-2);
            copy.EsIlusion = true;
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, boss);
            boss.Ilusiones.Add(copy.Id);
            copy.CurrentHP = 0;
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, boss);
            Assert.DoesNotContain(983, fight.ChallengesBroken);
            copy.CurrentHP = 100;
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, boss);
            Assert.Contains(983, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Rakoopeur_counts_distinct_active_weaknesses_on_one_ally()
        {
            if (!Available) return;
            Load();
            var (fight, a, b, _) = Fight(992, 991992);
            void Weak(Fighter f, int effect, int delay = 0) => f.Buffs.Restaurar(new Buff
                { EffectId = effect, Cuanto = -10, EmpiezaEnRonda = fight.RoundNumber + delay });
            Weak(a, 215);
            Weak(a, 215);
            Weak(a, 218);
            Weak(a, 217, 1);
            Weak(b, 219);
            await ChallengeWatcher.AllyTurnStartedAsync(fight, a);
            Assert.DoesNotContain(992, fight.ChallengesBroken);
            Weak(a, 219);
            await ChallengeWatcher.AllyTurnStartedAsync(fight, a);
            Assert.Contains(992, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Bud_explosions_are_counted_per_ally()
        {
            if (!Available) return;
            Load();
            var (fight, a, b, bud) = Fight(1024, 992024);
            bud.MonsterId = 6328;
            await ChallengeWatcher.DamagedAsync(fight, a, 0, bud, 1);
            await ChallengeWatcher.DamagedAsync(fight, a, 4, bud, 1);
            await ChallengeWatcher.DamagedAsync(fight, b, 4, bud, 1);
            Assert.DoesNotContain(1024, fight.ChallengesBroken);
            var next = fight.Buscar(-2);
            next.MonsterId = 6328;
            await ChallengeWatcher.DamagedAsync(fight, a, 4, next, 2);
            Assert.Contains(1024, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Bonbomb_healing_only_fails_on_an_ally()
        {
            if (!Available) return;
            Load();
            var (fight, a, b, bomb) = Fight(1076, 992076);
            bomb.MonsterId = 3725;
            await ChallengeWatcher.HealedAsync(fight, a, b);
            await ChallengeWatcher.HealedAsync(fight, bomb, fight.Buscar(-2));
            Assert.DoesNotContain(1076, fight.ChallengesBroken);
            await ChallengeWatcher.HealedAsync(fight, bomb, b);
            Assert.Contains(1076, fight.ChallengesBroken);
        }

        [Fact]
        public void The_four_are_offered()
        {
            if (!Available) return;
            Load();
            foreach (int id in new[] { ChallengeWatcher.ManosLimpias, ChallengeWatcher.DosPorUno,
                                       ChallengeWatcher.CadaUnoConSuMonstruo, ChallengeWatcher.Espejo })
                Assert.Equal(id, Challenges.KindOf(id));
        }

        [Fact]
        public async Task Return_displacement_is_owed_by_the_actual_enemy()
        {
            if (!Available) return;
            Load();
            var (fight, hero, _, enemy) = Fight(1011, 847011);
            var other = fight.Buscar(-2);
            await ChallengeWatcher.DisplacedAsync(fight, hero, enemy);
            await ChallengeWatcher.DisplacedAsync(fight, enemy, hero);
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, enemy);
            Assert.DoesNotContain(1011, fight.ChallengesBroken);
            await ChallengeWatcher.DisplacedAsync(fight, hero, enemy);
            await ChallengeWatcher.DisplacedAsync(fight, other, hero);
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, other);
            Assert.DoesNotContain(1011, fight.ChallengesBroken);
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, enemy);
            Assert.Contains(1011, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(1094, 6496)]
        [InlineData(1095, 6490)]
        public async Task Lotus_counterpart_must_be_killed_by_the_players(int challenge, int template)
        {
            if (!Available) return;
            Load();
            var (fight, hero, _, summoned) = Fight(challenge, 846000 + challenge);
            summoned.MonsterId = template;
            await ChallengeWatcher.DiedAsync(fight, summoned, false, hero);
            Assert.DoesNotContain(challenge, fight.ChallengesBroken);
            await ChallengeWatcher.DiedAsync(fight, summoned, false, summoned);
            Assert.Contains(challenge, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Flea_melee_count_resets_each_round()
        {
            if (!Available) return;
            Load();
            var (fight, hero, _, flea) = Fight(1025, 847025);
            fight.StartFight();
            flea.MonsterId = 4279;
            flea.CellId = 214;
            await ChallengeWatcher.DamagedAsync(fight, flea, 10, hero, 1);
            for (int i = 0; i < fight.TurnOrder.Count; ++i) fight.NextTurn();
            await ChallengeWatcher.DamagedAsync(fight, flea, 10, hero, 1);
            Assert.DoesNotContain(1025, fight.ChallengesBroken);
            await ChallengeWatcher.DamagedAsync(fight, flea, 10, hero, 2);
            Assert.Contains(1025, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Chaloeil_allows_other_cells_with_the_same_number()
        {
            if (!Available) return;
            Load();
            var (fight, _, _, _) = Fight(1079, 847079);
            await ChallengeWatcher.CheckDieFaceAsync(fight, 176, 190);
            Assert.DoesNotContain(1079, fight.ChallengesBroken);
            await ChallengeWatcher.CheckDieFaceAsync(fight, 176, 214);
            Assert.Contains(1079, fight.ChallengesBroken);
        }

        /// <summary>Every challenge these sides can be offered.</summary>
        private static HashSet<int> Offered(int players, int monsters)
            => Challenges.Candidates(500, (players, monsters), Array.Empty<int>()).Select(reto => reto.Id).ToHashSet();

        [Fact]
        public void The_sides_decide_what_is_offered()
        {
            if (!Available) return;
            Load();

            // A player alone: nothing whose activation asks for more than one on the players' side.
            var alone = Offered(players: 1, monsters: 3);
            Assert.Contains(ChallengeWatcher.Zombi, alone);
            Assert.Contains(ChallengeWatcher.Focalizacion, alone);
            Assert.Empty(alone.Intersect(new[] { ChallengeWatcher.Pegajoso, ChallengeWatcher.Anacoreta, ChallengeWatcher.MismoLinaje,
                ChallengeWatcher.Diagonal, ChallengeWatcher.Duelo, ChallengeWatcher.Superviviente, ChallengeWatcher.Espejo,
                ChallengeWatcher.Reparto, ChallengeWatcher.CadaUnoConSuMonstruo, ChallengeWatcher.SinCorazon,
                ChallengeWatcher.Elemental, ChallengeWatcher.Blitzkrieg, ChallengeWatcher.Imprevisible, ChallengeWatcher.Ahorrador }));
            Assert.Contains(ChallengeWatcher.MismoLinaje, Offered(players: 2, monsters: 3));

            // A lone monster: nothing that needs more than one.
            var single = Offered(players: 2, monsters: 1);
            Assert.Contains(ChallengeWatcher.Pegajoso, single);
            Assert.Empty(single.Intersect(new[] { ChallengeWatcher.Primero, ChallengeWatcher.Ultimo,
                                                  ChallengeWatcher.Focalizacion, ChallengeWatcher.Elitista }));
        }

        [Theory]   // «|» and brackets: an even count of monsters, a share of them, an ally and fewer than six.
        [InlineData(ChallengeWatcher.DosPorUno, 1, 2, true)]
        [InlineData(ChallengeWatcher.DosPorUno, 1, 3, false)]
        [InlineData(ChallengeWatcher.DosPorUno, 1, 4, true)]
        [InlineData(ChallengeWatcher.Reparto, 2, 2, true)]
        [InlineData(ChallengeWatcher.Reparto, 3, 2, false)]
        [InlineData(ChallengeWatcher.Reparto, 1, 4, false)]
        [InlineData(ChallengeWatcher.SiNoSeVe, 2, 5, true)]
        [InlineData(ChallengeWatcher.SiNoSeVe, 2, 6, false)]
        public void The_activation_is_read_as_a_formula(int id, int players, int monsters, bool fits)
        {
            if (!Available) return;
            Load();

            Assert.Equal(fits, Challenges.FitsParty(Challenges.Get(id)!, (players, monsters)));
        }

        [Fact]
        public async Task Clean_hands_breaks_on_a_direct_hit_only()
        {
            if (!Available) return;
            Load();
            var (fight, a, _, enemy) = Fight(ChallengeWatcher.ManosLimpias, 8_960_100_000);

            await ChallengeWatcher.DiedAsync(fight, enemy, false, a, direct: false);   // a trap, a poison
            Assert.DoesNotContain(ChallengeWatcher.ManosLimpias, fight.ChallengesBroken);
            await ChallengeWatcher.DiedAsync(fight, enemy, false, a, direct: true);
            Assert.Contains(ChallengeWatcher.ManosLimpias, fight.ChallengesBroken);
        }

        [Fact]
        public async Task A_summon_repeating_a_spell_keeps_versatile_and_its_master_does_not()
        {
            if (!Available) return;
            Load();
            var (fight, a, _, enemy) = Fight(ChallengeWatcher.Versatil, 8_960_100_090);
            var summon = new Fighter
            {
                Id = -5, TeamId = 0, CellId = 210, MaxHP = 50, CurrentHP = 50, IsMonster = true,
                Invocador = a.Id, Name = "Double"
            };
            fight.AddPlayer(summon);
            Assert.True(summon.EsInvocado);

            await ChallengeWatcher.CastAsync(fight, summon, 31154, enemy, 2);
            Assert.DoesNotContain(ChallengeWatcher.Versatil, fight.ChallengesBroken);
            await ChallengeWatcher.CastAsync(fight, a, 161, enemy, 2);
            Assert.Contains(ChallengeWatcher.Versatil, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(0, 5)]
        [InlineData(5, 0)]
        public async Task Contamination_counts_personal_turns_from_the_first_loss(int life, int shield)
        {
            if (!Available) return;
            Load();
            var (fight, a, b, enemy) = Fight(47, 8_960_109_047);
            await ChallengeWatcher.DamagedAsync(fight, a, life, enemy, 1, shield);
            for (int i = 0; i < 3; i++) await ChallengeWatcher.AllyTurnStartedAsync(fight, b);
            await ChallengeWatcher.AllyTurnStartedAsync(fight, a);
            await ChallengeWatcher.DamagedAsync(fight, a, 1, enemy, 1);
            await ChallengeWatcher.AllyTurnStartedAsync(fight, a);
            Assert.DoesNotContain(47, fight.ChallengesBroken);
            await ChallengeWatcher.AllyTurnStartedAsync(fight, a);
            Assert.Contains(47, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Contamination_ignores_summons_prevented_hits_and_dead_allies()
        {
            if (!Available) return;
            Load();
            var (fight, a, b, enemy) = Fight(47, 8_960_109_048);
            var summon = new Fighter { Id = -5, TeamId = 0, CurrentHP = 50, MaxHP = 50, Invocador = a.Id, IsMonster = true };
            fight.AddPlayer(summon);
            await ChallengeWatcher.DamagedAsync(fight, summon, 1, enemy, 1);
            await ChallengeWatcher.DamagedAsync(fight, b, 0, enemy, 1);
            await ChallengeWatcher.DamagedAsync(fight, a, 5, enemy, 1);
            a.CurrentHP = 0;
            await ChallengeWatcher.AllyDiedAsync(fight, a, enemy);
            a.CurrentHP = 10;
            for (int i = 0; i < 3; i++)
                foreach (var ally in new[] { summon, a, b })
                    await ChallengeWatcher.AllyTurnStartedAsync(fight, ally);
            Assert.DoesNotContain(47, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Each_his_own_monster_breaks_when_another_ally_hits_it()
        {
            if (!Available) return;
            Load();
            var (fight, a, b, enemy) = Fight(ChallengeWatcher.CadaUnoConSuMonstruo, 8_960_100_010);

            await ChallengeWatcher.DamagedAsync(fight, enemy, 10, a, 1);
            await ChallengeWatcher.DamagedAsync(fight, enemy, 10, a, 1);
            Assert.DoesNotContain(ChallengeWatcher.CadaUnoConSuMonstruo, fight.ChallengesBroken);
            await ChallengeWatcher.DamagedAsync(fight, enemy, 10, b, 1);
            Assert.Contains(ChallengeWatcher.CadaUnoConSuMonstruo, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Mirror_wants_an_ally_behind_the_one_who_falls()
        {
            if (!Available) return;
            Load();

            var (fight, a, b, enemy) = Fight(ChallengeWatcher.Espejo, 8_960_100_020);
            b.CellId = MapGeometry.Reflejar(a.CellId, enemy.CellId);
            Assert.True(b.CellId >= 0);
            enemy.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, enemy, false, a);
            Assert.DoesNotContain(ChallengeWatcher.Espejo, fight.ChallengesBroken);

            var (lonely, a2, _, enemy2) = Fight(ChallengeWatcher.Espejo, 8_960_100_030);
            enemy2.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(lonely, enemy2, false, a2);
            Assert.Contains(ChallengeWatcher.Espejo, lonely.ChallengesBroken);
        }

        [Theory]
        [InlineData(true, true, true, 50)]
        [InlineData(false, true, false, 0)]
        [InlineData(true, false, false, 0)]
        public async Task Mirror_has_a_final_verdict_for_every_client(bool mirrored, bool won, bool success, int bonus)
        {
            if (Available) Load();
            long id = 8_960_101_000 + (mirrored ? 10 : 20) + (won ? 0 : 100);
            var (fight, a, b, enemy) = Fight(ChallengeWatcher.Espejo, id);
            fight.Rojo.RemoveAll(f => f.Id != enemy.Id);
            await using var killer = await ClientPipe.OpenAsync(a.Id, a.Id, fight.MapId, a.Name);
            await using var teammate = await ClientPipe.OpenAsync(b.Id, b.Id, fight.MapId, b.Name);
            if (mirrored) b.CellId = MapGeometry.Reflejar(a.CellId, enemy.CellId);
            fight.StartFight();

            try
            {
                if (won)
                {
                    enemy.CurrentHP = 0;
                    await ChallengeWatcher.DiedAsync(fight, enemy, false, a);
                    if (!mirrored)
                    {
                        foreach (var client in new[] { killer, teammate })
                        {
                            var early = await client.NextEvent<Game.ChallengeResultEvent>();
                            Assert.Equal(ChallengeWatcher.Espejo, early.ChallengeId);
                            Assert.False(early.Success);
                            var notice = await client.NextEvent<Game.TextInformationEvent>();
                            Assert.Equal([a.Name, ChallengeWatcher.Espejo.ToString()], notice.Parameters);
                        }
                    }
                }
                Assert.Equal(bonus, ChallengeWatcher.EndBonus(fight, won));

                Assert.Equal(bonus, await ChallengeWatcher.FightEndedAsync(killer.Session, fight, won));
                Assert.Equal(bonus, await ChallengeWatcher.FightEndedAsync(teammate.Session, fight, won));

                foreach (var client in new[] { killer, teammate })
                {
                    var verdict = await client.NextEvent<Game.ChallengeResultEvent>();
                    Assert.Equal(ChallengeWatcher.Espejo, verdict.ChallengeId);
                    Assert.Equal(success, verdict.Success);
                }
                Assert.Equal(success, ChallengeWatcher.WonIn(fight).Contains(ChallengeWatcher.Espejo));
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Fact]
        public async Task Live_results_and_new_targets_are_shared_but_hover_and_settlement_use_the_recipient()
        {
            if (Available) Load();
            var (fight, a, b, enemy) = Fight(ChallengeWatcher.Primero, 8_960_102_000);
            fight.ChallengesFixed.AddRange([(ChallengeWatcher.AsesinoASueldo, 70), (ChallengeWatcher.Reparto, 50)]);
            fight.ChallengeTargets[ChallengeWatcher.Primero] = enemy.Id;
            fight.ChallengeTargets[ChallengeWatcher.AsesinoASueldo] = enemy.Id;
            fight.StartFight();

            var received = new List<Game.GameFrame>();
            await using var first = await ClientPipe.OpenAsync(a.Id, a.Id, fight.MapId, a.Name);
            await using var second = await ClientPipe.OpenAsync(b.Id, b.Id, fight.MapId, b.Name,
                new CombatRecordingCodec(received.Add));
            await using var outsider = await ClientPipe.OpenAsync(b.Id + 1, b.Id + 1, fight.MapId, "Outsider");
            using var ambient = SessionContext.Push(outsider.Session);
            try
            {
                enemy.CurrentHP = 0;
                await ChallengeWatcher.DiedAsync(fight, enemy, false, a);
                var early = new Game.ChallengeResultEvent(ChallengeWatcher.Primero, true);
                Assert.Equal(early, await first.NextEvent<Game.ChallengeResultEvent>());
                var next = fight.Rojo[1].Id;
                var target = await first.NextEvent<Game.ChallengeTargetsEvent>();
                Assert.Equal(next, Assert.Single(target.Challenge!.Targets).FighterId);
                Assert.Equal(2, received.Count);
                Assert.Equal(early, received[0].Content);
                var shared = Assert.IsType<Game.ChallengeTargetsEvent>(received[1].Content);
                Assert.Equal(next, Assert.Single(shared.Challenge!.Targets).FighterId);
                received.Clear();

                await ChallengeWatcher.ShowTargetAsync(first.Session, fight, ChallengeWatcher.AsesinoASueldo);
                await first.NextEvent<Game.ChallengeTargetsEvent>();
                Assert.Empty(received);

                // Only Uno killed an enemy. Distribution fails at settlement, once per player.
                Assert.Equal(120, await ChallengeWatcher.FightEndedAsync(first.Session, fight, won: true));
                Assert.Empty(received);
                Assert.Equal(120, await ChallengeWatcher.FightEndedAsync(second.Session, fight, won: true));
                var failure = new Game.ChallengeResultEvent(ChallengeWatcher.Reparto, false);
                var hitman = new Game.ChallengeResultEvent(ChallengeWatcher.AsesinoASueldo, true);
                Assert.Equal(failure, await first.NextEvent<Game.ChallengeResultEvent>());
                var notice = await first.NextEvent<Game.TextInformationEvent>();
                Assert.Equal(b.Name, notice.Parameters[0]);
                Assert.Equal(early, await first.NextEvent<Game.ChallengeResultEvent>());
                Assert.Equal(hitman, await first.NextEvent<Game.ChallengeResultEvent>());
                Assert.Equal(4, received.Count);
                Assert.Equal(failure, received[0].Content);
                Assert.Equal(notice.Parameters, Assert.IsType<Game.TextInformationEvent>(received[1].Content).Parameters);
                Assert.Equal(early, received[2].Content);
                Assert.Equal(hitman, received[3].Content);
                await Task.WhenAll(first.Quiet(), outsider.Quiet());
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        /// <summary>
        /// «First» is met the moment its target falls first, as the real game draws it green then,
        /// and the end still pays it.
        /// </summary>
        [Fact]
        public async Task First_is_met_when_its_target_falls_first()
        {
            if (!Available) return;
            Load();
            await using var pipe = await ClientPipe.OpenAsync(8_960_100_041, 8_960_100_041, 191105026, "Uno");
            var (fight, a, _, enemy) = Fight(ChallengeWatcher.Primero, 8_960_100_040);
            fight.ChallengeTargets[ChallengeWatcher.Primero] = enemy.Id;

            enemy.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, enemy, false, a);
            Assert.Contains(ChallengeWatcher.Primero, fight.ChallengesMet);
            Assert.Contains(ChallengeWatcher.Primero, fight.ChallengesBroken);

            try
            {
                Assert.Equal(50, ChallengeWatcher.EndBonus(fight, won: true));
                Assert.Equal(50, await ChallengeWatcher.FightEndedAsync(pipe.Session, fight, won: true));
                Assert.Contains(ChallengeWatcher.Primero, ChallengeWatcher.WonIn(fight));
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Fact]
        public async Task First_is_broken_when_another_falls_first()
        {
            if (!Available) return;
            Load();
            var (fight, a, _, enemy) = Fight(ChallengeWatcher.Primero, 8_960_100_050);
            fight.ChallengeTargets[ChallengeWatcher.Primero] = -2;

            enemy.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, enemy, false, a);
            Assert.Contains(ChallengeWatcher.Primero, fight.ChallengesBroken);
            Assert.DoesNotContain(ChallengeWatcher.Primero, fight.ChallengesMet);
            Assert.Equal(0, ChallengeWatcher.EndBonus(fight, won: true));
        }

        /// <summary>A boss's «CK#4051,1» (117, the Chadalid falls first): met when the Chadalid falls first.</summary>
        [Fact]
        public async Task A_boss_s_first_is_met_when_the_boss_falls_first()
        {
            if (!Available) return;
            Load();
            const int chadalidFirst = 117;
            Assert.Equal(new[] { 4051 }, Challenges.Get(chadalidFirst)!.KillFirst);

            var (fight, a, _, enemy) = Fight(chadalidFirst, 8_960_100_060);
            enemy.MonsterId = 4051;
            enemy.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, enemy, false, a);
            Assert.Contains(chadalidFirst, fight.ChallengesMet);

            var (other, a2, _, enemy2) = Fight(chadalidFirst, 8_960_100_070);
            enemy2.MonsterId = 31;
            enemy2.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(other, enemy2, false, a2);
            Assert.Contains(chadalidFirst, other.ChallengesBroken);
            Assert.DoesNotContain(chadalidFirst, other.ChallengesMet);
        }

        [Theory]
        [InlineData("boss ends beside a player", true)]
        [InlineData("boss ends beside a monster", false)]
        [InlineData("boss ends alone", false)]
        [InlineData("Chadarib takes damage", true)]
        [InlineData("Chadarib loses shields", true)]
        [InlineData("boss takes damage", false)]
        [InlineData("Chadarib is pushed", true)]
        [InlineData("Chadarib is pulled", false)]
        public async Task Kardorim_special_checks_boss_position_and_protects_chadaribs(string action, bool broken)
        {
            Load();
            const int special = 977;
            const long characterId = 8_960_100_081;
            var (fight, player, _, boss) = Fight(special, characterId - 1);
            boss.MonsterId = 4051;
            var chadarib = new Fighter
            {
                Id = -3, TeamId = 1, MonsterId = 4052, IsMonster = true, Invocador = boss.Id,
                CellId = 550, MaxHP = 100, CurrentHP = 100, Name = "Chadarib"
            };
            fight.AddMonster(chadarib);

            switch (action)
            {
                case "boss ends beside a player":
                    player.CellId = MapGeometry.GetNeighbors(boss.CellId).First();
                    await ChallengeWatcher.TurnEndedAsync(fight, boss);
                    break;
                case "boss ends beside a monster":
                    chadarib.CellId = MapGeometry.GetNeighbors(boss.CellId).First();
                    await ChallengeWatcher.TurnEndedAsync(fight, boss);
                    break;
                case "boss ends alone":
                    await ChallengeWatcher.TurnEndedAsync(fight, boss);
                    break;
                case "Chadarib takes damage":
                    await ChallengeWatcher.DamagedAsync(fight, chadarib, 10, player, 1);
                    break;
                case "Chadarib loses shields":
                    await ChallengeWatcher.DamagedAsync(fight, chadarib, 0, player, 1, shieldLoss: 10);
                    break;
                case "boss takes damage":
                    await ChallengeWatcher.DamagedAsync(fight, boss, 10, player, 1);
                    break;
                case "Chadarib is pushed":
                    await ChallengeWatcher.DisplacedAsync(fight, chadarib, player, pushed: true);
                    break;
                case "Chadarib is pulled":
                    await ChallengeWatcher.DisplacedAsync(fight, chadarib, player, pulled: true);
                    break;
            }

            Assert.Equal(broken, fight.ChallengesBroken.Contains(special));
        }

        [Fact]
        public async Task Maxilubo_counts_damage_lines_per_attacker_and_enemy_on_each_turn()
        {
            Load();
            const int special = 1015;
            const long characterId = 8_960_100_091;
            var (fight, first, second, enemy) = Fight(special, characterId - 1);

            try
            {
                for (int i = 0; i < 3; i++)
                    await ChallengeWatcher.DamagedAsync(fight, enemy, 10, first, 1);
                await ChallengeWatcher.DamagedAsync(fight, fight.Rojo[1], 10, first, 1);
                await ChallengeWatcher.DamagedAsync(fight, enemy, 10, second, 1);
                Assert.DoesNotContain(special, fight.ChallengesBroken);

                ChallengeWatcher.TurnStarted(fight, first);
                for (int i = 0; i < 3; i++)
                    await ChallengeWatcher.DamagedAsync(fight, enemy, 10, first, 1);
                Assert.DoesNotContain(special, fight.ChallengesBroken);
                await ChallengeWatcher.DamagedAsync(fight, enemy, 0, first, 1, shieldLoss: 10);
                Assert.Contains(special, fight.ChallengesBroken);
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Theory]
        [InlineData(4, 10, true)]
        [InlineData(5, 9, true)]
        [InlineData(8, 9, false)]
        public async Task Externam_checks_the_boss_at_the_third_reinforcement(int players, int deadline, bool alive)
        {
            Load();
            var (fight, _, _, boss) = Fight(1085, 8960100810);
            boss.MonsterId = 4967;
            for (int i = 2; i < players; i++)
                fight.AddPlayer(new Fighter { Id = 9000 + i, TeamId = 0, CurrentHP = 100, MaxHP = 100, CellId = i });
            fight.StartFight();
            try
            {
                for (int round = 1; round < deadline; round++)
                {
                    Assert.Equal(round, fight.RoundNumber);
                    await ChallengeWatcher.RoundStartedAsync(fight);
                    Assert.DoesNotContain(1085, fight.ChallengesBroken);
                    for (int i = 0; i < fight.TurnOrder.Count; i++) fight.NextTurn();
                }
                if (!alive) boss.CurrentHP = 0;
                await ChallengeWatcher.RoundStartedAsync(fight);
                Assert.Equal(alive, fight.ChallengesBroken.Contains(1085));
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Theory]
        [InlineData(true, 1, true)]
        [InlineData(false, 1, false)]
        [InlineData(true, 2, false)]
        public async Task Bombzerman_checks_only_the_first_reinforcement(bool immune, int wave, bool fails)
        {
            Load();
            var (fight, _, _, boss) = Fight(2090, 8960100820);
            boss.MonsterId = 8052;
            fight.StartFight();
            if (immune) boss.Buffs.PonerEstado(56);
            try
            {
                Assert.Equal(Challenges.BossRule.VulnerableAtSecondWave, Challenges.Get(2090)!.Rule);
                Assert.Equal(immune, boss.Buffs.TieneEstado(56));
                Assert.True(boss.IsAlive && !boss.EsInvocado);
                await ChallengeWatcher.WaveArrivedAsync(fight, wave);
                Assert.Equal(fails, fight.ChallengesBroken.Contains(2090));
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Fact]
        public async Task Ush_counts_damage_across_allied_turns_in_the_same_round()
        {
            Load();
            const int special = 1051;
            const long characterId = 8_960_100_101;
            var (fight, first, second, enemy) = Fight(special, characterId - 1);
            fight.StartFight();

            try
            {
                await ChallengeWatcher.DamagedAsync(fight, enemy, 10, first, 1);
                int firstRound = fight.RoundNumber;
                for (int i = 0; i < fight.TurnOrder.Count; i++) fight.NextTurn();
                Assert.Equal(firstRound + 1, fight.RoundNumber);
                await ChallengeWatcher.RoundStartedAsync(fight);

                await ChallengeWatcher.DamagedAsync(fight, enemy, 10, first, 1);
                Assert.DoesNotContain(special, fight.ChallengesBroken);
                ChallengeWatcher.TurnStarted(fight, second);
                await ChallengeWatcher.DamagedAsync(fight, enemy, 10, second, 1);
                Assert.Contains(special, fight.ChallengesBroken);
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Fact]
        public async Task Hungry_Sunflower_summons_get_one_turn_each()
        {
            Load();
            const int special = 978;
            const long characterId = 8_960_100_111;
            var (fight, _, _, sunflower) = Fight(special, characterId - 1);
            sunflower.MonsterId = 799;
            var first = fight.Rojo[1];
            first.Invocador = sunflower.Id;
            var second = new Fighter { Id = -3, TeamId = 1, Invocador = sunflower.Id, CurrentHP = 100 };
            fight.AddMonster(second);

            await ChallengeWatcher.EnemyTurnStartedAsync(fight, first);
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, second);
            Assert.DoesNotContain(special, fight.ChallengesBroken);
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, first);
            Assert.Contains(special, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Mob_Lasponja_must_be_pushed_or_pulled_in_the_round_it_dies(bool pushed)
        {
            Load();
            const int special = 979;
            long characterId = pushed ? 8_960_100_121 : 8_960_100_131;
            var (fight, ally, _, boss) = Fight(special, characterId - 1);
            boss.MonsterId = 928;
            fight.StartFight();
            for (int i = 0; i < fight.TurnOrder.Count; i++) fight.NextTurn();
            Assert.Equal(2, fight.RoundNumber);

            try
            {
                await ChallengeWatcher.DisplacedAsync(fight, boss, ally, pushed: pushed);
                boss.CurrentHP = 0;
                await ChallengeWatcher.DiedAsync(fight, boss, false, ally);
                Assert.Equal(!pushed, fight.ChallengesBroken.Contains(special));
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Fact]
        public async Task Cocabulia_counts_turn_starts_for_its_actual_shells()
        {
            Load();
            const int special = 1031;
            const long characterId = 8_960_100_141;
            var (fight, _, _, boss) = Fight(special, characterId - 1);
            boss.MonsterId = 854;
            var shell = fight.Rojo[1];
            shell.MonsterId = 5815;

            try
            {
                for (int i = 0; i < 3; i++)
                    await ChallengeWatcher.EnemyTurnStartedAsync(fight, boss);
                for (int i = 0; i < 2; i++)
                    await ChallengeWatcher.EnemyTurnStartedAsync(fight, shell);
                Assert.DoesNotContain(special, fight.ChallengesBroken);
                await ChallengeWatcher.EnemyTurnStartedAsync(fight, shell);
                Assert.Contains(special, fight.ChallengesBroken);
            }
            finally { ChallengeWatcher.Forget(fight); }
        }

        [Theory]
        [InlineData(5499, true)]
        [InlineData(1191, false)]
        public async Task Papa_No_es_requires_a_puppet_before_the_boss(int templateId, bool broken)
        {
            Load();
            const int special = 1280;
            long characterId = 8_960_100_150 + templateId;
            var (fight, ally, _, boss) = Fight(special, characterId - 1);
            boss.MonsterId = 1194;
            var other = fight.Rojo[1];
            other.MonsterId = templateId;
            other.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, other, false, ally);
            boss.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, boss, false, ally);
            Assert.Equal(broken, fight.ChallengesBroken.Contains(special));
        }

        [Fact]
        public async Task Necronyx_checks_enemy_state_entry_only_while_the_boss_is_alive()
        {
            Load();
            const int special = 1086;
            const long characterId = 8_960_100_161;
            var (fight, ally, _, boss) = Fight(special, characterId - 1);
            boss.MonsterId = 5110;
            var other = fight.Rojo[1];

            await ChallengeWatcher.LateSpecialStateAddedAsync(fight, ally, 571);
            await ChallengeWatcher.LateSpecialStateAddedAsync(fight, boss, 571);
            Assert.DoesNotContain(special, fight.ChallengesBroken);
            await ChallengeWatcher.LateSpecialStateAddedAsync(fight, other, 571);
            Assert.Contains(special, fight.ChallengesBroken);

            var (after, _, _, defeatedBoss) = Fight(special, characterId + 1);
            defeatedBoss.MonsterId = 5110;
            defeatedBoss.CurrentHP = 0;
            await ChallengeWatcher.LateSpecialStateAddedAsync(after, after.Rojo[1], 571);
            Assert.DoesNotContain(special, after.ChallengesBroken);
        }

        [Fact]
        public async Task Trankitronko_breaks_when_its_spell_transforms_an_ally()
        {
            Load();
            const int special = 1014;
            const long characterId = 8_960_100_171;
            await using var pipe = await ClientPipe.OpenAsync(characterId, characterId, 191105026, "Uno");
            var (fight, ally, _, enemy) = Fight(special, characterId - 1);
            enemy.MonsterId = 670;

            await ChallengeWatcher.AppearanceChangedAsync(fight, enemy, 607, 876);
            await ChallengeWatcher.AppearanceChangedAsync(fight, ally, 607, 0);
            await ChallengeWatcher.AppearanceChangedAsync(fight, ally, 606, 876);
            Assert.DoesNotContain(special, fight.ChallengesBroken);

            var transformation = SpellEffects.De(607, 1).Single(row => row.EffectId == 149);
            await FightHandler.CastEffectsAsync(pipe.ToClient, fight, enemy, 607, 1, ally, ally.CellId,
                                                false, new[] { transformation });
            Assert.Contains(special, fight.ChallengesBroken);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Puppet_Master_requires_summon_order_even_after_the_victim_reaches_zero_life(bool reversed)
        {
            Load();
            const int special = 1019;
            long characterId = reversed ? 8_960_100_181 : 8_960_100_191;
            var (fight, ally, _, boss) = Fight(special, characterId - 1);
            boss.MonsterId = 3476;
            var first = new Fighter { Id = -3, MonsterId = 3478, CurrentHP = 100 };
            var second = new Fighter { Id = -4, MonsterId = 3477, CurrentHP = 100 };
            fight.Invocar(first, boss);
            ChallengeWatcher.PuppetSummoned(fight, first, boss);
            fight.Invocar(second, boss);
            ChallengeWatcher.PuppetSummoned(fight, second, boss);

            var victim = reversed ? second : first;
            victim.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, victim, false, ally);
            Assert.Equal(reversed, fight.ChallengesBroken.Contains(special));
            ChallengeWatcher.Forget(fight);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Skeunk_draws_only_living_dolls_and_checks_the_actual_kill(bool wrong)
        {
            if (!Available) return;
            Load();
            var (fight, hero, _, first) = Fight(1027, wrong ? 861027 : 862027);
            first.MonsterId = 673;
            var second = fight.Buscar(-2);
            second.MonsterId = 676;
            await ChallengeWatcher.MarkNextDollAsync(fight);
            var expected = fight.Buscar(fight.ChallengeTargets[1027]);
            var other = expected == first ? second : first;
            var victim = wrong ? other : expected;
            victim.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, victim, false, hero);
            Assert.Equal(wrong, fight.ChallengesBroken.Contains(1027));
            if (wrong) return;
            Assert.Equal(other.Id, fight.ChallengeTargets[1027]);
            other.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, other, false, hero);
            Assert.False(fight.ChallengeTargets.ContainsKey(1027));
        }

        [Fact]
        public async Task Royal_heal_restriction_expires_with_the_boss()
        {
            if (!Available) return;
            Load();
            var (fight, a, b, boss) = Fight(1040, 861040);
            boss.MonsterId = 2848;
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, boss);
            var marked = fight.Buscar(fight.ChallengeTargets[1040]);
            var other = marked == a ? b : a;
            await ChallengeWatcher.HealedAsync(fight, other, marked);
            Assert.DoesNotContain(1040, fight.ChallengesBroken);
            await ChallengeWatcher.HealedAsync(fight, marked, other);
            Assert.Contains(1040, fight.ChallengesBroken);
            var (done, x, y, dead) = Fight(1040, 862040);
            dead.MonsterId = 2848;
            done.ChallengeTargets[1040] = x.Id;
            dead.CurrentHP = 0;
            await ChallengeWatcher.HealedAsync(done, x, y);
            Assert.DoesNotContain(1040, done.ChallengesBroken);
        }

        [Theory]   // A Sadida's tree between the two hides them from each other, as it does from a spell.
        [InlineData("none", true)]
        [InlineData("tree", false)]
        [InlineData("dead tree", true)]
        [InlineData("invisible", true)]
        public async Task A_fighter_in_between_blocks_the_challenges_sight(string between, bool seen)
        {
            if (!Available) return;
            Load();
            const int enemiesInSight = 1016;
            foreach (int id in new[] { ChallengeWatcher.LineaDeMira, ChallengeWatcher.SiNoSeVe, enemiesInSight })
            {
                var (fight, a, b, enemy) = InSight(id);
                if (between != "none")
                {
                    // An ally's tree would itself see the enemy, which is all 1016 asks: there it is the enemy's.
                    int side = id == enemiesInSight ? 1 : 0;
                    var tree = new Fighter
                    {
                        Id = -5, TeamId = side, CellId = 214, MaxHP = 50, CurrentHP = between == "dead tree" ? 0 : 50,
                        IsMonster = true, Invocador = side == 0 ? a.Id : enemy.Id, Name = "Arbol"
                    };
                    if (between == "invisible") Hide(tree);
                    if (side == 0) fight.AddPlayer(tree); else fight.AddMonster(tree);
                }
                if (id == enemiesInSight)
                {
                    b.CurrentHP = 0;
                    await ChallengeWatcher.EnemyTurnStartedAsync(fight, enemy);
                    Assert.DoesNotContain(id, fight.ChallengesBroken);   // not judged on its first turn
                    await ChallengeWatcher.EnemyTurnStartedAsync(fight, enemy);
                }
                else await ChallengeWatcher.TurnEndedAsync(fight, a);

                bool broken = id == ChallengeWatcher.SiNoSeVe ? seen : !seen;
                Assert.Equal(broken, fight.ChallengesBroken.Contains(id));
            }
        }

        [Fact]   // 968 says «un enemigo visible»; 969 only «un enemigo».
        public async Task An_invisible_enemy_does_not_break_out_of_sight()
        {
            if (!Available) return;
            Load();
            foreach (int id in new[] { ChallengeWatcher.LineaDeMira, ChallengeWatcher.SiNoSeVe })
            {
                var (fight, a, _, enemy) = InSight(id);
                Hide(enemy);
                await ChallengeWatcher.TurnEndedAsync(fight, a);
                Assert.DoesNotContain(id, fight.ChallengesBroken);
            }
        }

        /// <summary>A on 200 and the only living enemy on 229, with 214 between them.</summary>
        private static (FightInstance Fight, Fighter A, Fighter B, Fighter Enemy) InSight(int challenge)
        {
            var set = Fight(challenge, 8_960_200_000 + challenge * 10);
            set.Enemy.CellId = 229;
            set.Fight.Buscar(-2).CurrentHP = 0;
            return set;
        }

        private static void Hide(Fighter fighter)
            => fighter.Buffs.Poner(new Buff { EffectId = Jondo.Unity.World.Combat.EffectSupport.Visibility,
                                              Disparador = "I", CaducaEnRonda = 5, EmpiezaEnRonda = 0 }, () => 1);

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public async Task Belladonna_checks_sight_at_her_next_turn(int obstruction)
        {
            if (!Available) return;
            Load();
            var (fight, a, b, boss) = Fight(1098, 861098 + obstruction);
            boss.MonsterId = 7210;
            boss.CellId = 229;
            await ChallengeWatcher.TurnEndedAsync(fight, boss);
            var target = fight.Buscar(fight.ChallengeTargets[1098]);
            var other = target == a ? b : a;
            target.CellId = 200;
            other.CellId = obstruction == 1 ? 214 : 300;
            if (obstruction == 2) await ChallengeWatcher.AllyDiedAsync(fight, target, boss);
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, boss);
            Assert.Equal(obstruction != 0, fight.ChallengesBroken.Contains(1098));
        }

        [Fact]
        public async Task Dazahk_checks_the_Nanoimpatience_state_of_the_enemy_that_dies()
        {
            Load();
            const int special = 1088;
            const long characterId = 8_960_100_201;
            var (fight, ally, _, enemy) = Fight(special, characterId - 1);
            enemy.Buffs.PonerEstado(695);
            enemy.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, enemy, false, ally);
            Assert.DoesNotContain(special, fight.ChallengesBroken);

            var other = fight.Rojo[1];
            other.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, other, false, ally);
            Assert.Contains(special, fight.ChallengesBroken);
            ChallengeWatcher.Forget(fight);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task War_breaks_when_an_ally_moves_or_kills_a_weapon(bool killed)
        {
            Load();
            const int special = 1093;
            long characterId = killed ? 8_960_100_211 : 8_960_100_221;
            var (fight, ally, _, weapon) = Fight(special, characterId - 1);
            weapon.MonsterId = 6010;
            var other = fight.Rojo[1];

            await ChallengeWatcher.DisplacedAsync(fight, weapon, other);
            await ChallengeWatcher.DisplacedAsync(fight, other, ally);
            Assert.DoesNotContain(special, fight.ChallengesBroken);

            if (killed)
            {
                weapon.CurrentHP = 0;
                await ChallengeWatcher.DiedAsync(fight, weapon, false, ally);
            }
            else
            {
                await ChallengeWatcher.DisplacedAsync(fight, weapon, ally);
            }

            Assert.Contains(special, fight.ChallengesBroken);
            ChallengeWatcher.Forget(fight);
        }

        [Theory]
        [InlineData(1006, 1362, 0)]
        [InlineData(1089, 1199, 0)]
        [InlineData(1089, 1203, 0)]
        [InlineData(1096, 0, 6655)]
        [InlineData(1096, 0, 6689)]
        public async Task Required_kill_states_and_demonic_arms(int id, int state, int killer)
        {
            if (!Available) return;
            Load();
            var (fight, hero, _, enemy) = Fight(id, 990000 + id);
            if (state > 0) enemy.Buffs.PonerEstado(state);
            hero.MonsterId = killer;
            enemy.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, enemy, false, hero);
            Assert.DoesNotContain(id, fight.ChallengesBroken);
            var (other, player, _, victim) = Fight(id, 995000 + id);
            victim.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(other, victim, false, player);
            Assert.Contains(id, other.ChallengesBroken);
        }

        [Theory]
        [InlineData(6212, false)]
        [InlineData(6217, false)]
        [InlineData(6204, true)]
        [InlineData(6215, true)]
        public async Task Wind_damage_uses_the_targets_school(int monster, bool melee)
        {
            if (!Available) return;
            Load();
            var (fight, ally, _, target) = Fight(1041, 960000 + monster);
            target.MonsterId = monster;
            target.CellId = melee ? 214 : 228;
            await ChallengeWatcher.DamagedAsync(fight, target, 1, ally, 1);
            Assert.DoesNotContain(1041, fight.ChallengesBroken);
            target.CellId = melee ? 228 : 214;
            await ChallengeWatcher.DamagedAsync(fight, target, 1, ally, 1);
            Assert.Contains(1041, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Fires_and_lunar_orb_observe_the_specific_trigger()
        {
            if (!Available) return;
            Load();
            var (fight, _, _, orb) = Fight(1089, 961089);
            fight.ChallengesFixed.Add((1042, 0));
            await ChallengeWatcher.SpecialTriggerAsync(fight, orb, "DBE");
            await ChallengeWatcher.SpecialTriggerAsync(fight, orb, "EON1882");
            Assert.Empty(fight.ChallengesBroken);
            orb.MonsterId = 5812;
            await ChallengeWatcher.SpecialTriggerAsync(fight, orb, "DBE");
            Assert.Contains(1089, fight.ChallengesBroken);
            await ChallengeWatcher.SpecialTriggerAsync(fight, orb, "EOFF1882");
            Assert.Contains(1042, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Misery_requires_collection_and_first_kill()
        {
            if (!Available) return;
            Load();
            var (fight, a, _, boss) = Fight(1092, 961092);
            boss.MonsterId = 5990;
            await ChallengeWatcher.LateSpecialStateAddedAsync(fight, boss, 1559);
            await ChallengeWatcher.TurnEndedAsync(fight, boss);
            Assert.DoesNotContain(1092, fight.ChallengesBroken);
            var minion = fight.Buscar(-2);
            minion.MonsterId = 5991;
            minion.CurrentHP = 0;
            await ChallengeWatcher.DiedAsync(fight, minion, false, a);
            Assert.Contains(1092, fight.ChallengesBroken);
            var (other, _, _, missing) = Fight(1092, 961093);
            missing.MonsterId = 5990;
            await ChallengeWatcher.TurnEndedAsync(other, missing);
            Assert.Contains(1092, other.ChallengesBroken);
        }
    }
}
