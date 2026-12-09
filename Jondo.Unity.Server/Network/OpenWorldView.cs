using System.Collections.Concurrent;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// The actors of the maps around a character, for a client that draws those maps too (an open-world client mod).
/// Such a client asks for a neighbouring map with the request it sends for its own (MapInformationRequest with
/// another map's id). The answer is that map's actors under alias ids that carry the map, and from then on what
/// its own audience is told about them: shown, moved, turned, removed. A request for minus a map's id ends that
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
        if (gone.Count > 0) _ = RemoveInBatchesAsync(session, gone);
    }

    private static async Task RemoveInBatchesAsync(GameSession session, IReadOnlyList<long> aliases)
    {
        for (int i = 0; i < aliases.Count; i++)
        {
            if (i > 0 && i % RemovalsPerBatch == 0) await Task.Delay(BatchGap);
            await SendQuietlyAsync(session, new ContextRemoveElementEvent(aliases[i]));
        }
    }

    internal static void Forget(GameSession session) => Views.TryRemove(session.Id, out _);

    /// <summary>
    /// A request for a map that is not the character's own. True when it was taken as this view's (answered, or
    /// let pass: a request can cross a map change on the way); false leaves it the protocol fault it was.
    /// </summary>
    internal static async Task<bool> RequestAsync(GameSession session, int asked)
    {
        if (!session.IsInWorld || session.CharacterId <= 0) return false;
        // Open world off (it is experimental): a client that has the mod anyway draws the maps but gets no actors.
        if (!ServerSettings.Current.OpenWorld) return true;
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
        await ShowInBatchesAsync(session, view, asked, actors);
        return true;
    }

    // The client builds every actor of a message in one frame (a few milliseconds each): a neighbour's actors go
    // a few at a time, so walking into a crowded area does not stall a frame. A batch whose view ended or moved
    // on is not sent.
    private const int ActorsPerBatch = 6, RemovalsPerBatch = 12;
    private static readonly TimeSpan BatchGap = TimeSpan.FromMilliseconds(35);

    private static async Task ShowInBatchesAsync(GameSession session, View view, long map, ActorPositionInformation[] actors)
    {
        for (int at = 0; at < actors.Length; at += ActorsPerBatch)
        {
            if (at > 0) await Task.Delay(BatchGap);
            ActorPositionInformation[] batch;
            lock (view)
            {
                if (!Views.TryGetValue(session.Id, out var current) || !ReferenceEquals(current, view)) return;
                batch = actors.Skip(at).Take(ActorsPerBatch)
                    .Where(actor => view.Shown.TryGetValue(actor.ActorId, out long shownOn) && shownOn == map).ToArray();
            }
            if (batch.Length > 0) await SendQuietlyAsync(session, new GameRolePlayShowActorsEvent(batch));
        }
    }

    /// <summary>What a map's own audience was just told, for those who watch the map from a neighbour.</summary>
    internal static Task ForwardAsync(long map, GameEvent message, long? fightId = null)
    {
        if (Views.IsEmpty || map <= 0 || (fightId ?? 0) != 0) return Task.CompletedTask;
        if (message is not (GameRolePlayShowActorsEvent or GameMapMovementEvent or MapChangeOrientationEvent or ContextRemoveElementEvent))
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
        await RemoveInBatchesAsync(session, gone);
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
                actors.Add(MapActorMessages.Player(player, other.State.CellId, other.State.Orientation, other.AccountId));
        foreach (var companion in CompanionPresence.On(map))
            actors.Add(MapActorMessages.Player(companion.Character, companion.Cell, companion.Facing, companion.AccountId));
        foreach (var group in MobSpawnManager.GetMobsForMap(map))
            if (group.Members.Count > 0 && !FightHandler.IsGroupFighting(group.MobId) && MobSpawnManager.SeenBy(viewer, group, map))
                actors.Add(MapActorMessages.MonsterGroup(group));
        Jondo.Unity.World.Content.Criterion.Resolver? resolver = null;
        foreach (var npc in Npcs.Of(map))
            if (Npcs.VisibleNow(npc)) actors.Add(MapActorMessages.Npc(npc, map, ref resolver));
        return actors.Select(actor => actor with { ActorId = Alias(map, actor.ActorId) }).ToArray();
    }
}
