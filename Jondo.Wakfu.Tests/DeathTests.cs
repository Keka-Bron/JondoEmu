using System.Net;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Who loses a fight dies, and what is eaten and drunk.</summary>
public sealed class DeathTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int KenKo = 9247, Bandage = 20471, Chips = 3663, Power = 1210;

    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new();
    private WakfuServer _server = null!;
    private long _id;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        if (MapTests.Client is { } folder)
            _server.UseClient(folder);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private async Task<(FakeClient Client, WakfuConnection Side)> EnterAsync(int nation = 0, Place? at = null)
    {
        _id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], at ?? new Place(527, 8, 53, 0)) { IsNew = false, Nation = nation, Experience = Experience.Of(40) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(_id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettleAsync(client);
        return (client, _server.Parts.Population.Everybody().Single());
    }

    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    /// <summary>It goes against somebody near and gives up at once, which is losing.</summary>
    private async Task LoseAsync(FakeClient client, WakfuConnection side)
    {
        MonsterArea area = new(side.Character!.Place.World, side.Character.Place.X, side.Character.Place.Y, 6, 1, [Monster.All(MapTests.Client!).Values.First(kind => kind.MinLevel is > 0 and < 5).Id]);
        MonsterGroup group = (await _server.Parts.Population.Monsters!.BringAsync(area))[0];
        await client.SayAsync("FightWithActorRequest", WorldChannel, new WireWriter().Long(group.Monsters[0].Id).Bool(false).ToArray());
        await client.WaitForAsync("FightCreationEnd");
        await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
        await client.WaitForAsync("FightReport");
        await client.SayAsync("FightLeft", WorldChannel, []);
    }

    private static (byte State, short Kind, long Who, bool Revived) Read(WireReader dead) => (dead.Byte(), dead.Short(), dead.Long(), dead.Int() == 1 && dead.Bool());

    [Fact]
    public async Task Who_loses_lies_dead_until_it_goes_back_to_its_phoenix()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(nation: 31);
        using (client)
        {
            await LoseAsync(client, side);
            Assert.Equal((Occupation.Begins, Occupation.Dead, _id, true), Read(await client.WaitForAsync("Dead")));
            await client.SayAsync("RespawnRequest", WorldChannel, []);
            Assert.Equal((Occupation.Cancelled, Occupation.Dead, _id, false), Read(await client.WaitForAsync("Dead")));
            await SettleAsync(client);
            Assert.True(side.States.ContainsKey(DeathHandler.Weakness));
            Place back = side.Character!.Place;
            Assert.Equal(527, back.World);               // the statue of the world it was in is nearer than that of its nation
            Assert.InRange(Math.Abs(back.X - 9) + Math.Abs(back.Y - 12), 0, 6);

            // the weakness goes away by itself in a few minutes
            _clock.Advance(TimeSpan.FromSeconds(241));
            for (int left = 50; left > 0 && side.States.ContainsKey(DeathHandler.Weakness); left--)
                await Task.Delay(20);
            Assert.Empty(side.States);
        }
    }

    [Fact]
    public async Task Whoever_rode_rides_again_once_it_is_back_from_death()
    {
        if (MapTests.Client is not { } folder)
            return;
        int kind = new ItemBook(folder).Pets.First(pet => pet.Value.IsMount).Key;
        (FakeClient client, WakfuConnection side) = await EnterAsync(nation: 31);
        using (client)
        {
            side.Belongings!.Add(kind, 1, out _);
            long mount = side.Belongings.Bags.SelectMany(bag => side.Belongings.In(bag.Uid)).Single(item => item.Kind == kind).Uid;
            side.Builds!.Save(side.Builds.Current with { Worn = new Dictionary<int, long> { [(int)WornAt.Mount] = mount } });
            await client.SayAsync("RideRequest", WorldChannel, []);
            await client.WaitForAsync("RideBegins");
            await LoseAsync(client, side);
            await client.WaitForAsync("Dead");
            Assert.False(side.Rides);
            await client.SayAsync("RespawnRequest", WorldChannel, []);
            await client.WaitForAsync("RideBegins");
            Assert.True(side.Rides);
        }
    }

    [Fact]
    public async Task Whoever_dies_where_it_learns_to_play_stays_there()
    {
        if (MapTests.Client is null)
            return;
        Place start = new WakfuSettings().Start;
        (FakeClient client, WakfuConnection side) = await EnterAsync(at: start with { X = start.X - 4 });
        using (client)
        {
            await LoseAsync(client, side);
            await client.WaitForAsync("Dead");
            await client.SayAsync("RespawnRequest", WorldChannel, []);
            await client.WaitForAsync("Dead");
            await SettleAsync(client);
            Assert.Equal(start, side.Character!.Place);
        }
    }

    [Fact]
    public async Task A_drink_wakes_the_dead_and_a_bandage_takes_the_weakness_away()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync();
        using (client)
        {
            await client.SayAsync("ReviveRequest", WorldChannel, new WireWriter().Long(_id).ToArray());
            await LoseAsync(client, side);
            await client.WaitForAsync("Dead");
            await client.SayAsync("ReviveRequest", WorldChannel, new WireWriter().Long(_id).ToArray());
            await SettleAsync(client);                   // without the drink nothing happens
            await _server.Parts.Residents.GiveAsync(side, KenKo, 1);
            await _server.Parts.Residents.GiveAsync(side, Bandage, 2);
            await client.SayAsync("ReviveRequest", WorldChannel, new WireWriter().Long(_id).ToArray());
            Assert.Equal((Occupation.Cancelled, Occupation.Dead, _id, true), Read(await client.WaitForAsync("Dead")));
            await SettleAsync(client);
            Assert.Equal((0, 0), (side.Belongings!.Count(KenKo), side.States.Count));

            // dead again, and this time its phoenix leaves it weak
            await LoseAsync(client, side);
            await client.WaitForAsync("Dead");
            await client.SayAsync("RespawnRequest", WorldChannel, []);
            await client.WaitForAsync("Dead");
            await SettleAsync(client);
            Assert.True(side.States.ContainsKey(DeathHandler.Weakness));
            await client.SayAsync("AutoHealRequest", WorldChannel, new WireWriter().Long(_id).Bool(true).ToArray());
            await SettleAsync(client);
            Assert.Equal((1, 0), (side.Belongings.Count(Bandage), side.States.Count));
        }
    }

    [Fact]
    public async Task What_is_eaten_lasts_for_a_while_and_is_brought_to_the_fights()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync();
        using (client)
        {
            await _server.Parts.Residents.GiveAsync(side, Chips, 2);
            long uid = side.Belongings!.Bags.SelectMany(bag => side.Belongings.In(bag.Uid)).Single(item => item.Kind == Chips).Uid;
            await client.SayAsync("ItemEffectsRequest", WorldChannel, new WireWriter().Long(uid).Byte(0).ToArray());
            await client.WaitForAsync("WorldEffect");
            await SettleAsync(client);
            Assert.Equal(1, side.Belongings.Count(Chips));
            Assert.Equal(10, side.States[Power].Level);
            Assert.Contains(_server.Parts.Fights.Challengers!.Of(side.Character!, side).Passives, passive => passive is { Id: -Power, Level: 10 });
            _clock.Advance(TimeSpan.FromMinutes(16));
            for (int left = 50; left > 0 && !side.States.IsEmpty; left--)
                await Task.Delay(20);
            Assert.Empty(side.States);
        }
    }
}
