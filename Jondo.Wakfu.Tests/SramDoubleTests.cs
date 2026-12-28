using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The Sram takes its Double over in the middle of its own turn, with the spell of the client.</summary>
public sealed class SramDoubleTests : IAsyncLifetime
{
    private const int Sram = 4, Double = 4603, ItsKind = 3251;

    private readonly List<IToClient> _told = [];
    private TcpListener _door = null!;
    private TcpClient _far = null!;
    private WakfuConnection _player = null!;

    public async Task InitializeAsync()
    {
        _door = new TcpListener(IPAddress.Loopback, 0);
        _door.Start();
        _far = new TcpClient();
        Task<TcpClient> comes = _door.AcceptTcpClientAsync();
        await _far.ConnectAsync((IPEndPoint)_door.LocalEndpoint);
        _player = new WakfuConnection(await comes, ProtocolProfile.For("1.94.3"));
        _ = _far.GetStream().CopyToAsync(Stream.Null);
    }

    public Task DisposeAsync()
    {
        _far.Dispose();
        _door.Stop();
        return Task.CompletedTask;
    }

    private async Task PassAsync(Fight fight)
    {
        await fight.PassAsync(_player);
        for (int turns = 0; turns < 4; turns++)
            await fight.ShownAsync(_player);
    }

    [Fact]
    public async Task The_Sram_goes_on_with_its_turn_once_its_Double_has_played()
    {
        if (MapTests.Client is not { } folder)
            return;
        var place = new Place(1, 0, 0, 0);
        long known = 0;
        for (long step = 1L << 40; step > 0; step >>= 1)
            if (Experience.LevelAt(known + step) < 100)
                known += step;
        var spells = new FightSpells(new SpellBook(folder), Monster.All(folder));
        Challenger me = Challengers.From(folder).Of(new WakfuCharacter(1, 1, "Tester", Sram, [1, 2], place) { Experience = known + 1 }, _player);
        me = me with { Initiative = 10_000 };
        var fight = new Fight(1, new Arena(place, null), [me],
            [new Challenger(-3, ActorKind.Monster, 1, 1, place with { X = 6 }) { Health = 1_000_000 }], new HandClock(), _ => Task.CompletedTask)
            { Lots = new Random(1), Overheard = _told.Add };
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        Fighter sram = fight.Fighters[0];
        (sram.Cell, fight.Fighters[1].Cell) = (new Cell(0, 0, 0), new Cell(0, 6, 0));
        long uid = sram.Castable.Single(spell => spell.Id == Double).Uid;

        await fight.CastAsync(_player, uid, new Cell(1, 0, 0));
        Fighter its = fight.Fighters.Single(each => each.Summoner == sram);
        Assert.Equal(ItsKind, its.Who.Breed);
        await PassAsync(fight);
        Assert.Equal(its, fight.Current);
        await PassAsync(fight);

        Assert.Equal((sram, 2), (fight.Current, fight.Round));
        sram.ActionPoints -= 2;
        (int points, int most) = (sram.ActionPoints, sram.MostActionPoints);
        Assert.True(points < most);
        await fight.CastAsync(_player, uid, sram.Cell);                  // with its Double there it is cast on itself
        Assert.Contains(_told.OfType<EffectExecution>(), each => each.Kind == EffectAction.OneMoreTurn && each.TargetId == sram.Id && each.CasterId == its.Id);
        await PassAsync(fight);
        Assert.Equal((its, 2), (fight.Current, fight.Round));
        await PassAsync(fight);
        Assert.Equal((sram, 2), (fight.Current, fight.Round));           // the same turn, with what it had left
        Assert.Equal(points, sram.ActionPoints);
        Assert.DoesNotContain(sram.Lasting, each => each.Effect.Action == EffectAction.QuietTurn);
        await PassAsync(fight);
        Assert.Equal((sram, 3), (fight.Current, fight.Round));           // and the next round goes as always
        Assert.Equal(most, sram.ActionPoints);
        await PassAsync(fight);
        Assert.Equal((its, 3), (fight.Current, fight.Round));
        await PassAsync(fight);
        Assert.Equal((sram, 4), (fight.Current, fight.Round));
    }
}
