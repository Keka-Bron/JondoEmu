using System.Reflection;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Nations;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What the laws of a nation say of those who fight and trade in its land, by the rules of the client.</summary>
public sealed class LawTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Amakna = 30, Bonta = 31;
    private const long Pacifism = 8, Partycrasher = 15, Dishonor = 17, Brutish = 19, BrutusBlow = 20, Barter = 24, ImportExport = 25, Collaboration = 26;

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

    private static Place LandOf(int nation)
    {
        string folder = MapTests.Client!;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var territories = new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds));
        return territories.All.Where(each => each.Protector.Nation == nation).SelectMany(each => territories.Of(each.World).Where(one => one.Protector.Id == each.Protector.Id)).First().Ground[0];
    }

    private void Rule(int nation, params long[] laws) => _store.Storage.Nations.SetLaws(nation, laws, DateTimeOffset.UtcNow);

    private async Task<(FakeClient Client, long Id)> EnterAsync(string login, string name, Place at, int nation, int land, int score)
    {
        long id = _store.Add(new WakfuCharacter(0, login.Length, name, 8, [1, 2], at) { IsNew = false, Nation = nation })!.Id;
        _store.Storage.Nations.AddScore(id, land, score);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
        return (client, id);
    }

    /// <summary>Waits, with patience, for somebody to have so many points in a nation.</summary>
    private async Task OwesAsync(int expected, long id, int nation)
    {
        int Now() => _store.Storage.Nations.ScoresOf(id).GetValueOrDefault(nation);
        for (int left = 600; left > 0 && Now() != expected; left--)
            await Task.Delay(50);
        Assert.Equal(expected, Now());
    }

    private static byte[] Attack(long whom) => new WireWriter().Long(whom).Int(0).Int(0).Short(0).Bool(false).ToArray();
    private static byte[] Duel(long whom, Place at) => new WireWriter().Long(whom).Int(at.X).Int(at.Y).Short(at.Altitude).Bool(false).Byte(DuelRequest.Friendly).ToArray();
    private static byte[] Yes(long to) => new WireWriter().Long(to).Bool(true).Bool(false).ToArray();

    [Fact]
    public void Somebody_looks_after_every_law_of_the_client()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyList<NationLaw> laws = NationLaw.All(folder);
        Assert.Equal(18, laws.Count);
        Assert.All(laws, law => Assert.True(Enum.IsDefined(law.Kind), $"law {law.Id} of kind {(int)law.Kind}"));
        Assert.Equal([(36, 0), (37, 1)], laws.Where(law => law.Way is not null).Select(law => (law.Id, law.Way!.Value)).Order());
    }

    /// <summary>The client has the points that each rank takes, and tells whoever has no longer as many that it is out of the government.</summary>
    [Fact]
    public async Task Who_has_not_the_points_of_its_rank_is_not_in_the_government()
    {
        if (MapTests.Client is null)
            return;
        const int nation = 31;
        IWakfuNations nations = _store.Storage.Nations;
        Place place = LandOf(nation);
        (FakeClient first, long governor) = await EnterAsync("one", "Belnador", place, nation, nation, 1010);
        (FakeClient second, long deputy) = await EnterAsync("other", "Selmaris", place, nation, nation, 999);
        using (first)
        using (second)
        {
            WakfuConnection On(long id) => _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            Task LoseAsync(long id, int points) => _server.Parts.Nations.ScoreAsync(On(id), nation, -points);
            async Task<int> NamedAsync()
            {
                byte[] name = "Selmaris"u8.ToArray();
                await first.SayAsync("NameMinisterRequest", WorldChannel, new WireWriter().Long(Minister.Deputy).Int(name.Length).Raw(name).ToArray());
                WireReader answer = await first.WaitForAsync("MinisterNamed");
                answer.Long();
                return answer.Int();
            }

            nations.Govern(nation, new InOffice(governor, DateTimeOffset.UtcNow, "", 0));
            Assert.Equal(MinisterNamed.NotEnough, await NamedAsync());

            nations.AddScore(deputy, nation, 6);
            nations.Appoint(nation, Minister.Deputy, deputy);
            await LoseAsync(deputy, 5);
            Assert.Equal(deputy, nations.Ministers(nation)[Minister.Deputy]);
            await LoseAsync(deputy, 1);
            Assert.Empty(nations.Ministers(nation));
            WireReader gone = await first.WaitForAsync("MinisterGone");
            Assert.Equal((deputy, Minister.Deputy), (gone.Long(), gone.Long()));

            nations.Appoint(nation, Minister.Marshal, deputy);
            await LoseAsync(deputy, 899);
            Assert.Equal(deputy, nations.Ministers(nation)[Minister.Marshal]);
            await LoseAsync(governor, 10);
            Assert.Equal(governor, nations.Governor(nation)?.CharacterId);
            await LoseAsync(governor, 1);
            Assert.Null(nations.Governor(nation));
            Assert.Empty(nations.Ministers(nation));
        }
    }

    /// <summary>Nobody wants monsters in the capitals, and their land is of their nation all the same: an outlaw can be attacked there.</summary>
    [Fact]
    public async Task The_capitals_are_of_their_nations()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Protector> keepers = Protector.All(folder).Where(each => each.Monsters.Count == 0 && each.Nation != 0).GroupBy(each => each.Zone).ToDictionary(same => same.Key, same => same.MaxBy(each => each.Id)!);
        (Protector Keeper, Place Ground)[] capitals = [.. new (int Nation, long World)[] { (30, 1134), (31, 1136), (32, 1137), (33, 1135) }.Select(city => Territory.All(folder)
            .Where(land => land.World == city.World && keepers.TryGetValue(land.Id, out Protector? keeper) && keeper.Nation == city.Nation)
            .Select(land => (keepers[land.Id], land.Squares.Select(at => maps.Nearest(land.World, at.X * MapBlock.Side + MapBlock.Side / 2, at.Y * MapBlock.Side + MapBlock.Side / 2)).OfType<Place>().First(land.Has))).First())];
        Assert.All(capitals, city => Assert.Equal(city.Keeper.Nation, _server.Parts.Nations.NationAt(city.Ground)));

        Place square = capitals.Single(city => city.Keeper.Nation == Bonta).Ground;
        (FakeClient citizen, _) = await EnterAsync("one", "Belnador", square, Bonta, Bonta, 200);
        (FakeClient outlaw, long wanted) = await EnterAsync("other", "Selmaris", square, Amakna, Bonta, -200);
        using (citizen)
        using (outlaw)
        {
            await citizen.SayAsync("FightAttackRequest", WorldChannel, Attack(wanted));
            await outlaw.WaitForAsync("FightCreationEnd");
        }
    }

    [Fact]
    public async Task To_ask_for_a_duel_or_to_lose_one_may_be_against_the_law()
    {
        if (MapTests.Client is null)
            return;
        foreach (var (nation, law, asker, loser) in new[] { (Amakna, Pacifism, 188, 200), (Bonta, Dishonor, 200, 188) })
        {
            Rule(nation, law);
            Place land = LandOf(nation);
            (FakeClient one, long first) = await EnterAsync("one", $"Belnador{(char)('a' + nation - 30)}", land, Bonta, nation, 200);
            (FakeClient other, long second) = await EnterAsync("other", $"Selmaris{(char)('a' + nation - 30)}", land, Amakna, nation, 200);
            using (one)
            using (other)
            {
                await one.SayAsync("DuelRequest", WorldChannel, Duel(second, land));
                await other.WaitForAsync("DuelInvitation");
                await other.SayAsync("FightRequestAnswer", WorldChannel, Yes(first));
                await other.WaitForAsync("FightCreationEnd");
                await other.SayAsync("FightGiveUpRequest", WorldChannel, []);
                await other.WaitForAsync("FightReport");
                await one.WaitForAsync("FightReport");
                await OwesAsync(asker, first, nation);
                await OwesAsync(loser, second, nation);
            }
        }
    }

    [Fact]
    public async Task To_join_uninvited_to_kill_a_friend_and_to_lose_what_one_began_are_against_the_law()
    {
        if (MapTests.Client is null)
            return;
        Rule(Bonta, Partycrasher, Brutish, BrutusBlow);
        Place land = LandOf(Bonta);
        (FakeClient citizen, long began) = await EnterAsync("one", "Belnador", land, Bonta, Bonta, 200);
        (FakeClient outlaw, long wanted) = await EnterAsync("other", "Selmaris", land, Amakna, Bonta, -200);
        (FakeClient third, long joined) = await EnterAsync("another", "Quenaris", land, Bonta, Bonta, 100);
        using (citizen)
        using (outlaw)
        using (third)
        {
            await citizen.SayAsync("FightAttackRequest", WorldChannel, Attack(wanted));
            await citizen.WaitForAsync("FightCreationEnd");
            await third.SayAsync("FightWithActorRequest", WorldChannel, new WireWriter().Long(began).Bool(false).ToArray());
            await third.WaitForAsync("FightCreationEnd");
            await OwesAsync(89, joined, Bonta);              // the fight is open to anybody, but it is not of the group

            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var going = (System.Collections.IDictionary)typeof(FightHandler).GetField("_going", any)!.GetValue(_server.Parts.Fights)!;
            Fight fight = Assert.Single(going.Values.Cast<Fight>());
            await (Task)typeof(Fight).GetMethod("DoAsync", any)!.Invoke(fight, [(Action)(() =>
            {
                Fighter killer = fight.Fighters.First(each => each.Id == began), friend = fight.Fighters.First(each => each.Id == joined);
                friend.Fall();
                typeof(Fight).GetMethod("Dies", any)!.Invoke(fight, [killer, friend, false]);
            })])!;
            await citizen.SayAsync("FightGiveUpRequest", WorldChannel, []);
            await citizen.WaitForAsync("FightReport");
            await OwesAsync(177, began, Bonta);              // 200, less 10 and 2 for the fight, and less 10 and 1 for the friend
            await OwesAsync(89, joined, Bonta);              // it has lost too, but did not begin it
        }
    }

    [Fact]
    public async Task Trade_goes_by_the_law_of_the_land()
    {
        if (MapTests.Client is null)
            return;
        Rule(Amakna, ImportExport, Collaboration);
        Rule(Bonta, Barter);
        Place land = LandOf(Amakna);
        (FakeClient one, long first) = await EnterAsync("one", "Belnador", land, Bonta, Amakna, 200);
        (FakeClient other, long second) = await EnterAsync("other", "Selmaris", land, Bonta, Amakna, -200);
        using (one)
        using (other)
        {
            WakfuConnection Of(long id) => _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            await _server.Parts.Nations.TradeAsync(Of(first), Of(second));
            await OwesAsync(200 - 12 - 35, first, Amakna);   // with a foreigner there, 10 and 1 %, who is an outlaw too, 30 and 3 % of the 188 left
            await OwesAsync(-210, second, Amakna);           // with a foreigner; nothing in hundredths of what is owed
            Assert.Equal(0, _store.Storage.Nations.ScoresOf(first).GetValueOrDefault(Bonta));     // its own nation has no say there
        }
    }
}
