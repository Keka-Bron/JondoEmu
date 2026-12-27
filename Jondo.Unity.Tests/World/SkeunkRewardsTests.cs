using System;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Achievements;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public class SkeunkRewardsTests
{
    private const int Exit = 107486208;

    [Fact]
    public void The_Kaliptus_rolls_its_full_prospecting_range()
    {
        if (Forgemagic.WeightOf(176) == 0) Forgemagic.Initialize();
        var template = Forgemagic.TemplateOf(8072);
        Assert.NotNull(template);
        var dice = new Random(8072);
        var rolls = Enumerable.Range(0, 512).Select(_ =>
            Forgemagic.Roll(template!, dice).Single(e => e.Effect == 176).Value).ToArray();
        Assert.Equal(6, rolls.Min());
        Assert.Equal(30, rolls.Max());
        Assert.Equal(25, rolls.Distinct().Count());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void The_sisters_fight_at_grade_six_then_join_Skeunk_at_the_party_grade(int players)
    {
        MobSpawnManager.EnsureMonsterData();
        var dungeon = DungeonManager.ReadSnapshot(Paths.DungeonsJson, Paths.ContentFile(DungeonManager.AuthoredFile))[46];
        dungeon.LastRoom = 107485184;
        dungeon.Quarry[dungeon.LastRoom] = dungeon.WrittenQuarry[dungeon.LastRoom].ToList();
        Assert.Equal(new long[] { 107481088, 107482112, 107483136, 107484160, 107485184 }, dungeon.Rooms);
        int[][] members =
        {
            new[] { 681, 745, 756, 745, 756 },
            new[] { 673, 674, 674, 674, 674, 674, 674 },
            new[] { 677, 783, 745, 744, 749 },
            new[] { 675, 676, 744, 749, 744, 749 },
            new[] { 780, 673, 675, 677, 681, 676 }
        };
        int[] levels = { 480, 240, 480, 360 };
        for (int i = 0; i < members.Length; i++)
        {
            var group = MobSpawnManager.ComposeDungeonRoom(dungeon, i, Array.Empty<int>(), -1, null);
            Assert.NotNull(group);
            var team = MobSpawnManager.MembersFor(group!, players);
            int size = members[i].Length - (i == 4 ? 0 : 8 - Math.Max(4, players));
            Assert.Equal(members[i].Take(size), team.Select(m => m.Monster.Id));
            if (i < 4)
            {
                Assert.Equal(levels[i], team[0].Level);
                Assert.Equal(5, team[0].GradeIndex);
            }
            else
            {
                Assert.All(team.Skip(1).Take(4), m => Assert.Equal(60 + Math.Max(0, players - 4) * 30, m.Level));
                Assert.Equal(120, team[0].Level);
                Assert.Equal(120, team[5].Level);
            }
        }
    }

    [Fact]
    public void The_Kaliptus_requires_all_four_brooches_and_a_dungeon_victory()
    {
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        state.CharacterId = 9_460_090_056;
        state.CharacterLevel = 200;
        state.MapId = Exit;
        QuestEngine.Load();
        state.Quests = new QuestLog(QuestEngine.Book!, () => state.CharacterLevel, () => state.MapId, new Achievements.CharacterFacts().Scalar);
        var catalogue = new AchievementCatalogue();
        var log = state.Achievements = new AchievementLog(catalogue, new Achievements.CharacterFacts()) { Owner = state.CharacterId };
        var tree = NpcDialogues.For(760, Exit)!;
        Assert.Empty(NpcDialogueContent.Complaints(tree));
        var intro = tree.Line(3143)!;
        var give = tree.Line(3144)!.Choice(6628)!;
        int[] pins = { 7935, 7936, 7937, 7938 };
        Assert.Equal(pins, give.TakesAll);
        Assert.Equal(1, give.TakesCount);
        Assert.Equal(8072, give.Gives);
        Assert.Equal(63310595, give.TeleportsTo);

        void Check(bool allowed)
        {
            Assert.Equal(allowed, NpcHandler.SeLeOfrece(intro.Choice(2766)!));
            Assert.Equal(allowed, NpcHandler.SeLeOfrece(give));
            Assert.Equal(!allowed, NpcHandler.SeLeOfrece(intro.Choice(24655)!));
        }
        foreach (int id in pins)
            state.EquipmentItems[id] = new Equipment.Item { Uid = id, Template = id, Quantity = 1, Position = Equipment.Bag };
        state.AchievementTallies[("EM", 780)] = 1;
        Check(false);
        state.AchievementTallies[("EMd", 780)] = 1;
        Check(true);
        foreach (int id in pins)
        {
            var pin = state.EquipmentItems[id];
            state.EquipmentItems.Remove(id);
            Check(false);
            state.EquipmentItems[id] = pin;
        }
        Assert.False(log.Check(9056).Earned);
        state.ElementsUsed.Add(give.Marks);
        Assert.True(log.Check(9056).Earned);
        Assert.False(log.Check(9056).Earned);
    }

    [Fact]
    public void Diamantine_checks_each_stack_before_showing_and_finalising_the_trade()
    {
        var session = GameSession.SinSocket();
        using var context = SessionContext.Push(session);
        var state = session.State;
        state.CharacterId = 9_460_090_057;
        state.CharacterLevel = 200;
        state.MapId = Exit;
        QuestEngine.Load();
        state.Quests = new QuestLog(QuestEngine.Book!, () => state.CharacterLevel, () => state.MapId, new Achievements.CharacterFacts().Scalar);
        var tree = NpcDialogues.For(763, Exit)!;
        Assert.Empty(NpcDialogueContent.Complaints(tree));
        var show = tree.Line(3149)!.Choice(2770)!;
        var trade = tree.Line(57339)!.Choice(78070)!;
        int[] materials = { 8064, 8075, 8076, 8077 };
        Assert.Equal(materials, trade.TakesAll);
        Assert.Equal(10, trade.TakesCount);
        Assert.Equal(364, trade.TeachesSpell);
        foreach (int id in materials)
            state.EquipmentItems[id] = new Equipment.Item { Uid = id, Template = id, Quantity = 10, Position = Equipment.Bag };
        Assert.False(NpcHandler.SeLeOfrece(trade));
        state.AchievementTallies[("EMd", 780)] = 1;
        Assert.True(NpcHandler.SeLeOfrece(show));
        Assert.True(NpcHandler.SeLeOfrece(trade));
        foreach (int id in materials)
        {
            state.EquipmentItems[id].Quantity = 9;
            Assert.False(NpcHandler.SeLeOfrece(show));
            Assert.False(NpcHandler.SeLeOfrece(trade));
            state.EquipmentItems[id].Quantity = 10;
        }
    }
}
