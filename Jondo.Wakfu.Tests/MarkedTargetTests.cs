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
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>Spells of players that go on from somebody they have marked or turned, with the rows of the client.</summary>
public sealed class MarkedTargetTests : IAsyncLifetime
{
    private const int Sram = 4, Fright = 4596, Sadida = 10, Voodoll = 926, Seed = 8137, TotemicRitual = 8140, IsTree = 8217;

    private readonly List<IToClient> _told = [];
    private TcpListener _door = null!;
    private TcpClient _far = null!;
    private WakfuConnection _player = null!;
    private SpellBook _book = null!;
    private FightSpells _spells = null!;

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

    private async Task<Fight?> BeginAsync(int breed, Func<Challenger>? foe = null)
    {
        if (MapTests.Client is not { } folder)
            return null;
        var place = new Place(1, 0, 0, 0);
        long known = 0;
        for (long step = 1L << 40; step > 0; step >>= 1)
            if (Experience.LevelAt(known + step) < 100)
                known += step;
        _book = new SpellBook(folder);
        var spells = _spells = new FightSpells(_book, Monster.All(folder));
        Challenger me = Challengers.From(folder).Of(new WakfuCharacter(1, 1, "Tester", breed, [1, 2], place) { Experience = known + 1 }, _player);
        me = me with { Initiative = 10_000 };
        var fight = new Fight(1, new Arena(place, null), [me],
            [foe?.Invoke() ?? new Challenger(-3, ActorKind.Monster, 1, 1, place with { X = 6 }) { Health = 1_000_000 }], new HandClock(), _ => Task.CompletedTask)
            { Lots = new Random(1), Overheard = _told.Add };
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        (fight.Fighters[0].Cell, fight.Fighters[1].Cell) = (new Cell(0, 0, 0), new Cell(0, 6, 0));
        return fight;
    }

    private FightSpell Spell(int id) => _spells.Of(_book.Spell(id)!, 100);

    [Fact]
    public async Task Fright_leaves_the_target_with_its_back_to_the_Sram()
    {
        if (await BeginAsync(Sram) is not { } fight)
            return;
        (Fighter sram, Fighter enemy) = (fight.Fighters[0], fight.Fighters[1]);
        (enemy.Cell, enemy.Direction) = (new Cell(1, 0, 0), Fight.Towards(new Cell(1, 0, 0), sram.Cell));
        fight.CastChecked(sram, Spell(Fright), enemy.Cell);
        Assert.Equal(Fight.Towards(sram.Cell, enemy.Cell), enemy.Direction);
    }

    /// <summary>
    /// An archmonster is turned like anybody else, turn after turn, whatever it does in its own and whatever weak points it has: only who cannot be moved is not (the
    /// spell's own condition), or who cannot be turned.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(30, 0, 0)]
    [InlineData(100, 1, 0)]
    [InlineData(0, 0, 11)]
    [InlineData(0, 0, 51)]
    public async Task Fright_turns_an_archmonster_each_time_unless_it_cannot_be_moved_or_turned(int weakPoints, int consumed, int property)
    {
        const int filholl = 4086, weakPoint = 3125, hasConsumed = 9131, turns = 25;
        if (await BeginAsync(Sram, () => _spells.Of(Monster.All(MapTests.Client!)[filholl], 28, -3, new Place(1, 6, 0, 0)) with { Health = 1_000_000, Strength = 1 }) is not { } fight)
            return;
        (Fighter sram, Fighter enemy) = (fight.Fighters[0], fight.Fighters[1]);
        if (property != 0)
            new SpellRun(fight, SpellRunTests.Spell(Does(EffectAction.Property, EffectTargets.InArea, property) with { Turns = new(-1, 0) })).Go(enemy, enemy.Cell);
        int turned = 0;
        for (int turn = 0; turn < turns; turn++)
        {
            sram.Cell = new Cell(enemy.Cell.X, enemy.Cell.Y - 1, 0);
            if (weakPoints > 0)
                new SpellRun(fight, _spells.Being(weakPoint, weakPoints)).Stand(enemy);
            if (consumed > 0)
                new SpellRun(fight, _spells.Being(hasConsumed, consumed)).Stand(sram);
            enemy.Direction = Fight.Towards(enemy.Cell, sram.Cell);
            fight.CastChecked(sram, Spell(Fright), enemy.Cell);
            turned += enemy.Direction == Fight.Towards(sram.Cell, enemy.Cell) ? 1 : 0;
            (enemy.ActionPoints, enemy.MovementPoints) = (10, 4);
            MonsterMind.Play(fight, enemy);
        }

        Assert.Equal(property == 0 ? turns : 0, turned);
    }

    /// <summary>The group that works the armor out turns to the Sadida for its health, and then goes back to the tree that the spell has marked.</summary>
    [Fact]
    public async Task The_ritual_of_the_Voodoll_on_a_tree_gives_armor_to_the_allies_around_it()
    {
        if (await BeginAsync(Sadida) is not { } fight)
            return;
        (Fighter sadida, Fighter enemy, Cell at) = (fight.Fighters[0], fight.Fighters[1], new Cell(0, 2, 0));
        fight.CastChecked(sadida, Spell(Voodoll), new Cell(1, 0, 0));
        Fighter doll = fight.Fighters.Single(each => each.Summoner == sadida);
        fight.CastChecked(sadida, Spell(Seed), at);
        fight.CastChecked(sadida, Spell(Seed), at);
        Fighter tree = fight.Fighters.Single(each => each.InState(IsTree) is not null);
        (sadida.Cell, enemy.Cell) = (new Cell(0, 1, 0), new Cell(0, 3, 0));
        fight.CastChecked(doll, Spell(TotemicRitual), tree.Cell);
        Assert.Equal((int)Math.Round(sadida.MostHealth * 0.05, MidpointRounding.AwayFromZero), sadida.Armor);
        Assert.Equal((0, 0, 0), (enemy.Armor, tree.Armor, doll.Armor));                               // an enemy, the tree itself, and one that is not beside it
        Assert.DoesNotContain(tree.Lasting, each => each.Effect.Id == 379685);                      // the mark goes with the cast
    }
}
