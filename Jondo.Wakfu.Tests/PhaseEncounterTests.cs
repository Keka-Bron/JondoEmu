using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class PhaseEncounterTests
{
    private static readonly SpellEffect Call = Does(EffectAction.Summon, EffectTargets.InArea, 23);

    internal static async Task<TcpClient> ConnectAsync(TcpClient peer)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        await peer.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        return await listener.AcceptTcpClientAsync();
    }

    /// <summary>Ends a turn, and shows it as the client does: until then no other begins.</summary>
    private static async Task PassAsync(Fight fight, WakfuConnection client)
    {
        await fight.PassAsync(client);
        for (int i = 0; i < 8; i++)
            await fight.ShownAsync(client);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_turn_waits_for_whoever_is_still_falling_in_the_one_before(bool falls, bool normalDamage)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3"));
        var (_, monster, _, player) = Party();
        var foe = monster.Who with { MovementPoints = 0 };
        var clock = new HandClock();
        List<IToClient> told = [];
        var fight = new Fight(1, new Arena(player.Who.Place, null), [player.Who with { Client = client, Initiative = 100 }],
            [foe, foe with { Id = foe.Id - 1 }], clock, _ => Task.CompletedTask) { Overheard = told.Add, Burying = TimeSpan.FromSeconds(1) };
        await fight.StartAsync();
        await fight.ReadyAsync(client, true);
        if (normalDamage)
        {
            var attacker = fight.Fighters[0];
            var victim = fight.Fighters[^1];
            fight.Hurt(attacker, victim, Does(EffectKind.FireDamage, Enemy, 999), 999, new Happening(new HashSet<int>(), attacker, victim));
            Assert.False(victim.Alive);
        }
        else if (falls)
            fight.Kill(fight.Fighters[0], fight.Fighters[^1], Does(EffectAction.KnockOut, Enemy));
        told.Clear();
        await PassAsync(fight, client);
        Assert.Equal(falls, !told.OfType<FighterTurnReady>().Any());
        Assert.Empty(told.OfType<FightTimelineNow>());
        if (falls)
        {
            await clock.UntilAsync(Task.Run(async () =>
            {
                while (!told.ToArray().OfType<FighterTurnReady>().Any())
                    await Task.Delay(10);
                return true;
            }), TimeSpan.FromSeconds(1));
            FightTimelineNow refresh = Assert.Single(told.OfType<FightTimelineNow>());
            Assert.True(refresh.Timeline.Between);
            Assert.Equal(0, refresh.Timeline.TurnEnds);
            Assert.DoesNotContain(refresh.Timeline.Order, entry => entry.Id == fight.Fighters[^1].Id);
            Assert.True(told.IndexOf(refresh) < told.FindIndex(message => message is FighterTurnReady), string.Join(", ", told.Select(x => x.GetType().Name)));
        }
    }

    [Fact]
    public async Task A_client_that_never_shows_the_turn_does_not_hurry_whoever_is_falling()
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3"));
        var (_, monster, _, player) = Party();
        var foe = monster.Who with { MovementPoints = 0 };
        var clock = new HandClock();
        List<IToClient> told = [];
        var fight = new Fight(1, new Arena(player.Who.Place, null), [player.Who with { Client = client, Initiative = 100 }],
            [foe, foe with { Id = foe.Id - 1 }], clock, _ => Task.CompletedTask) { Overheard = told.Add, Burying = TimeSpan.FromSeconds(1) };
        await fight.StartAsync();
        await fight.ReadyAsync(client, true);
        fight.Kill(fight.Fighters[0], fight.Fighters[^1], Does(EffectAction.KnockOut, Enemy));
        told.Clear();
        await fight.PassAsync(client);                   // and it never says that it has shown it
        await clock.UntilAsync(Task.Run(async () =>
        {
            while (!told.ToArray().OfType<FighterTurnReady>().Any())
                await Task.Delay(10);
            return true;
        }), TimeSpan.FromSeconds(1));
        Assert.InRange(told.FindIndex(message => message is FightTimelineNow), 0, told.FindIndex(message => message is FighterTurnReady));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_carrier_can_revive_on_death_but_cannot_reverse_surrender(bool alone, bool surrender)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        using var otherPeer = new TcpClient();
        using var otherSocket = await ConnectAsync(otherPeer);
        var profile = ProtocolProfile.For("1.94.3");
        var owner = new WakfuConnection(socket, profile);
        var other = new WakfuConnection(otherSocket, profile);
        var (_, monster, _, player) = Party();
        var first = player.Who with { Client = owner, Initiative = 100 };
        var second = first with { Id = 2, Client = other, Initiative = 50 };
        List<IToClient> told = [];
        var fight = new Fight(1, new Arena(first.Place, null), alone ? [first] : [first, second],
            [monster.Who with { MovementPoints = 0 }], new HandClock(), _ => Task.CompletedTask) { Overheard = told.Add };
        await fight.StartAsync();
        await fight.ReadyAsync(owner, true);
        if (!alone)
            await fight.ReadyAsync(other, true);
        var carrier = fight.Fighters[0];
        var passenger = fight.Fighters[1];
        Assert.Same(carrier, fight.Current);
        var revive = RoundEncounterTests.Listen(FightEvent.Death) with
        {
            Action = EffectAction.Raise, Listens = TriggerListener.Target, Times = new(1, 0),
        };
        new SpellRun(fight, Spell(revive)).Stand(carrier);
        Assert.True(fight.Carry(carrier, passenger, Does(EffectAction.Carry, EffectTargets.InArea)));
        if (!surrender)
        {
            fight.Kill(fight.Fighters[^1], carrier, Does(EffectAction.KnockOut, Enemy));
            Assert.True(carrier.Alive);
            Assert.False(fight.IsOutOfPlay(carrier));
            Assert.Single(told.OfType<FighterBack>());
            return;
        }
        await fight.LeaveAsync(owner);
        Assert.False(carrier.Alive);
        Assert.True(fight.IsOutOfPlay(carrier));
        Assert.Null(passenger.CarriedBy);
        Assert.Same(passenger, fight.StandingAt(carrier.Cell));
        Assert.False(Assert.Single(told.OfType<FighterDeath>(), entry => entry.FighterId == carrier.Id).CanBeRaised);
        Assert.Empty(told.OfType<FighterBack>());
        Assert.Equal(alone, fight.Over);
        if (!alone)
        {
            Assert.True(carrier.Gone);
            for (int i = 0; i < 4; i++)
                await fight.ShownAsync(other);
            Assert.Same(passenger, fight.Current);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_connection_with_fighters_on_both_sides_receives_and_acknowledges_each_turn_once(bool split, bool ownerFirst)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        using var otherPeer = new TcpClient();
        using var otherSocket = await ConnectAsync(otherPeer);
        using var spectatorPeer = new TcpClient();
        using var spectatorSocket = await ConnectAsync(spectatorPeer);
        var profile = ProtocolProfile.For("1.94.3");
        var owner = new WakfuConnection(socket, profile);
        var rival = new WakfuConnection(otherSocket, profile);
        var spectator = new WakfuConnection(spectatorSocket, profile);
        var (_, _, _, player) = Party();
        var first = player.Who with { Client = owner, Initiative = 100 };
        var hero = first with { Id = 2, Initiative = 10, Hero = new Server.Characters.WakfuCharacter(2, 1, "Hero", 1, [1, 2], first.Place) };
        var enemy = first with { Id = 3, Client = rival, Initiative = 50 };
        var fight = new Fight(1, new Arena(first.Place, null), [first, hero], [enemy], new HandClock(), _ => Task.CompletedTask);
        await fight.StartAsync();
        await fight.ReadyAsync(owner, true);
        await fight.ReadyAsync(rival, true);
        Assert.Equal(first.Id, fight.Current?.Id);
        await fight.LookAsync(spectator, true);
        await fight.WatchAsync(spectator);
        if (split)
            fight.ChangeSide(fight.Fighters[2], fight.Fighters[1], Does(EffectAction.ChangeSide, Enemy), 1, 2, null);
        await fight.PassAsync(owner);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        foreach (var (connection, reader) in new[] { (owner, peer), (rival, otherPeer), (spectator, spectatorPeer) })
        {
            await connection.SendAsync(new PlayedTime(TimeSpan.Zero));
            int ends = 0;
            while (await Frames.ReadFromServerAsync(reader.GetStream(), timeout.Token) is { } frame && frame.Opcode != profile.ToClient["PlayedTime"])
                if (frame.Opcode == profile.ToClient["FighterTurnEnd"])
                    ends++;
            Assert.Equal(1, ends);
        }
        await fight.ShownAsync(ownerFirst ? owner : rival);
        Assert.Equal(first.Id, fight.Current?.Id);
        await fight.ShownAsync(ownerFirst ? rival : owner);
        Assert.Equal(enemy.Id, fight.Current?.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Placement_keeps_departed_ids_out_of_new_rosters(bool repeat)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        using var otherPeer = new TcpClient();
        using var otherSocket = await ConnectAsync(otherPeer);
        using var nextPeer = new TcpClient();
        using var nextSocket = await ConnectAsync(nextPeer);
        var profile = ProtocolProfile.For("1.94.3");
        var leader = new WakfuConnection(socket, profile);
        var ally = new WakfuConnection(otherSocket, profile);
        var newcomer = new WakfuConnection(nextSocket, profile);
        var (_, monster, _, player) = Party();
        var first = player.Who with { Client = leader };
        var second = player.Who with { Id = 2, Client = ally };
        List<IToClient> told = [];
        var fight = new Fight(1, new Arena(first.Place, null), [first, second], [monster.Who],
            new HandClock(), _ => Task.CompletedTask) { Overheard = told.Add };
        await fight.StartAsync();
        Assert.NotNull(await fight.LeaveAsync(leader));
        told.Clear();
        await fight.LookAsync(newcomer, true);
        var joining = player.Who with { Id = repeat ? first.Id : 3, Client = newcomer };
        int result = await fight.JoinAsync(joining, second.Id, _ => true);
        if (repeat)
        {
            Assert.NotEqual(0, result);
            Assert.Single(fight.Fighters, fighter => fighter.Id == first.Id);
            return;
        }

        Assert.Equal(0, result);
        var creation = Assert.Single(told.OfType<FightCreation>());
        Assert.DoesNotContain(creation.Members, member => member.Id == first.Id);
        Assert.Equal(second.Id, creation.AttackerId);
        Assert.Equal(second.Id, Assert.Single(told.OfType<OutsideFight>()).AttackerId);
        Assert.DoesNotContain(told.OfType<FighterReady>(), ready => ready.FighterId == first.Id);
        Assert.Equal(new[] { 1, 2, 3 }, creation.Ground.Standing.Select(each => each.Slot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Placement_changes_wait_for_the_new_connection_to_finish_loading(bool ready)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        using var otherPeer = new TcpClient();
        using var otherSocket = await ConnectAsync(otherPeer);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3"));
        var returning = new WakfuConnection(otherSocket, ProtocolProfile.For("1.94.3"));
        var (_, monster, _, player) = Party();
        var first = player.Who with { Client = client, Initiative = 100 };
        var fight = new Fight(1, new Arena(first.Place, null), [first], [monster.Who with { MovementPoints = 0 }],
            new HandClock(), _ => Task.CompletedTask);
        await fight.StartAsync();
        await fight.HandAsync(client, returning);
        var fighter = fight.FighterOf(returning)!;
        Cell start = fighter.Cell;
        Cell target = fight.Arena.Nearest(start).First(cell => fight.Arena.SideOf(cell) == fighter.Team && fight.IsFree(cell));
        Task ChangeAsync() => ready ? fight.ReadyAsync(returning, true) : fight.PlaceAsync(returning, first.Id, target);

        await ChangeAsync();
        Assert.True(fight.IsPlacing);
        Assert.False(fighter.Ready);
        Assert.Equal(start, fighter.Cell);
        await fight.ReturnAsync(returning);
        await ChangeAsync();
        Assert.Equal(!ready, fight.IsPlacing);
        Assert.Equal(ready ? start : target, fighter.Cell);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_turn_cannot_be_passed_until_the_returning_player_is_present(bool reconnect)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        using var otherPeer = new TcpClient();
        using var otherSocket = await ConnectAsync(otherPeer);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3"));
        var returning = reconnect ? new WakfuConnection(otherSocket, ProtocolProfile.For("1.94.3")) : client;
        var (_, monster, _, player) = Party();
        var first = player.Who with { Client = client, Initiative = 100 };
        var fight = new Fight(1, new Arena(first.Place, null), [first], [monster.Who with { MovementPoints = 0 }],
            new HandClock(), _ => Task.CompletedTask);
        await fight.StartAsync();
        await fight.ReadyAsync(client, true);
        Assert.Equal(first.Id, fight.Current!.Id);
        await fight.DropAsync(client);
        if (reconnect)
            await fight.HandAsync(client, returning);
        Cell start = fight.Current.Cell;
        Cell target = fight.Arena.Around(start).First(cell => fight.IsFree(cell));
        await fight.WalkAsync(returning, [target]);
        Assert.Equal(start, fight.Current.Cell);
        await fight.PassAsync(returning);
        Assert.Equal(1, fight.Round);
        await fight.ReturnAsync(returning);
        await fight.WalkAsync(returning, [target]);
        Assert.Equal(target, fight.Current.Cell);
        await fight.PassAsync(returning);
        await fight.ShownAsync(returning);
        await fight.ShownAsync(returning);
        Assert.Equal(2, fight.Round);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_player_knocked_out_during_a_wave_change_can_take_turns_after_reviving(bool played)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3"));
        var (_, monster, _, player) = Party();
        var first = player.Who with { Client = client, Initiative = 100 };
        var second = first with { Id = 2, Initiative = 50 };
        var enemy = monster.Who with { MovementPoints = 0 };
        var fight = new Fight(1, new Arena(first.Place, null), [first, second], [enemy],
            new HandClock(), _ => Task.CompletedTask)
        {
            NextWave = wave => wave == 2 ? [enemy with { Id = -3 }] : [],
            Lots = new Random(1),
        };
        await fight.StartAsync();
        await fight.ReadyAsync(client, true);
        if (played)
            await PassAsync(fight, client);
        Fighter survivor = fight.Fighters[played ? 1 : 0], down = fight.Fighters[played ? 0 : 1], foe = fight.Fighters[2];
        Assert.Same(survivor, fight.Current);
        down.Cell = fight.Arena.Around(survivor.Cell).First(cell => fight.IsFree(cell));
        fight.Kill(foe, down, Does(EffectAction.KnockOut, Enemy));
        fight.Kill(survivor, foe, Does(EffectAction.Kill, Enemy));
        await PassAsync(fight, client);
        Assert.Equal(2, fight.Wave);
        Assert.Same(survivor, fight.Current);
        Assert.Equal(20, fight.Rise(survivor, down, Does(EffectAction.Raise, Enemy), 20));
        await PassAsync(fight, client);
        Assert.Same(down, fight.Current);
        Assert.Single(fight.Order, fighter => fighter == down);
    }

    [Fact]
    public async Task What_counts_the_turns_of_somebody_who_falls_lasts_as_many_rounds()
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3"));
        var (_, monster, _, player) = Party();
        var first = player.Who with { Client = client, Initiative = 100 };
        List<IToClient> told = [];
        var fight = new Fight(1, new Arena(first.Place, null), [first, first with { Id = 2, Initiative = 50 }], [monster.Who with { MovementPoints = 0, Spells = [] }],
            new HandClock(), _ => Task.CompletedTask) { Overheard = told.Add };
        await fight.StartAsync();
        await fight.ReadyAsync(client, true);
        Fighter giver = fight.Fighters[0], friend = fight.Fighters[1], foe = fight.Fighters[2];
        SpellEffect gift = Does(EffectAction.MovementPointsBoost, EffectTargets.Anybody, 2) with { Turns = new PerLevel(3, 0), CountsCasterTurns = true };
        new SpellRun(fight, Spell(gift)).Go(giver, friend.Cell);
        await PassAsync(fight, client);                  // the turn it was given in is one of the three
        Assert.Same(friend, fight.Current);
        fight.Kill(foe, giver, Does(EffectAction.KnockOut, Enemy));
        Assert.Single(friend.Lasting);
        var waits = Assert.Single(told.OfType<FightRound>().Last().Timeline.Waiting.DefaultIfEmpty());
        Assert.Equal(default, waits);
        await PassAsync(fight, client);
        Assert.Single(friend.Lasting);                   // the second one
        waits = Assert.Single(told.OfType<FightRound>().Last().Timeline.Waiting);
        Assert.Equal((giver.Id, 0), (waits.Id, waits.Place));
        await PassAsync(fight, client);
        Assert.Single(friend.Lasting);                   // and the third
        await PassAsync(fight, client);
        Assert.Empty(friend.Lasting);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_speed_bonus_closes_only_a_lost_turn_in_an_ongoing_fight(bool lethal, bool ally)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3"));
        var (_, monster, _, player) = Party();
        var first = player.Who with { Client = client, Initiative = 100 };
        var second = first with { Id = 2, Initiative = 50 };
        var enemy = monster.Who with { Properties = [FightProperty.HasNoTurns] };
        List<IToClient> told = [];
        var fight = new Fight(1, new Arena(first.Place, null), ally ? [first, second] : [first], [enemy],
            new HandClock(), _ => Task.CompletedTask)
        {
            Overheard = told.Add, Bonuses = [7],
            BonusOf = (_, _) => Spell(Does(EffectKind.FireDamage, EffectTargets.Caster, lethal ? 500 : 1)),
        };
        await fight.StartAsync();
        await fight.ReadyAsync(client, true);
        for (int i = 0; i < (ally ? 4 : 2); i++)
            await PassAsync(fight, client);
        Assert.Equal(first.Id, fight.Current?.Id);
        Assert.Contains(told.OfType<SpeedBonusOffer>(), offer => offer.FighterId == first.Id);
        told.Clear();
        await fight.TakeBonusAsync(client, first.Id, 7);
        await fight.ShownAsync(client);
        Assert.Equal(!lethal, fight.Fighters[0].Alive);
        Assert.Equal(lethal && !ally, fight.Over);
        if (lethal && ally)
        {
            Assert.Equal(first.Id, Assert.Single(told.OfType<FighterTurnEnd>()).FighterId);
            await fight.ShownAsync(client);
            Assert.Equal(second.Id, fight.Current?.Id);
        }
        else
        {
            Assert.Empty(told.OfType<FighterTurnEnd>());
            if (!lethal)
                Assert.Equal(first.Id, fight.Current?.Id);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lowered_hero_and_its_summons_use_the_heros_level_and_bag(bool summoned)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3"));
        var (_, monster, _, player) = Party();
        var hero = new Server.Characters.WakfuCharacter(42, 3, "Hero", 1, [1, 2], player.Who.Place) { Experience = 50000 };
        int real = Experience.LevelAt(hero.Experience);
        Assert.True(real > 1);
        var member = player.Who with { Id = hero.Id, Client = client, Hero = hero, Level = 1, IsLowered = true,
            HeroItems = kind => kind == 71 ? 2 : 0 };
        var fight = new Fight(1, new Arena(player.Who.Place, null), [member, player.Who with { Client = client }],
            [monster.Who], new HandClock(), _ => Task.CompletedTask)
        {
            Elsewhere = (_, name, args) => name switch
            {
                "getreallevel" => real + 1,
                "getdate" => args.Count == 0 ? 10 : 9,
                "getitemquantity" when args[0].Number == 72 => 5,
                _ => 0,
            },
        };
        var (me, leader, foe) = (fight.Fighters[0], fight.Fighters[1], fight.Fighters[2]);
        var source = summoned ? new Fighter(monster.Who with { Id = -3 }, me.Team, new Cell(1, 0, 0)) { Summoner = me } : me;
        bool Check(Fighter caster, Fighter target, string condition) => Criterion.Holds(condition,
            new FightQuestions(fight, caster, target, target.Cell, Spell(), 1).Answer);
        Assert.True(Check(source, foe, $"GetRealLevel() == {real} and GetItemQuantity(71) == 2"));
        Assert.True(Check(source, foe, "GetDate() > GetDate(1, 1, 2025)"));
        Assert.False(Check(source, leader, "GetItemQuantity(72) > 0"));
        var empty = new Fighter(member with { HeroItems = null }, me.Team, me.Cell);
        Assert.False(Check(empty, foe, "GetItemQuantity(72) > 0"));
        Assert.True(Check(leader, me, $"GetRealLevel() == {real + 1} and GetItemQuantity(72) == 5"));
        Assert.True(Check(leader, me, $"GetRealLevel(\"target\") == {real} and GetItemQuantity(71, \"target\") == 2"));
        Assert.True(Check(leader, me, "GetLevel(\"target\") == 1"));
    }

    [Theory]
    [InlineData("enemy")]
    [InlineData("summon")]
    [InlineData("ground")]
    public async Task Item_requirements_follow_the_controller_placing_the_spell(string aim)
    {
        using var peer = new TcpClient();
        using var socket = await ConnectAsync(peer);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3"));
        var (_, monster, _, player) = Party();
        var spell = Spell() with { Criterion = "GetItemQuantity(71) >= 2" };
        int carried = 2;
        var fight = new Fight(1, new Arena(player.Who.Place, null), [player.Who with { Client = client, Spells = [spell] }],
            [monster.Who], new HandClock(), _ => Task.CompletedTask)
        {
            Elsewhere = (who, name, args) => who == client && name == "getitemquantity" && args[0].Number == 71 ? carried : 0
        };
        var (me, enemy) = (fight.Fighters[0], fight.Fighters[1]);
        (me.Cell, enemy.Cell) = (player.Cell, monster.Cell);
        var caster = aim == "summon" ? new Fighter(monster.Who with { Id = -3 }, me.Team, new Cell(1, 0, 0)) { Summoner = me } : me;
        var cell = aim == "ground" ? new Cell(2, 0, 0) : enemy.Cell;
        Assert.True(fight.CanCast(caster, spell, caster.Cell, cell));
        Assert.False(fight.CanCast(enemy, spell, enemy.Cell, me.Cell));
        var targeted = spell with { Criterion = "GetItemQuantity(71, \"target\") >= 2" };
        Assert.False(fight.CanCast(caster, targeted, caster.Cell, cell));
        Assert.True(fight.CanCast(enemy, targeted, enemy.Cell, me.Cell));
        carried = 1;
        Assert.False(fight.CanCast(caster, spell, caster.Cell, cell));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(6, 0)]
    [InlineData(7, 4)]
    public void Everyone_sees_the_difficulty_of_the_encounter_only(int dungeon, int difficulty)
    {
        var run = new DungeonRun(new Dungeon(7, 30, 0, 1, 3, [17, 18]), 4);
        var group = new MonsterGroup(-3, new MonsterArea(1, 0, 0, 1, 1, [17]) { Dungeon = dungeon }, []);
        var here = Fight.RunFor(group, run);
        var (_, me, _, enemy) = Party();
        var fight = new Fight(1, new Arena(me.Who.Place, null), [me.Who], [enemy.Who], new HandClock(), _ => Task.CompletedTask)
            { Against = group, DungeonRun = here };
        foreach (var each in fight.Fighters)
        {
            var ask = new FightQuestions(fight, each, null, each.Cell, Spell(), 1);
            Assert.Equal(difficulty, ask.Answer("getdungeondifficulty", []));
            Assert.Equal(dungeon == 7 ? 30 : 0, ask.Answer("dungeonminlevel", []));
        }
    }

    [Fact]
    public void A_nested_summon_still_has_the_same_original_controller()
    {
        var (fight, me, ally, _) = Party();
        var child = new Fighter(ally.Who, 0, ally.Cell) { Summoner = me };
        var pet = new Fighter(ally.Who with { Id = -3 }, 0, new Cell(1, 0, 0)) { Summoner = child };
        var ask = new FightQuestions(fight, me, pet, pet.Cell, Spell(), 1);
        Assert.Equal(pet.Id, ask.Answer("geteffecttarget", []));
        Assert.Equal(me.Id, ask.Answer("geteffecttargetoriginalcontroller", []));
        Assert.True(Criterion.Holds("GetFighterId(\"targetController\") == GetEffectCaster()", ask.Answer));
        var reverse = new FightQuestions(fight, pet, me, me.Cell, Spell(), 1);
        Assert.True(Criterion.Holds("IsOriginalController() && GetFighterId(\"casterController\") == GetEffectTarget()", reverse.Answer));
        Assert.Equal(0, new FightQuestions(fight, pet, child, child.Cell, Spell(), 1).Answer("isoriginalcontroller", []));
    }

    [Fact]
    public void A_departed_summon_no_longer_counts_for_reinforcement_conditions()
    {
        var (fight, me, ally, _) = Party();
        var pet = fight.Summon(me, Call, ally.Who with { Id = 0, Breed = 23 }, new Cell(1, 0, 0), me.Team, null)!;
        var ask = new FightQuestions(fight, me, me, me.Cell, Spell(), 1);
        string[] tests = ["NbSummons() == 1", "HasSummonWithBreed(23)",
            "HasSurroundingCellWithOwnSummon(23)", "GetAlliesCount() == 3", "GetMonstersInFight(-1,23) == 1"];
        foreach (var test in tests)
            Assert.True(Criterion.Holds(test, ask.Answer), test);
        pet.Gone = true;
        foreach (var test in tests)
            Assert.False(Criterion.Holds(test, ask.Answer), test);
    }

    [Fact]
    public void Permanent_elimination_differs_from_a_revivable_knockout()
    {
        var (fight, me, ally, enemy) = Party();
        fight.Kill(me, enemy, Call);
        fight.Kill(me, ally, Call);
        var player = new FightQuestions(fight, me, enemy, enemy.Cell, Spell(), 1);
        var monster = new FightQuestions(fight, me, ally, ally.Cell, Spell(), 1);
        Assert.True(Criterion.Holds("IsOffPlay(\"target\")", player.Answer));
        Assert.False(Criterion.Holds("IsOutOfPlay(\"target\")", player.Answer));
        Assert.True(Criterion.Holds("IsOutOfPlay(\"target\")", monster.Answer));
    }

    [Fact]
    public void Hero_and_level_conditions_do_not_require_a_connected_client()
    {
        var (_, me, _, rival) = Party();
        var hero = rival.Who with { Id = 2, Level = 44, Hero = new(2, 1, "Hero", 1, [], rival.Who.Place) };
        var fight = new Fight(1, new Arena(me.Who.Place, null), [me.Who], [rival.Who, hero], new HandClock(), _ => Task.CompletedTask);
        var other = fight.Fighters.Single(f => f.Id == 2);
        var ask = new FightQuestions(fight, me, other, other.Cell, Spell(), 1);
        Assert.False(Criterion.Holds("IsHero()", ask.Answer));
        Assert.True(Criterion.Holds("IsHero()", new FightQuestions(fight, other, me, me.Cell, Spell(), 1).Answer));
        Assert.Equal(44, ask.Answer("getfightersmaxlevel", []));
        Assert.Equal(rival.Who.Level, ask.Answer("getfightersminlevel", []));
        other.Gone = true;
        Assert.Equal(rival.Who.Level, ask.Answer("getfightersmaxlevel", []));
    }

    [Fact]
    public void Temporary_and_replacement_spells_supply_their_current_level()
    {
        var (fight, me, _, _) = Party();
        var ask = new FightQuestions(fight, me, me, me.Cell, Spell(), 1);
        var gift = Spell(Call) with { Id = 121, Level = 15 };
        me.Lasting.Add(new Lasting(1, Call, me, me, 1) { Lends = gift });
        Assert.True(Criterion.Holds("GetSpellLevel(121) == 15", ask.Answer));
        me.Lasting.Add(new Lasting(2, Call, me, me, 1) { Instead = [gift with { Level = 24 }] });
        Assert.True(Criterion.Holds("GetSpellLevel(121) == 24", ask.Answer));
    }
}
