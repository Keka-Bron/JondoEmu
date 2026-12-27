using System;
using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Achievements;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public class SkaleTrainingTests
{
    [Fact]
    public void The_draw_stays_the_same_until_the_weekly_reset()
    {
        DateTime reset = new(2026, 12, 22, 7, 0, 0);
        var weeks = Enumerable.Range(0, 128).Select(i => reset.AddDays(7 * i)).ToArray();
        foreach (var t in weeks)
            Assert.Equal(SkaleTraining.Draw(t), SkaleTraining.Draw(t.AddDays(7).AddTicks(-1)));
        Assert.Equal(Enumerable.Range(2208, 6), weeks.Select(SkaleTraining.Draw).Distinct().OrderBy(n => n));
    }

    [Theory]
    [InlineData(1446, 34, 463)]
    [InlineData(1447, 35, 462)]
    [InlineData(1448, 117, 554)]
    [InlineData(1449, 119, 446)]
    [InlineData(1450, 1518, 3670)]
    [InlineData(1451, 544, 2901)]
    [InlineData(1452, 1436, 3528)]
    [InlineData(1453, 548, 2905)]
    [InlineData(1454, 551, 2908)]
    [InlineData(1455, 1437, 3533)]
    public void All_six_recruits_can_train_in_each_year(int year, int bounty, int prisoner)
    {
        QuestEngine.Load();
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        state.CharacterId = 9_460_200_000 + year;
        state.CharacterLevel = 200;
        state.MapId = SkaleTraining.Room;
        var facts = new Achievements.CharacterFacts();
        QuestLog Journal() => new QuestLog(QuestEngine.Book!, () => state.CharacterLevel, () => state.MapId, facts.Scalar);
        int[] replies = { 19857, 19869, 19880, 19899, 19915, 19929 };
        int win = 8009 + (year - 1446) * 4;
        for (int i = 0; i < 6; i++)
        {
            int npc = 2208 + i;
            var log = state.Quests = Journal();
            void Finish(int q) => log.Restore(q, QuestEngine.Book!.Of(q)!.Steps.Last().Id, "", true);
            Finish(bounty);
            Assert.NotNull(log.Start(1445));
            var run = log.Start(year)!;
            Assert.NotNull(run);
            run.Seed = npc;
            Assert.Equal(0, SkaleTraining.Current(log));
            run.Done.Add(win - 2);
            run.Done.Add(win - 1);
            var restored = Journal();
            restored.Restore(year, run.StepId, QuestLog.Pack(run), false);
            Assert.Equal(npc, SkaleTraining.Current(restored));
            Assert.Equal(npc, SkaleTraining.Current(log));
            Assert.Null(NpcFights.For(npc, state.MapId, replies[(i + 1) % 6]));
            Assert.Null(NpcFights.For(2208 + (i + 1) % 6, state.MapId, replies[(i + 1) % 6]));
            var fight = NpcFights.For(npc, state.MapId, replies[i]);
            Assert.NotNull(fight);
            Assert.True(fight.AlliesMustLive);
            Assert.Equal(prisoner, Assert.Single(fight.Monsters).Monster);
            Assert.Equal((3593 + i, year - 1446), Assert.Single(fight.Allies));
            run.Done.Add(win);
            Assert.Equal(0, SkaleTraining.Current(log));
            Assert.Null(NpcFights.For(npc, state.MapId, replies[i]));
        }
    }

    [Fact]
    public void Bizutage_needs_all_six_different_cards()
    {
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        state.CharacterId = 9_460_200_030;
        state.CharacterLevel = 200;
        var log = state.Achievements = new AchievementLog(new AchievementCatalogue(), new Achievements.CharacterFacts())
            { Owner = state.CharacterId };
        for (int i = 0; i < 6; i++)
        {
            Assert.False(log.Check(1030).Earned);
            state.EquipmentItems[i + 1] = new Equipment.Item
                { Uid = i + 1, Template = 14938 + i, Quantity = 6, Position = Equipment.Bag };
        }
        Assert.True(log.Check(1030).Earned);
        Assert.False(log.Check(1030).Earned);
    }

    [Fact]
    public void The_card_corresponds_to_the_surviving_recruit()
    {
        var fight = new FightInstance(1, SkaleTraining.Room);
        var ally = new Fighter { Id = -3, IsMonster = true, MonsterId = 3596, TeamId = FightInstance.Azules, CurrentHP = 100, MaxHP = 100 };
        Assert.Equal(0, SkaleTraining.Card(fight));
        fight.AddPlayer(ally);
        Assert.Equal(14941, SkaleTraining.Card(fight));
        ally.Invocador = 123;
        Assert.Equal(0, SkaleTraining.Card(fight));
        ally.Invocador = 0;
        ally.CurrentHP = 0;
        Assert.Equal(0, SkaleTraining.Card(fight));
    }
}
