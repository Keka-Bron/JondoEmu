using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Protocol.Messages;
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

    private static void Score(SqliteFeats db, long[] party, long damage, DateTimeOffset at)
    {
        if (LadderHandler.Scored([.. party.Select(id => new FeatMember(id, id, 0, 8, 0, "Member" + id))],
            damage, 2, 20, at) is { } feat) db.Add(feat);
    }

    [Fact]
    public async Task A_player_can_take_the_tear_quest_over_the_wire_and_collect_once()
    {
        if (MapTests.Client is not { } folder) return;
        using var store = new CharacterStore();
        var board = Assert.IsType<SqliteFeats>(store.Storage.Feats);
        var clock = new FixedDay();
        for (int i = 1; i <= 6; i++) Score(board, [i], 5000000, clock.GetUtcNow().AddDays(-1));
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { }, clock);
        server.UseClient(folder);
        server.Start();
        const string login = "meridian", name = "Norwen";
        long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [], new Place(527, 8, 53, 0))
            { IsNew = false, Experience = Experience.Of(190) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, login);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, "fr"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.WaitForAsync("ActorSpawnPhase");             // once it is all told
            var player = server.Parts.Population.Everybody().Single(p => p.Character?.Id == id);
            await client.SayAsync("ProgrestRequest", 3, new WireWriter().Byte(2).Int(131).ToArray());
            var bar = await client.WaitForAsync("ProgrestBar");
            Assert.Equal((131, 30000000L), (bar.Int(), bar.Long()));
            Score(board, [id], 31000000, clock.GetUtcNow());
            Score(board, [id], 17000000, clock.GetUtcNow());
            await client.SayAsync("LadderPageRequest", 3, new WireWriter().Byte(2).Int(131).Int(0).ToArray());
            var answer = await client.WaitForAsync("LadderPage");
            var page = new ProtoReader(answer.Block());
            var own = new ProtoReader(answer.Block());
            Assert.Equal(6, page.Number(2));
            Assert.Equal(6, page.Messages(4).Count());
            Assert.Equal(31000000, page.Messages(4).First().Messages(2).Single().Number(9));
            Assert.Equal(31000000, Assert.Single(own.Messages(4)).Messages(2).Single().Number(9));
            await client.SayAsync("ProgrestRequest", 3, new WireWriter().Byte(2).Int(131).ToArray());
            var updated = await client.WaitForAsync("ProgrestBar");
            Assert.Equal((131, 30000000L), (updated.Int(), updated.Long()));
            var reply = new WireWriter().Int(4105).Int(10270).ToArray();
            await client.SayAsync("DialogReplyRequest", 3, reply);
            await client.WaitForAsync("DialogStep");
            Assert.False(player.Quests!.Started.ContainsKey(3874));
            await client.SayAsync("EnterHavenBagRequest", 3, new WireWriter().Long(0).ToArray());
            await client.WaitForAsync("HavenBagEntered");
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, "fr"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            var npc = server.Parts.Residents.Find(9, 4399)!.Value.Id;
            var walk = new WireWriter().Int(1);
            new WalkPath(-3, 2, 0, [new Step(7, 0)]).Write(walk);
            await client.SayAsync("WalkRequest", 3, walk.ToArray());
            var talk = new WireWriter().Long(npc).Long(1).ToArray();
            await client.SayAsync("NpcActionRequest", 3, talk);
            var opened = await client.WaitForAsync("DialogOpen");
            Assert.Equal(4105, opened.Int());
            Assert.Equal(2, opened.Byte());
            Assert.Equal(npc, opened.Long());
            await client.SayAsync("DialogCloseRequest", 3, []);
            await client.SayAsync("DialogReplyRequest", 3, reply);
            await client.WaitForAsync("DialogStep");
            Assert.False(player.Quests!.Started.ContainsKey(3874));
            await client.SayAsync("NpcActionRequest", 3, talk);
            Assert.Equal(4105, (await client.WaitForAsync("DialogOpen")).Int());
            await client.SayAsync("DialogReplyRequest", 3, reply);
            while (true)
            {
                var started = await client.WaitForAsync("QuestStarted");
                if (started.Long() == id && started.Int() == 3874) break;
            }
            await client.WaitForAsync("DialogStep");
            await client.SayAsync("NpcActionRequest", 3, talk);
            Assert.Equal(3972, (await client.WaitForAsync("DialogOpen")).Int());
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
            await quests.PrayAsync(player);
            await quests.PrayAsync(player);
            Assert.Equal(1, player.Quests.Progress[8764]);
            Assert.Equal(1, store.Storage.Items.Of(id).Where(item => item.Kind == 14168).Sum(item => item.Quantity));
            clock.Today = clock.Today.AddHours(13.5);       // another day in Paris, but not for the client: it counts them from a date, as all the others
            await quests.PrayAsync(player);
            Assert.Equal(1, player.Quests.Progress[8764]);
            clock.Today = clock.Today.AddDays(1);
            await quests.PrayAsync(player);
            await client.SayAsync("NpcActionRequest", 3, talk);
            Assert.Equal(4105, (await client.WaitForAsync("DialogOpen")).Int());
            clock.Today = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
            await client.SayAsync("DialogReplyRequest", 3, reply);
            await client.WaitForAsync("DialogStep");
            Assert.False(player.Quests.Started.ContainsKey(3874));
            await client.SayAsync("NpcActionRequest", 3, talk);
            Assert.Equal(3972, (await client.WaitForAsync("DialogOpen")).Int());
            Assert.Equal(2, player.Quests.Progress[8764]);
            Assert.Equal(2, store.Storage.Items.Of(id).Where(item => item.Kind == 14168).Sum(item => item.Quantity));
        }
    }

    [Fact]
    public async Task The_tofu_scoreboard_pays_once_at_the_level_played_before_victory_xp()
    {
        if (MapTests.Client is not { } folder) return;
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0, Address = System.Net.IPAddress.Loopback },
            new FakeAccounts(), store.Storage, _ => { }, new FixedDay());
        server.UseClient(folder);
        server.Start();
        const string login = "scoreboard", name = "Liorane";
        const int quest = 4063, tokens = 20752;
        long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [], new Place(527, 8, 53, 0))
            { IsNew = false, Experience = Experience.Of(51) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, login);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, "fr"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.WaitForAsync("ActorSpawnPhase");
            var player = server.Parts.Population.Everybody().Single(p => p.Character?.Id == id);
            var quests = server.Parts.Quests;
            Assert.True(await quests.StartAsync(player, quest));
            Task Win(int dungeon, long fighter, int level) => quests.ClearedAsync(player, dungeon, false, true,
                new FightFacts { Levels = new Dictionary<long, int> { [fighter] = level } });
            await Win(90, id, 20);
            await Win(27, id, 21);
            await Win(27, id + 1, 20);
            Assert.False(player.Quests!.Finished.ContainsKey(quest));
            await Win(27, id, 20);
            await Win(27, id, 20);
            Assert.True(store.Storage.Quests.Of(id).Finished.ContainsKey(quest));
            Assert.Equal(2, store.Storage.Items.Of(id).Where(item => item.Kind == tokens).Sum(item => item.Quantity));
        }
    }

    private static WireReader Sent(Jondo.Wakfu.Protocol.IToClient message)
    {
        var writer = new WireWriter();
        message.Write(writer);
        return new WireReader(writer.ToArray());
    }

    private sealed class FixedDay : TimeProvider
    {
        public DateTimeOffset Today { get; set; } = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Today;
    }

    [Fact]
    public void Client_stele_conditions_are_all_recognized()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[131];
        var stones = Stele.All(folder).Values.ToArray();
        Assert.NotEmpty(stones);
        foreach (var stone in stones)
        {
            Assert.True(SteleHandler.Accepts(stone, new DungeonRun(dungeon, 2, true)));
            Assert.Equal(stone.When.Trim() == "", SteleHandler.Accepts(stone, new DungeonRun(dungeon)));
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
        Assert.Equal(new NationSurvey(2, 0, 0, 0), db.Survey(2));
        for (int i = 1; i <= 7; i++)
            Assert.True(db.Vote(2, date, i, 1));
        // Half of all who voted, as the client counts them: those who say nothing count too, and each one in favour takes one off.
        Assert.False(db.Review(2, 7, 1, date.AddDays(3)));
        for (int i = 1; i <= 4; i++)
            Assert.False(db.Review(2, i, -1, date.AddDays(3)));
        Assert.Equal(new NationSurvey(2, 7, 1, 4), db.Survey(2));
        Assert.Equal((new Ballot(date, -1), new Ballot(date, 0), default), (db.BallotOf(2, date, 1), db.BallotOf(2, date, 6), db.BallotOf(2, date, 500)));
        Assert.True(db.Review(2, 5, -1, date.AddDays(3)));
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
            Score(db, [i,i+1,i+2], 150000, at);
        Score(db, [1], 12, at);
        Assert.Equal(0, db.Progrest(at));
        var tomorrow = at.AddSeconds(1);
        Score(db, [1], 250000, tomorrow);
        Score(db, [2,2], 150000, tomorrow);
        Assert.True(db.Calm(tomorrow));
        Assert.Equal(25000000, db.Progrest(tomorrow));
        Assert.Equal(25200000, db.Progrest(tomorrow.AddDays(1)));
        Assert.Equal(0, db.Progrest(tomorrow.AddDays(6)));
    }

    [Fact]
    public void The_client_shares_out_the_score_of_a_team_and_what_Ogrest_leaves_goes_by_the_score()
    {
        LadderMember Member(long id) => new(id, 8, 0, "Member" + id, true);
        WireReader page = Sent(new LadderEntered(new LadderTeam(1, 0, 131, LadderTime.ThisMonth, 2, DateTimeOffset.UnixEpoch, 20, 20, [Member(1), Member(2), Member(3)]) { Score = 1000000 }));
        Assert.Equal(0, page.Int());
        Assert.Equal(3000000, new ProtoReader(page.Block()).Number(9));

        Monster ogrest = new(4378, 1, 230, 230) { Drops = [new(10, 1, Score: 1000000), new(20, 1, Score: 1000001)] };
        Assert.Empty(Jondo.Wakfu.Server.Fights.Loot.Of([ogrest], 0, new Random(1)));
        Assert.Equal([(10, 1)], Jondo.Wakfu.Server.Fights.Loot.Of([ogrest], 0, new Random(1), score: 1000000));
    }

    [Fact]
    public void The_opinions_go_in_the_parts_that_the_client_reads()
    {
        var wire = Sent(new NationSurvey(30, 7, 1, 4));
        Assert.Equal(30, wire.Int());
        var sheet = new WireReader(wire.Block());
        Assert.Equal((5, 30, 3), (sheet.Byte(), sheet.Int(), sheet.Short()));
        Assert.Equal((255, 4, 0, 2, 1, 1), (sheet.Byte(), sheet.Int(), sheet.Byte(), sheet.Int(), sheet.Byte(), sheet.Int()));

        var guild = Sent(new OwnGuild(9, 30, null) { Rank = 2, Ballot = new Ballot(DateTimeOffset.FromUnixTimeSeconds(5), -1) });
        guild.Raw(8 + 2 + 1 + 4);
        Assert.Equal((2L, 0L, 5000L, 255), (guild.Long(), guild.Long(), guild.Long(), guild.Byte()));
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
