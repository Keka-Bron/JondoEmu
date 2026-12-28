using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Face = Jondo.Unity.Server.Managers.LinkedPlateCircuits.Face;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// Optional world gates opened by the genuine defeat of one configured authored
/// group. The same operation restores that group and closes every face.
/// No quest/item/character mark, staff command, or absence criterion grants access.
/// </summary>
internal static class VictoryRespawnGates
{
    internal const string AuthoredFile = "maps/victory_respawn_gates.json";
    internal sealed record Rule(string Id, long Map, long Group, int Monster, TimeSpan Respawn, Face[] Faces);

    internal sealed class Window
    {
        private readonly object _sync = new();
        private object? _token;
        private DateTime _until;
        internal bool IsOpen { get { lock (_sync) return _token != null; } }
        internal DateTime Until { get { lock (_sync) return _until; } }
        internal bool Owns(object token) { lock (_sync) return ReferenceEquals(_token, token); }
        internal object? Won(DateTime now, TimeSpan respawn)
        {
            lock (_sync)
            {
                if (_token != null) return null;
                _until = now + respawn;
                return _token = new object();
            }
        }
        internal bool Close(object token)
        {
            lock (_sync)
            {
                if (!ReferenceEquals(_token, token)) return false;
                _token = null;
                _until = default;
                return true;
            }
        }
        internal void Reset() { lock (_sync) { _token = null; _until = default; } }
    }

    internal sealed class Entry(Rule rule)
    {
        internal Rule Rule { get; } = rule;
        internal Window Window { get; } = new();
        internal SemaphoreSlim Turn { get; } = new(1, 1);
    }

    private static readonly object LoadLock = new();
    private static Entry[]? _entries;
    private static Task _reload = Task.CompletedTask;
    private static Task ReloadSettled { get { lock (LoadLock) return _reload; } }
    private static bool Current(Entry entry) => Load().Contains(entry);

    internal static void Forget()
    {
        lock (LoadLock)
        {
            var old = _entries;
            _entries = null;
            // ContentReload will reload the authored groups as well. Cancel old timers
            // and close their old faces; never restore an obsolete group from a timer.
            if (old is { Length: > 0 }) _reload = CloseForgottenAsync(_reload, old);
        }
    }

    private static async Task CloseForgottenAsync(Task previous, Entry[] old)
    {
        await Task.Yield();
        await previous;
        foreach (var entry in old)
        {
            await entry.Turn.WaitAsync();
            try { entry.Window.Reset(); await ShowAsync(entry.Rule, false); }
            catch (Exception ex) { Console.WriteLine($"[VictoryGates] Reload-close {entry.Rule.Id}: {ex.Message}"); }
            finally { entry.Turn.Release(); }
        }
    }

    // Reserved monsters remain available to their authored encounter. They must not
    // be randomly copied into another roaming group by its subarea roster.
    internal static bool Reserves(int monster)
    {
        foreach (var entry in Load())
            if (entry.Rule.Monster == monster) return true;
        return false;
    }
    internal static IEnumerable<Face> FacesOn(long map)
        => Load().SelectMany(entry => entry.Rule.Faces).Where(face => face.Map == map);
    private static Entry? ForFace(long map, int element)
        => Load().SingleOrDefault(entry => entry.Rule.Faces.Any(face => face.Map == map && face.Elements.Contains(element)));
    internal static bool IsGateElement(long map, int element) => ForFace(map, element) != null;
    internal static bool MayPass(long map, int element)
        => ForFace(map, element) is not { } entry || entry.Window.IsOpen;
    internal static bool TryState(long map, int element, out int state)
    {
        state = 0;
        if (ForFace(map, element) is not { } entry) return false;
        var face = entry.Rule.Faces.Single(face => face.Map == map && face.Elements.Contains(element));
        if (!face.Drawn.Contains(element)) return false;
        state = entry.Window.IsOpen ? face.OpenState : face.ClosedState;
        return true;
    }
    internal static IReadOnlyList<MapObstacle> Obstacles(long map)
        => Load().SelectMany(entry => entry.Rule.Faces.Where(face => face.Map == map)
            .SelectMany(face => face.Obstacles.Select(cell => new MapObstacle(cell,
                entry.Window.IsOpen ? MapObstacleState.ObstacleOpened : MapObstacleState.ObstacleClosed)))).ToArray();

    /// <summary>
    /// Pure contract used by the real settlement hook: a loss, another map, an NPC
    /// fight, an unrelated group or a summoned/unbeaten target cannot open the gate.
    /// </summary>
    internal static bool Matches(Rule rule, bool won, bool removesWorldGroup, long map,
        long group, IEnumerable<int> actuallyBeaten)
        => won && removesWorldGroup && map == rule.Map && group == rule.Group
           && actuallyBeaten.Contains(rule.Monster);

    /// <summary>
    /// Called once inside the existing won-world-group settlement, immediately after
    /// its removal. True means this manager owns its later restoration.
    /// </summary>
    internal static async Task<bool> TryOpenAsync(FightInstance fight, bool won, MobSpawnManager.MobGroup? original)
    {
        if (original == null) return false;
        await ReloadSettled;
        var entry = Load().SingleOrDefault(e => e.Rule.Map == fight.RoleplayMapId && e.Rule.Group == original.MobId);
        if (entry == null || fight.DefenderLeaderId != original.MobId) return false;
        var beaten = fight.Rojo.Where(member => member.IsMonster && member.BeatenAsGroupMember && !member.IsAlive)
            .Select(member => member.MonsterId).ToArray();
        if (!Matches(entry.Rule, won, fight.Reglas.BorraElGrupoAlGanar, fight.RoleplayMapId, original.MobId, beaten)
            || original.Members.Count(member => member.Monster?.Id == entry.Rule.Monster) != 1
            || original.Members[0].Monster?.Id != entry.Rule.Monster || !original.Modular)
            return false;

        await entry.Turn.WaitAsync();
        try
        {
            if (!Current(entry) || !ReloadSettled.IsCompleted) return false;
            var token = entry.Window.Won(DateTime.UtcNow, entry.Rule.Respawn);
            if (token == null) return true;
            // Own restoration before any socket publication can fail.
            _ = RestoreLaterAsync(entry, token);
            try { await ShowAsync(entry.Rule, true); }
            catch (Exception ex) { Console.WriteLine($"[VictoryGates] Open broadcast {entry.Rule.Id}: {ex.Message}"); }
            Console.WriteLine($"[VictoryGates] {entry.Rule.Id} opened by real fight {fight.FightId}; group {original.MobId} returns at {entry.Window.Until:O}.");
            return true;
        }
        finally { entry.Turn.Release(); }
    }

    private static async Task RestoreLaterAsync(Entry entry, object token)
    {
        try
        {
            var delay = entry.Window.Until - DateTime.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            await entry.Turn.WaitAsync();
            try
            {
                if (!Current(entry) || !entry.Window.Owns(token)) return;
                // RestoreWritten is the existing authored-group path: same ID, cell
                // and members, no random replacement and no fabricated rewards.
                var group = MobSpawnManager.RestoreWritten(entry.Rule.Map, entry.Rule.Group);
                entry.Window.Close(token);
                await ShowAsync(entry.Rule, false);
                if (group != null && Current(entry))
                {
                    var seers = SessionRegistry.OnMap(entry.Rule.Map)
                        .Where(session => SessionRegistry.StandsOnTheMap(session)
                            && MobSpawnManager.SeenBy(session, group, entry.Rule.Map)).ToList();
                    if (seers.Count > 0)
                        await SessionRegistry.SendToAsync(seers, new GameRolePlayShowActorsEvent([MapActorMessages.MonsterGroup(group)]));
                }
                else Console.WriteLine($"[VictoryGates] {entry.Rule.Id} closed, but its authored group no longer exists.");
            }
            finally { entry.Turn.Release(); }
        }
        catch (Exception ex)
        {
            // Access fails closed even when the authored group was removed or a
            // broadcast failed; an expired encounter must not leave a free door.
            bool closed = entry.Window.Close(token);
            Console.WriteLine($"[VictoryGates] Restore {entry.Rule.Id}: {ex.Message}");
            try { if (closed && Current(entry)) await ShowAsync(entry.Rule, false); } catch { }
        }
    }

    private static async Task ShowAsync(Rule rule, bool open)
    {
        foreach (var face in rule.Faces)
        {
            if (face.Obstacles.Length > 0)
                await SessionRegistry.BroadcastToMapAsync(face.Map, new MapObstacleUpdateEvent(face.Obstacles.Select(cell =>
                    new MapObstacle(cell, open ? MapObstacleState.ObstacleOpened : MapObstacleState.ObstacleClosed)).ToArray()), fightId: 0);
            foreach (int id in face.Drawn)
            {
                var native = Interactives.ByElementId(face.Map, id);
                if (native.Id != 0)
                    await SessionRegistry.BroadcastToMapAsync(face.Map, new StatedElementUpdatedEvent(
                        new(id, native.Cell, open ? face.OpenState : face.ClosedState, true)), fightId: 0);
            }
        }
    }

    internal static Rule[] Parse(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var rules = new List<Rule>();
        var groups = new HashSet<(long, long)>();
        var elements = new HashSet<(long, int)>();
        foreach (var row in doc.RootElement.GetProperty("gates").EnumerateArray())
        {
            string id = row.GetProperty("id").GetString() ?? "";
            long map = row.GetProperty("map").GetInt64(), group = row.GetProperty("group").GetInt64();
            int monster = row.GetProperty("monster").GetInt32(), seconds = row.GetProperty("respawnSeconds").GetInt32();
            var faces = row.GetProperty("faces").EnumerateArray().Select(face => new Face(
                face.GetProperty("map").GetInt64(), Ints(face, "elements"), Ints(face, "drawn"), Ints(face, "obstacles"),
                face.GetProperty("closedState").GetInt32(), face.GetProperty("openState").GetInt32())).ToArray();
            if (id.Length == 0 || rules.Any(rule => rule.Id == id) || map <= 0 || group > -2_000_000
                || monster <= 0 || seconds is <= 0 or > 86400 || !groups.Add((map, group))
                || faces.Length == 0 || faces.Any(face => face.Map <= 0 || face.Elements.Length == 0
                    || face.Elements.Any(e => e <= 0) || face.Elements.Distinct().Count() != face.Elements.Length
                    || face.Drawn.Any(e => !face.Elements.Contains(e)) || face.Drawn.Distinct().Count() != face.Drawn.Length
                    || face.Obstacles.Any(cell => cell is < 0 or >= 560) || face.ClosedState < 0 || face.OpenState < 0
                    || face.Drawn.Length > 0 && face.ClosedState == face.OpenState))
                throw new InvalidDataException("Invalid victory/respawn gate " + id);
            if (faces.SelectMany(face => face.Elements.Select(e => (face.Map, e))).Any(key => !elements.Add(key)))
                throw new InvalidDataException("A victory-gate element is declared twice");
            rules.Add(new(id, map, group, monster, TimeSpan.FromSeconds(seconds), faces));
        }
        return rules.ToArray();
    }

    private static int[] Ints(JsonElement row, string name)
        => row.GetProperty(name).EnumerateArray().Select(x => x.GetInt32()).ToArray();

    private static Entry[] Load()
    {
        lock (LoadLock)
        {
            if (_entries != null) return _entries;
            string path = Paths.ContentFile(AuthoredFile);
            if (!File.Exists(path)) return _entries = [];
            // Malformed configured content must fail, never silently make authored
            // passages unguarded. Loading has no map/spawn side effect.
            return _entries = Parse(File.ReadAllText(path)).Select(rule => new Entry(rule)).ToArray();
        }
    }
}
