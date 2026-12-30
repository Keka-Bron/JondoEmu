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
/// hero whatever it casts for him, and hears of every wait that changes on either.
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
        var codec = new GameCodec();
        _ = Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                    if (await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer) is not { } bytes) return;
                    else if (codec.Decode(bytes).Content is FightSpellCooldownEvent told) waits[told.CharacterId] = told;
            }
            catch (Exception ex) when (ex is System.IO.IOException or ObjectDisposedException or OperationCanceledException) { }
        });
        pipe.Session.State.Breed = breed;
        pipe.Session.State.CharacterLevel = 200;
        Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
        using (SessionContext.Push(pipe.Session))
        {
            var group = new MobSpawnManager.MobGroup { MobId = -owner, Members = [new() { Monster = new() { Id = 494, Look = "{1}" }, Level = 200 }] };
            await FightHandler.InitiateFightFromMobCollision(pipe.ToClient, group, Map, arenaMapId: Board, solo: false);
            var fight = Assert.IsType<FightInstance>(FightHandler.FightById(pipe.Session.State.FightId));
            await FightHandler.InTurnAsync(fight, () => FightHandler.StartFightAsync(fight));
            return new Table
            {
                Pipe = pipe, Package = _package, Fight = fight, Owner = fight.Buscar(owner)!, Hero = fight.Buscar(hero)!,
                Waits = waits, Stop = stop, Row = InARow(),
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
