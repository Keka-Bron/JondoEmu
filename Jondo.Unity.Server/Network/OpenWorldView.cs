using System.Collections.Concurrent;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// The actors of the maps around a character, for a client that draws those maps too (an open-world client mod).
/// Such a client asks for a neighbouring map with the request it sends for its own (MapInformationRequest with
/// another map's id). The answer is the state of that map's usable things (a field cut, a door open) and its actors
/// under alias ids that carry the map, and from then on what its own audience is told about them: shown, moved,
/// turned, removed, a thing's new state. The states go as a StatedMapUpdateEvent, which the server sends for nothing
/// else: the mod takes every one for the maps around and the client's own handler never sees it. Its first element
/// names the map (<see cref="MapHeader"/>): maps made from one model share their elements' ids (Incarnam's fields
/// side by side carry the same wheat). A request for minus a map's id ends that
/// map's view, zero ends them all; the actors shown are removed. A client that never asks is told nothing more
/// than before, and the view ends by itself when the character changes map: the client forgets every actor then.
/// </summary>
internal static class OpenWorldView
{
    /// <summary>An alias is -(AliasBase + map * PerMap + n): below every real id, exact in a double.</summary>
    internal const long AliasBase = 1_000_000_000_000_000;
    internal const long PerMap = 1_000_000;
    private const int MostMaps = 24, Reach = 3;

    private sealed class View(long centre)
    {
        public readonly long Centre = centre;
        public readonly HashSet<long> Maps = [];
        public readonly Dictionary<long, long> Shown = [];      // alias -> its map
    }

    private static readonly ConcurrentDictionary<Guid, View> Views = new();

    /// <summary>The sessions whose client draws the maps around its own: they asked for a neighbour once.</summary>
    private static readonly ConcurrentDictionary<Guid, byte> Drawers = new();

    /// <summary>
    /// Whether this session's client draws the world around its map (the open world mod), so a map it walks into
    /// is already on its screen and its actors can come a few at a time (MapInformationMessages).
    /// </summary>
    internal static bool DrawsNeighbours(GameSession session) => Drawers.ContainsKey(session.Id);

    internal static void DrawsNeighboursNow(GameSession session) => Drawers[session.Id] = 0;
    private static readonly ConcurrentDictionary<(long Map, long Actor), long> Aliases = new();
    private static readonly ConcurrentDictionary<long, int> Counters = new();

    internal static long Alias(long map, long actor) => Aliases.GetOrAdd((map, actor),
        key => -(AliasBase + key.Map * PerMap + Counters.AddOrUpdate(key.Map, 1, (_, n) => n % (int)(PerMap - 1) + 1)));

    internal static bool IsAlias(long id) => id <= -AliasBase;
    internal static long MapOf(long alias) => (-alias - AliasBase) / PerMap;

    /// <summary>
    /// The character asked for its own map: it has just come to it. A client that walked across an edge keeps the
    /// aliases of the maps still around it and drops those of the map it entered itself, so the view moves with it:
    /// the maps still near stay watched; the entered one and those now too far are forgotten and their aliases
    /// removed from the client (a client that cleared everything takes the removals as no-ops and asks again).
    /// </summary>
    internal static void Arrived(GameSession session)
    {
        if (!Views.TryGetValue(session.Id, out var old)) return;
        long centre = session.MapId;
        // The same map again (a reload, a fight's end): the client forgot every actor and asks again.
        if (centre == old.Centre) { Views.TryRemove(session.Id, out _); return; }
        var next = new View(centre);
        var gone = new List<long>();
        lock (old)
        {
            foreach (long map in old.Maps)
                if (Near(centre, map)) next.Maps.Add(map);
            foreach (var (alias, map) in old.Shown)
                if (next.Maps.Contains(map)) next.Shown[alias] = map;
                else gone.Add(alias);
        }
        if (next.Maps.Count == 0) Views.TryRemove(session.Id, out _);
        else Views[session.Id] = next;
        if (gone.Count > 0) Track(session, RemoveInBatchesAsync(session, gone));
    }

    private static async Task RemoveInBatchesAsync(GameSession session, IReadOnlyList<long> aliases)
    {
        try
        {
            for (int i = 0; i < aliases.Count; i++)
            {
                if (i > 0 && i % RemovalsPerBatch == 0) await Task.Delay(BatchGap);
                // Asked for again meanwhile (the removals go in the background): it is shown again, not removed.
                if (ShownAgain(session, aliases[i])) continue;
                await SendQuietlyAsync(session, new ContextRemoveElementEvent(aliases[i]));
            }
        }
        catch (Exception ex) { Program.LogDebug($"[OpenWorld] Removals for {session.Id}: {ex.Message}"); }
    }

    private static bool ShownAgain(GameSession session, long alias)
    {
        if (!Views.TryGetValue(session.Id, out var view)) return false;
        lock (view) return view.Shown.ContainsKey(alias);
    }

    internal static void Forget(GameSession session)
    {
        Views.TryRemove(session.Id, out _);
        Showing.TryRemove(session.Id, out _);
        Drawers.TryRemove(session.Id, out _);
    }

    /// <summary>
    /// A request for a map that is not the character's own. True when it was taken as this view's (answered, or
    /// let pass: a request can cross a map change on the way); false leaves it the protocol fault it was.
    /// </summary>
    internal static async Task<bool> RequestAsync(GameSession session, int asked)
    {
        if (!session.IsInWorld || session.CharacterId <= 0) return false;
        // Open world off (it is experimental): a client that has the mod anyway draws the maps but gets no actors.
        if (!ServerSettings.Current.OpenWorld) return true;
        DrawsNeighboursNow(session);
        if (asked <= 0)
        {
            await DropAsync(session, -(long)asked);
            return true;
        }
        long centre = session.MapId;
        if (!SessionRegistry.StandsOnTheMap(session) || !Near(centre, asked)) return true;
        var view = Views.AddOrUpdate(session.Id, _ => new View(centre), (_, old) => old.Centre == centre ? old : new View(centre));
        ActorPositionInformation[] actors;
        lock (view)
        {
            if (!view.Maps.Contains(asked) && view.Maps.Count >= MostMaps) return true;
            view.Maps.Add(asked);
            actors = ActorsOf(session, asked);
            foreach (var actor in actors) view.Shown[actor.ActorId] = asked;
        }
        // Before the actors: the map's things are drawn as soon as it is, and a field already cut stood whole until then.
        if (StatesOf(session, asked) is { } states) await SendQuietlyAsync(session, states);
        // The actors go in the background. Their batches are paced (BatchGap apart), and this session's next
        // requests are read only once this one returns: the walk's end at an edge (jqi) and the map change it asks
        // for (jqk) stood behind a neighbour's batches for up to 180 ms, the character standing on the border.
        Track(session, ShowInBackgroundAsync(session, view, asked, actors));
        return true;
    }

    private static void Track(GameSession session, Task task)
        => Showing.AddOrUpdate(session.Id, task, (_, old) => old.IsCompleted ? task : Task.WhenAll(old, task));

    private static readonly ConcurrentDictionary<Guid, Task> Showing = new();

    /// <summary>Done once the actors and removals this session asked for so far have all gone (or stopped).</summary>
    internal static Task ShownAsync(GameSession session) => Showing.TryGetValue(session.Id, out var task) ? task : Task.CompletedTask;

    private static async Task ShowInBackgroundAsync(GameSession session, View view, long map, ActorPositionInformation[] actors)
    {
        try { await ShowInBatchesAsync(session, view, map, actors); }
        catch (Exception ex) { Program.LogDebug($"[OpenWorld] Actors of {map} for {session.Id}: {ex.Message}"); }
    }

    // The client builds every entity of a message in one frame (two milliseconds or so each): a neighbour's actors
    // go a few entities at a time, so walking into a crowded area does not stall a frame. A monster group is an
    // entity for each of its monsters: six actors had been up to 24 entities in one frame (50-80 ms). A batch whose
    // view ended or moved on is not sent.
    internal const int EntitiesPerBatch = 6;
    private const int RemovalsPerBatch = 12;
    internal static readonly TimeSpan BatchGap = TimeSpan.FromMilliseconds(35);

    // One batch at a time for a client, whatever map it is of. The client asks for every new neighbour in the same
    // frame after a step into the next map, and each map's batches went side by side: four maps were 24 actors
    // built in one frame (45-58 ms) a second after the crossing. The batches of the map the character stands on
    // (MapInformationMessages) go before any neighbour's.
    private sealed class Pacer
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public int Own;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameSession, Pacer> Pacers = new();

    private static Pacer PacerOf(GameSession session) => Pacers.GetValue(session, _ => new Pacer());

    /// <summary>The batches of the character's own map begin: a neighbour's wait until <see cref="OwnActorsEnd"/>.</summary>
    internal static void OwnActorsStart(GameSession session) => Interlocked.Increment(ref PacerOf(session).Own);

    internal static void OwnActorsEnd(GameSession session) => Interlocked.Decrement(ref PacerOf(session).Own);

    /// <summary>
    /// Sends the batch <paramref name="next"/> makes, in this client's turn: read when the turn comes, so it is as
    /// fresh as it can be. Go false stops the batches (false back); a null message has nothing to send this time.
    /// </summary>
    internal static async Task<bool> PacedAsync(GameSession session, bool own, Func<(bool Go, GameEvent? Message)> next)
    {
        var pacer = PacerOf(session);
        while (!own && Volatile.Read(ref pacer.Own) > 0) await Task.Delay(BatchGap);
        await pacer.Gate.WaitAsync();
        try
        {
            var (go, message) = next();
            if (!go) return false;
            if (message == null) return true;
            await SendQuietlyAsync(session, message);
            await Task.Delay(BatchGap);
            return true;
        }
        finally
        {
            pacer.Gate.Release();
        }
    }

    /// <summary>How many entities the client builds for an actor: a monster group's every monster, or one.</summary>
    internal static int EntitiesOf(ActorPositionInformation actor)
        => actor.ActorInformation?.ActorCase is ActorInformationCaseRolePlayActor { Value.ActorCase: RolePlayActorCaseMonsterGroupActor group }
            ? 1 + group.Value.Identification.Underlings.Count
            : 1;

    /// <summary>The first actors of a list that make a batch: <see cref="EntitiesPerBatch"/> entities at most, one actor at least.</summary>
    internal static ActorPositionInformation[] Batch(IEnumerable<ActorPositionInformation> actors)
    {
        var batch = new List<ActorPositionInformation>();
        int entities = 0;
        foreach (var actor in actors)
        {
            int weight = EntitiesOf(actor);
            if (batch.Count > 0 && entities + weight > EntitiesPerBatch) break;
            batch.Add(actor);
            entities += weight;
        }
        return batch.ToArray();
    }

    private static async Task ShowInBatchesAsync(GameSession session, View view, long map, ActorPositionInformation[] actors)
    {
        var rest = new List<ActorPositionInformation>(actors);
        while (rest.Count > 0)
        {
            ActorPositionInformation[] sent = [];
            bool more = await PacedAsync(session, own: false, () =>
            {
                lock (view)
                {
                    if (!Views.TryGetValue(session.Id, out var current) || !ReferenceEquals(current, view)) return (false, null);
                    rest.RemoveAll(actor => !(view.Shown.TryGetValue(actor.ActorId, out long shownOn) && shownOn == map));
                    var batch = Batch(rest);
                    rest.RemoveRange(0, batch.Length);
                    sent = batch;
                    return (true, batch.Length > 0 ? new GameRolePlayShowActorsEvent(batch) : null);
                }
            });
            // The requests no longer wait for the batches, so the view can end or move on between a batch being
            // read and sent: its removal went first, and an actor shown after it would stay. Removed again.
            foreach (var actor in sent)
                if (!StillShown(session, actor.ActorId, map))
                    await SendQuietlyAsync(session, new ContextRemoveElementEvent(actor.ActorId));
            if (!more) return;
        }
    }

    private static bool StillShown(GameSession session, long alias, long map)
    {
        if (!Views.TryGetValue(session.Id, out var view)) return false;
        lock (view) return view.Shown.TryGetValue(alias, out long shownOn) && shownOn == map;
    }

    /// <summary>What a map's own audience was just told, for those who watch the map from a neighbour.</summary>
    internal static Task ForwardAsync(long map, GameEvent message, long? fightId = null)
    {
        if (Views.IsEmpty || map <= 0 || (fightId ?? 0) != 0) return Task.CompletedTask;
        if (message is not (GameRolePlayShowActorsEvent or GameMapMovementEvent or MapChangeOrientationEvent or ContextRemoveElementEvent
            or StatedElementUpdatedEvent { StatedElement: not null }))
            return Task.CompletedTask;
        var sends = new List<Task>();
        foreach (var session in SessionRegistry.All())
        {
            if (!Views.TryGetValue(session.Id, out var view) || !Watches(session, view)) continue;
            GameEvent? told;
            lock (view)
            {
                if (!view.Maps.Contains(map)) continue;
                told = Told(view, map, message);
            }
            if (told != null) sends.Add(SendQuietlyAsync(session, told));
        }
        return sends.Count == 0 ? Task.CompletedTask : Task.WhenAll(sends);
    }

    /// <summary>Still on the map it asked from, and drawn on it: a fight shows no map actors.</summary>
    private static bool Watches(GameSession session, View view)
        => session.IsInWorld && session.MapId == view.Centre && SessionRegistry.StandsOnTheMap(session);

    /// <summary>The maps somebody watches from a neighbour: their monster groups roam though nobody stands there.</summary>
    internal static IReadOnlyCollection<long> Watched()
    {
        if (Views.IsEmpty) return [];
        var maps = new HashSet<long>();
        foreach (var session in SessionRegistry.All())
        {
            if (!Views.TryGetValue(session.Id, out var view) || !Watches(session, view)) continue;
            lock (view) maps.UnionWith(view.Maps);
        }
        return maps;
    }

    private static GameEvent? Told(View view, long map, GameEvent message)
    {
        switch (message)
        {
            case GameRolePlayShowActorsEvent shown:
                var actors = shown.Actors.Select(actor => actor with { ActorId = Alias(map, actor.ActorId) }).ToArray();
                foreach (var actor in actors) view.Shown[actor.ActorId] = map;
                return actors.Length == 0 ? null : new GameRolePlayShowActorsEvent(actors);
            case GameMapMovementEvent moved:
                return Held(view, map, moved.CharacterId, out long walker) ? moved with { CharacterId = walker } : null;
            case MapChangeOrientationEvent turned:
                return Held(view, map, turned.ActorId, out long facing) ? turned with { ActorId = facing } : null;
            case ContextRemoveElementEvent removed:
                return Held(view, map, removed.ElementId, out long gone) && view.Shown.Remove(gone) ? new ContextRemoveElementEvent(gone) : null;
            case StatedElementUpdatedEvent { StatedElement: { } element }:
                return map > int.MaxValue ? null : new StatedMapUpdateEvent([MapHeader(map), element with { OnCurrentMap = false }]);
            default:
                return null;
        }
    }

    private static bool Held(View view, long map, long actor, out long alias)
        => Aliases.TryGetValue((map, actor), out alias) && view.Shown.ContainsKey(alias);

    private static async Task DropAsync(GameSession session, long map)
    {
        if (!Views.TryGetValue(session.Id, out var view)) return;
        long[] gone;
        lock (view)
        {
            gone = view.Shown.Where(shown => map == 0 || shown.Value == map).Select(shown => shown.Key).ToArray();
            foreach (long alias in gone) view.Shown.Remove(alias);
            if (map == 0) view.Maps.Clear(); else view.Maps.Remove(map);
        }
        if (map == 0) Views.TryRemove(session.Id, out _);
        // In the background too: the removals are paced, and the walk on after a map change (jrw) came behind them.
        Track(session, RemoveInBatchesAsync(session, gone));
    }

    /// <summary>The first element of a neighbour's states: no element (-1), the map's id where the cell goes.</summary>
    internal static StatedElement MapHeader(long map) => new(-1, (int)map, -1, false);

    /// <summary>The state of a map's usable things, as its viewer would be told on entering it; null when it has none.</summary>
    internal static StatedMapUpdateEvent? StatesOf(GameSession session, long map)
    {
        try
        {
            var states = MapInteractiveMessages.Snapshot(map, session.AccountId).States;
            return states.Length == 0 || map > int.MaxValue ? null
                : new StatedMapUpdateEvent([MapHeader(map), .. states.Select(state => state with { OnCurrentMap = false })]);
        }
        catch (Exception ex)
        {
            Program.LogDebug($"[OpenWorld] States of {map} not read: {ex.Message}");
            return null;
        }
    }

    private static async Task SendQuietlyAsync(GameSession session, GameEvent message)
    {
        try { await session.SendAsync(message); }
        catch (Exception ex) { Program.LogDebug($"[OpenWorld] Send to {session.Id} failed: {ex.Message}"); }
    }

    /// <summary>Both maps outdoors, and the asked one a few maps away at most on the world's grid.</summary>
    private static bool Near(long centre, long asked)
        => centre != asked && MapManager.GetMapInfo(centre) is { Outdoor: true } here && MapManager.GetMapInfo(asked) is { Outdoor: true } there
           && Math.Abs(here.PosX - there.PosX) <= Reach && Math.Abs(here.PosY - there.PosY) <= Reach;

    /// <summary>The actors standing on a map the viewer is not on, under their aliases.</summary>
    private static ActorPositionInformation[] ActorsOf(GameSession viewer, long map)
    {
        using var context = SessionContext.Push(viewer);
        var actors = new List<ActorPositionInformation>();
        foreach (var other in SessionRegistry.All())
            if (other.IsInWorld && other.MapId == map && other.Id != viewer.Id && other.CharacterId > 0
                && SessionRegistry.StandsOnTheMap(other) && DatabaseManager.GetCharacterById(other.CharacterId) is { } player)
                actors.Add(MapActorMessages.Player(player, other.State.CellId, other.State.Orientation, other.AccountId, other));
        foreach (var companion in CompanionPresence.On(map))
            actors.Add(MapActorMessages.Player(companion.Character, companion.Cell, companion.Facing, companion.AccountId, companion.Session));
        foreach (var group in MobSpawnManager.GetMobsForMap(map))
            if (group.Members.Count > 0 && !FightHandler.IsGroupFighting(group.MobId) && MobSpawnManager.SeenBy(viewer, group, map))
                actors.Add(MapActorMessages.MonsterGroup(group));
        Jondo.Unity.World.Content.Criterion.Resolver? resolver = null;
        foreach (var npc in Npcs.Of(map))
            if (Npcs.VisibleNow(npc)) actors.Add(MapActorMessages.Npc(viewer, npc, map, ref resolver));
        return actors.Select(actor => actor with { ActorId = Alias(map, actor.ActorId) }).ToArray();
    }
}
