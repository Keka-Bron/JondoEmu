using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    internal bool IsPlayerbotManaged { get; init; }
    internal bool IsLobbyBot { get; init; }
    internal int? LobbyStartingLevel { get; init; }
    internal int? LobbyStartingBreed { get; init; }
    internal long LobbyStartingMap { get; init; }
    internal int LobbyStartingCell { get; init; }
    private bool _lobbyOutfitted;
    internal PlayerbotPopulationOptions? PlayerbotOptions => SimulatedPlayers.PlayerbotOptions;
    internal int Number => _number;
    internal long CharacterId => _characterId;
    private volatile string _playerbotActivity = "connecting";
    private volatile string _playerbotReason = "native session handshake";
    private readonly SemaphoreSlim _playerbotWake = new(0, 1);
    private static readonly SemaphoreSlim PlayerbotPlanners = new(2, 2);
    private CancellationToken _playerbotLifetime;
    private DateTime _playerbotFightPendingUntil;
    private bool _playerbotAutonomousTurn;

    // Only the serialized activity loop enters these scopes. The socket reader may accept a
    // group meanwhile; checkpoints stop the old autonomous errand at a native action boundary.
    internal IDisposable BeginPlayerbotActivity(bool autonomous)
    {
        bool previous = _playerbotAutonomousTurn;
        _playerbotAutonomousTurn = IsPlayerbotManaged && autonomous;
        return new PlayerbotActivityContext(this, previous);
    }

    internal void ThrowIfAutonomousPartyPriority()
    {
        if (_playerbotAutonomousTurn && IsReservedForParty)
            throw new PlayerbotActivityPreemptedException();
    }

    internal sealed class PlayerbotActivityPreemptedException : OperationCanceledException { }

    private sealed class PlayerbotActivityContext(SimulatedPlayer owner, bool previous) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) owner._playerbotAutonomousTurn = previous;
        }
    }

    private static readonly Lazy<(long Map, int Cell)[]> PlayerbotBirthplaces = new(() =>
    {
        var queue = new Queue<(long Map, int Depth)>();
        var seen = new HashSet<long>();
        var places = new List<(long Map, int Cell)>();
        long start = CharacterCreationHandler.StartingMap;
        queue.Enqueue((start, 0));
        seen.Add(start);
        while (queue.Count > 0 && seen.Count <= 128)
        {
            var (map, depth) = queue.Dequeue();
            var cells = MobSpawnManager.GetInnerWalkableCells(map);
            if (cells.Count > 0) places.Add((map, cells[cells.Count / 2]));
            if (depth >= 6) continue;
            foreach (var way in WaysOut(map))
                if (AreaOf(way.To) == HomeArea.Value && seen.Add(way.To)) queue.Enqueue((way.To, depth + 1));
        }
        if (places.Count == 0) places.Add((start, MapManager.GetNearestWalkableCell(start, TeleportHandler.MapCentre)));
        return places.ToArray();
    });

    private static (long Map, int Cell) PlayerbotBirthplace(int number)
    {
        var places = PlayerbotBirthplaces.Value;
        return places[(number - 1) % places.Length];
    }

    internal void WakePlayerbot()
    {
        try { _playerbotWake.Release(); } catch (SemaphoreFullException) { }
    }

    private async Task WaitManagedThinkAsync(int milliseconds, CancellationToken stop)
        => await _playerbotWake.WaitAsync(Math.Clamp(milliseconds, 1_000, 300_000), stop);

    private async Task<IDisposable> EnterPlayerbotPlannerAsync()
    {
        await PlayerbotPlanners.WaitAsync(_playerbotLifetime);
        return new PlannerLease();
    }

    private sealed class PlannerLease : IDisposable
    {
        private int _released;
        public void Dispose() { if (Interlocked.Exchange(ref _released, 1) == 0) PlayerbotPlanners.Release(); }
    }

    internal PlayerbotStatus ReadPlayerbotStatus()
    {
        var s = Session;
        return new(_number, _characterId, s?.State.CharacterName ?? _characterName, s?.State.CharacterLevel ?? 0,
            s?.State.MapId ?? 0, _playerbotActivity, _playerbotReason, QuestGoalDescription,
            QuestProgressCount, s?.State.IsInFight == true, HasPartyCommitment);
    }

    internal bool MayStartAutonomousFight()
        => !IsPlayerbotManaged || HasPartyCommitment || SimulatedPlayers.TryReserveAutonomousFight(_number);

    private async Task<int> ManagedActAsync(GameSession session, CancellationToken stop)
    {
        if (IsLobbyBot)
        {
            // Room companions neither compete with the autonomous activity budget nor leave
            // their leader to shop. Their kit is provisioned in place on the native session.
            try
            {
                if (!_lobbyOutfitted)
                {
                    if (session.State.IsInFight) return 1_000;
                    // Tried once: a kit that keeps failing must not keep the companion from following its leader.
                    _lobbyOutfitted = true;
                    await OutfitLobbyAsync(session, stop);
                    _lobbyOutfitted = !session.State.IsInFight && _cosmeticsOutfitted;
                }
                await TryPartyAsync(session, stop);
                _playerbotActivity = "dungeon group";
                _playerbotReason = PartyActivity;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
            catch (Exception ex) { SimulatedPlayers.Journal($"{_name}: lobby activity: {ex}"); }
            return 1_000;
        }
        var options = PlayerbotOptions;
        var director = SimulatedPlayers.PlayerbotDirector;
        if (options == null || director == null) return 5_000;
        bool priority = HasPartyCommitment;
        using var work = SimulatedPlayers.TryManagedWork(priority);
        if (work == null)
        {
            _playerbotReason = priority ? "waiting for reserved group work budget" : "resting while the world activity budget is busy";
            return priority ? 1_000 : (SimulatedPlayers.NearPlayer(session.State.MapId)
                ? options.MinimumThinkMilliseconds : options.DistantThinkMilliseconds) + _number % 5_000;
        }
        PlayerbotDecision decision = default;
        bool succeeded = false;
        try
        {
            // Lazy and under the existing work budget: no mass wardrobe writes at server boot.
            if (!_cosmeticsOutfitted && !session.State.IsInFight
                && (priority || SimulatedPlayers.NearPlayer(session.State.MapId)))
                await OutfitCosmeticsAsync(session, stop);
            await SpendCapitalAsync();
            if (HasPartyCommitment && !_managedDungeonStyled && !session.State.IsInFight)
                await OutfitManagedDungeonStyleAsync(session, stop);
            if (await TryPartyAsync(session, stop))
            {
                _playerbotActivity = HasPartyCommitment ? "group" : "dungeon standby";
                _playerbotReason = PartyActivity;
                return HasPartyCommitment ? 1_000 : options.DistantThinkMilliseconds;
            }
            // If an immediate group invitation interrupted the initial outfit,
            // retry only when free and only once per two minutes. This uses the
            // existing bounded world-work budget, not an extra per-bot background loop.
            if (!_starterKitComplete && !HasPartyCommitment && !session.State.IsInFight
                && DateTime.UtcNow >= _nextStarterKitAttempt)
                await EnsureStarterEquipmentAsync(session, stop);
            if (!_mountOutfitted && !HasPartyCommitment && !session.State.IsInFight
                && session.State.CharacterLevel >= 60)
                await OutfitMountAsync(session, stop);

            if (_queuedSince is DateTime since && (!options.EnableKoliseum || DateTime.UtcNow - since > TimeSpan.FromMinutes(6)))
            {
                await SendAsync(new Game.ArenaUnregisterRequest());
                _queuedSince = null;
            }
            long started = Stopwatch.GetTimestamp();
            decision = director.Decide(new(_number, _characterId, session.State.CharacterLevel,
                session.State.MapId, session.State.Kamas, SimulatedPlayers.NearPlayer(session.State.MapId),
                HasPartyCommitment, _queuedSince != null, DateTime.UtcNow));
            SimulatedPlayers.DecisionTime(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            _playerbotActivity = decision.Activity.ToString().ToLowerInvariant();
            _playerbotReason = decision.Reason;
            using var activity = BeginPlayerbotActivity(decision.Activity != PlayerbotActivity.Group);
            ThrowIfAutonomousPartyPriority();
            succeeded = decision.Activity switch
            {
                PlayerbotActivity.Quest when options.EnableQuests => await TryQuestAsync(session, stop),
                PlayerbotActivity.Gather when options.EnableGathering => await GatherAsync(session, stop),
                PlayerbotActivity.Equipment when options.EnableEconomy => await GearUpAsync(session, stop),
                PlayerbotActivity.Explore when options.EnableWorldTravel => await ExploreWorldAsync(session, stop),
                PlayerbotActivity.Monsters when MayStartAutonomousFight() => await FightMonstersAsync(session, stop),
                PlayerbotActivity.Duel when options.EnableDuels && MayStartAutonomousFight() => await ChallengeAsync(session),
                PlayerbotActivity.Koliseum when options.EnableKoliseum && MayStartAutonomousFight() => await EnrolAsync(),
                PlayerbotActivity.Social => await TrySocialAsync(session, stop),
                PlayerbotActivity.Group => await TryPartyAsync(session, stop),
                PlayerbotActivity.Rest => true,
                _ => false,
            };
            director.Observe(new(_number, decision.Activity, succeeded, DateTime.UtcNow,
                decision.Activity == PlayerbotActivity.Quest ? QuestGoalDescription : succeeded ? "native action completed" : "no eligible action here"));
            return Math.Clamp(decision.ThinkMilliseconds, 1_000, 300_000);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch (PlayerbotActivityPreemptedException)
        {
            // This is a normal handover, not an action failure or a cancelled native movement.
            _playerbotActivity = HasPartyCommitment ? "group" : "dungeon standby";
            _playerbotReason = "autonomous errand yielded to party priority";
            return 1_000;
        }
        catch (Exception ex)
        {
            SimulatedPlayers.ManagedActivityFailed();
            _playerbotReason = "activity deferred: " + ex.GetType().Name;
            SimulatedPlayers.JournalFailure(decision.Activity.ToString(), _name, ex);
            director.Observe(new(_number, decision.Activity, false, DateTime.UtcNow, ex.GetType().Name));
            return 30_000;
        }
        finally
        {
            if (!session.State.IsInFight && _queuedSince == null && DateTime.UtcNow >= _playerbotFightPendingUntil)
                SimulatedPlayers.ReleaseAutonomousFight(_number);
        }
    }

    private long _previousExplorationMap;
    private async Task<bool> ExploreWorldAsync(GameSession session, CancellationToken stop)
    {
        // Discover the world through its real exits. Do not reset everyone to Astrub, reveal locked
        // islands, or teleport to an arbitrary map. One segment bounds work and keeps groups responsive.
        long here = session.State.MapId;
        var steps = StepsFrom(here).Where(s => s.To != _previousExplorationMap).ToArray();
        if (steps.Length == 0) steps = StepsFrom(here).ToArray();
        if (steps.Length == 0) return await WanderAsync(session, stop);
        var step = steps[_dice.Next(steps.Length)];
        bool moved = await TakeAsync(session, step, stop);
        if (moved) _previousExplorationMap = here;
        return moved;
    }
}
