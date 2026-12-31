using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The stele in the room of a boss, from the door of its dungeon.</summary>
public sealed class SteleTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long Outside = 796, Door = 21779;
    private const int Exit = 1502, Normal = 2, Opens = 12, Stone = 8, Mask = 32964;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public async Task What_a_stele_makes_of_the_boss_falls_on_the_players()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int spreads = 8308, slime = 675;
        var spells = new FightSpells(new SpellBook(folder));
        var middle = new Place(1, 0, 0, 0);
        var player = new Challenger(1, ActorKind.Player, 8, 1, middle) { Health = 100, ActionPoints = 6 };
        var boss = new Challenger(-1, ActorKind.Monster, 1, 1, middle with { X = 5 }) { Health = 100, Passives = [spells.Being(spreads, 1)] };
        HashSet<long> slimed = [];
        var clock = new HandClock();
        Fight fight = null!;
        fight = new Fight(1, new Arena(middle, null), [player], [boss], clock, _ => Task.CompletedTask)
        {
            NextWave = _ => [],                          // so that it ends some day
            Overheard = _ => slimed.UnionWith(fight.Fighters.Where(each => fight.Zones.Any(zone => zone.Row.Id == slime && zone.Covers(each.Cell))).Select(each => each.Id)),
        };
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        await Task.Delay(200);
        Assert.Equal([1L], slimed);
    }

    [Fact]
    public async Task A_party_hears_of_the_dungeon_one_of_them_is_in_and_the_others_go_into_the_same()
    {
        if (MapTests.Client is null)
            return;
        async Task<(FakeClient, long)> EnterAsync(string login, string name)
        {
            long id = _store.Add(new WakfuCharacter(0, login.Length, name, 8, [1, 2], new Place(Outside, -71, 97, 20)) { IsNew = false, Experience = Experience.Of(130) })!.Id;
            (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            return (client, id);
        }

        (FakeClient first, long firstId) = await EnterAsync("one", "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", "Selmaris");
        using (first)
        using (second)
        {
            await first.SayAsync("PartyInviteRequest", WorldChannel, new WireWriter().Byte(1).Long(0).Long(0).Byte(0).ShortText("selmaris").ToArray());
            await second.WaitForAsync("PartyInvitation");
            await second.SayAsync("PartyAnswerRequest", WorldChannel, new WireWriter().Byte(1).Bool(true).ShortText("Belnador").ShortText("Selmaris").Long(firstId).ToArray());
            await second.WaitForAsync("PartyUpdate");
            const int harder = 5;
            WakfuConnection[] both = [.. _server.Parts.Population.Everybody()];
            await first.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(Door).Int(Exit).Bool(false).Int(harder).ToArray());
            await first.WaitForAsync("EnterWorld");
            WireReader told = await second.WaitForAsync("PartyDungeon");
            Assert.Equal(806, told.Long());
            Assert.Equal(new PlaceDifficulty(Level: harder) { Available = true, CanBeRaised = true }.Pack(), told.Block());
            // Whatever the second one asks for, it is the dungeon of the first.
            await second.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(Door).Int(Exit).Bool(false).Int(Normal).ToArray());
            await second.WaitForAsync("EnterWorld");
            Assert.Equal([harder, harder], both.Select(each => each.Run!.Level));
            Assert.Single(both.Select(each => each.Character!.Place.Copy).Distinct());

            // It is as hard for both, and only the first one says how much.
            const int hardest = 7;
            await second.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await second.SayAsync("DungeonDifficultyRequest", WorldChannel, new WireWriter().Long(secondId).Int(Normal).Long(0).ToArray());
            await first.SayAsync("DungeonDifficultyRequest", WorldChannel, new WireWriter().Long(firstId).Int(hardest).Long(0).ToArray());
            Assert.Equal(secondId, (await second.WaitForAsync("DungeonDifficulty")).Long());
            Assert.Equal([hardest, hardest], both.Select(each => each.Run!.Level));

            // Whoever leaves the party goes out of what they were in together.
            await second.SayAsync("PartyExcludeRequest", WorldChannel, new WireWriter().Long(0).Long(secondId).ToArray());
            await second.WaitForAsync("EnterWorld");
            Assert.Equal([firstId], both.Where(each => each.Character!.Place.World == 806).Select(each => each.Character!.Id));
        }
    }

    /// <summary>
    /// The window has the fixed ones in one column and those to choose in the other, and it only sends what is chosen in the second: by its class (zH and dfO)
    /// the first list of a level is that of the fixed ones. Two are fixed and four to choose, and only these can be asked for.
    /// </summary>
    [Fact]
    public void The_fixed_winnings_of_a_stele_go_in_their_column_and_the_others_can_be_chosen()
    {
        if (MapTests.Client is not { } folder)
            return;
        Stele stele = SteleHandler.Monthly(Stele.All(folder)[Stone], DateTimeOffset.UnixEpoch);
        var body = new WireWriter();
        SteleHandler.SheetOf(stele, null).Write(body);
        ProtoReader[] tiers = [.. new ProtoReader(body.ToArray()).Messages(2)];
        Assert.Equal(stele.Tiers.Count, tiers.Length);
        foreach (var (tier, sheet) in stele.Tiers.Zip(tiers))
        {
            int[] Ids(int field) => [.. sheet.Messages(field).Select(each => (int)each.Number(1)!)];
            Assert.Equal((2, 4), (Ids(2).Length, Ids(3).Length));
            Assert.Equal(tier.Always.Select(each => each.Id), Ids(2));
            Assert.All(tier.Always, each => Assert.True(each.Fixed));
        }

        int[] trials = [.. stele.Trials.Select(each => each.Id)];
        int[] Picked(int field) => [.. tiers.Select(each => (int)each.Messages(field).First().Number(1)!)];
        Assert.NotNull(SteleHandler.Select(stele, new(Stone, trials, Picked(3))));
        Assert.Null(SteleHandler.Select(stele, new(Stone, trials, Picked(2))));
    }

    /// <summary>What there is to choose is dealt again at the start of each month, and is the same all that month: each stele has a pool of just as many as its levels show.</summary>
    [Fact]
    public void What_a_stele_has_to_choose_changes_with_the_month()
    {
        if (MapTests.Client is not { } folder)
            return;
        var all = Stele.All(folder);
        Stele[] real = [.. all.Values.Where(stele => stele.Pool.Count >= 12)];
        Assert.Equal(35, real.Length);
        static int[][] Of(Stele stele, DateTimeOffset when) => [.. SteleHandler.Monthly(stele, when).Tiers.Select(tier => tier.Choose.Select(each => each.Id).ToArray())];
        var first = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        int changed = 0;
        foreach (Stele stele in real)
        {
            int[][] january = Of(stele, first);
            Assert.All(january, tier => Assert.InRange(tier.Length, 3, 4));
            Assert.Equal(stele.Pool.Select(each => each.Id).Order(), january.SelectMany(tier => tier).Order());
            for (int day = 1; day < 31; day++)
                Assert.Equal(january, Of(stele, first.AddDays(day)));
            changed += january.SelectMany(tier => tier).SequenceEqual(Of(stele, first.AddMonths(1)).SelectMany(tier => tier)) ? 0 : 1;
        }

        Assert.Equal(real.Length, changed);
    }

    /// <summary>Until an account has a character of level 50 its client has no box for the competition, and whoever asks for it all the same goes in as usual.</summary>
    [Theory]
    [InlineData(49, 0, false)]
    [InlineData(50, 0, true)]
    [InlineData(20, 50, true)]
    public async Task The_competition_waits_for_a_character_of_level_50(int level, int other, bool competes)
    {
        if (MapTests.Client is null)
            return;
        WakfuCharacter One(string name, int at) => _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, name, 8, [1, 2], new Place(Outside, -71, 97, 20)) { IsNew = false, Experience = Experience.Of(at) })!;
        long id = One("Belnador", level).Id;
        if (other > 0)
            One("Selmaris", other);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.WaitForAsync("ActorSpawnPhase");             // once it is all told
            WakfuConnection side = _server.Parts.Population.Everybody().Single();
            await client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(Door).Int(Exit).Bool(true).Int(Normal).ToArray());
            await client.WaitForAsync("EnterWorld");
            Assert.Equal((806, competes), (side.Character!.Place.World, side.Run!.Competitive));
        }
    }

    /// <summary>The one stele with nothing asked for in its row wakes for anybody, and not only for who is at the level of the dungeon.</summary>
    [Fact]
    public async Task A_stele_asks_only_for_what_its_own_row_says()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int world = 1435, free = 40;
        WorldElement stone = new WorldElements(folder).Of(world).Values.Single(element => element.Kind == ElementKind.Stele);
        Stele stele = SteleHandler.Monthly(Stele.All(folder)[free], DateTimeOffset.UtcNow);
        Assert.False(stele.OnlyCompetitive);
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(Outside, -71, 97, 20)) { IsNew = false, Experience = Experience.Of(245) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {world} {stone.X} {stone.Y + 1}").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            var (item, quantity) = stele.Prices[0];
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {item} {quantity}").ToArray());
            await client.WaitForItemAsync();
            WakfuConnection side = _server.Parts.Population.Everybody().Single();
            Assert.True(side.Run!.Competitive);          // the client has it ticked for good for the dungeons for three
            side.Run = side.Run with { Competitive = false };
            await client.SayAsync("SteleRequest", WorldChannel, new WireWriter().Long(free).Short(1).Int(stele.Trials[0].Id).Short(1).Int(stele.Tiers[0].Choose[0].Id).ToArray());
            Assert.Equal((free, true), Active(await client.WaitForAsync("SteleSheet")));
            Assert.Equal((free, 0), (side.Run!.Stele!.Id, side.Belongings!.Count(item)));
        }

        static (int, bool) Active(WireReader body)
        {
            var sheet = new ProtoReader(body.Raw(body.Left));
            return ((int)sheet.Number(1)!, sheet.Number(4) == 1);
        }
    }

    [Fact]
    public async Task A_stele_wakes_for_who_pays_in_the_competition()
    {
        if (MapTests.Client is not { } folder)
            return;
        WorldElement stone = new WorldElements(folder).Of(806).Values.Single(element => element.Kind == ElementKind.Stele);
        Stele stele = SteleHandler.Monthly(Stele.All(folder)[Stone], DateTimeOffset.UtcNow);
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(Outside, -71, 97, 20)) { IsNew = false, Experience = Experience.Of(130) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            // The window of the dungeons shows it from anywhere, asleep.
            await client.SayAsync("StelePreviewRequest", WorldChannel, new WireWriter().Int(Stone).ToArray());
            Assert.Equal((Stone, false), Active(await client.WaitForAsync("SteleSheet")));
            await client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(Door).Int(Exit).Bool(true).Int(Normal).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());    // it has loaded it
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto 806 {stone.X} {stone.Y + 1}").ToArray());
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Mask} 1").ToArray());
            await client.WaitForAsync("InventoryChanges");

            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(stone.Id).Short(Opens).ToArray());
            Assert.Equal((Stone, false), Active(await client.WaitForAsync("SteleSheet")));
            // A second pick needs powder as well. Failing that must leave the mask untouched.
            await client.SayAsync("SteleRequest", WorldChannel,
                new WireWriter().Long(Stone).Short(1).Int(stele.Trials[0].Id).Short(2)
                    .Int(stele.Tiers[0].Choose[0].Id).Int(stele.Tiers[0].Choose[1].Id).ToArray());
            await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
            await client.WaitForAsync("PingResult");
            Assert.Equal(1, _server.Parts.Population.Everybody().Single().Belongings!.Count(Mask));
            await client.SayAsync("SteleRequest", WorldChannel,
                new WireWriter().Long(Stone).Short(1).Int(stele.Trials[0].Id).Short(1).Int(stele.Tiers[0].Choose[0].Id).ToArray());
            Assert.Equal(stone.Id, (await client.WaitForAsync("ElementChanges")).Long());
            Assert.Equal((Stone, true), Active(await client.WaitForAsync("SteleSheet")));

            // Whoever comes into the room later finds it awake.
            byte[] awake = new ElementState(stone.Id, 1) { Usable = true, Blocks = stone.Blocks, Direction = stone.Direction }.Pack();
            client.Heard.Clear();
            await _server.Parts.Scenery.ArriveAsync(_server.Parts.Population.Everybody().Single());
            await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
            await client.WaitForAsync("PingResult");
            Assert.Contains(client.Heard.ToList(), each => each.Name == FakeClient.HeardAs("ElementsAppear") && each.Body.AsSpan().IndexOf(awake) >= 0
                && each.Body.AsSpan().IndexOf(new WireWriter().Long(stone.Id).ToArray()) >= 0);
        }

        static (int, bool) Active(WireReader body)
        {
            var sheet = new ProtoReader(body.Raw(body.Left));
            return ((int)sheet.Number(1)!, sheet.Number(4) == 1);
        }
    }
}
