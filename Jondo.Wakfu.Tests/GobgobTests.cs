using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Gobgobs;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>How an Osamodas captures creatures, keeps them in its Gobgob and calls them to its fights.</summary>
public sealed class GobgobTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Tofu = 4, Gobbette = 41, Boowolf = 5112, Wodent = 5347, Dummy = 1;
    private const int Summons = 7348, OwnGobgob = 7350, PhoenixSpirit = 7334, TofuKiss = 7359;
    private const int Marked = 7128, Called = 7134;

    private readonly CharacterStore _store = new();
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
        _store.Dispose();
        return Task.CompletedTask;
    }

    private Gobgob Mine => _store.Storage.Gobgobs.Of(1);

    [Fact]
    public void Creatures_are_kept_one_of_each_kind_with_their_names_and_the_one_to_call()
    {
        Gobgob gobgob = Mine;
        Assert.Equal((10, 0), (gobgob.Room, gobgob.Chosen));
        Assert.Equal(0, gobgob.Add(Tofu));
        Assert.Null(gobgob.Add(Tofu));
        Assert.Equal((1, 2), (gobgob.Add(Gobbette), gobgob.Add(Boowolf)));
        Assert.True(gobgob.Rename(1, "Greedy") && gobgob.Choose(1));
        Assert.False(gobgob.Rename(7, "Nobody") || gobgob.Choose(7) || gobgob.Release(7));

        gobgob = Mine;                                   // as after a restart
        Assert.Equal([new Captive(0, Tofu, ""), new Captive(1, Gobbette, "Greedy"), new Captive(2, Boowolf, "")], gobgob.Creatures);
        Assert.Equal(1, gobgob.Chosen);
        Assert.True(gobgob.Release(1));
        Assert.Equal((2, 8), (gobgob.Chosen, gobgob.Room)); // the client goes on to the last one
        Assert.Equal(1, gobgob.Add(Wodent));
        Assert.Equal(2, Mine.Chosen);
        Assert.Empty(_store.Storage.Gobgobs.Of(2).Creatures);
    }

    [Fact]
    public void A_full_one_takes_no_more()
    {
        Gobgob gobgob = Mine;
        Assert.All(Enumerable.Range(0, Gobgob.Places), place => Assert.Equal(place, gobgob.Add(100 + place)));
        Assert.Null(gobgob.Add(Tofu));
        Assert.Equal(0, gobgob.Room);
    }

    [Fact]
    public void The_client_reads_them_as_they_are_written()
    {
        var update = new WireWriter();
        new GobgobUpdate(7, [(true, -1), (false, -9)]).Write(update);
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 7, 0, 0, 0, 2, 1, 255, 255, 255, 255, 255, 255, 255, 255, 0, 255, 255, 255, 255, 255, 255, 255, 247], update.ToArray());

        var sheet = new WireWriter();
        new GobgobSheet([(3, Tofu, "Al")], 3).Write(sheet);
        Assert.Equal([1, 3, 0, 4, 0, 1, 0, 2, (byte)'A', (byte)'l', 3], sheet.ToArray());

        byte[] summon = new SummonSheet(-9, Tofu, 5, 30, 1, 3, 0, 7, []) { Captive = (2, 1, 0.5f), Name = "Al", TurnsAfter = 2 }.Pack();
        var read = new WireReader(summon);
        Assert.Equal((1f, 0.5f, Tofu, "Al", 30, -9L, 5, 3), (read.Float(), read.Float(), (int)read.Short(), read.Text(), read.Int(), read.Long(), (int)read.Short(), (int)read.Byte()));
        Assert.Equal((false, false, 1, 7L, true), (read.Bool(), read.Bool(), read.Int(), read.Long(), read.Bool()));
        Assert.Equal((2, 2, 7L, 2, 0), (read.Byte(), read.Byte(), read.Long(), read.Int(), read.Left));
    }

    [Fact]
    public async Task The_window_names_chooses_and_lets_go()
    {
        long staff = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", GobgobHandler.Osamodas, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        Gobgob before = _store.Storage.Gobgobs.Of(id);
        before.Add(Tofu);
        before.Add(Gobbette);
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        server.Start();
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            Task Name(long whose, int place, string name, bool byPlayer) =>
                client.SayAsync("GobgobNameRequest", WorldChannel, new WireWriter().Long(whose).Byte(place).ShortText(name).Bool(byPlayer).ToArray());
            await Name(id, 0, "Tofu", false);
            await Name(id, 0, "Another", false);         // it has one already
            await Name(id, 1, "Greedy", true);
            await Name(id + 1, 1, "Stolen", true);
            await Name(id, 1, " ", true);
            await client.SayAsync("GobgobChooseRequest", WorldChannel, new WireWriter().Long(id).Byte(1).ToArray());
            await client.SayAsync("FightLeft", WorldChannel, []);
            WireReader update = await client.WaitForAsync("GobgobUpdate");
            Assert.Equal((id, Gobgob.Places, true, -1L), (update.Long(), update.Int(), update.Bool(), update.Long()));
            Gobgob now = _store.Storage.Gobgobs.Of(id);
            Assert.Equal(["Tofu", "Greedy"], now.Creatures.Select(each => each.Name));
            Assert.Equal(1, now.Chosen);

            await client.SayAsync("GobgobReleaseRequest", WorldChannel, new WireWriter().Byte(1).Long(id).ToArray());
            await client.SayAsync("FightLeft", WorldChannel, []);
            await client.WaitForAsync("GobgobUpdate");
            now = _store.Storage.Gobgobs.Of(id);
            Assert.Equal((Tofu, 0), (now.Creatures.Single().Kind, now.Chosen));
        }
    }

    /// <summary>What it would have of a characteristic goes by who calls it, and all its mastery into one.</summary>
    [Fact]
    public async Task It_is_as_strong_as_its_master_and_plays_after_the_Gobgob()
    {
        if (MapTests.Client is not { } folder)
            return;
        Gobgob gobgob = Mine;
        gobgob.Add(Tofu);
        _has = new[] { (FighterStat.FireMastery, 200), (FighterStat.WaterMastery, 100), (FighterStat.MeleeMastery, 60), (FighterStat.DistanceMastery, 40), (FighterStat.FireResistance, 30), (FighterStat.Lock, 77) }.ToDictionary(each => each.Item1, each => each.Item2);    // from the beginning: it goes by what there was then
        (Fight fight, Fighter me, _, _, _) = await BeginAsync(folder, gobgob);
        await fight.CastAsync(_player, OwnGobgob, new Cell(0, 1, 0));
        await fight.CastAsync(_player, Summons, new Cell(1, 1, 0));
        Fighter helper = fight.Fighters.Single(each => each.Who.Breed == 1620), tofu = fight.Fighters.Single(each => each.Captive == 0);
        Assert.Equal((260, 0, 0, 0, 0), (tofu.Stat(FighterStat.ElementalMastery), tofu.Stat(FighterStat.FireMastery), tofu.Stat(FighterStat.WaterMastery), tofu.Stat(FighterStat.MeleeMastery), tofu.Stat(FighterStat.DistanceMastery)));
        Assert.Equal(30, tofu.Stat(FighterStat.FireResistance));
        Assert.Equal([me, helper, tofu], fight.Order.Take(3));
        Assert.Equal(2, _told.OfType<EffectExecution>().Single(each => each.Kind == EffectAction.SummonCaptive).Summon!.TurnsAfter);
    }

    /// <summary>What the Osamodas has of some things, other than what it would.</summary>
    private Dictionary<FighterStat, int> _has = [];

    /// <summary>An Osamodas of level 100 against a creature and somebody nobody can beat, on its first turn.</summary>
    private async Task<(Fight Fight, Fighter Me, Fighter Prey, Fighter Other, HandClock Clock)> BeginAsync(string folder, Gobgob gobgob, int prey = Tofu, params int[] passives)
    {
        var place = new Place(1, 0, 0, 0);
        Challengers all = Challengers.From(folder);
        all.GobgobOf = _ => gobgob;
        long known = 0;
        for (long step = 1L << 40; step > 0; step >>= 1)
            if (Experience.LevelAt(known + step) < 100)
                known += step;
        var spells = new FightSpells(new SpellBook(folder), Monster.All(folder));
        Challenger me = all.Of(new WakfuCharacter(1, 1, "Belnador", GobgobHandler.Osamodas, [1, 2], place) { Experience = known + 1 }, _player);
        me = me with { Passives = [.. me.Passives.Where(each => each.Id < 0), .. spells.Of(passives, me.Level)], Initiative = 10_000 };
        Func<FighterStat, int> own = me.Stat;
        me = me with { Stat = which => _has.TryGetValue(which, out int amount) ? amount : own(which) };
        var clock = new HandClock();
        var fight = new Fight(1, new Arena(place, null), [me],
            [spells.Of(Monster.All(folder)[prey], 10, -2, place with { X = 3 }) with { Spells = [], MovementPoints = 0 }, new Challenger(-3, ActorKind.Monster, Dummy, 1, place with { X = 6 }) { Health = 1_000_000 }],
            clock, _ => Task.CompletedTask) { Lots = new Random(1), Overheard = _told.Add };
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        (Fighter self, Fighter first, Fighter other) = (fight.Fighters[0], fight.Fighters[1], fight.Fighters[2]);
        (self.Cell, first.Cell, other.Cell) = (new Cell(0, 0, 0), new Cell(2, 0, 0), new Cell(0, 3, 0));
        Assert.Equal(self, fight.Current);
        return (fight, self, first, other, clock);
    }

    private static FightSpell Spell(Fighter who, int id) => who.Castable.Single(spell => spell.Id == id);

    private static readonly FightSpell Finish = SpellRunTests.Spell(SpellRunTests.Does(EffectAction.Kill, SpellRunTests.Enemy)) with { Cost = 0 };

    [Fact]
    public async Task What_it_marks_and_beats_goes_into_its_Gobgob()
    {
        if (MapTests.Client is not { } folder)
            return;
        Gobgob gobgob = Mine;
        (Fight fight, Fighter me, Fighter prey, Fighter other, _) = await BeginAsync(folder, gobgob);
        await fight.CastAsync(_player, Summons, other.Cell);
        Assert.Null(other.InState(Marked));              // it is none of those that can be captured
        await fight.CastAsync(_player, Summons, prey.Cell);
        Assert.NotNull(prey.InState(Marked));
        fight.Cast(me, Finish, prey.Cell);
        Assert.False(prey.Alive);
        Assert.Equal(new Captive(0, Tofu, ""), Mine.Creatures.Single());
        EffectExecution taken = _told.OfType<EffectExecution>().Single(each => each.Kind == EffectAction.Capture);
        Assert.Equal(EffectExecution.Captured, taken.Outcome);
        Assert.Equal((me.Id, prey.Id, 0), (taken.CasterId, taken.TargetId, taken.Value));
    }

    /// <summary>It is there until the turn of who has it begins, and then it kills.</summary>
    private static readonly FightSpell Venom = SpellRunTests.Spell(SpellRunTests.Does(EffectAction.Kill, SpellRunTests.Enemy) with
    {
        Id = 50, Turns = new PerLevel(-1, 0), Times = new PerLevel(1, 0), Listens = TriggerListener.Target, HitsWhenSetOff = TriggerRole.Holder, CastsWhenSetOff = TriggerRole.Same,
        Triggers = [[], [], [], [], [], [FightEvent.TurnStart], []],
    }) with { Cost = 0 };

    /// <summary>Whether it gives the last blow, or one of those it has called, at once or by what they have left on the prey.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task What_its_summons_and_its_venom_beat_goes_into_its_Gobgob_too(bool bySummon, bool later)
    {
        if (MapTests.Client is not { } folder)
            return;
        Gobgob gobgob = Mine;
        (Fight fight, Fighter me, Fighter prey, _, _) = await BeginAsync(folder, gobgob);
        await fight.CastAsync(_player, OwnGobgob, new Cell(0, 1, 0));
        Fighter called = fight.Fighters.Single(each => each.Summoner == me);
        await fight.CastAsync(_player, Summons, prey.Cell);
        Assert.NotNull(prey.InState(Marked));
        fight.Cast(bySummon ? called : me, later ? Venom : Finish, prey.Cell);
        if (later)
        {
            Assert.True(prey.Alive);
            fight.Raise(FightEvent.TurnStart, prey);
        }

        Assert.False(prey.Alive);
        Assert.Equal(new Captive(0, Tofu, ""), Mine.Creatures.Single());
        Assert.Equal(me.Id, _told.OfType<EffectExecution>().Single(each => each.Kind == EffectAction.Capture).CasterId);
    }

    [Fact]
    public async Task What_somebody_else_beats_or_does_not_fit_is_not_captured()
    {
        if (MapTests.Client is not { } folder)
            return;
        (Fight fight, _, Fighter prey, Fighter other, _) = await BeginAsync(folder, Mine);
        await fight.CastAsync(_player, Summons, prey.Cell);
        Assert.NotNull(prey.InState(Marked));
        fight.Kill(other, prey, SpellRunTests.Does(EffectAction.Kill, EffectTargets.Anybody));
        Assert.Empty(Mine.Creatures);

        Gobgob full = Mine;
        Assert.All(Enumerable.Range(0, Gobgob.Places), place => Assert.Equal(place, full.Add(100 + place)));
        (fight, _, prey, _, _) = await BeginAsync(folder, full);
        await fight.CastAsync(_player, Summons, prey.Cell);
        Assert.Null(prey.InState(Marked));

        Gobgob has = _store.Storage.Gobgobs.Of(2);
        has.Add(Tofu);
        (fight, _, prey, _, _) = await BeginAsync(folder, has);
        await fight.CastAsync(_player, Summons, prey.Cell);
        Assert.Null(prey.InState(Marked));               // one of each kind
    }

    [Fact]
    public async Task The_chosen_one_comes_is_played_by_its_master_and_goes_back()
    {
        if (MapTests.Client is not { } folder)
            return;
        Gobgob gobgob = Mine;
        gobgob.Add(Gobbette);
        gobgob.Add(Tofu);
        gobgob.Choose(1);
        gobgob.Rename(1, "Al");
        (Fight fight, Fighter me, Fighter prey, Fighter other, HandClock clock) = await BeginAsync(folder, gobgob);
        var cell = new Cell(0, 2, 0);
        await fight.CastAsync(_player, Summons, cell);
        Fighter tofu = fight.Fighters.Single(each => each.Summoner == me);
        Assert.Equal((Tofu, "Al", me.Who.Level, 1), (tofu.Who.Breed, tofu.Who.Name, tofu.Who.Level, tofu.Captive));
        Assert.NotNull(tofu.InState(Called));
        Assert.Equal((Blow.Round(me.MostHealth / 2f), 4, me.WakfuPoints), (tofu.MostHealth, tofu.MostActionPoints, tofu.WakfuPoints));
        Assert.Equal((1, 1f, 1f), _told.OfType<EffectExecution>().Single(each => each.Kind == EffectAction.SummonCaptive).Summon!.Captive);
        await fight.CastAsync(_player, Summons, new Cell(1, 1, 0));
        Assert.Single(fight.Fighters, each => each.Summoner == me); // it is already there

        await PassAsync(fight);
        Assert.Equal(tofu, fight.Current);               // its master plays it
        int health = other.Health, wakfu = tofu.WakfuPoints;
        await fight.CastAsync(_player, TofuKiss, other.Cell);
        Assert.Equal((wakfu - 1, wakfu - 1), (tofu.WakfuPoints, me.WakfuPoints)); // they share them
        Assert.True(other.Health < health);
        await PassAsync(fight);
        Assert.Equal(me, fight.Current);

        await fight.CastAsync(_player, Summons, tofu.Cell);
        Assert.False(tofu.Alive);
        int back = fight.Round;
        while (fight.Round < back + 4)
        {
            await fight.CastAsync(_player, Summons, cell);
            Assert.DoesNotContain(fight.Fighters, each => each.Summoner == me && each.Alive);
            await PassAsync(fight);
        }

        await fight.CastAsync(_player, Summons, cell);
        Assert.Equal(Tofu, fight.Fighters.Single(each => each.Summoner == me && each.Alive).Who.Breed);
        await PassAsync(fight);
        clock.Advance(TimeSpan.FromMinutes(1));          // nobody plays it: its turn goes by
        Assert.False(prey.Id == fight.Current?.Id);
    }

    /// <summary>
    /// What it calls is as its master was when the fight began: the client works that out then, and not as somebody comes. An Osamodas with 302 of its 479 points of health
    /// called a creature with 151 of 240.
    /// </summary>
    [Fact]
    public async Task What_a_wounded_master_calls_is_not_wounded()
    {
        if (MapTests.Client is not { } folder)
            return;
        (Fight fight, Fighter me, _, _, _) = await BeginAsync(folder, Mine);
        int whole = me.MostHealth, mastery = me.Stat(FighterStat.FireMastery);
        me.SetHealth(whole * 6 / 10, most: false);
        me.SetStat(FighterStat.FireMastery, mastery + 500);
        await fight.CastAsync(_player, Summons, new Cell(0, 2, 0));
        Fighter called = fight.Fighters.Single(each => each.Summoner == me);
        Assert.Equal((Blow.Round(whole / 2f), Blow.Round(whole / 2f)), (called.Health, called.MostHealth));
        Assert.True(called.Stat(FighterStat.FireMastery) < mastery + 500);
    }

    [Fact]
    public async Task With_nothing_captured_a_Wodent_comes_and_the_Gobgob_too()
    {
        if (MapTests.Client is not { } folder)
            return;
        (Fight fight, Fighter me, _, _, _) = await BeginAsync(folder, Mine);
        await fight.CastAsync(_player, Summons, new Cell(0, 2, 0));
        Fighter wodent = fight.Fighters.Single(each => each.Summoner == me);
        Assert.Equal((Wodent, null, Blow.Round(me.MostHealth / 2f)), (wodent.Who.Breed, wodent.Captive, wodent.MostHealth));
        await fight.CastAsync(_player, OwnGobgob, new Cell(0, 1, 0));
        Fighter gobgob = fight.Fighters.Single(each => each.Summoner == me && each != wodent);
        Assert.InRange(gobgob.MostHealth, 2, me.MostHealth);
        await PassAsync(fight);
        Assert.True(fight.Current!.Summoner == me && Fight.PlayerOf(fight.Current) == _player);
        var controlled = fight.Current;
        Assert.Null(controlled.Who.Client);
        Assert.True(fight.OwnsTurn(_player));
        Assert.True(await fight.PlayAsync(_player));
        await fight.ShownAsync(_player);
        Assert.NotSame(controlled, fight.Current);
    }

    [Fact]
    public async Task With_the_right_passive_it_is_ready_sooner()
    {
        if (MapTests.Client is not { } folder)
            return;
        Gobgob gobgob = Mine;
        gobgob.Add(Tofu);
        (Fight fight, Fighter me, _, _, _) = await BeginAsync(folder, gobgob, passives: PhoenixSpirit);
        Assert.Equal(-2, me.Stat(FighterStat.GobgobRecharge));
        await fight.CastAsync(_player, Summons, new Cell(0, 2, 0));
        fight.Kill(me, fight.Fighters.Single(each => each.Summoner == me), SpellRunTests.Does(EffectAction.Kill, EffectTargets.Anybody));
        Assert.False(fight.IsReady(me, gobgob.At(0)));
        await PassAsync(fight);
        Assert.False(fight.IsReady(me, gobgob.At(0)));
        await PassAsync(fight);
        Assert.True(fight.IsReady(me, gobgob.At(0)));
    }

    /// <summary>Passes the turn, with a client that shows at once the end of each one.</summary>
    private async Task PassAsync(Fight fight)
    {
        await fight.PassAsync(_player);
        for (int turns = 0; turns < 4; turns++)
            await fight.ShownAsync(_player);
    }
}
