using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

/// <summary>The experience of a character with higher ones on his account: x2, x3 and x4.</summary>
[Collection("guild raids")]
public sealed class SecondaryCharactersTests
{
    /// <summary>The rows of one account's four characters in the captures: 354, 236, 210 and 165.</summary>
    [Theory]
    [InlineData(354, 1)]
    [InlineData(236, 2)]
    [InlineData(210, 3)]
    [InlineData(165, 4)]
    [InlineData(1, 4)]
    public void Each_higher_character_adds_one_up_to_four(int level, int expected)
        => Assert.Equal(expected, SecondaryCharacters.Multiplier(level, new[] { 354, 236, 210, 165 }));

    [Fact]
    public void One_of_the_same_level_does_not_count() => Assert.Equal(1, SecondaryCharacters.Multiplier(50, new[] { 50, 50 }));

    private static GameSession Session(long id, int level, params int[] others)
    {
        var session = GameSession.SinSocket();
        session.BindAccount(id, 1);
        session.State.CharacterId = id;
        session.State.CharacterLevel = level;
        session.State.AccountLevels = others.Select((l, i) => (l, i)).ToDictionary(o => id + 1 + o.i, o => o.l);
        session.EnterWorld();
        return session;
    }

    /// <summary>A level 1 beside a level 173 has 210 and 210 in the captured hox; achievement 423 pays 109 at x2.</summary>
    [Fact]
    public void It_multiplies_the_five_percent_as_the_captures_have_it()
    {
        var state = Session(8_997_601, 1, 173).State;
        Assert.Equal(new ServerExperienceModifierEvent(210, 210, 100), ExperienceLimitHandler.Settings(100, state));
        Assert.Equal(109, RewardFormula.Experience(253, 1, 0.1, 1, CombatExperience.BonusPercent(state)));
        // Alone, or once he has caught up, he is the one he was.
        state.CharacterLevel = 173;
        Assert.Equal(new ServerExperienceModifierEvent(105, 105, 100), ExperienceLimitHandler.Settings(100, state));
    }

    /// <summary>A fight pays it, says it on the end screen, and the server's own bonus goes on top.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void A_fight_pays_it_and_its_row_says_it(int serverBonus)
    {
        const long alone = 8_997_611, second = 8_997_621;
        var sessions = new[] { Session(alone, 100, 40), Session(second, 100, 200, 150, 120, 110, 40) };
        foreach (var session in sessions) Assert.True(SessionRegistry.Register(session));
        try
        {
            ServerSettings.UseForTests(new ServerSettings { ExperienceBonusPercent = serverBonus });
            FightHandler.Reward Paid(long id)
            {
                var fight = new FightInstance(id * 10 + serverBonus / 100, 1);
                fight.AddPlayer(new Fighter { Id = id, Level = 100, MaxHP = 100, CurrentHP = 100 });
                fight.AddMonster(new Fighter { Id = -1, Level = 100, MaxHP = 100, CurrentHP = 0, IsMonster = true, XpReward = 10000 });
                FightHandler.PlanRewards(fight);
                return FightHandler.RewardOf(fight, id)!;
            }
            var one = Paid(alone);
            var four = Paid(second);
            Assert.Equal(1, one.ExperienceMultiplier);
            Assert.Equal(4, four.ExperienceMultiplier);
            Assert.Equal(ServerSettings.WithBonus(10500, serverBonus), one.Xp, 2d);
            Assert.Equal(ServerSettings.WithBonus(42000, serverBonus), four.Xp, 2d);

            var row = FightSettlementMessages.Row(new FightProtocol.FightResult
                { Fighter = second, Winner = true, Level = 100, XpGained = four.Xp, ExperienceMultiplier = four.ExperienceMultiplier });
            var who = Assert.IsType<FighterListEntryCaseCharacter>(row.Fighter.FighterCase);
            var data = Assert.IsType<FightResultAdditionalDataCaseExperienceData>(who.Value.Additional[0].AdditionalData);
            Assert.Equal(4, data.Value.ReRollExperienceMultiplier);
        }
        finally
        {
            ServerSettings.UseForTests(new ServerSettings());
            foreach (var session in sessions) SessionRegistry.Unregister(session);
        }
    }

    /// <summary>Catching another one up tells the client its new bonus at once.</summary>
    [Fact]
    public async Task A_level_that_reaches_the_other_one_sends_the_bonus_again()
    {
        var codec = new GameCodec();
        var packets = new List<byte[]>();
        var session = new GameSession(codec, packet => { packets.Add(packet); return Task.CompletedTask; });
        session.BindAccount(8_997_631, 1);
        session.State.CharacterId = 8_997_631;
        session.State.CharacterLevel = 9;
        session.State.AccountLevels = new() { [8_997_632] = 10 };
        int before = CombatExperience.BonusPercent(session.State);
        session.State.CharacterLevel = 10;
        await SecondaryCharacters.LevelChangedAsync(session, before);
        var sent = Assert.Single(packets.Select(p => codec.Decode(p).Content).OfType<ServerExperienceModifierEvent>());
        Assert.Equal(105, sent.ExperiencePercentage);
    }

    /// <summary>Only his own account's characters on his own server are read with him.</summary>
    [Fact]
    public void His_account_s_characters_on_his_server_are_read_when_he_enters()
    {
        const long account = 8_997_641;
        var made = new List<(long Id, long Account)>();
        long Make(long owner, int server, int level)
        {
            string name = "Reroll-" + string.Concat(Guid.NewGuid().ToString("N")[..8].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))));
            long id = DatabaseManager.CreateCharacter(owner, server, name, 5, 0, 1, new long[] { -1, -1, -1, -1, -1 }, 191105026, level, 0, 0, Array.Empty<(int, int)>());
            Assert.True(id > 0);
            made.Add((id, owner));
            return id;
        }
        try
        {
            long low = Make(account, 290, 10);
            long high = Make(account, 290, 60);
            Make(account, 291, 80);
            Make(account + 1, 290, 90);
            using (SessionContext.Push(GameSession.SinSocket()))
            {
                Assert.True(DatabaseManager.LoadCharacter(low));
                Assert.Equal(new Dictionary<long, int> { [high] = 60 }, SessionContext.State.AccountLevels);
                Assert.Equal(2, SecondaryCharacters.Multiplier(SessionContext.State));
            }
        }
        finally
        {
            foreach (var (id, owner) in made) DatabaseManager.DeleteCharacter(id, owner);
        }
    }
}
