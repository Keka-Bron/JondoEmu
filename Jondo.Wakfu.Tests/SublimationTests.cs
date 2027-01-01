using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Wakfu.Tests;

/// <summary>The sublimations of the client in a whole fight: when each one looks at its condition, in which order they go, and how many do all they can.</summary>
public sealed class SublimationTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const int Shield = 189, Dagger = 112, TwoHanded = 101, OneHanded = 110;

    private readonly HandClock _clock = new();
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

    private static readonly Lazy<Tables?> Client = new(() => MapTests.Client is { } folder ? new Tables(folder) : null);

    private sealed class Tables(string folder)
    {
        public ItemBook Items { get; } = new(folder);
        public SpellBook Book { get; } = new(folder);
        public IReadOnlyList<Item> All => field ??= [.. Items.Items.Values.Where(item => item.Sublimation is not null)];
        public FightSpells Spells => field ??= new FightSpells(Book, Monster.All(folder));

        /// <summary>What somebody is by its breed: among other things, whether it counts as berserk.</summary>
        public IReadOnlyList<FightSpell> OfBreed => field ??= [.. Breed.All(folder)[8].States.Select(each => Spells.Being(each.State, each.Level))];

        /// <summary>The state that a sublimation puts on whoever wears it, and at which level.</summary>
        public (SpellState State, int Level) StateOf(Item item)
        {
            SpellEffect puts = item.Effects.Select(Book.Effect).OfType<SpellEffect>().Single(effect => effect.Action == EffectAction.PutState);
            return (Book.State(puts.Values[0].Rounded(1))!, puts.Values[1].Rounded(1));
        }

        /// <summary>What somebody has who wears some of them, each in an item of its own.</summary>
        public Bonuses Worn(IEnumerable<int> sublimations)
        {
            Item hat = Items.Items.Values.First(item => item is { MostSockets: > 0, Set: 0, Effects.Count: 0 } || item.MostSockets > 0 && item.Set == 0);
            var with = new Bonuses();
            new ItemEffects(Items, Book).AddTo(with, sublimations.Select((id, place) => Items.Items[id].Sublimation!.IsSpecial
                ? new OwnedItem(place + 1, 1, hat.Id) { SpecialSublimation = id } : new OwnedItem(place + 1, 1, hat.Id) { Sublimation = id }));
            return with;
        }
    }

    private Fight Of(Challenger me, IEnumerable<Challenger> others, IEnumerable<Challenger>? allies = null, Action<SpellEffect, Fighter, int>? hears = null, List<IToClient>? told = null) =>
        new(1, new Arena(me.Place, null), [me, .. allies ?? []], [.. others], _clock, _ => Task.CompletedTask)
            { Lots = new Random(1), CarriedOut = hears, Overheard = told is null ? null : told.Add, Burying = TimeSpan.Zero };

    private static readonly Place Here = new(1, 0, 0, 0);

    private Challenger Me(IReadOnlyDictionary<FighterStat, int> stats, IEnumerable<FightSpell> passives, int level = 200, int[]? hands = null) => new(1, ActorKind.Player, 8, level, Here)
    {
        Client = _player, Health = 5000, ActionPoints = stats.GetValueOrDefault(FighterStat.ActionPoints, 10), MovementPoints = stats.GetValueOrDefault(FighterStat.MovementPoints, 4),
        WakfuPoints = stats.GetValueOrDefault(FighterStat.WakfuPoints, 6), Initiative = stats.GetValueOrDefault(FighterStat.Initiative, 1000), Stat = stat => stats.GetValueOrDefault(stat), Passives = [.. passives.Select(Client.Value!.Spells.With)],
        WeaponTypes = (hands ?? []).ToHashSet(),
    };

    private static Challenger Bag(long id = -2, int health = 100_000) => new(id, ActorKind.Monster, 1, 200, Here with { X = 6 }) { Health = health };

    private async Task<Fighter> StartedAsync(Fight fight)
    {
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        return fight.Fighters[0];
    }

    private const int Devastate = 27113, CriticalSecret = 32644, Neutrality = 29001, InflexibilityTwo = 29874, Stupefaction = 27125, Ambition = 29591, SecondaryDevastation = 27140,
        Steadfast = 24131, CrimsonInfluence = 33402, Pillar = 28385, Escape = 27117, Evasion = 30963, Outrage = 28383, Topology = 28840, Precision = 24133, Featherweight = 29513, WakfuPact = 27189;

    /// <summary>Passive spells: of the Feca, the Xelor, the Cra, the Ecaflip and the Foggernaut.</summary>
    private const int RockySkin = 6997, Line = 6989, Memory = 756, UntouchableScout = 6956, HeadsIWin = 7957, SereneConquest = 6941;

    /// <summary>
    /// Pairs of which players know what comes out, for the order decides it. It is the same whichever is worn, or taken, first.
    /// </summary>
    /// <param name="row">What the second one does when its condition holds.</param>
    [Theory]
    [InlineData(0, CriticalSecret, 407888, true)]
    [InlineData(Devastate, CriticalSecret, 407888, false)]
    [InlineData(Stupefaction, CriticalSecret, 407888, true)]           // it is for the round, which comes later
    [InlineData(0, Neutrality, 317915, true)]
    [InlineData(Devastate, Neutrality, 317915, false)]
    [InlineData(Stupefaction, Neutrality, 317915, false)]              // and the first turn is after that
    [InlineData(Stupefaction, Ambition, 325779, false)]
    [InlineData(Devastate, InflexibilityTwo, 394774, false)]
    [InlineData(Stupefaction, InflexibilityTwo, 394774, true)]
    [InlineData(0, Steadfast, 238178, true, FighterStat.CriticalHit, 9)]
    [InlineData(SecondaryDevastation, Steadfast, 238178, false, FighterStat.CriticalHit, 9)]
    [InlineData(CrimsonInfluence, Steadfast, 238178, false, FighterStat.CriticalHit, 9)]
    [InlineData(0, Pillar, 309441, false, FighterStat.Block, 48)]
    [InlineData(SecondaryDevastation, Pillar, 309441, true, FighterStat.Block, 48)]
    [InlineData(Escape, Pillar, 309441, false, FighterStat.Block, 48)]
    [InlineData(Evasion, Outrage, 309433, true, FighterStat.Dodge, 150)]
    [InlineData(Evasion, Topology, 283261, true)]
    [InlineData(-RockySkin, Pillar, 309441, true, FighterStat.Block, 20)]
    [InlineData(-SereneConquest, Pillar, 309441, true)]
    [InlineData(0, Precision, 238183, true, FighterStat.Range, 1)]
    [InlineData(-Line, Precision, 238183, false, FighterStat.Range, 1)]
    [InlineData(0, Featherweight, 323925, true, FighterStat.MovementPoints, 6)]
    [InlineData(-Memory, Featherweight, 323925, false, FighterStat.MovementPoints, 6)]
    [InlineData(-Memory, WakfuPact, 287373, true, FighterStat.WakfuPoints, 3)]
    [InlineData(-UntouchableScout, Topology, 283261, false, FighterStat.Dodge, 300)]
    [InlineData(-UntouchableScout, Evasion, 352961, true, FighterStat.Dodge, 300)]
    [InlineData(-HeadsIWin, Topology, 283261, true, FighterStat.Dodge, 300)]
    public async Task What_counts_at_the_start_goes_by_the_order_of_the_client_wherever_it_is_worn(int first, int second, int row, bool done, FighterStat? has = null, int amount = 0)
    {
        if (Client.Value is not { } client)
            return;
        Dictionary<FighterStat, int> stats = has is { } stat ? new() { [stat] = amount } : [];
        FightSpell[] From(int what) => what switch { 0 => [], < 0 => [.. client.Spells.Of([-what], 200)], _ => [.. client.Worn([what]).Passives] };
        foreach (FightSpell[] passives in new[] { [.. From(first), .. From(second)], (FightSpell[])[.. From(second), .. From(first)] })
        {
            HashSet<int> carried = [];
            Fight fight = Of(Me(stats, passives), [Bag()], hears: (effect, _, came) =>
            {
                if (came != 0)
                    carried.Add(effect.Id);
            });
            Fighter me = await StartedAsync(fight);
            Assert.Equal(me, fight.Current);
            Assert.Equal(done, carried.Contains(row));
            if (first == -UntouchableScout && second == Evasion)
                Assert.Equal(300, me.Stat(FighterStat.Dodge)); // the dodge it had is gone, and what comes after stays
        }
    }

    private Task<(Fight Fight, Fighter Me, Fighter Friend)> TwoAsync(params FightSpell[] passives) => TwoAsync(null, passives);

    private async Task<(Fight Fight, Fighter Me, Fighter Friend)> TwoAsync(List<IToClient>? told, params FightSpell[] passives)
    {
        Challenger me = Me(new Dictionary<FighterStat, int>(), []) with { Passives = passives }, friend = me with { Id = 2, Initiative = 500, Passives = [] };
        Fight fight = Of(me, [Bag() with { Properties = [FightProperty.HasNoTurns] }], [friend], told: told);
        await StartedAsync(fight);
        return (fight, fight.Fighters[0], fight.Fighters[1]);
    }

    private async Task PassAsync(Fight fight, Fighter next)
    {
        await fight.PassAsync(_player);
        for (int wait = 0; wait < 20 && fight.Current != next; wait++)
            await fight.ShownAsync(_player);
        Assert.Same(next, fight.Current);
    }

    private static SpellEffect Gift(EffectTargets to, bool endsWithTurn = false) => SpellRunTests.Does(EffectAction.MovementPointsBoost, to, 2) with
    {
        Id = 9_000_200, Turns = new PerLevel(1, 0), EndsWithTurn = endsWithTurn, MaxLevel = 1000,
    };

    private static int Gifts(Fighter who) => who.Lasting.Count(each => each.Effect.Id == 9_000_200);

    /// <summary>The way of Alternation or Calibration: one turn, given as one ends, is the next one.</summary>
    [Fact]
    public async Task What_is_put_on_when_a_turn_has_ended_is_there_for_the_whole_of_the_next_one()
    {
        if (Client.Value is null)
            return;
        SpellEffect ends = RoundEncounterTests.Listen(FightEvent.TurnEnd) with { Id = 9_000_201, Listens = TriggerListener.Caster, MaxLevel = 1000 }, gift = Gift(EffectTargets.Caster, endsWithTurn: true);
        var (fight, me, friend) = await TwoAsync(SpellRunTests.Spell(ends) with { Inside = effect => effect == ends ? [gift] : [] });
        Assert.Equal(0, Gifts(me));
        for (int turn = 0; turn < 3; turn++)
        {
            await PassAsync(fight, friend);
            Assert.Equal(1, Gifts(me));
            await PassAsync(fight, me);
            Assert.Equal(1, Gifts(me));
        }
    }

    /// <summary>
    /// The client works out by itself until when a state lasts, by whether the turn is over for it. Told of one of those of the end of a turn before
    /// being told of that end, it took it for one of this turn: the end of the Fury of the Sacrier went a whole turn early from its icons.
    /// </summary>
    [Fact]
    public async Task A_turn_is_told_to_be_over_before_what_waits_for_its_end()
    {
        if (Client.Value is null)
            return;
        List<IToClient> told = [];
        SpellEffect ends = RoundEncounterTests.Listen(FightEvent.TurnEnd) with { Id = 9_000_201, Listens = TriggerListener.Caster, MaxLevel = 1000 };
        var (fight, me, friend) = await TwoAsync(told, SpellRunTests.Spell(ends) with { Inside = effect => effect == ends ? [Gift(EffectTargets.Caster)] : [] });
        await PassAsync(fight, friend);
        int over = told.FindIndex(each => each is FighterTurnEnd end && end.FighterId == me.Id);
        int put = told.FindIndex(each => each is EffectApplication { Effect.EffectUid: 9_000_200 });
        Assert.InRange(over, 0, put - 1);
        Assert.Equal((me.Id, 3, false), ((EffectApplication)told[put]).Effect.Ends);
    }

    /// <summary>
    /// What waits for the end of a turn asks for the points that were left of it, as the Treasure Hunter of the Enutrof does. The client has
    /// given them back by then (fgm.y): what is lost at that moment is missing in the next turn, on both sides.
    /// </summary>
    [Theory]
    [InlineData(2, 2, 1)]
    [InlineData(2, 3, 0)]
    public async Task The_end_of_a_turn_knows_the_points_left_and_takes_from_the_next(int left, int asks, int lost)
    {
        if (Client.Value is null)
            return;
        SpellEffect ends = RoundEncounterTests.Listen(FightEvent.TurnEnd) with { Id = 9_000_202, Listens = TriggerListener.Caster, MaxLevel = 1000 };
        SpellEffect takes = SpellRunTests.Does(EffectAction.ActionPointsLoss, EffectTargets.Caster, 1) with
        {
            Id = 9_000_203, MaxLevel = 1000, Criterion = $"GetCharac(\"AP\", \"caster\") == {asks}",
        };
        var (fight, me, friend) = await TwoAsync(SpellRunTests.Spell(ends) with { Inside = effect => effect == ends ? [takes] : [] });
        me.ActionPoints = left;
        await PassAsync(fight, friend);
        Assert.Equal(me.MostActionPoints - lost, me.ActionPoints);
        Assert.Equal(me.MostMovementPoints, me.MovementPoints);
    }

    /// <summary>TH.a of the client: a turn that has not started is whole, whoever gives it; one's own, already begun, is the one that counts.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_turn_given_to_somebody_else_is_a_whole_one_of_its_own_or_of_who_gives_it(bool castersTurns)
    {
        if (Client.Value is null)
            return;
        var (fight, me, friend) = await TwoAsync();
        new SpellRun(fight, SpellRunTests.Spell(Gift(EffectTargets.InArea) with { CountsCasterTurns = castersTurns })).Go(me, friend.Cell);
        Assert.Equal(1, Gifts(friend));
        await PassAsync(fight, friend);
        Assert.Equal(1, Gifts(friend));
        await PassAsync(fight, me);
        Assert.Equal(castersTurns ? 0 : 1, Gifts(friend));
        await PassAsync(fight, friend);
        Assert.Equal(0, Gifts(friend));
    }

    /// <summary>
    /// The client writes "N turns left" beside the icon of a state from the round and the turn in which it goes, which it is told with
    /// each effect (bSr.m); and it does go then.
    /// </summary>
    [Theory]
    [InlineData(1, 1, true, 1)]                          // who plays, on itself: until this turn ends
    [InlineData(1, 1, false, 2)]                         // or until its next one starts
    [InlineData(1, 2, true, 1)]                          // on who has still to play in the round
    [InlineData(1, 2, false, 2)]
    [InlineData(2, 1, true, 2)]                          // on who has played already
    [InlineData(2, 1, false, 3)]
    public async Task The_client_is_told_when_each_effect_goes(int caster, int target, bool atEnd, int round)
    {
        if (Client.Value is null)
            return;
        List<IToClient> told = [];
        var (fight, me, friend) = await TwoAsync(told);
        if (caster == 2)
            await PassAsync(fight, friend);
        Fighter on = target == 1 ? me : friend;
        new SpellRun(fight, SpellRunTests.Spell(Gift(EffectTargets.InArea, atEnd))).Go(fight.Current!, on.Cell);
        Assert.Equal((on.Id, round, atEnd), told.OfType<EffectApplication>().Last(each => each.Effect.EffectUid == 9_000_200).Effect.Ends);
        while (fight.Round < round || fight.Current != on)
        {
            Assert.Equal(1, Gifts(on));
            await PassAsync(fight, fight.Current == me ? friend : me);
        }
        Assert.Equal(atEnd ? 1 : 0, Gifts(on));
        await PassAsync(fight, on == me ? friend : me);
        Assert.Equal(0, Gifts(on));
    }

    /// <summary>
    /// What is put on a doll or a bag, which has no turns, goes as the round after the one it was for begins (TH.c of the client). Counting its
    /// turns, it would never go.
    /// </summary>
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    public async Task What_is_put_on_somebody_without_turns_goes_with_the_rounds(bool atEnd, int gone)
    {
        if (Client.Value is null)
            return;
        var (fight, me, friend) = await TwoAsync();
        Fighter bag = fight.Fighters[2];
        new SpellRun(fight, SpellRunTests.Spell(Gift(EffectTargets.InArea, atEnd))).Go(me, bag.Cell);
        for (int round = 1; round <= gone; round++)
        {
            Assert.Equal((round, round < gone ? 1 : 0), (fight.Round, Gifts(bag)));
            await PassAsync(fight, friend);
            await PassAsync(fight, me);
        }
    }

    /// <summary>The turns left are counted from the last round each one has finished (Th.bhM): whoever comes back in the middle of one is told those.</summary>
    [Theory]
    [InlineData(3, 1, false, 3, 2, 2)]
    [InlineData(3, 1, true, 3, 3, 2)]
    [InlineData(3, -1, false, 2, 2, 2)]
    [InlineData(0, -1, false, 0, 0, 0)]
    public void A_timeline_says_which_round_each_one_has_finished(short round, int current, bool between, int first, int second, int third)
    {
        var order = new WireReader(new FightTimeline(round, 9, [(10, 1), (20, 1), (30, 1)], current) { Between = between }.Pack());
        order.Raw(sizeof(short) + sizeof(int) + 1 + sizeof(long));
        foreach (int _ in Enumerable.Range(0, 2))
            order.Raw(sizeof(long) * order.Byte());
        Assert.Equal(3, order.Byte());
        foreach (var (id, done) in new[] { (10L, first), (20L, second), (30L, third) })
            Assert.Equal((id, done), (order.Long(), (int)order.Short()));
    }

    /// <summary>What a removal gives goes with the next turn of who has lost the points; from the fifth stasis on the state of a dungeon monster gives as much again as that one ends, and it is two.</summary>
    [Theory]
    [InlineData(4, 10, "20 20 10 10 10 10 10")]
    [InlineData(5, 20, "30 30 30 30 20 20 20")]
    [InlineData(10, 30, "40 40 40 40 30 30 30")]
    public async Task The_will_of_a_dungeon_monster_after_a_removal_lasts_longer(int stasis, int own, string after)
    {
        if (Client.Value is not { } client)
            return;
        var (fight, me, friend) = await TwoAsync(client.Spells.Being(Stasis.StateOf(1), stasis));
        await PassAsync(fight, friend);
        Assert.Equal(own, me.Stat(FighterStat.Willpower));
        SpellEffect takes = SpellRunTests.Does(EffectAction.MovementPointsLoss, EffectTargets.InArea, 1) with { Marks = [(int)EffectMark.IgnoresWillpower] };
        new SpellRun(fight, SpellRunTests.Spell(takes) with { StateOf = client.Book.State, EffectOf = client.Book.Effect }).Go(friend, me.Cell);
        List<int> will = [me.Stat(FighterStat.Willpower)];
        for (int turn = 0; turn < 6; turn++)
        {
            await PassAsync(fight, turn % 2 == 0 ? me : friend);
            will.Add(me.Stat(FighterStat.Willpower));
        }

        Assert.Equal(after, string.Join(" ", will));
    }

    /// <summary>
    /// The client puts its camera on whoever a timeline says is playing each time it gets one, and after every death it got one with who had just finished: the view
    /// jumped there and came back. Between two turns nobody is, and this round goes on with who comes next.
    /// </summary>
    [Theory]
    [InlineData(1, false, 1, "10 20 30", 2)]             // in the turn of the second one
    [InlineData(1, true, -1, "30", 0)]                   // after it
    [InlineData(2, true, -1, "", 0)]                     // and at the end of the round
    [InlineData(-1, false, -1, "10 20 30", 2)]
    [InlineData(-1, true, -1, "10 20 30", 2)]
    public void Between_two_turns_nobody_is_playing(int current, bool between, int playing, string left, int place)
    {
        var order = new WireReader(new FightTimeline(3, 9, [(10, 1), (20, 1), (30, 1)], current) { Between = between, Waiting = [(40, 3, 2), (50, 4, 1)] }.Pack());
        order.Raw(sizeof(short) + sizeof(int) + 1 + sizeof(long));
        string Listed() => string.Join(" ", Enumerable.Range(0, order.Byte()).Select(_ => order.Long()).ToArray());
        Assert.Equal((left, "10 20 30"), (Listed(), Listed()));
        order.Raw((sizeof(long) + sizeof(short)) * order.Byte());
        Assert.Equal(playing, (sbyte)order.Byte());
        Assert.Equal(2, order.Byte());                   // those who may still be raised: in this round, by its place among who is left, and in the next one
        Assert.Equal((40, 3, place, 0), (order.Long(), (int)order.Short(), order.Int(), (int)order.Short()));
        Assert.Equal((50, 4, 1, 0), (order.Long(), (int)order.Short(), order.Int(), (int)order.Short()));
    }

    /// <summary>What a state brings is dated as the state is, for the icon is of the state and the date is read from what it brings (fdz.c).</summary>
    [Fact]
    public async Task What_a_state_brings_is_told_to_go_with_it()
    {
        if (Client.Value is not { } client)
            return;
        List<IToClient> told = [];
        var (fight, me, _) = await TwoAsync(told);
        SpellState state = client.Book.State(9315)! with { Turns = new PerLevel(1, 0), EndsWithTurn = true };
        Lasting its = fight.PutOn(me, me, Gift(EffectTargets.Caster), state, 1, null);
        fight.PutOn(me, me, Gift(EffectTargets.Caster), 2, -1, its, null, shown: true);
        Assert.Equal((me.Id, 1, true), told.OfType<EffectApplication>().Last().Effect.Ends);
    }

    /// <summary>Qj.a of the client: once something is done, what waited for it still finds what lasts only until then.</summary>
    [Fact]
    public async Task What_ends_with_a_blow_is_still_there_for_what_the_blow_sets_off()
    {
        if (Client.Value is null)
            return;
        const int blow = 2;
        SpellEffect until = SpellRunTests.Does(EffectAction.Nothing, EffectTargets.Caster) with { Id = 9_000_202, MaxLevel = 1000, Turns = new PerLevel(-1, 0), Listens = TriggerListener.Caster, Triggers = [[], [], [blow], [], [], [], []] },
            after = RoundEncounterTests.Listen(FightEvent.TurnEnd) with
            {
                Id = 9_000_203, MaxLevel = 1000, Listens = TriggerListener.Caster, Triggers = [[], [], [], [blow], [], [], []], Criterion = "HasEffectWithSpecificId(\"caster\", 9000202)",
            },
            gift = Gift(EffectTargets.Caster);
        var (fight, me, _) = await TwoAsync(SpellRunTests.Spell(until, after) with { Inside = effect => effect == after ? [gift] : [] });
        FightSpell strikes = SpellRunTests.Spell(SpellRunTests.Does(EffectKind.FireDamage, EffectTargets.InArea, 5));
        fight.Cast(me, strikes, fight.Fighters[2].Cell);
        fight.Cast(me, strikes, fight.Fighters[2].Cell);
        Assert.Equal(1, Gifts(me));                      // with the first one, and no more
    }

    /// <summary>What waits for a spell says nothing of a weapon, and the other way round: the rows that want both name both.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_weapon_is_told_apart_from_a_spell(bool weapon)
    {
        if (Client.Value is null)
            return;
        int[] events = [FightEvent.BeforeCast, FightEvent.AfterCast, FightEvent.BeforeWeapon, FightEvent.AfterWeapon];
        SpellEffect[] listen = [.. events.Select(id => RoundEncounterTests.Listen(id) with { Id = 9_100_000 + id, Listens = TriggerListener.Caster, MaxLevel = 1000 })];
        var (fight, me, _) = await TwoAsync(SpellRunTests.Spell(listen) with { Inside = effect => [SpellRunTests.Does(EffectAction.MovementPointsBoost, EffectTargets.Caster, 1) with { Id = effect.Id + 1_000_000, Turns = new PerLevel(1, 0) }] });
        fight.Cast(me, SpellRunTests.Spell(SpellRunTests.Does(EffectKind.FireDamage, EffectTargets.InArea, 5)) with { IsItem = weapon }, fight.Fighters[2].Cell);
        Assert.Equal(weapon ? events[2..] : events[..2], events.Where(id => me.Lasting.Any(each => each.Effect.Id == 10_100_000 + id)));
    }

    /// <summary>All that a state does, however deep it is, but for what the client itself has switched off; and how deep in it another one is.</summary>
    private static List<SpellEffect> Rows(SpellBook book, SpellState state, int level)
    {
        List<SpellEffect> all = [];
        HashSet<int> seen = [], states = [state.Id];
        void Take(IEnumerable<SpellEffect> effects, int at)
        {
            foreach (SpellEffect effect in effects)
            {
                if (effect.Criterion.Trim() is var asks && (asks == "False" || asks.EndsWith("and False", StringComparison.Ordinal)) || !seen.Add(effect.Id))
                    continue;
                all.Add(effect);
                Take(book.Within(effect), at);
                if (effect.Action == EffectAction.PutState && effect.Values.Count > 0 && states.Add(effect.Values[0].Rounded(1)) && book.State(effect.Values[0].Rounded(1)) is { } other)
                    Take(other.Effects.Select(book.Effect).OfType<SpellEffect>(), 1);
            }
        }

        Take(state.Effects.Select(book.Effect).OfType<SpellEffect>().Where(effect => effect.IsAt(level)), level);
        return all;
    }

    /// <summary>How somebody is who fights with one of them; between them there is one for each condition there is.</summary>
    private static readonly (Dictionary<FighterStat, int> Stats, int[] Hands)[] Kinds =
    [
        (new() { [FighterStat.FireMastery] = 300, [FighterStat.WaterMastery] = 300, [FighterStat.EarthMastery] = 300, [FighterStat.AirMastery] = 200, [FighterStat.Range] = 0, [FighterStat.ActionPoints] = 9, [FighterStat.Lock] = 400 }, [TwoHanded, 519]),
        (new()
        {
            [FighterStat.ElementalMastery] = 100, [FighterStat.WaterMastery] = 100, [FighterStat.MeleeMastery] = 200, [FighterStat.CriticalMastery] = 100, [FighterStat.RearMastery] = 10, [FighterStat.HealingMastery] = 50, [FighterStat.CriticalHit] = 100, [FighterStat.Block] = 60,
            [FighterStat.Range] = 4, [FighterStat.ActionPoints] = 16, [FighterStat.MovementPoints] = 7, [FighterStat.WakfuPoints] = 12, [FighterStat.Dodge] = 500, [FighterStat.Lock] = 10, [FighterStat.Initiative] = 10,
        }, [OneHanded, Shield]),
        (new()
        {
            [FighterStat.AirMastery] = 200, [FighterStat.CriticalHit] = 45, [FighterStat.Block] = 100, [FighterStat.Range] = 1, [FighterStat.ActionPoints] = 12, [FighterStat.MovementPoints] = 5, [FighterStat.Dodge] = 20, [FighterStat.Lock] = 300,
        }, [OneHanded, Dagger]),
        (new() { [FighterStat.EarthMastery] = 200, [FighterStat.Range] = 7, [FighterStat.ActionPoints] = 11, [FighterStat.MovementPoints] = 6, [FighterStat.Dodge] = 900, [FighterStat.CriticalHit] = 10, [FighterStat.WakfuPoints] = 1 }, [OneHanded]),
    ];

    /// <summary>What it has in its hands in one turn and another: some ask for it each time they are set off.</summary>
    private static readonly int[][] Hands = [[TwoHanded], [111], [223], [254], [108], [OneHanded, Shield], [OneHanded]];

    private static SpellEffect Row(int id, int action, EffectTargets to, params float[] values) => SpellRunTests.Does(action, to, values) with { Id = 9_000_000 + id, MaxLevel = 1000 };

    /// <summary>A fight in which all that sublimations wait for happens, round after round.</summary>
    private async Task<Fighter> PlayedAsync(FightSpells spells, IReadOnlyList<FightSpell> passives, int kind, Action<SpellEffect, Fighter, int> hears, List<IToClient> told, Action<Fighter, int>? each = null)
    {
        const EffectTargets enemy = EffectTargets.InArea | EffectTargets.Enemies, ally = EffectTargets.InArea | EffectTargets.Allies, foes = EffectTargets.Enemies;
        int uid = 100;
        FightSpell Does(params SpellEffect[] effects) => spells.With(SpellRunTests.Spell(effects)) with
        {
            Uid = ++uid, Id = uid, Level = 200, Cost = 2, MaxRange = 30, CriticalEffects = [.. effects.Select(effect => effect with { Critical = true, Id = effect.Id + 500 })],
        };
        SpellEffect Blow(int id, int action, params EffectMark[] marks) => Row(id, action, enemy, 40) with { Marks = [.. marks.Select(mark => (int)mark)] };
        FightSpell fire = Does(Blow(1, 2, EffectMark.SingleTarget)) with { Element = Element.Fire }, water = Does(Blow(2, 4)) with { Element = Element.Water, WakfuCost = 1 },
            earth = Does(Blow(3, 3, EffectMark.Area) with { Area = AreaShape.Circle, AreaSize = [1] }) with { Element = Element.Earth, Cost = 4 }, air = Does(Blow(4, 5, EffectMark.SingleTarget)) with { Element = Element.Air },
            weapon = Does(Blow(5, 5)) with { IsItem = true }, mends = Does(Row(6, EffectAction.WaterHeal, ally, 40) with { Marks = [(int)EffectMark.SingleTarget] }) with { Element = Element.Water },
            arms = Does(Row(7, EffectAction.ArmorGift, ally, 100, 0)), takes = Does(Row(8, EffectAction.ActionPointsLoss, enemy, 4), Row(9, EffectAction.MovementPointsLoss, enemy, 4), Row(10, 178, enemy, 5) with { Turns = new PerLevel(1, 0) }),
            hops = Does(Row(11, EffectAction.TeleportCaster, EffectTargets.InArea)), pushes = Does(Row(12, EffectAction.Push, enemy, 1)), shies = Does(Row(14, EffectAction.Push, EffectTargets.Caster, 1, 0, 5) with { Area = AreaShape.Nothing }), burns = Does(Blow(13, 2)) with { IsPassive = true },
            nudges = Does(Row(15, EffectAction.Push, ally, 1)), hammers = Does(Blow(16, 2)) with { Effects = [Blow(16, 2) with { Values = [new(4000, 0)] }] }, spends = Does(Row(17, EffectAction.WakfuPointsLoss, EffectTargets.Caster, 1)),
            shines = Does(Blow(18, 1083)), decays = Does(Blow(19, 917)), calls = Does(Row(20, EffectAction.Summon, EffectTargets.InArea, 5466, 1));
        // What the enemies do in their turns: from near and from afar, and what takes away points.
        SpellEffect starts = RoundEncounterTests.Listen(FightEvent.TurnStart) with { Id = 9_000_100, Listens = TriggerListener.Caster, MaxLevel = 1000 };
        SpellEffect[] does =
        [
            Row(101, 2, foes, 60) with { Area = AreaShape.Nothing }, Row(102, 4, foes, 60) with { Area = AreaShape.Nothing }, Row(103, EffectAction.ActionPointsLoss, foes, 6) with { Area = AreaShape.Nothing },
            Row(104, EffectAction.MovementPointsLoss, foes, 6) with { Area = AreaShape.Nothing }, Row(105, 90, foes, 20) with { Area = AreaShape.Nothing, Turns = new PerLevel(1, 0) },
        ];
        FightSpell strikes = spells.With(SpellRunTests.Spell(starts)) with { Level = 200, Inside = effect => effect == starts ? does : [] };
        Challenger me = Me(Kinds[kind].Stats, passives, hands: Kinds[kind].Hands) with { WorldProperties = [] };
        Challenger Foe(long id, int health, bool hits) => Bag(id, health) with { Initiative = 500, Passives = hits ? [strikes] : [], Properties = hits ? [] : [FightProperty.HasNoTurns], Stat = stat => stat == FighterStat.Lock ? 30 : 0 };
        Challenger Friend(long id) => new(id, ActorKind.Player, 7, 200, Here) { Client = _player, Health = 5000, ActionPoints = 6 };
        Fight fight = Of(me, [Foe(-2, 1_000_000, true), Foe(-3, 1_000_000, true), .. Enumerable.Range(0, 12).Select(which => Foe(-10 - which, 30, false))], [Friend(2), Friend(3)], hears, told);
        Fighter self = await StartedAsync(fight);
        Fighter[] friends = [.. fight.Fighters.Skip(1).Take(2)], big = [.. fight.Fighters.Where(each => each.Id is -2 or -3)];
        Queue<Fighter> weak = new(fight.Fighters.Where(each => each.Id <= -10));
        static Cell At(int x, int y) => new(x, y, 0);
        for (int guard = 0; guard < 400 && !fight.Over && self.Alive && fight.Round < 14; guard++)
        {
            if (fight.Current is not { } now || !fight.OwnsTurn(_player))
            {
                await fight.ShownAsync(_player);
                continue;
            }
            if (now == self)
            {
                int round = fight.Round;
                each?.Invoke(self, round);
                bool near = round % 2 == 1;
                foreach (var (who, where) in fight.Fighters.Where(other => other.Id <= -10).Select((who, place) => (who, At(-6 + place, 8))))
                    who.Cell = where;
                big[0].ActionPoints = big[0].MovementPoints = 20;
                (self.Cell, big[0].Cell, big[1].Cell) = (At(0, 0), At(1, 0), near ? At(0, 1) : At(0, 3));
                (friends[0].Cell, friends[1].Cell) = near ? (At(-1, 0), At(0, -1)) : (At(-8, -8), At(-8, -7));
                big[0].Direction = (round % 4) switch { 0 => 1, 1 => 5, 2 => 3, _ => 7 };
                (self.ActionPoints, self.WakfuPoints) = (Math.Max(self.ActionPoints, 40), Math.Max(self.WakfuPoints, 5));
                void Cast(FightSpell spell, Cell cell)
                {
                    self.ActionPoints = Math.Max(self.ActionPoints, 12);
                    fight.Cast(self, spell with { PerTurn = 0 }, cell);
                }

                void Strikes(FightSpell spell, Fighter? who = null, Cell? at = null)
                {
                    who ??= big[0];
                    who.ActionPoints = who.WakfuPoints = who.MovementPoints = 20;
                    fight.Cast(who, spell, at ?? self.Cell);
                }

                if (round > 1)
                    self.Who = self.Who with { WeaponTypes = Hands[round % Hands.Length].ToHashSet() };
                if (round == 3)
                    fight.Broadcast(FightEvent.Reinforcements);
                if (round % 3 == 0)
                    big[0].SetArmor(300);
                FightSpell[] each4 = [fire, water, earth, air];
                if (round is 1 or 2 or 4 or 6 or 8 or 10)  // of one element only
                    for (int times = 0; times < 2; times++)
                        Cast(round < 3 ? fire : each4[round / 2 % 4], big[0].Cell);
                else if (round == 12)                      // nobody is hit
                {
                    friends[1].SetHealth(300, most: false);
                    Cast(mends, friends[1].Cell);
                }
                else
                {
                    foreach (FightSpell spell in round % 4 == 1 ? each4 : each4.Reverse())
                    {
                        Cast(spell, big[0].Cell);
                        Cast(spell, big[1].Cell);
                    }
                    Cast(weapon, big[0].Cell);
                    foreach (FightSpell spell in new[] { fire, burns, earth, water, round == 9 ? fire : hammers })
                        Strikes(spell);
                    big[1].Cell = At(4, 0);
                    Strikes(air, big[1]);
                    Strikes(calls, big[0], At(5, 5));
                    if (fight.StandingAt(At(5, 5)) is { } called)
                        Cast(fire, called.Cell);
                    self.Heal(3000);
                    foreach (int lowest in new[] { 0, 1, 2, 3 })
                    {
                        big[0].Who = big[0].Who with { Stat = stat => stat - FighterStat.FireResistance == lowest ? -10 : stat == FighterStat.Lock ? 30 : 0 };
                        Cast(decays, big[0].Cell);
                    }
                    Cast(shines, big[0].Cell);
                    Cast(spends, self.Cell);
                    big[1].SetHealth(1000, most: false);
                    Cast(fire, big[1].Cell);
                    big[1].SetHealth(900_000, most: false);
                    if (round % 4 == 1)
                    {
                        self.SetArmor(0);
                        Strikes(air);
                    }
                    friends[1].SetHealth(300, most: false);
                    Cast(mends, friends[1].Cell);
                    friends[1].Cell = At(0, -5);
                    friends[1].SetArmor(0);
                    foreach (Fighter friend in friends)
                    {
                        friend.SetHealth(2000, most: false);
                        Cast(arms, friend.Cell);
                        Cast(arms, friend.Cell);
                        Cast(mends, friend.Cell);
                    }
                    Cast(takes, big[0].Cell);
                    Cast(burns, big[0].Cell);
                    foreach (Cell far in new[] { At(2, 2), At(3, 0), At(9, 0) })
                    {
                        big[0].Cell = far;
                        big[0].SetArmor(20);
                        Cast(fire, far);
                        Cast(air, far);
                        Cast(earth, far);
                    }
                    big[0].Cell = At(1, 0);
                    foreach (int _ in new[] { 0, 1 })
                        if (weak.TryDequeue(out Fighter? victim))
                        {
                            victim.Cell = At(0, 2);
                            Cast(fire, victim.Cell);
                        }
                    Cast(pushes, big[0].Cell);
                    self.Cell = At(-4, 4);
                    Cast(shies, At(-4, 6));
                    self.Cell = At(0, 0);
                    big[0].Cell = At(1, 0);
                    Cast(hops, At(-1, 1));
                    Cast(earth, big[0].Cell);
                    self.Cell = At(0, 0);
                    fight.Walk(big[0], [At(1, 0), At(2, 0), At(3, 0)]);
                    big[0].Cell = At(1, 0);
                    big[1].Cell = At(4, 4);
                    self.MovementPoints = Math.Max(self.MovementPoints, 6);
                    fight.Walk(self, [At(0, 0), At(0, -1), At(0, -2)]);
                    self.Cell = At(0, 0);
                }

                if (round == 10)
                    big[0].Cell = At(4, 0);
                if (round is 8 or 9)
                    self.SetHealth(round == 8 ? 2510 : 300, most: false);
                else if (round is not 10)
                    self.SetHealth(self.MostHealth, most: false);
                self.ActionPoints = round < 6 ? 6 - round : round == 6 ? 8 : 0;
                self.MovementPoints = round < 6 ? 5 - round : round == 6 ? 6 : 0;
            }
            else if (now.Id > 0)
            {
                now.ActionPoints = 20;
                now.Cell = At(-1, 0);
                if (fight.Round % 3 != 0)
                    fight.Cast(now, mends with { MinRange = 0 }, self.Cell);
                fight.Cast(now, arms, self.Cell);
                (self.Cell, now.Cell) = (At(-4, -4), At(-4, -5));
                fight.Cast(now, nudges, self.Cell);
                (self.Cell, now.Cell) = (At(0, 0), At(-1, 0));
            }
            await fight.PassAsync(_player);
        }

        return self;
    }

    /// <summary>
    /// How many have a row that these fights do not reach. Most are for the Huppermage alone, or ask for what does not happen here: a value over 32000,
    /// somebody killed by its flames, a weapon of one kind in one of its turns. Lower it when more is reached; never raise it for something that has stopped working.
    /// </summary>
    private const int KnownUndone = 27;

    /// <summary>
    /// What each one does by the rows of the client, against what comes of it in such fights, with one of them on and with as many as add up.
    /// A row here is one that nothing in these fights has carried out: the engine does nothing with it, or it needs what they do not have.
    /// </summary>
    [Fact]
    public async Task Hardly_any_does_less_than_the_rows_of_the_client_say()
    {
        if (Client.Value is not { } client)
            return;
        const int together = 16;
        var lines = new System.Collections.Concurrent.ConcurrentBag<string>();
        var all = client.All.GroupBy(item => client.StateOf(item).State.Id).OrderBy(same => same.Key).Select(same => (First: same.First(), client.StateOf(same.First()).State)).ToList();
        await Parallel.ForEachAsync(all.Select((one, place) => (one, place)).GroupBy(each => each.place / together, each => each.one), async (some, _) =>
        {
            HashSet<int> done = [];
            static int LevelIn(SpellState state, int kind) => kind switch { 1 => 1, 2 => (state.MaxLevel + 1) / 2, _ => state.MaxLevel };
            for (int kind = 0; kind < Kinds.Length; kind++)
                await PlayedAsync(client.Spells, [.. some.Select(one => client.Spells.Being(one.State.Id, LevelIn(one.State, kind))), .. client.OfBreed], kind, (effect, _, _) => done.Add(effect.Id), []);
            foreach (var (first, state) in some)
            {
                HashSet<int> rows = [.. Enumerable.Range(0, Kinds.Length).SelectMany(kind => Rows(client.Book, state, LevelIn(state, kind)))
                    .Where(effect => !EffectAction.Gathers(effect.Action)).Select(effect => effect.Id)];
                int[] left = [.. rows.Except(done).Order()];
                if (left.Length > 0)
                    lines.Add($"{first.Id} state {state.Id}: {left.Length} of {rows.Count}: {string.Join(' ', left.Select(id => $"{id}/{client.Book.Effect(id)!.Action}"))}");
            }
        });

        output.WriteLine(string.Join('\n', lines.Order()));
        Assert.True(lines.Count <= KnownUndone, $"{lines.Count} of {all.Count} sublimations with something undone, more than {KnownUndone}:\n{string.Join('\n', lines.Order())}");
    }
}
