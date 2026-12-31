using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// A player's client playing his own character and a hero of the same class and level: it casts for the
/// hero whatever it casts for him, hears of every wait that changes on either, and why a cast was refused.
/// </summary>
[Collection("Heroes gameplay")]
public sealed class HeroCastsLikeHisOwnerTests : IDisposable
{
    private const long Map = 990_313_001, Board = 191105026;
    private const int Feca = 1, Uginak = 18;

    private readonly HeroesTestPackage _package = new();
    private static long _account = 8_970_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 64;

    public void Dispose() => _package.Dispose();

    /// <summary>A fight begun by a character with a hero of his class, and what his client was told.</summary>
    private sealed class Table : IAsyncDisposable
    {
        public required ClientPipe Pipe { get; init; }
        public required HeroesTestPackage Package { get; init; }
        public required FightInstance Fight { get; init; }
        public required Fighter Owner { get; init; }
        public required Fighter Hero { get; init; }
        public required ConcurrentDictionary<long, FightSpellCooldownEvent> Waits { get; init; }
        public required ConcurrentQueue<TextInformationEvent> Told { get; init; }
        public required ConcurrentDictionary<long, FightActorContextEvent> Bars { get; init; }
        public required CancellationTokenSource Stop { get; init; }
        public required int[] Row { get; init; }
        public Fighter Foe => Fight.Rojo.First();

        /// <summary>The turn of one of the two, whole again and with nothing left on the board.</summary>
        public async Task TurnOf(Fighter who)
        {
            foreach (var f in Fight.Todos) { f.MaxHP = 60000; f.CurrentHP = 60000; }
            using (SessionContext.Push(Pipe.Session))
                foreach (var each in new[] { who == Owner ? Hero : Owner, who })
                    await FightHandler.InTurnAsync(Fight, () => FightHandler.FreshTurnAsync(Pipe.ToClient, Fight, each, withoutSummons: true));
            who.CurrentAP = who.MaxAP = 12;
            Fight.TurnOrder.Remove(who);
            Fight.TurnOrder.Insert(Math.Min(Fight.CurrentTurnIndex, Fight.TurnOrder.Count), who);
            Assert.Same(who, Fight.CurrentFighter);
        }

        /// <summary>The client's own request, and whether the spell was cast.</summary>
        public async Task<bool> Cast(Fighter who, int spell, int cell)
        {
            int before = who.LanzadosEsteTurno.GetValueOrDefault(spell);
            await FightHandler.HandleLiveRequestAsync(Pipe.Session, new GameActionFightCastRequest(cell, spell), 1);
            return who.LanzadosEsteTurno.GetValueOrDefault(spell) > before;
        }

        /// <summary>A cast the server refuses, and the warning the client gets for it (0, none).</summary>
        public async Task<(int Id, string Words)> Refused(Fighter who, int spell, int cell)
        {
            Told.Clear();
            Assert.False(await Cast(who, spell, cell), $"{spell} was cast on {cell}");
            for (int n = 0; n < 40 && Told.IsEmpty; n++) await Task.Delay(50);
            return Told.TryDequeue(out var why) && why.MessageType == TextInformationType.TextInformationError
                ? (why.MessageId, string.Join(",", why.Parameters)) : (0, "");
        }

        /// <summary>What the client was last told that fighter waits for, once it says so of that spell.</summary>
        public async Task<int> ToldWait(Fighter who, int spell)
        {
            for (int n = 0; n < 40; n++)
            {
                if (Waits.TryGetValue(who.Id, out var told) && told.Cooldowns.FirstOrDefault(c => c.SpellId == spell) is { Cooldown: > 0 } wait)
                    return wait.Cooldown;
                await Task.Delay(50);
            }
            return 0;
        }

        public async ValueTask DisposeAsync()
        {
            using (SessionContext.Push(Pipe.Session))
                if (FightHandler.FightById(Pipe.Session.State.FightId) is { } left) await FightHandler.AbandonFromOutsideAsync(left, Owner.Id);
            Package.Groups.DisconnectAll(Owner.Id);
            SessionRegistry.Unregister(Pipe.Session);
            Stop.Cancel();
            await Pipe.DisposeAsync();
        }
    }

    private async Task<Table> OpenAsync(int breed)
    {
        if (MapManager.GetFightWalkable(Board) == null) MapManager.Initialize();
        long account = Interlocked.Add(ref _account, 64);
        string tag = Guid.NewGuid().ToString("N")[..6];
        long New(string name) => DatabaseManager.CreateCharacter(account, 1, name + tag, breed, 0, 1,
            [-1, -1, -1, -1, -1], Map, 200, 0, 0, Array.Empty<(int, int)>());
        long owner = New("Jefe-"), hero = New("Heroe-");
        var pipe = await ClientPipe.OpenAsync(account, owner, Map, "Jefe-" + tag);
        var stop = new CancellationTokenSource();
        var waits = new ConcurrentDictionary<long, FightSpellCooldownEvent>();
        var said = new ConcurrentQueue<TextInformationEvent>();
        var bars = new ConcurrentDictionary<long, FightActorContextEvent>();
        var codec = new GameCodec();
        _ = Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                    if (await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer) is not { } bytes) return;
                    else
                        switch (codec.Decode(bytes).Content)
                        {
                            case FightSpellCooldownEvent told: waits[told.CharacterId] = told; break;
                            case TextInformationEvent line: said.Enqueue(line); break;
                            case FightActorContextEvent bar: bars[bar.ActorId] = bar; break;
                        }
            }
            catch (Exception ex) when (ex is System.IO.IOException or ObjectDisposedException or OperationCanceledException) { }
        });
        pipe.Session.State.Breed = breed;
        pipe.Session.State.CharacterLevel = 200;
        Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
        using (SessionContext.Push(pipe.Session))
        {
            var group = new MobSpawnManager.MobGroup { MobId = -owner, Members = [new() { Monster = new() { Id = 494, Look = "{1}" }, Level = 200 }] };
            await FightHandler.InitiateFightFromMobCollision(pipe.Session, group, Map, arenaMapId: Board, solo: false);
            var fight = Assert.IsType<FightInstance>(FightHandler.FightById(pipe.Session.State.FightId));
            await FightHandler.InTurnAsync(fight, () => FightHandler.StartFightAsync(fight));
            return new Table
            {
                Pipe = pipe, Package = _package, Fight = fight, Owner = fight.Buscar(owner)!, Hero = fight.Buscar(hero)!,
                Waits = waits, Told = said, Bars = bars, Stop = stop, Row = InARow(),
            };
        }
    }

    public static IEnumerable<object[]> Classes() => Enumerable.Range(1, 20).Where(b => b != 19).Select(b => new object[] { b });

    [Theory, MemberData(nameof(Classes))]
    public async Task A_hero_casts_every_spell_his_owner_can(int breed)
    {
        await using var t = await OpenAsync(breed);
        var spells = t.Hero.HechizosDeInvocado.Select(s => s.Spell).Append(0).ToList();
        Assert.True(spells.Count > 20, $"{spells.Count} spells");
        var cast = new Dictionary<Fighter, HashSet<int>>();
        foreach (var who in new[] { t.Owner, t.Hero })
        {
            var done = cast[who] = [];
            var other = who == t.Owner ? t.Hero : t.Owner;
            foreach (int spell in spells)
                foreach (int distance in new[] { 2, 1, 3, 5, 0, -1 }) // At the foe that far, at oneself, at the ally.
                {
                    await t.TurnOf(who);
                    who.CellId = t.Row[0];
                    t.Foe.CellId = distance == -1 ? t.Row[^1] : t.Row[Math.Max(1, distance)];
                    other.CellId = distance == -1 ? t.Row[2] : t.Row[^1];
                    int aimed = distance == 0 ? t.Row[0] : distance == -1 ? t.Row[2] : t.Row[distance];
                    if (await t.Cast(who, spell, aimed) || await t.Cast(who, spell, t.Row[^2])) { done.Add(spell); break; }
                }
        }
        // A side shares some spells in a round, as the client's data has it (SharedCasts): the owner's took theirs.
        var refused = cast[t.Owner].Except(cast[t.Hero]).Where(spell => SharedCasts.Limits(spell).Total == 0).ToList();
        Assert.True(cast[t.Owner].Count > spells.Count / 2, $"the owner cast {cast[t.Owner].Count} of {spells.Count}");
        Assert.True(refused.Count == 0, $"class {breed}: only the owner casts {string.Join(", ", refused)}");
    }

    /// <summary>
    /// Clamor de la Manada takes a round off Lanzagozquetes's wait. The hero's stayed shut on his player's
    /// client, which nobody told, though the server would have let him cast it.
    /// </summary>
    [Fact]
    public async Task The_client_hears_of_the_waits_a_heros_own_spell_changes()
    {
        const int Clamor = 14357, Lanzagozquetes = 13774;
        await using var t = await OpenAsync(Uginak);
        if (t.Hero.HechizosDeInvocado.All(s => s.Spell != Clamor)) t.Hero.HechizosDeInvocado = [.. t.Hero.HechizosDeInvocado, (Clamor, 2)];
        foreach (var who in new[] { t.Owner, t.Hero })
        {
            await t.TurnOf(who);
            who.CellId = t.Row[0]; t.Foe.CellId = t.Row[2]; (who == t.Owner ? t.Hero : t.Owner).CellId = t.Row[^1];
            who.Recarga[Lanzagozquetes] = 3;
            t.Waits.Clear();
            Assert.True(await t.Cast(who, Clamor, t.Row[2]) || await t.Cast(who, Clamor, t.Row[1]) || await t.Cast(who, Clamor, t.Row[0]),
                "Clamor de la Manada was not cast");
            Assert.Equal(2, who.Recarga.GetValueOrDefault(Lanzagozquetes));
            Assert.Equal(2, await t.ToldWait(who, Lanzagozquetes));
        }
    }

    /// <summary>A spell with a global cooldown (Barricada) makes the allies wait too, whoever of the two casts it.</summary>
    [Fact]
    public async Task The_client_hears_of_the_wait_one_of_them_lays_on_the_other()
    {
        const int Barricada = 12979;
        await using var t = await OpenAsync(Feca);
        foreach (var (who, other) in new[] { (t.Hero, t.Owner), (t.Owner, t.Hero) })
        {
            await t.TurnOf(who);
            t.Waits.Clear();
            who.CellId = t.Row[0]; other.CellId = t.Row[2]; t.Foe.CellId = t.Row[^1];
            Assert.True(await t.Cast(who, Barricada, t.Row[0]), "Barricada was not cast");
            int waits = other.Recarga.GetValueOrDefault(Barricada);
            Assert.True(waits > 0, "the ally waits for nothing");
            Assert.Equal(waits, await t.ToldWait(other, Barricada));
        }
    }

    /// <summary>
    /// Every reason the server has not to cast a spell is told in the client's own words, for the owner and for
    /// his hero. It said nothing: the spell went off the pointer and that was all the player saw.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_refused_cast_says_why(bool hero)
    {
        const int Iop = 8;
        await using var t = await OpenAsync(Iop);
        Fighter who = hero ? t.Hero : t.Owner, other = hero ? t.Owner : t.Hero;
        var known = t.Hero.HechizosDeInvocado.Select(s => s.Spell).Where(s => SharedCasts.Limits(s).Total == 0)
            .Select(s => (Spell: s, Is: FightHandler.LimitesDelQueLanza(t.Pipe.Session, t.Hero, s))).ToList();
        int A(Func<FightHandler.LimitesDelHechizo, bool> like) => known.First(s => like(s.Is)).Spell;
        const int Line = SpellLevelFlags.CastInLine, Diagonal = SpellLevelFlags.CastInDiagonal, Sees = SpellLevelFlags.CastTestLos;
        async Task Ready()
        {
            await t.TurnOf(who);
            who.CellId = t.Row[0]; t.Foe.CellId = t.Row[2]; other.CellId = t.Row[^1];
        }

        int near = A(l => l.AlcanceMinimo <= 1 && l.AlcanceMaximo is > 1 and < 5 && !l.NeedFreeCell);
        await Ready(); who.CurrentAP = 1;
        Assert.Equal((170, $"1,{FightHandler.LimitesDelQueLanza(t.Pipe.Session, who, near).Cost}"), await t.Refused(who, near, t.Row[2]));
        await Ready();
        var far = await t.Refused(who, near, t.Row[^1]);
        Assert.True(far.Id == 171 && far.Words.EndsWith(",7"), $"{far}");
        await Ready();
        Assert.Equal((172, ""), await t.Refused(who, A(l => l.NeedFreeCell && l.AlcanceMinimo <= 2 && l.AlcanceMaximo >= 2), t.Row[2]));
        Assert.Equal((193, ""), await t.Refused(who, near, 0));
        Assert.Equal((193, ""), await t.Refused(who, near, 9999));

        // Off its line: two cells along the row and one across.
        int straight = A(l => (l.Flags & (Line | Diagonal)) == Line && l.AlcanceMaximo >= 3 && l.AlcanceMinimo <= 3);
        int aside = Enumerable.Range(1, 559).First(c => MapGeometry.CellToPoint(c) is var p && MapGeometry.CellToPoint(t.Row[0]) is var from
            && p.Item1 != from.Item1 && p.Item2 != from.Item2
            && Math.Abs(p.Item1 - from.Item1) + Math.Abs(p.Item2 - from.Item2) == Math.Max(3, FightHandler.LimitesDelQueLanza(t.Pipe.Session, who, straight).AlcanceMinimo)
            && Math.Abs(p.Item1 - from.Item1) != Math.Abs(p.Item2 - from.Item2));
        who.Range = 6;
        var line = await t.Refused(who, straight, aside);
        Assert.True(line.Id == 173, $"{line}");
        who.Range = 0;

        // Behind somebody.
        int seen = A(l => (l.Flags & Sees) != 0 && l.AlcanceMaximo >= 4 && l.AlcanceMinimo <= 4);
        await Ready(); t.Foe.CellId = t.Row[4]; other.CellId = t.Row[2];
        Assert.Equal((174, ""), await t.Refused(who, seen, t.Row[4]));

        // Its wait, which the client is told again; its caps, and the turn of another.
        await Ready(); who.Recarga[near] = 2; t.Waits.Clear();
        Assert.Equal((175, ""), await t.Refused(who, near, t.Row[2]));
        Assert.Equal(2, await t.ToldWait(who, near));
        who.Recarga[near] = 0;
        int capped = A(l => l.PorTurno > 0 && l.AlcanceMinimo <= 2 && l.AlcanceMaximo >= 2 && !l.NeedFreeCell && (l.Flags & Diagonal) == 0);
        await Ready(); who.LanzadosEsteTurno[capped] = 99;
        Assert.Equal((175, ""), await t.Refused(who, capped, t.Row[2]));
        int once = A(l => l.PorObjetivo > 0 && l.AlcanceMinimo <= 2 && l.AlcanceMaximo >= 2 && !l.NeedFreeCell && (l.Flags & Diagonal) == 0);
        await Ready(); who.LanzadosPorObjetivo[(once, t.Foe.Id)] = 99;
        Assert.Equal((175, ""), await t.Refused(who, once, t.Row[2]));
        await t.TurnOf(who);
        t.Fight.TurnOrder.Remove(t.Foe);
        t.Fight.TurnOrder.Insert(Math.Min(t.Fight.CurrentTurnIndex, t.Fight.TurnOrder.Count), t.Foe);
        Assert.Equal((175, ""), await t.Refused(who, near, t.Row[2]));
        if (!hero) return;
        await Ready();
        Assert.Equal((169, ""), await t.Refused(who, 32446, t.Row[2]));
    }

    /// <summary>What a side casts once a round: the second of the two is told, and nobody else's turn takes it back.</summary>
    [Fact]
    public async Task The_cast_the_other_one_spent_for_the_side_says_so()
    {
        await using var t = await OpenAsync(Feca);
        int shared = t.Hero.HechizosDeInvocado.Select(s => s.Spell).First(s => SharedCasts.Limits(s).Total == 1);
        async Task<int> On(Fighter who, Fighter other, Func<int, Task<bool>> cast)
        {
            foreach (int cell in new[] { 2, 1, 3, 0 })
            {
                await t.TurnOf(who);
                who.CellId = t.Row[0]; t.Foe.CellId = t.Row[2]; other.CellId = t.Row[^1];
                if (await cast(t.Row[cell])) return t.Row[cell];
            }
            return -1;
        }
        int landed = await On(t.Owner, t.Hero, cell => t.Cast(t.Owner, shared, cell));
        Assert.True(landed >= 0, $"{shared} was not cast");
        // The hero, who has yet to play in this round, sees it wait: the client does not count what a side shares.
        Assert.Equal(1, await t.ToldWait(t.Hero, shared));
        await t.TurnOf(t.Hero);
        t.Hero.CellId = t.Row[0]; t.Foe.CellId = t.Row[2]; t.Owner.CellId = t.Row[^1];
        Assert.Equal((175, ""), await t.Refused(t.Hero, shared, landed));
    }

    /// <summary>
    /// A spell the fight itself gives (3405, or lent against a monster) is on the hero's bar and is cast, as his
    /// owner's: his list was made as he came in, so his player neither saw it nor could cast it. The row is that
    /// of 30469, one of the 134 that give a spell, with Flecha Voraz for the spell.
    /// </summary>
    [Fact]
    public async Task A_spell_the_fight_gives_a_hero_is_his_to_cast()
    {
        const int Iop = 8, Given = 32446, GivenLevel = 86192;
        await using var t = await OpenAsync(Iop);
        foreach (var who in new[] { t.Owner, t.Hero })
        {
            await t.TurnOf(who);
            who.CellId = t.Row[0]; t.Foe.CellId = t.Row[4]; (who == t.Owner ? t.Hero : t.Owner).CellId = t.Row[^1];
            t.Bars.Clear();
            using (SessionContext.Push(t.Pipe.Session))
                await FightHandler.InTurnAsync(t.Fight, () => FightHandler.CastEffectsAsync(t.Pipe.ToClient, t.Fight, who, 30469, 1, who, who.CellId, false,
                    [new SpellEffect { EffectId = 3405, EffectUid = 900401, Value = GivenLevel, TargetMask = "C", Triggers = "I" }]));
            for (int n = 0; n < 40 && !t.Bars.ContainsKey(who.Id); n++) await Task.Delay(50);
            Assert.True(t.Bars.TryGetValue(who.Id, out var bar), "no bar for " + (who == t.Hero ? "the hero" : "the owner"));
            Assert.Contains(bar!.Spells, item => item.SpellId == Given);
            Assert.True(await t.Cast(who, Given, t.Row[4]), "the spell given was not cast");
        }
    }

    /// <summary>A straight run of eight fight cells.</summary>
    private static int[] InARow()
    {
        var walk = MapManager.GetFightWalkable(Board).ToHashSet();
        foreach (int from in walk.Order())
        {
            var (x, y) = MapGeometry.CellToPoint(from);
            var cells = walk.Where(c => MapGeometry.CellToPoint(c) is var p && p.Item2 == y && p.Item1 >= x && p.Item1 < x + 8)
                            .OrderBy(c => MapGeometry.CellToPoint(c).Item1).ToArray();
            if (cells.Length == 8) return cells;
        }
        throw new InvalidOperationException("no run of eight cells");
    }
}
