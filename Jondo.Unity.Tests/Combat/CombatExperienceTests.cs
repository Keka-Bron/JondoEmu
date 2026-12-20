using System;
using System.IO;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;
using ServerExperienceModifierEvent = Jondo.Unity.Protocol.Game.ServerExperienceModifierEvent;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The experience of a fight against monsters, as the client works it out for the tooltip of
    /// a monster group (see <see cref="CombatExperience"/>).
    /// </summary>
    [Collection("guild raids")]
    public sealed class CombatExperienceTests : IDisposable
    {
        private readonly string file = Path.Combine(Path.GetTempPath(), $"jondo-combat-xp-{Guid.NewGuid():N}.db");

        public CombatExperienceTests() => GuildStore.ConnectionStringOverride = $"Data Source={file}";

        public void Dispose()
        {
            GuildStore.ConnectionStringOverride = null;
            TestDatabases.ReleasePool(file);
            try { File.Delete(file); } catch (IOException) { }
        }

        [Theory]
        [InlineData(0, 5500)]
        [InlineData(50, 8250)]
        [InlineData(150, 13750)]
        [InlineData(300, 22000)]
        [InlineData(-100, 5500)]
        public void Wisdom_is_personal_and_has_no_hundred_point_steps(int wisdom, long expected)
            => Assert.Equal(expected, CombatExperience.Share(10000, 100, new[] { 100, 100 }, 100, 200, wisdom));

        [Fact]
        public void Too_strong_monsters_reduce_solo_XP_as_well()
            => Assert.Equal(2750, CombatExperience.Share(10000, 100, new[] { 100 }, 400, 400));

        [Fact]
        public void Omega_levels_do_not_change_the_share_or_the_group_threshold()
        {
            Assert.Equal(3437, CombatExperience.Share(10000, 500, new[] { 500, 354 }, 50, 400));
            Assert.Equal(CombatExperience.Share(10000, 200, new[] { 200, 70 }, 200, 270),
                         CombatExperience.Share(10000, 500, new[] { 500, 70 }, 200, 270));
        }

        /// <summary>
        /// The client counts for the group those at the highest level divided by three in whole
        /// numbers or more: with a 100, a 33 counts (1.1) and a 32 does not.
        /// </summary>
        [Fact]
        public void The_third_is_rounded_down_as_the_client_does()
        {
            Assert.Equal(8270, CombatExperience.Share(10000, 100, new[] { 100, 33 }, 100, 133));
            Assert.Equal(7575, CombatExperience.Share(10000, 100, new[] { 100, 32 }, 100, 132));
            Assert.Equal(0, CombatExperience.Share(0, 100, new[] { 100 }, 0, 0));
        }

        /// <summary>
        /// Two real fights. The solo one of «entrar a combate-desconectarse-reconectar…»: eight
        /// monsters, 13,894 gradeXp, levels adding up to 109, the strongest at 15, a 354 with wisdom 100, a hox
        /// of 105 and its challenge failed. The four monsters of the follow capture for the 354 with wisdom
        /// 352, beside a 447. The client's sum gives 2,800 and 339, and 2,939 and 355 with the bonus (585
        /// with the challenge's 65 %); the real server paid 2,980 and 589.
        /// </summary>
        [Fact]
        public void The_captured_fights_by_the_client_s_sum()
        {
            Assert.Equal(2800, CombatExperience.Share(13894, 354, new[] { 354 }, 15, 109, 100));
            Assert.Equal(339, CombatExperience.Share(6260, 354, new[] { 447, 354 }, 14, 50, 352));
            Assert.Equal(2939, CombatExperience.WithCharacterBonus(2800, 5));
            Assert.Equal(355, CombatExperience.WithCharacterBonus(339, 5));
        }

        /// <summary>The bonus factor is worked out in single precision, as the client does: 5 % of 2,800 is not quite 140.</summary>
        [Theory]
        [InlineData(2800, 5, 2939)]
        [InlineData(2800, 0, 2800)]
        [InlineData(1000, 50, 1500)]
        [InlineData(0, 5, 0)]
        public void The_character_s_bonus_multiplies_as_the_client_does(long experience, int bonus, long expected)
            => Assert.Equal(expected, CombatExperience.WithCharacterBonus(experience, bonus));

        [Fact]
        public void A_defeat_pays_nothing()
        {
            const long player = 8_999_001;
            var session = GameSession.SinSocket();
            session.BindAccount(player, 1);
            session.State.CharacterId = player;
            session.State.CharacterLevel = 100;
            session.EnterWorld();
            Assert.True(SessionRegistry.Register(session));
            try
            {
                var fight = new FightInstance(8_999_001, 1);
                fight.AddPlayer(new Fighter { Id = player, Level = 100, MaxHP = 100, CurrentHP = 0 });
                fight.AddMonster(new Fighter { Id = -1, Level = 100, MaxHP = 100, CurrentHP = 0,
                    IsMonster = true, XpReward = 10000 });
                fight.AddMonster(new Fighter { Id = -2, Level = 100, MaxHP = 100, CurrentHP = 100,
                    IsMonster = true, XpReward = 90000 });
                FightHandler.PlanRewards(fight);
                Assert.Null(FightHandler.RewardOf(fight, player));
            }
            finally { SessionRegistry.Unregister(session); }
        }

        [Fact]
        public void A_shared_challenge_keeps_personal_wisdom()
        {
            const long first = 8_999_011, second = 8_999_012;
            var a = GameSession.SinSocket();
            var b = GameSession.SinSocket();
            foreach (var (session, id, wisdom) in new[] { (a, first, 100), (b, second, 300) })
            {
                session.BindAccount(id, 1);
                session.State.CharacterId = id;
                session.State.CharacterLevel = 100;
                session.State.StatWisdom = wisdom;
                session.EnterWorld();
                Assert.True(SessionRegistry.Register(session));
            }
            try
            {
                var fight = new FightInstance(8_999_011, 1);
                fight.AddPlayer(new Fighter { Id = first, Level = 100, MaxHP = 100, CurrentHP = 100 });
                fight.AddPlayer(new Fighter { Id = second, Level = 100, MaxHP = 100, CurrentHP = 0 });
                for (int i = 1; i <= 2; i++)
                    fight.AddMonster(new Fighter { Id = -i, Level = 100, MaxHP = 100, CurrentHP = 0,
                        IsMonster = true, XpReward = 5000 });
                fight.ChallengesFixed.Add((1, 100));
                FightHandler.PlanRewards(fight);
                // 5,500 each, ×2 and ×4 by wisdom, ×1.05 by the bonus (11,549 and 23,099), ×2 by the challenge.
                Assert.Equal(23098, FightHandler.RewardOf(fight, first).Xp);
                Assert.Equal(46198, FightHandler.RewardOf(fight, second).Xp);
                var planned = FightHandler.RewardOf(fight, first);
                FightHandler.PlanRewards(fight);
                Assert.Same(planned, FightHandler.RewardOf(fight, first));
            }
            finally
            {
                SessionRegistry.Unregister(a);
                SessionRegistry.Unregister(b);
            }
        }

        /// <summary>Each winner's limit on earned experience cuts his own share, last, and nobody else's.</summary>
        [Fact]
        public void The_limit_cuts_only_its_owner_s_share()
        {
            const long first = 8_999_031, second = 8_999_032;
            var a = GameSession.SinSocket();
            var b = GameSession.SinSocket();
            foreach (var (session, id) in new[] { (a, first), (b, second) })
            {
                session.BindAccount(id, 1);
                session.State.CharacterId = id;
                session.State.CharacterLevel = 100;
                session.EnterWorld();
                Assert.True(SessionRegistry.Register(session));
            }
            ExperienceLimit.Set(first, 50);
            try
            {
                var fight = new FightInstance(8_999_031, 1);
                fight.AddPlayer(new Fighter { Id = first, Level = 100, MaxHP = 100, CurrentHP = 100 });
                fight.AddPlayer(new Fighter { Id = second, Level = 100, MaxHP = 100, CurrentHP = 100 });
                fight.AddMonster(new Fighter { Id = -1, Level = 100, MaxHP = 100, CurrentHP = 0,
                    IsMonster = true, XpReward = 10001 });
                FightHandler.PlanRewards(fight);
                long whole = CombatExperience.WithCharacterBonus(
                    CombatExperience.Share(10001, 100, new[] { 100, 100 }, 100, 100), CombatExperience.CharacterBonusPercent);
                Assert.Equal(whole / 2, FightHandler.RewardOf(fight, first).Xp);
                Assert.Equal(whole, FightHandler.RewardOf(fight, second).Xp);
            }
            finally
            {
                ExperienceLimit.Set(first, ExperienceLimit.Full);
                SessionRegistry.Unregister(a);
                SessionRegistry.Unregister(b);
            }
        }

        /// <summary>
        /// One who walked out of the fight is no longer of the group: the other is paid alone, and
        /// the one who left, back on the map, takes nothing of a win he gave up.
        /// </summary>
        [Fact]
        public void Who_left_does_not_count_for_the_group()
        {
            const long stays = 8_999_021, left = 8_999_022;
            var a = GameSession.SinSocket();
            var b = GameSession.SinSocket();
            foreach (var (session, id) in new[] { (a, stays), (b, left) })
            {
                session.BindAccount(id, 1);
                session.State.CharacterId = id;
                session.State.CharacterLevel = 100;
                session.EnterWorld();
                Assert.True(SessionRegistry.Register(session));
            }
            try
            {
                var fight = new FightInstance(8_999_021, 1);
                fight.AddPlayer(new Fighter { Id = stays, Level = 100, MaxHP = 100, CurrentHP = 100 });
                fight.AddPlayer(new Fighter { Id = left, Level = 100, MaxHP = 100, CurrentHP = 0 });
                fight.Gone.Add(left);
                fight.AddMonster(new Fighter { Id = -1, Level = 100, MaxHP = 100, CurrentHP = 0,
                    IsMonster = true, XpReward = 10000 });
                FightHandler.PlanRewards(fight);
                Assert.Equal(CombatExperience.WithCharacterBonus(CombatExperience.Share(10000, 100, new[] { 100 }, 100, 100),
                                                                 CombatExperience.CharacterBonusPercent),
                             FightHandler.RewardOf(fight, stays).Xp);
                Assert.Null(FightHandler.RewardOf(fight, left));
            }
            finally
            {
                SessionRegistry.Unregister(a);
                SessionRegistry.Unregister(b);
            }
        }

        [Fact]
        public void A_worn_experience_multiplier_adds_what_is_over_a_hundred()
        {
            var session = new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => System.Threading.Tasks.Task.CompletedTask);
            var item = new Equipment.Item { Uid = 1, Template = 34577, Position = 9 };
            item.Effects.Add(new Equipment.ItemEffect(CombatExperience.ExperienceMultiplierEffect, 105, 0, 0));
            session.State.EquipmentItems[1] = item;
            using var context = SessionContext.Push(session);

            Assert.Equal(5, CombatExperience.ItemBonusPercent());
            // Added to the character's own 5: the hox's one figure says 110.
            Assert.Equal(10, CombatExperience.BonusPercent(session.State));
            item.Position = Equipment.Bag;
            Assert.Equal(0, CombatExperience.ItemBonusPercent());
            Assert.Equal(CombatExperience.CharacterBonusPercent, CombatExperience.BonusPercent(session.State));
        }

        /// <summary>A winner in session, wearing the Dofus de la Fuente («Experiencia x105%») or not.</summary>
        private static GameSession Winner(long id, bool wearsTheSourceDofus)
        {
            var session = GameSession.SinSocket();
            session.BindAccount(id, 1);
            session.State.CharacterId = id;
            session.State.CharacterLevel = 100;
            session.EnterWorld();
            if (wearsTheSourceDofus)
            {
                var dofus = new Equipment.Item { Uid = 1, Template = 34577, Position = 9 };
                dofus.Effects.Add(new Equipment.ItemEffect(CombatExperience.ExperienceMultiplierEffect, 105, 0, 0));
                session.State.EquipmentItems[1] = dofus;
            }
            Assert.True(SessionRegistry.Register(session));
            return session;
        }

        /// <summary>«Experiencia x105% (excepto en arenas)»: a fight against monsters pays five percent more.</summary>
        [Fact]
        public void The_Source_Dofus_pays_five_percent_more_against_monsters()
        {
            const long plain = 8_999_041, wearing = 8_999_042;
            var sessions = new[] { Winner(plain, false), Winner(wearing, true) };
            try
            {
                long Paid(long id)
                {
                    var fight = new FightInstance(id, 1);
                    fight.AddPlayer(new Fighter { Id = id, Level = 100, MaxHP = 100, CurrentHP = 100 });
                    fight.AddMonster(new Fighter { Id = -1, Level = 100, MaxHP = 100, CurrentHP = 0,
                        IsMonster = true, XpReward = 10000 });
                    FightHandler.PlanRewards(fight);
                    return FightHandler.RewardOf(fight, id).Xp;
                }

                long without = Paid(plain), with = Paid(wearing);
                Assert.True(with > without);
                // One factor, as the client's tooltip has one figure (hox 110): the dofus's 5 is
                // added to the character's 5, not paid on top of what that 5 already gave.
                long share = CombatExperience.Share(10000, 100, new[] { 100 }, 100, 100);
                Assert.Equal(CombatExperience.WithCharacterBonus(share, CombatExperience.CharacterBonusPercent), without);
                Assert.Equal(CombatExperience.WithCharacterBonus(share, CombatExperience.CharacterBonusPercent + 5), with);
                Assert.NotEqual(CombatExperience.WithCharacterBonus(without, 5), with);
            }
            finally
            {
                foreach (var session in sessions) SessionRegistry.Unregister(session);
            }
        }

        /// <summary>
        /// A dream is no arena: its fight pays the intensity's experience and then the winner's
        /// bonus, the Dofus de la Fuente's 5 added to his own 5.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(6)]
        public void A_dream_fight_pays_the_winner_s_bonus_and_the_Source_Dofus_s(int difficulty)
        {
            const long plain = 8_999_061, wearing = 8_999_062;
            var sessions = new[] { Winner(plain, false), Winner(wearing, true) };
            try
            {
                long dream = FightHandler.DreamExperience(10000, difficulty);
                Assert.Equal(CombatExperience.WithCharacterBonus(dream, 5),
                             FightHandler.DreamExperienceFor(10000, difficulty, sessions[0].State));
                Assert.Equal(CombatExperience.WithCharacterBonus(dream, 10),
                             FightHandler.DreamExperienceFor(10000, difficulty, sessions[1].State));
            }
            finally
            {
                foreach (var session in sessions) SessionRegistry.Unregister(session);
            }
        }

        /// <summary>
        /// The hox carries the whole bonus, which the client's tooltips multiply by: 105 bare, 110
        /// with the Dofus de la Fuente, at world entry and again when it is put on or taken off.
        /// </summary>
        [Fact]
        public async Task The_hox_carries_the_Source_Dofus_s_bonus_and_is_sent_again_when_it_changes()
        {
            const long who = 8_999_071;
            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            var packets = new List<byte[]>();
            var session = new GameSession(codec, packet => { packets.Add(packet); return System.Threading.Tasks.Task.CompletedTask; });
            session.BindAccount(who, 1);
            session.State.CharacterId = who;
            var dofus = new Equipment.Item { Uid = 1, Template = 34577, Position = Equipment.Bag };
            dofus.Effects.Add(new Equipment.ItemEffect(CombatExperience.ExperienceMultiplierEffect, 105, 0, 0));
            session.State.EquipmentItems[1] = dofus;

            Assert.Equal(new ServerExperienceModifierEvent(105, 105, 100), ExperienceLimitHandler.Settings(100, CombatExperience.BonusPercent(session.State)));
            int before = CombatExperience.BonusPercent(session.State);
            await ExperienceLimitHandler.BonusChangedAsync(session, before);
            Assert.Empty(packets);   // nothing changed, nothing sent

            dofus.Position = 9;
            Assert.Equal(new ServerExperienceModifierEvent(110, 105, 100), ExperienceLimitHandler.Settings(100, CombatExperience.BonusPercent(session.State)));
            await ExperienceLimitHandler.BonusChangedAsync(session, before);
            var sent = Assert.Single(packets.Select(packet => codec.Decode(packet).Content).OfType<ServerExperienceModifierEvent>());
            Assert.Equal(new ServerExperienceModifierEvent(110, 105, ExperienceLimit.Of(who)), sent);
        }

        /// <summary>
        /// «Excepto en arenas»: the Koliseo (FightRules.Koliseo, the arena's rules) pays its own
        /// experience, the same with the dofus as without it.
        /// </summary>
        [Fact]
        public void The_Source_Dofus_pays_nothing_more_in_the_Koliseo()
        {
            const long plain = 8_999_051, wearing = 8_999_052;
            var sessions = new[] { Winner(plain, false), Winner(wearing, true) };
            try
            {
                long Paid(long id)
                {
                    var fight = new FightInstance(id, 1) { Reglas = FightRules.Koliseo, KoliseoMode = 1 };
                    fight.AddPlayer(new Fighter { Id = id, Level = 100, MaxHP = 100, CurrentHP = 100 });
                    fight.AddOpponent(new Fighter { Id = id + 100, Level = 100, MaxHP = 100, CurrentHP = 0 });
                    FightHandler.PlanRewards(fight);
                    return FightHandler.RewardOf(fight, id).Xp;
                }

                long without = Paid(plain);
                Assert.True(without > 0);
                Assert.Equal(without, Paid(wearing));
            }
            finally
            {
                foreach (var session in sessions) SessionRegistry.Unregister(session);
            }
        }
    }
}
