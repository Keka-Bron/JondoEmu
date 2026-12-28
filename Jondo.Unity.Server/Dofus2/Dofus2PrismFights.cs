using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Attacking the other city's prism and defending one's own: the alert to the side, the window where its characters
/// take a place or wait in the reserve (PrismInfo*, PrismFight*), and the honour of it.
/// </summary>
internal sealed partial class Dofus2Guilds
{
    /// <summary>The window's first row of defenders, and how many may wait behind it.</summary>
    private const int MainSlots = 7, ReserveSlots = 35;

    private const int PrismFight = 2;

    // PrismInfoInValidMessage's reasons and PrismFightStateUpdateMessage's states, as the client's frame tells them apart.
    private const uint NoFight = 1, FightBegun = 2, StateOver = 0, StateJoinable = 1, StateFighting = 2;

    private sealed class Siege(Dofus2Prism prism, Dofus2Player attacker)
    {
        public Dofus2Prism Prism { get; } = prism;
        public Dofus2Player Attacker { get; } = attacker;
        public List<Dofus2Player> Main { get; } = [];
        public List<Dofus2Player> Reserve { get; } = [];
        public HashSet<Dofus2Player> Watchers { get; } = [];
        public DateTime Started { get; } = DateTime.UtcNow;
        public volatile bool Fighting;
    }

    private static readonly ConcurrentDictionary<int, Siege> Sieges = new();

    private static bool InFight(Dofus2Prism prism) => Sieges.ContainsKey(prism.SubArea);
    private static bool AtPeace(Dofus2Prism prism) => DateTime.UtcNow - prism.PlacedAt < PrismPeace;

    private static CharacterMinimalPlusLookAndGradeInformations PlusGrade(Dofus2Player player) => new()
    {
        Id = (uint)player.ActorId, Level = (uint)player.Level, Name = player.Character.Name, EntityLook = Dofus2World.LookOf(player),
        Grade = (uint)GradeOf(player),
    };

    private static int GradeOf(Dofus2Player player) => Dofus2Alignment.Oaths.Of(player.Character.Id).HonourGrade;

    private static async Task ToSideAsync(int side, params NetworkMessage[] messages)
    {
        foreach (var player in Dofus2World.Online.Where(p => Dofus2Alignment.SideOf(p) == side).ToList()) await player.Connection.SendAsync(messages);
    }

    private static async Task ToWatchersAsync(Siege siege, params NetworkMessage[] messages)
    {
        List<Dofus2Player> watchers;
        lock (siege) watchers = [.. siege.Watchers];
        foreach (var watcher in watchers) await watcher.Connection.SendAsync(messages);
    }

    private static NetworkMessage[] AlertOf(Siege siege)
    {
        var (x, y) = Dofus2Interactives.PositionOf(siege.Prism.MapId);
        return [new PrismFightAttackedMessage
        {
            WorldX = x, WorldY = y, MapId = (int)siege.Prism.MapId, SubAreaId = (uint)siege.Prism.SubArea, PrismSide = siege.Prism.Side,
        }, new PrismFightStateUpdateMessage { State = siege.Fighting ? StateFighting : StateJoinable }];
    }

    /// <summary>To a character that comes in while its side is attacked.</summary>
    private static async Task TellSiegesAsync(Dofus2Player player)
    {
        foreach (var siege in Sieges.Values.Where(s => s.Prism.Side == Dofus2Alignment.SideOf(player))) await player.Connection.SendAsync(AlertOf(siege));
    }

    // ----- attacking ------------------------------------------------------------------------------------------

    private static async Task AttackPrismAsync(Dofus2Player player)
    {
        if (IsBusy(player) || PrismOn(player.MapId) is not { } prism || InFight(prism)) return;
        int side = Dofus2Alignment.SideOf(player);
        if (!OfACity(side) || side == prism.Side) { await SayAsync(player, 1, 143); return; }
        if (!HasWings(player)) { await SayAsync(player, 1, 148); return; }
        if (AtPeace(prism)) { await SayAsync(player, 1, 154); return; }
        if (!Dofus2Territories.HeartOpensTo(side, prism.SubArea)) { await SayAsync(player, 1, 157); return; }
        if (KindOf(prism.Side) is null) return;
        var siege = new Siege(prism, player);
        if (!Sieges.TryAdd(prism.SubArea, siege)) return;
        await Dofus2World.BroadcastAsync(prism.MapId, new GameContextRemoveElementMessage { Id = ActorIdOf(prism) });
        if (!await StartAsync(player, new PrismGuardian(siege), async () =>
            {
                Sieges.TryRemove(prism.SubArea, out _);
                await Dofus2World.BroadcastAsync(prism.MapId, new GameRolePlayShowActorMessage { Informations = ActorOf(prism) });
            })) return;
        await ToSideAsync(prism.Side, AlertOf(siege));
    }

    // ----- defending ------------------------------------------------------------------------------------------

    /// <summary>The defence of the territory where the character is: the client names no other.</summary>
    private static Siege? SiegeAround(Dofus2Player player) =>
        Sieges.GetValueOrDefault(Dofus2Maps.SubAreaOf(player.MapId)) is { } siege && siege.Prism.Side == Dofus2Alignment.SideOf(player) ? siege : null;

    private static PrismFightDefendersStateMessage StateOf(Siege siege)
    {
        lock (siege)
            return new PrismFightDefendersStateMessage
            {
                FightId = siege.Prism.SubArea, MainFighters = [.. siege.Main.Select(PlusGrade)], ReserveFighters = [.. siege.Reserve.Select(PlusGrade)],
            };
    }

    private static async Task PrismInfoAsync(Dofus2Player player, bool join)
    {
        if (!join)
        {
            // Closing the window gives the place up; the client says so by itself (ui.prism.AutoDisjoin).
            foreach (var watched in Sieges.Values)
            {
                bool watching;
                lock (watched) watching = watched.Watchers.Remove(player);
                if (watching) await LeaveSiegeAsync(watched, player);
            }
            await player.Connection.SendAsync(new PrismInfoCloseMessage());
            return;
        }
        if (SiegeAround(player) is not { } siege) { await player.Connection.SendAsync(new PrismInfoInValidMessage { Reason = NoFight }); return; }
        if (siege.Fighting) { await player.Connection.SendAsync(new PrismInfoInValidMessage { Reason = FightBegun }); return; }
        lock (siege) siege.Watchers.Add(player);
        await player.Connection.SendAsync(new PrismInfoValidMessage { WaitingForHelpInfo = WaitingSince(siege.Started, MainSlots) }, StateOf(siege),
            new PrismFightAttackerAddMessage { FightId = siege.Prism.SubArea, CharactersDescription = [PlusGrade(siege.Attacker)] });
    }

    private static Siege? WatchedBy(Dofus2Player player)
    {
        foreach (var siege in Sieges.Values)
            lock (siege) if (siege.Watchers.Contains(player)) return siege;
        return null;
    }

    private static async Task PrismJoinAsync(Dofus2Player player, bool join)
    {
        if (WatchedBy(player) is not { Fighting: false } siege) return;
        if (!join) { await LeaveSiegeAsync(siege, player); return; }
        if (!HasWings(player)) { await SayAsync(player, 1, 148); return; }
        if (IsBusy(player)) { await SayAsync(player, 1, 217); return; }
        bool main;
        lock (siege)
        {
            if (siege.Fighting || siege.Main.Contains(player) || siege.Reserve.Contains(player)) return;
            main = siege.Main.Count < MainSlots;
            if (!main && siege.Reserve.Count >= ReserveSlots) return;
            (main ? siege.Main : siege.Reserve).Add(player);
        }
        await ToWatchersAsync(siege, new PrismFightDefenderAddMessage { FightId = siege.Prism.SubArea, FighterMovementInformations = PlusGrade(player), InMain = main });
    }

    private static async Task LeaveSiegeAsync(Siege siege, Dofus2Player player)
    {
        Dofus2Player? successor = null;
        bool main;
        lock (siege)
        {
            if (siege.Fighting) return;
            main = siege.Main.Remove(player);
            if (!main && !siege.Reserve.Remove(player)) return;
            if (main && siege.Reserve.Count > 0)
            {
                successor = siege.Reserve[0];
                siege.Reserve.RemoveAt(0);
                siege.Main.Add(successor);
            }
        }
        // The client only takes a leaver out of the first row: for the reserve the whole state goes again.
        NetworkMessage news = main
            ? new PrismFightDefenderLeaveMessage { FightId = siege.Prism.SubArea, FighterToRemoveId = (uint)player.ActorId, Successor = (uint)(successor?.ActorId ?? 0) }
            : StateOf(siege);
        await ToWatchersAsync(siege, news);
        bool watching;
        lock (siege) watching = siege.Watchers.Contains(player);
        if (main && !watching) await player.Connection.SendAsync(news);
    }

    /// <summary>One of the reserve takes the place of a defender of a lower grade.</summary>
    private static async Task PrismSwapAsync(Dofus2Player player, uint targetId)
    {
        if (WatchedBy(player) is not { } siege) return;
        lock (siege)
        {
            int place = siege.Main.FindIndex(p => p.ActorId == targetId);
            if (siege.Fighting || place < 0 || !siege.Reserve.Contains(player) || GradeOf(player) <= GradeOf(siege.Main[place])) return;
            siege.Reserve[siege.Reserve.IndexOf(player)] = siege.Main[place];
            siege.Main[place] = player;
        }
        await ToWatchersAsync(siege, new PrismFightDefendersSwapMessage { FightId = siege.Prism.SubArea, FighterId1 = (uint)player.ActorId, FighterId2 = targetId });
    }

    private static async Task ForgetSiegesAsync(Dofus2Player player)
    {
        foreach (var siege in Sieges.Values)
        {
            lock (siege) siege.Watchers.Remove(player);
            await LeaveSiegeAsync(siege, player);
        }
    }

    // ----- the fight ------------------------------------------------------------------------------------------

    /// <summary>
    /// The honour of a prism's fight. Between characters it is an aggression's; without anybody on the other side the
    /// attacker still wins the base of it for the prism, or loses the least there is.
    /// </summary>
    internal static Dictionary<long, Dofus2Alignment.Outcome> SettlePrism(IReadOnlyList<Dofus2Player> attackers, IReadOnlyList<Dofus2Player> defenders, bool attackersWon)
    {
        if (defenders.Count > 0)
            return attackersWon ? Dofus2Alignment.Settle(attackers, defenders, attackersWon: true) : Dofus2Alignment.Settle(defenders, attackers, attackersWon: false);
        var outcomes = new Dictionary<long, Dofus2Alignment.Outcome>();
        foreach (var attacker in attackers)
        {
            var before = Dofus2Alignment.Oaths.Of(attacker.Character.Id);
            int honour = attackersWon ? Honour.Base : -Math.Min(Honour.Least, before.Honour);
            if (honour == 0) continue;
            outcomes[attacker.Character.Id] = new Dofus2Alignment.Outcome(
                new Honour.Change(attacker.Character.Id, honour, 0, honour > 0 ? Honour.Gained : Honour.Lost, Math.Abs(honour)), before.HonourGrade);
            Dofus2Alignment.Oaths.AddHonour(attacker.Character.Id, honour);
        }
        return outcomes;
    }

    private sealed class PrismGuardian(Siege siege) : Watched
    {
        public override int FightType => PrismFight;

        protected override Dofus2Fighter Stand(int cell)
        {
            var kind = KindOf(siege.Prism.Side)!;
            var g = Dofus2Monsters.GradeOf(kind, GradeOf(siege.Prism));
            int steps = Math.Max(0, g.MovementPoints);
            return new Dofus2Fighter
            {
                Id = -1, Team = 1, Kind = kind, Grade = g.Grade, Level = g.Level, Look = kind.Look, Cell = cell, Direction = 5,
                Life = g.Life, MaxLife = g.Life, Ap = g.ActionPoints, MaxAp = g.ActionPoints, Mp = steps, MaxMp = steps,
                Resist = (g.Neutral, g.Earth, g.Water, g.Air, g.Fire), Initiative = g.Level,
            };
        }

        public override async Task<IReadOnlyList<Dofus2Player>> CloseListAsync()
        {
            List<Dofus2Player> coming;
            lock (siege)
            {
                siege.Fighting = true;
                coming = [.. siege.Main];
            }
            await ToSideAsync(siege.Prism.Side, new PrismFightStateUpdateMessage { State = StateFighting });
            return coming;
        }

        public override Dictionary<long, Dofus2Alignment.Outcome> Settle(IReadOnlyList<Dofus2Player> attackers,
            IReadOnlyList<Dofus2Player> defenders, bool attackersWon) => SettlePrism(attackers, defenders, attackersWon);

        public override async Task OverAsync(bool defended)
        {
            var prism = siege.Prism;
            if (!defended) Dofus2GuildStore.Remove(prism);
            Sieges.TryRemove(prism.SubArea, out _);
            await ToSideAsync(prism.Side, new PrismFightStateUpdateMessage { State = StateOver });
            if (defended)
            {
                await Dofus2World.BroadcastAsync(prism.MapId, new GameRolePlayShowActorMessage { Informations = ActorOf(prism) });
                return;
            }
            Dofus2Log.Info(Tag, $"side {prism.Side} loses the territory {prism.SubArea}");
            await SayTerritoryAsync(prism, placed: false);
        }
    }
}
