using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Monsters that are attacked outdoors where the way is too narrow for the ground to be given a shape.</summary>
public sealed class NarrowGroundTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    /// <summary>A nook of Astrub with fewer than forty cells.</summary>
    private static readonly Place Mine = new(527, 43, -63, 0), Its = new(527, 44, -63, 0);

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
        Assert.False(Arena.Between(Mine, Its, maps).ShapeOutdoor(Mine, Its, 1));
        Assert.False(Arena.Between(Its, Mine, maps).ShapeOutdoor(Its, Mine, 1));

        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], Mine) { IsNew = false, Experience = Experience.Of(50) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient own = client;
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
        WakfuConnection me = _server.Parts.Population.Everybody().Single();
        MonsterGroup group = _server.Parts.Population.Monsters!.In(Its.World)
            .First(each => each is { Fighting: false, After: null, Area: { Dungeon: 0, Placement: null, Staged: false, Ally: 0, When: "" } } && each.Ordeal == default);
        foreach (WorldMonster monster in group.Monsters)
            monster.Place = Its;
        await _server.Parts.Fights.AttackAsync(me, group.Monsters[0].Id);

        Fight fight = _server.Parts.Fights.Of(me)!;
        Assert.NotNull(fight);
        Assert.False(fight.Arena.Outdoor);
        Assert.True(fight.Arena.Holds(Mine) && fight.Arena.Holds(Its));
        Assert.Equal(1 + group.Monsters.Count, fight.Fighters.Select(each => each.Cell).Distinct().Count());
    }
}
