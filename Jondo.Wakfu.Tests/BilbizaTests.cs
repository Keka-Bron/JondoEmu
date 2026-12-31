using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class BilbizaTests
{
    [Theory]
    [InlineData(0, 1, 1, 0, false)]
    [InlineData(1, 0, 1, 0, false)]
    [InlineData(1, 1, 0, 0, false)]
    [InlineData(1, 1, 1, 1, false)]
    [InlineData(1, 1, 1, 0, true)]
    public void Waterproof_chest_requires_the_show_and_a_missing_amulet(int won, int completed, int running, int count, bool visible)
    {
        var folder = new WakfuSettings().ContentFolder;
        var people = NpcContent.Load(folder);
        var reveal = Assert.Single(people.Reveals, r => r.World == 554 && r.Element == 27669);
        var use = Assert.Single(people.Touches, t => t.World == 554 && t.Element == reveal.Element);
        Assert.Equal(reveal.When, use.When);
        Assert.Equal(visible, Criterion.Holds(use.When, (name, args) => name switch
        {
            "getachievementvariable" => won,
            "isachievementcomplete" when args[0].Number == 1272 => completed,
            "isachievementrunning" when args[0].Number == 3229 => running,
            "getitemquantity" when args[0].Number == 21599 => count,
            _ => throw new InvalidOperationException(name)
        }));
        Assert.Equal(1, use.Deed.Gives[21599]);
        Assert.True(use.Deed.OnlyMissing);
        var retry = Assert.Single(people.Snares, s => s.World == 554 && s.Arriving);
        Assert.Equal(1, retry.Deed.Then!.Won!.Notes["gelaxWon"]);
        Assert.Empty(retry.Deed.Then.Won.All.SelectMany(d => d.Goals));
        var quests = QuestContent.Load(folder);
        Assert.Empty(quests.Goals[6757].Talk);
        Assert.Empty(quests.Goals[6757].Items);
        Assert.False(quests.Ends.ContainsKey(9723));
        Assert.Equal(6757, quests.Ends[9724]);
    }

    [Theory]
    [InlineData(84, 527, 0, false)]
    [InlineData(85, 527, 0, true)]
    [InlineData(90, 458, 0, false)]
    [InlineData(90, 554, 0, false)]
    [InlineData(90, 527, 1510, false)]
    [InlineData(90, 527, 1260, false)]
    public void Bilbyza_invitation_only_precedes_the_first_arrival(int level, int world, int prior, bool expected)
    {
        if (MapTests.Client is not { } client) return;
        var folder = new WakfuSettings().ContentFolder;
        var book = new QuestBook(Quest.All(client), new Dictionary<string, int>(), QuestContent.Load(folder));
        var invitation = book.Quests[1512];
        Assert.Equal(expected, Criterion.Holds(invitation.When, (name, args) => name switch
        {
            "getreallevel" => level,
            "getinstanceid" => world,
            "isachievementactive" => args[0].Number == prior ? 1 : 0,
            "isachievementrunning" => 0,
            _ => throw new InvalidOperationException(name)
        }));
        Assert.Contains(2826, book.ByArriving[458]);
        Assert.Contains(2830, book.ByArriving[458]);
    }

    [Fact]
    public void GelaxShowNeedsTheRightSequenceAndTwoVictoriesEvenAfterReentry()
    {
        var folder = new WakfuSettings().ContentFolder;
        var people = NpcContent.Load(folder);
        var goals = QuestContent.Load(folder).Goals;
        var stages = people.Welcomes.Where(w => w.World == 554).ToDictionary(w => w.Until, w => w.Deed);
        for (int i = 0; i < 3; i++)
        {
            var goal = goals[2400 + i];
            Assert.Empty(goal.Use);
            Assert.Empty(goal.Kill);
            var condition = $"IsAchievementRunning({1270 + i})";
            Assert.Equal(condition, stages[2400 + i].When);
            var host = Assert.Single(people.Npcs, n => n.World == 554 && n.Kind == 2528 && (n.When == condition || i == 2 && n.When.StartsWith(condition + " or ", StringComparison.Ordinal)));
            Assert.Equal(-12 + 54 * i, host.X);
        }
        Assert.Equal(0, stages[2400].Notes["bilbyPlatine"]);
        int[] kinds = [2508, 2513, 2514];
        int[] actions = [337, 340, 341];
        for (int i = 0; i < kinds.Length; i++)
        {
            var jelly = Assert.Single(people.Npcs, n => n.World == 554 && n.Kind == kinds[i]);
            var press = jelly.Acts[actions[i]];
            Assert.Equal($"GetAchievementVariable(\"bilbyPlatine\") == {i}", press.When);
            Assert.Equal(0, press.Instead!.Notes["bilbyPlatine"]);
            Assert.Empty(press.Instead.All.SelectMany(d => d.Goals));
            if (i < 2)
            {
                Assert.Equal(i + 1, press.Notes["bilbyPlatine"]);
                Assert.Empty(press.All.SelectMany(d => d.Goals));
            }
            else
            {
                Assert.Equal(2400, Assert.Single(press.Then!.Goals));
                CheckFights(press.Then);
            }
        }
        CheckFights(stages[2401]);
        CheckFinal(stages[2402]);

        static void CheckFights(Deed intro)
        {
            Assert.Equal(new[] { 554, 47, 0, 1 }, intro.Travel);
            var fight = intro.Then!;
            Assert.Equal(2519, fight.Fight);
            Assert.Equal(new[] { 2520, 2521, 2648 }, fight.With);
            Assert.Empty(fight.Lost!.All.SelectMany(d => d.Goals));
            Assert.Equal(2401, Assert.Single(fight.Won!.Then!.Goals));
            CheckFinal(fight.Won.Then);
        }

        static void CheckFinal(Deed intro)
        {
            Assert.Equal(new[] { 554, 101, 0, 1 }, intro.Travel);
            var boss = intro.Then!;
            Assert.Equal(2535, boss.Fight);
            Assert.Empty(boss.Lost!.All.SelectMany(d => d.Goals));
            Assert.Equal(new[] { 1575, 12586 }, boss.Won!.Scene);
            Assert.Equal(2402, Assert.Single(boss.Won.Then!.Goals));
            Assert.Equal(1, boss.Won.Then.Notes["gelaxWon"]);
            Assert.Equal(new[] { 553, 15, -43, -20 }, boss.Won.Then.Instead!.Travel);
            Assert.Empty(boss.Won.Then.Travel);
            Assert.Equal(2402, Assert.Single(boss.Won.Then.Instead.Goals));
        }
    }

    [Fact]
    public async Task CitronCollectsIntermediateOrbsAndChangesTheJellyForPresseGelee()
    {
        if (MapTests.Client is not { } client) return;
        var kinds = Monster.All(client);
        var spells = new FightSpells(new SpellBook(client), kinds);
        var start = new Place(479, 0, 0, 0);
        var maze = new Arena(start, new WorldMaps(client), true, (-1, 0));
        using var peer = new System.Net.Sockets.TcpClient();
        using var socket = await PhaseEncounterTests.ConnectAsync(peer);
        var player = new Challenger(1, ActorKind.Player, 1, 90, start) {
            Client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3")),
            Passives = [spells.Bonus(92064, 1)!], MovementPoints = 3, ActionPoints = 6, Health = 1, Initiative = 1000 };
        var jelly = spells.Of(kinds[2534], 1, -1, start with { X = 6, Y = 6 });
        var puzzle = new Puzzle([0,0,0]) { Crate = 2534, Crates = [[6,6,0]] };
        var fight = new Fight(1, maze, [player], [jelly], new HandClock(), _ => Task.CompletedTask, puzzle);
        await fight.StartAsync();
        var hero = fight.Fighters[0];
        Assert.Equal(3723, Assert.Single(hero.Castable).Id);
        Assert.Equal(139, fight.Zones.Count);
        Assert.True(fight.Walk(hero, [hero.Cell, new(0,1,0), new(0,2,0)]));
        Assert.Equal(137, fight.Zones.Count);
        hero.Cell = new(5,7,0);
        Assert.True(fight.Walk(hero, [hero.Cell, new(6,7,0)]));
        var scared = Assert.Single(fight.Fighters, f => f.Team == 1 && f.Present);
        Assert.Equal(2451, scared.Who.Breed);
        var press = hero.Castable.Single();
        Assert.True(fight.Cast(hero, press, scared.Cell));
        Assert.False(fight.Over);
        Assert.False(scared.Present);
    }

    [Fact]
    public void PacgelaxUsesTheCitronCorridorsAndOnlyTheLastOrbWins()
    {
        if (MapTests.Client is not { } client) return;
        var maze = new Arena(new Place(479, 0, 0, 0), new WorldMaps(client), true, (-1, 0));
        var player = maze.Start;
        var game = Assert.IsType<Pacgelax>(Pacgelax.Create(maze, player));
        Assert.Equal(139, game.Orbs.Count);
        Assert.DoesNotContain(player, game.Orbs.Keys);
        Assert.All(game.Orbs.Keys, c => Assert.NotNull(maze.Way(player, c, _ => false)));
        var jelly = maze.At(0, -1)!.Value;
        Assert.Null(game.Step(maze, jelly, player, 1, _ => true));
        var bonus = game.Orbs.First(kv => kv.Value == Pacgelax.Bonus).Key;
        Assert.Equal(426, game.Collect(bonus, 1));
        Assert.Equal(0, game.Collect(bonus, 2));
        Assert.NotNull(game.Step(maze, jelly, player, 2, _ => true));
        Assert.Null(game.Step(maze, jelly, player, 2, _ => false));
        game.Bite(2);
        Assert.False(game.Bitten);
        game.Bite(3);
        Assert.True(game.Bitten);
        Assert.False(game.Won);
        game = Assert.IsType<Pacgelax>(Pacgelax.Create(maze, player));
        foreach (var cell in game.Orbs.Keys.ToArray())
        {
            Assert.False(game.Won);
            Assert.NotEqual(0, game.Collect(cell, 1));
        }
        Assert.True(game.Won);
    }

    [Fact]
    public void TheVipDoorDoesNotWinTheDanceAndEachElementIsDrawnOnce()
    {
        var folder = new WakfuSettings().ContentFolder;
        Assert.Empty(QuestContent.Load(folder).Goals[2393].Use);
        var stage = Assert.Single(NpcContent.Load(folder).Snares, s => s.World == 557 && s.Deed.Puzzle?.IsDance == true);
        Assert.Contains("IsAchievementRunning(1264)", stage.When);
        Assert.Empty(stage.Deed.Goals);
        Assert.Equal(2393, Assert.Single(stage.Deed.Won!.Goals));
        var rng = new Random(1264);
        for (int i = 0; i < 64; i++)
        {
            var steps = Jondo.Wakfu.Server.Fights.Fight.DanceSequence(rng);
            Assert.All(steps, id => Assert.True(id is >= 1932 and <= 1935 or >= 1942 and <= 1945));
            Assert.Equal(new[] { 2, 3, 4, 5 }, steps.Select(id => id % 10).Order());
        }
    }

    [Fact]
    public void TrainingAndColourUseTheNativeRepliesAndTheTotemIsNotAVictory()
    {
        var folder = new WakfuSettings().ContentFolder;
        var content = QuestContent.Load(folder);
        var people = NpcContent.Load(folder);
        Assert.Empty(content.Goals[2396].Talk);
        Assert.Equal(2165, people.Replies[4894]);
        Assert.Equal(2396, content.Ends[5197]);
        Assert.False(content.Starts.ContainsKey(5197));
        Assert.Equal(2015, content.Starts[6492]);
        Assert.Equal(0, content.Starts.GetValueOrDefault(5217));
        Assert.Equal(1513, content.Starts[5345]);
        Assert.Equal(0, people.Replies[5215]);
        Assert.Empty(content.Goals[2397].Talk);
        Assert.Equal(2172, people.Replies[4898]);
        Assert.Equal(2397, content.Ends[4898]);
        Assert.Equal(0, content.Goals[2398].Reach);
        Assert.DoesNotContain(2398, content.Ends.Values);
    }

    [Fact]
    public void TheIslandStartsAtTheKioskAndEachTrialUnlocksOnlyTheNext()
    {
        var folder = new WakfuSettings().ContentFolder;
        var content = QuestContent.Load(folder);
        var people = NpcContent.Load(folder);
        var arrival = people.Welcomes.Where(w => w.World == 458).SelectMany(w => w.Deed.Quests).ToArray();
        Assert.Contains(1260, arrival);
        Assert.DoesNotContain(1272, arrival);
        Assert.Equal(0, content.Goals[2389].Reach);
        Assert.Equal(18974L, Assert.Single(content.Goals[2389].Use));
        Assert.Equal(560L, content.Goals[2390].World);
        Assert.Equal(0, content.Goals[2390].Reach);
        Assert.Equal(557L, content.Goals[2392].World);
        Assert.Empty(content.Goals[2391].Talk);
        Assert.Equal(2114, people.Replies[5043]);
        Assert.Equal(2115, people.Replies[5044]);
        Assert.Equal(2391, content.Ends[5045]);
        var groups = MonsterArea.Load(folder).Where(a => a.World == 560 && a.Together).ToArray();
        var counter = content.Counters["nbBilbyzaQuestBilbyboysKilled"];
        Assert.True(groups.Sum(a => a.Groups * a.Monsters.Count(counter.Kill.Contains)) >= 5);
        if (MapTests.Client is not { } client) return;
        var kiosk = new WorldElements(client).Of(458)[18974];
        Assert.Equal(ElementKind.Activable, kiosk.Kind);
        Assert.Equal("143", kiosk.Parameter);
        Assert.Equal(560, Assert.Single(Teleporter.All(client)[1106].Exits).World);
        var book = new QuestBook(Quest.All(client), new Dictionary<string, int>(), content);
        int[] steps = [1260, 1261, 1262, 1263, 1264, 1266, 1267, 1268, 1269, 1270, 1271, 1272];
        var journal = new QuestLog();
        for (int i = 0; i < steps.Length - 1; i++)
        {
            Assert.True(book.Unlocked(steps[i], journal));
            Assert.All(steps.Skip(i + 1), later => Assert.False(book.Unlocked(later, journal)));
            journal.Finished.Add(steps[i], 1);
            Assert.Contains(steps[i + 1], book.After[steps[i]]);
            Assert.True(book.Unlocked(steps[i + 1], journal));
        }
    }
}
