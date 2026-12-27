using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Battles;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Ladders;
using Jondo.Wakfu.Server.Nations;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class CommunityTests
{
    [Theory]
    [InlineData(50, 1, 0)]
    [InlineData(51, 2, 9)]
    [InlineData(186, 7, 89)]
    [InlineData(231, 10, 153)]
    [InlineData(231, 11, 0)]
    public void Tears_follow_the_dungeon_bracket(int level, int stasis, int expected) =>
        Assert.Equal(expected, Jondo.Wakfu.Server.Quests.QuestHandler.Tears(level, stasis));

    [Theory]
    [InlineData(1, 10, 21)]
    [InlineData(7, 9, 20)]
    public void Pandora_has_two_distinct_slots_in_Paris(int month, int first, int second)
    {
        var day = new DateTime(2026, month, 3);
        Assert.Equal(first, BattleHandler.Slot(day, 0).UtcDateTime.Hour);
        Assert.Equal(second, BattleHandler.Slot(day, 1).UtcDateTime.Hour);
    }

    [Fact]
    public async Task A_player_can_take_the_tear_quest_over_the_wire_and_collect_once()
    {
        if (MapTests.Client is not { } folder) return;
        using var store = new CharacterStore();
        var board = Assert.IsType<SqliteFeats>(store.Storage.Feats);
        var clock = new FixedDay();
        for (int i = 1; i <= 6; i++) board.OgrestVictory([i], 25000000, clock.GetUtcNow().AddDays(-1));
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { }, clock);
        server.UseClient(folder);
        server.Start();
        const string login = "meridian", name = "Liorane";
        long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [], new Place(527, 8, 53, 0))
            { IsNew = false, Experience = Experience.Of(190) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, login);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, "fr"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("VicinityChatRequest", 3, new WireWriter().Text(".ogrest larmes").ToArray());
            while (true)
            {
                var started = await client.WaitForAsync("QuestStarted");
                if (started.Long() == id && started.Int() == 3874) break;
            }
            var player = server.Parts.Population.Everybody().Single(p => p.Character?.Id == id);
            var quests = server.Parts.Quests;
            Assert.True(player.Quests!.Started.ContainsKey(3874));
            var dungeon = Dungeon.All(folder)[131];
            player.Run = new DungeonRun(dungeon, 7, false);
            await quests.ClearedAsync(player, 131, false, true, new FightFacts());
            Assert.False(player.Quests.Finished.ContainsKey(3874));
            player.Run = new DungeonRun(dungeon, 7, true);
            await quests.ClearedAsync(player, 131, false, true, new FightFacts());
            await quests.ClearedAsync(player, 131, false, true, new FightFacts());
            Assert.True(player.Quests.Finished.ContainsKey(3874));
            Assert.Equal(89, store.Storage.Items.Of(id).Where(item => item.Kind == 24029).Sum(item => item.Quantity));
            player.Run = null;
            await quests.UsedAsync(player, 26910);
            await quests.UsedAsync(player, 26910);
            Assert.Equal(1, player.Quests.Progress[8764]);
            Assert.Equal(1, store.Storage.Items.Of(id).Where(item => item.Kind == 14168).Sum(item => item.Quantity));
            clock.Today = clock.Today.AddDays(1);
            await quests.UsedAsync(player, 26910);
            Assert.Equal(2, player.Quests.Progress[8764]);
            Assert.Equal(2, store.Storage.Items.Of(id).Where(item => item.Kind == 14168).Sum(item => item.Quantity));
        }
    }

    private sealed class FixedDay : TimeProvider
    {
        public DateTimeOffset Today { get; set; } = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Today;
    }

    [Fact]
    public void Client_stele_conditions_are_all_recognized_only_in_competition()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[131];
        var stones = Stele.All(folder).Values.ToArray();
        Assert.NotEmpty(stones);
        foreach (var stone in stones)
        {
            Assert.True(SteleHandler.Accepts(stone, new DungeonRun(dungeon, 2, true)));
            Assert.False(SteleHandler.Accepts(stone, new DungeonRun(dungeon)));
            Assert.False(SteleHandler.Accepts(stone with { When = "False" }, new DungeonRun(dungeon, 2, true)));
        }
    }

    [Fact]
    public void Only_voters_can_remove_a_governor_and_the_penalty_applies_once()
    {
        using var store = new CharacterStore();
        var db = store.Storage.Nations;
        var date = DateTimeOffset.UnixEpoch;
        db.AddScore(1, 2, 2000);
        db.Stand(2, date, 1, "Peace");
        db.Govern(2, new InOffice(1, date, "", 0));
        Assert.False(db.Review(2, 500, -1, date));
        Assert.Equal(0, db.Popularity(2));
        for (int i = 1; i <= 71; i++)
        {
            Assert.True(db.Vote(2, date, i, 1));
            Assert.Equal(i == 71, db.Review(2, i, -1, date.AddDays(3)));
        }
        Assert.False(db.Review(2, 1, -1, date.AddDays(3)));
        Assert.Null(db.Governor(2));
        Assert.Equal(1000, db.ScoresOf(1)[2]);
        Assert.Equal(date.AddDays(3), db.Recall(2));
        Assert.True(db.Suspended(2, 1, date.AddDays(17)));
        Assert.False(db.Suspended(2, 1, date.AddDays(31)));
    }

    [Fact]
    public void Progrest_uses_closed_Paris_days_and_only_the_best_500_characters()
    {
        using var store = new CharacterStore();
        var db = Assert.IsType<SqliteFeats>(store.Storage.Feats);
        var at = new DateTimeOffset(2026, 6, 24, 21, 59, 59, TimeSpan.Zero);
        for (int i = 1; i <= 501; i += 3)
            db.OgrestVictory([i,i+1,i+2], 900000, at);
        db.OgrestVictory([1], 12, at);
        Assert.Equal(0, db.Progrest(at));
        var tomorrow = at.AddSeconds(1);
        db.OgrestVictory([1], 500000, tomorrow);
        db.OgrestVictory([2,2], 900000, tomorrow);
        Assert.True(db.Calm(tomorrow));
        Assert.Equal(150000000, db.Progrest(tomorrow));
        Assert.Equal(150200000, db.Progrest(tomorrow.AddDays(1)));
        Assert.Equal(0, db.Progrest(tomorrow.AddDays(6)));
    }

    [Fact]
    public async Task A_living_rare_returns_once_until_defeated()
    {
        if (MapTests.Client is not { } client) return;
        using var store = new CharacterStore();
        var kinds = Monster.All(client);
        var maps = new WorldMaps(client);
        MonsterGroups Start() => new MonsterGroups(maps, kinds, []) { LivingStore = store.Storage.Lands };
        var area = new MonsterArea(1076, 28, -8, 10, 1, [1790]) { Smallest = 1, Biggest = 1, Passing = true };
        Place home;
        await using (var first = Start())
            home = Assert.Single(await first.BringAsync(area, rare: true)).Monsters[0].Home;
        await using (var next = Start())
        {
            var rare = Assert.Single(next.In(1076));
            Assert.Equal(home, rare.Monsters[0].Home);
            Assert.Single(next.In(1076));
            await next.BeatenAsync(rare);
        }
        await using var last = Start();
        Assert.Empty(last.In(1076));
    }
}
