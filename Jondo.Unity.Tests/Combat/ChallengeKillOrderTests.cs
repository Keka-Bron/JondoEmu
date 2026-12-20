using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The challenges about the order the group falls in, by the client's own texts (en.bin):
    /// «Cruel» (10) «Enemies must be finished off in increasing order by level», «Maniac» (25)
    /// «... in decreasing order by level», «Elitist» (32) «All attacks must be focused on the
    /// designated target until it dies», and First, Last, Unpredictable around summons and deaths.
    /// </summary>
    [Collection("Challenges table")]   // Challenges.Initialize reloads a static table
    public class ChallengeKillOrderTests
    {
        private static readonly object _once = new object();
        private static bool _loaded;

        private static void Load()
        {
            lock (_once)
            {
                if (_loaded) return;
                if (File.Exists(Paths.Resolve("retos_3.6.10.10.json"))
                    && Challenges.Get(ChallengeWatcher.Zombi)?.Kind != ChallengeWatcher.Zombi)
                {
                    Challenges.Initialize();
                    Challenges.OnlyOffer(ChallengeWatcher.Watched);
                }
                _loaded = true;
            }
        }

        /// <summary>A fight with one ally and a group of monsters of these levels, ids -1, -2, -3...</summary>
        private static (FightInstance Fight, Fighter Ally, List<Fighter> Group) Fight(long id, int challenge, params int[] levels)
        {
            Load();
            var fight = new FightInstance(id, 191105026);
            var ally = new Fighter { Id = id + 1, TeamId = 0, CellId = 200, MaxHP = 100, CurrentHP = 100, Level = 50, Name = "Uno" };
            fight.AddPlayer(ally);
            var group = new List<Fighter>();
            for (int i = 0; i < levels.Length; i++)
            {
                var monster = new Fighter { Id = -(i + 1), TeamId = 1, CellId = 228 + 28 * i, MaxHP = 100, CurrentHP = 100,
                                            IsMonster = true, Level = levels[i], Name = $"Level{levels[i]}" };
                fight.AddMonster(monster);
                group.Add(monster);
            }
            fight.ChallengesFixed.Add((challenge, 60));
            return (fight, ally, group);
        }

        private static async Task<HashSet<int>> KillInOrder(FightInstance fight, Fighter ally, IEnumerable<Fighter> order)
        {
            await using var pipe = await ClientPipe.OpenAsync(ally.Id, ally.Id, fight.MapId, ally.Name);
            using (SessionContext.Push(pipe.Session))
            {
                foreach (var victim in order)
                {
                    victim.CurrentHP = 0;
                    await ChallengeWatcher.DiedAsync(pipe.ToClient, fight, victim, false, ally);
                }
            }
            return fight.ChallengesBroken.Where(c => !fight.ChallengesMet.Contains(c)).ToHashSet();
        }

        // Levels 10, 20, 30 in the group; the order is given by index into it.
        [Theory]
        [InlineData(ChallengeWatcher.Cruel, new[] { 0, 1, 2 }, false)]    // lowest first: kept
        [InlineData(ChallengeWatcher.Cruel, new[] { 2, 1, 0 }, true)]     // highest first: broken
        [InlineData(ChallengeWatcher.Cruel, new[] { 1, 2, 0 }, true)]     // intermediate first: broken
        [InlineData(ChallengeWatcher.Cruel, new[] { 0, 2, 1 }, true)]     // highest before the middle one
        [InlineData(ChallengeWatcher.Ordenado, new[] { 2, 1, 0 }, false)] // highest first: kept
        [InlineData(ChallengeWatcher.Ordenado, new[] { 0, 1, 2 }, true)]  // lowest first: broken
        [InlineData(ChallengeWatcher.Ordenado, new[] { 1, 0, 2 }, true)]  // intermediate first: broken
        [InlineData(ChallengeWatcher.Ordenado, new[] { 2, 0, 1 }, true)]  // lowest before the middle one
        public async Task Cruel_and_Maniac_judge_each_death_against_who_still_stands(int challenge, int[] order, bool broken)
        {
            long id = 8_981_000_000 + challenge * 1000 + order[0] * 100 + order[1] * 10 + order[2];
            var (fight, ally, group) = Fight(id, challenge, 10, 20, 30);

            var failed = await KillInOrder(fight, ally, order.Select(i => group[i]));

            Assert.Equal(broken, failed.Contains(challenge));
        }

        [Fact]
        public async Task Cruel_fails_at_the_first_wrong_death()
        {
            var (fight, ally, group) = Fight(8_981_100_000, ChallengeWatcher.Cruel, 10, 20, 30);
            await KillInOrder(fight, ally, [group[1]]);
            Assert.Contains(ChallengeWatcher.Cruel, fight.ChallengesBroken);
        }

        [Theory]   // An equal level goes in either order.
        [InlineData(ChallengeWatcher.Cruel)]
        [InlineData(ChallengeWatcher.Ordenado)]
        public async Task Equal_levels_go_in_either_order(int challenge)
        {
            var (fight, ally, group) = Fight(8_981_200_000 + challenge, challenge, 20, 20, 20);
            Assert.Empty(await KillInOrder(fight, ally, [group[1], group[2], group[0]]));
        }

        [Fact]
        public async Task A_summon_falling_settles_no_level_order()
        {
            var (fight, ally, group) = Fight(8_981_300_000, ChallengeWatcher.Ordenado, 10, 30);
            var summon = new Fighter { Id = -9, TeamId = 1, CellId = 400, MaxHP = 10, CurrentHP = 10, IsMonster = true,
                                       Level = 1, Invocador = group[1].Id, Name = "Summon" };
            fight.AddMonster(summon);
            Assert.True(summon.EsInvocado);

            Assert.Empty(await KillInOrder(fight, ally, [summon, group[1], group[0]]));
        }

        [Theory]   // The kwm names every enemy that may fall next: ties included, summons left out.
        [InlineData(ChallengeWatcher.Cruel, new long[] { -1, -3 })]
        [InlineData(ChallengeWatcher.Ordenado, new long[] { -2 })]
        public async Task Cruel_and_Maniac_point_out_whom_may_fall_next(int challenge, long[] expected)
        {
            var (fight, ally, group) = Fight(8_981_400_000 + challenge, challenge, 10, 30, 10);
            await using var pipe = await ClientPipe.OpenAsync(ally.Id, ally.Id, fight.MapId, ally.Name);

            await ChallengeWatcher.FightStartedAsync(pipe.Session, fight);
            var start = (await pipe.NextEvent<ChallengeTargetsEvent>()).Challenge!;
            Assert.Equal(challenge, start.ChallengeId);
            Assert.Equal(ChallengeState.InProgress, start.State);
            Assert.Equal(expected, start.Targets.Select(t => t.FighterId).OrderByDescending(t => t).ToArray());
            Assert.Equal(group.First(m => m.Id == expected[0]).CellId, start.Targets.First(t => t.FighterId == expected[0]).CellId);

            // After a right death, the next ones are pointed out again.
            using (SessionContext.Push(pipe.Session))
            {
                var victim = group.First(m => m.Id == expected[0]);
                victim.CurrentHP = 0;
                await ChallengeWatcher.DiedAsync(pipe.ToClient, fight, victim, false, ally);
            }
            var next = (await pipe.NextEvent<ChallengeTargetsEvent>()).Challenge!;
            long[] left = challenge == ChallengeWatcher.Cruel ? [-3] : [-1, -3];
            Assert.Equal(left, next.Targets.Select(t => t.FighterId).OrderByDescending(t => t).ToArray());
            Assert.DoesNotContain(challenge, fight.ChallengesBroken);
        }

        [Fact]
        public async Task Elitist_designates_a_target_at_the_start_and_only_it_may_be_attacked()
        {
            var (fight, ally, group) = Fight(8_981_500_000, ChallengeWatcher.Elitista, 10, 20, 30);
            await using var pipe = await ClientPipe.OpenAsync(ally.Id, ally.Id, fight.MapId, ally.Name);

            await ChallengeWatcher.FightStartedAsync(pipe.Session, fight);
            Assert.True(fight.ChallengeTargets.TryGetValue(ChallengeWatcher.Elitista, out long chosen));
            var mark = (await pipe.NextEvent<ChallengeTargetsEvent>()).Challenge!;
            Assert.Equal(ChallengeWatcher.Elitista, mark.ChallengeId);
            Assert.Equal(chosen, Assert.Single(mark.Targets).FighterId);

            var target = group.Single(m => m.Id == chosen);
            var other = group.First(m => m.Id != chosen);
            using (SessionContext.Push(pipe.Session))
            {
                await ChallengeWatcher.CastAsync(pipe.ToClient, fight, ally, 161, target, 1);
                Assert.DoesNotContain(ChallengeWatcher.Elitista, fight.ChallengesBroken);
                await ChallengeWatcher.CastAsync(pipe.ToClient, fight, ally, 162, other, 1);
            }
            Assert.Contains(ChallengeWatcher.Elitista, fight.ChallengesBroken);
            Assert.DoesNotContain(ChallengeWatcher.Elitista, fight.ChallengesMet);
        }

        [Fact]
        public async Task Elitist_is_met_when_its_target_dies_and_hitting_another_does_not_break_it_then()
        {
            var (fight, ally, group) = Fight(8_981_600_000, ChallengeWatcher.Elitista, 10, 20, 30);
            fight.ChallengeTargets[ChallengeWatcher.Elitista] = group[1].Id;
            await using var pipe = await ClientPipe.OpenAsync(ally.Id, ally.Id, fight.MapId, ally.Name);
            using (SessionContext.Push(pipe.Session))
            {
                await ChallengeWatcher.CastAsync(pipe.ToClient, fight, ally, 161, group[1], 1);
                group[1].CurrentHP = 0;
                await ChallengeWatcher.DiedAsync(pipe.ToClient, fight, group[1], false, ally);
                Assert.Contains(ChallengeWatcher.Elitista, fight.ChallengesMet);
                await ChallengeWatcher.CastAsync(pipe.ToClient, fight, ally, 162, group[0], 1);
            }
            Assert.Contains(ChallengeWatcher.Elitista, fight.ChallengesMet);
        }

        [Fact]
        public async Task Last_is_kept_when_its_target_falls_with_only_its_summons_around()
        {
            var (fight, ally, group) = Fight(8_981_700_000, ChallengeWatcher.Ultimo, 10, 20);
            fight.ChallengeTargets[ChallengeWatcher.Ultimo] = group[1].Id;
            fight.AddMonster(new Fighter { Id = -9, TeamId = 1, CellId = 400, MaxHP = 10, CurrentHP = 10, IsMonster = true,
                                           Level = 1, Invocador = group[1].Id, Name = "Summon" });

            Assert.Empty(await KillInOrder(fight, ally, [group[0], group[1]]));
        }

        [Fact]
        public async Task First_is_not_broken_by_an_enemy_summon_falling_before_its_target()
        {
            var (fight, ally, group) = Fight(8_981_800_000, ChallengeWatcher.Primero, 10, 20);
            fight.ChallengeTargets[ChallengeWatcher.Primero] = group[1].Id;
            var summon = new Fighter { Id = -9, TeamId = 1, CellId = 400, MaxHP = 10, CurrentHP = 10, IsMonster = true,
                                       Level = 1, Invocador = group[0].Id, Name = "Summon" };
            fight.AddMonster(summon);

            await KillInOrder(fight, ally, [summon, group[1]]);
            Assert.Contains(ChallengeWatcher.Primero, fight.ChallengesMet);
        }

        [Fact]
        public async Task Unpredictable_points_out_another_as_soon_as_its_target_falls()
        {
            var (fight, ally, group) = Fight(8_981_900_000, ChallengeWatcher.Imprevisible, 10, 20, 30);
            fight.ChallengeTargets[ChallengeWatcher.Imprevisible] = group[0].Id;
            await using var pipe = await ClientPipe.OpenAsync(ally.Id, ally.Id, fight.MapId, ally.Name);
            using (SessionContext.Push(pipe.Session))
            {
                group[0].CurrentHP = 0;
                await ChallengeWatcher.DiedAsync(pipe.ToClient, fight, group[0], false, ally);
                long next = fight.ChallengeTargets[ChallengeWatcher.Imprevisible];
                Assert.Contains(next, new[] { group[1].Id, group[2].Id });
                Assert.Equal(next, Assert.Single((await pipe.NextEvent<ChallengeTargetsEvent>()).Challenge!.Targets).FighterId);

                await ChallengeWatcher.CastAsync(pipe.ToClient, fight, ally, 161, group.Single(m => m.Id == next), 1);
            }
            Assert.DoesNotContain(ChallengeWatcher.Imprevisible, fight.ChallengesBroken);
        }
    }
}
