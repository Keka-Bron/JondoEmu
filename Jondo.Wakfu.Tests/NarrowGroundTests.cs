using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Monsters that are attacked outdoors where the ground is too narrow for a fair one.</summary>
public sealed class NarrowGroundTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    /// <summary>An islet of Astrub with fewer than forty cells.</summary>
    private static readonly Place Mine = new(527, -187, -217, -3), Its = new(527, -188, -217, -3);

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, new HandClock());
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
    public async Task The_fight_begins_on_the_ground_there_is()
    {
        if (MapTests.Client is not { } folder)
            return;
        // It is as narrow as that from both sides.
        var maps = new WorldMaps(folder);
        Assert.InRange(Arena.InTheOpen(Mine, Its, 1, maps)!.Count, 12, 49);
        Assert.InRange(Arena.InTheOpen(Its, Mine, 1, maps)!.Count, 12, 49);

        Fight fight = await AttackedAsync(Mine, Its);
        Assert.True(fight.Arena.Outdoor);
        Assert.True(fight.Arena.Holds(Mine) && fight.Arena.Holds(Its));
    }

    /// <summary>From a doorstep of Astrub, and under a low arch of a city, which one can step off but not onto; against whom is in the street, and the other way round.</summary>
    [Theory]
    [InlineData(527, -3, 6, 0, -5, 9, 0)]
    [InlineData(527, -5, 9, 0, -3, 6, 0)]
    [InlineData(527, 1, 54, 0, 1, 54, 0)]
    [InlineData(1134, -17, -13, 1, -15, -13, 0)]
    public async Task Whoever_stands_where_there_is_no_ground_fights_beside_it(long world, int x, int y, short altitude, int itsX, int itsY, short itsAltitude)
    {
        if (MapTests.Client is null)
            return;
        Fight fight = await AttackedAsync(new Place(world, x, y, altitude), new Place(world, itsX, itsY, itsAltitude));
        Assert.True(fight.Arena.Outdoor && fight.Arena.Count >= 50);
        Assert.All(fight.Fighters, each => Assert.Equal(each.Cell, fight.Arena.At(each.Cell.X, each.Cell.Y)));
        Assert.All(fight.Fighters, each => Assert.False(fight.Arena.IsEdge(each.Cell)));
    }

    /// <summary>Somebody comes in at a place and attacks some monsters of the wild that are at another.</summary>
    private async Task<Fight> AttackedAsync(Place mine, Place its)
    {
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], mine) { IsNew = false, Experience = Experience.Of(50) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient own = client;
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
        WakfuConnection me = _server.Parts.Population.Everybody().Single();
        MonsterGroup group = _server.Parts.Population.Monsters!.In(Mine.World)
            .First(each => each is { Fighting: false, After: null, Area: { Dungeon: 0, Placement: null, Staged: false, Ally: 0, When: "" } } && each.Ordeal == default);
        foreach (WorldMonster monster in group.Monsters)
            monster.Place = its;
        await _server.Parts.Fights.AttackAsync(me, group.Monsters[0].Id);

        Fight fight = _server.Parts.Fights.Of(me)!;
        Assert.NotNull(fight);
        Assert.Equal(1 + group.Monsters.Count, fight.Fighters.Select(each => each.Cell).Distinct().Count());
        return fight;
    }
}
