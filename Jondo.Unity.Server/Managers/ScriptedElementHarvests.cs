using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// Optional harvest attached to an existing element encounter. The encounter, its
/// criteria, combat drops and quest objectives remain owned by their normal handlers.
/// No profession, accelerated clock, victory reward or craft completion is introduced.
/// Content must explicitly choose the cooldown scope; there is no inferred default.
/// </summary>
internal static class ScriptedElementHarvests
{
    internal const string AuthoredFile = "interactives/scripted_harvests.json";
    internal enum CooldownScope { World, Character }
    internal sealed record Site(long Map, int Element, int Item, int ChancePercent,
        int RegrowthSeconds, CooldownScope Scope);

    private static readonly object DefinitionsGate = new();
    private static Site[]? _sites;
    private static readonly HarvestState State = new(() => DateTimeOffset.UtcNow);

    internal static Site[] Parse(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var sites = new List<Site>();
        var keys = new HashSet<(long, int)>();
        foreach (var row in doc.RootElement.GetProperty("sites").EnumerateArray())
        {
            long map = row.GetProperty("map").GetInt64();
            int element = row.GetProperty("element").GetInt32();
            int item = row.GetProperty("item").GetInt32();
            int chance = row.GetProperty("chancePercent").GetInt32();
            int seconds = row.GetProperty("regrowthSeconds").GetInt32();
            var scope = row.GetProperty("scope").GetString() switch
            {
                "world" => CooldownScope.World,
                "character" => CooldownScope.Character,
                _ => throw new FormatException("A scripted harvest needs an explicit world or character scope."),
            };
            if (map <= 0 || element <= 0 || item <= 0 || chance < 0 || chance > 100 ||
                seconds <= 0 || seconds > 86400 || !keys.Add((map, element)))
                throw new FormatException("Invalid or duplicate scripted harvest.");
            sites.Add(new(map, element, item, chance, seconds, scope));
        }
        return sites.ToArray();
    }

    private static Site[] Sites()
    {
        lock (DefinitionsGate)
        {
            if (_sites != null) return _sites;
            string path = Paths.ContentFile(AuthoredFile);
            // Malformed present content is an error, never a silently disabled cooldown.
            return _sites = File.Exists(path) ? Parse(File.ReadAllText(path)) : [];
        }
    }

    // Reload definitions without erasing any elapsed or reserved harvest.
    internal static void ForgetDefinitions() { lock (DefinitionsGate) _sites = null; }

    private static NpcFights.Fight? Encounter(GameSession session, Site site)
    {
        if (session.CharacterId <= 0 || session.MapId != site.Map ||
            session.State.IsInFight || session.State.FightId != 0 ||
            session.State.SpectatingFightId != 0) return null;
        return NpcFights.ForElement(site.Map, site.Element, session.State.ElementsUsed.Contains);
    }

    /// <summary>
    /// Called only after normal element/instance resolution, before scenery recording
    /// and quest click dispatch. A configured element owns even a refused click.
    /// </summary>
    internal static async Task<bool> TryUseAsync(GameSession session, long map, int element)
    {
        var site = Sites().FirstOrDefault(s => s.Map == map && s.Element == element);
        if (site == null) return false;
        using var context = SessionContext.Push(session);
        var fight = Encounter(session, site);
        if (fight == null)
        {
            await session.SendAsync(new InteractiveUseErrorEvent(element));
            await ShowToAsync(session, site, State);
            return true;
        }
        await UseAsync(session, site, fight, State, Random.Shared.Next,
            () => ScriptedFightHandler.StartAsync(session, fight, map),
            () => Equipment.GiveAsync(session, site.Item, 1));
        return true;
    }

    // Dependencies permit deterministic isolated boundary tests. Production above always
    // uses the real encounter, real inventory handler, wall clock and Random.Shared.
    internal static async Task UseAsync(GameSession session, Site site, NpcFights.Fight fight,
        HarvestState state, Func<int, int> dice, Func<Task<bool>> start, Func<Task<bool>> give)
    {
        using var context = SessionContext.Push(session);
        if (Encounter(session, site) == null) return;
        var held = state.TryHold(site, session.CharacterId);
        if (held == null)
        {
            await session.SendAsync(new InteractiveUseErrorEvent(site.Element));
            await ShowToAsync(session, site, state);
            return;
        }
        long before = session.State.FightId;
        bool committed = false;
        void Commit()
        {
            if (committed || !state.Spend(held)) return;
            committed = true;
            _ = RegrowAsync(held, state);
        }
        try
        {
            await ShowMapAsync(site, held.Character, state);
            bool started = await start();
            if (!started)
            {
                await session.SendAsync(new InteractiveUseErrorEvent(site.Element));
                return;
            }
            // Do not pay for an encounter which could not start. Spend before inventory
            // delivery so a failed socket notification cannot make a credited click reusable.
            Commit();
            if (!committed) throw new InvalidOperationException("Lost scripted harvest reservation.");
            int roll = dice(100);
            if (roll < 0 || roll >= 100) throw new ArgumentOutOfRangeException(nameof(dice));
            bool got = roll < site.ChancePercent && await give();
            Console.WriteLine($"[ScriptedHarvest] map={site.Map} element={site.Element} " +
                $"character={held.Character} fight={session.State.FightId} " +
                $"bonusItem={site.Item} bonusGiven={got} regrowthSeconds={site.RegrowthSeconds} scope={site.Scope}.");
        }
        finally
        {
            // A transport exception after the fight was created must not reopen its click.
            if (!committed && session.State.FightId != 0 && session.State.FightId != before) Commit();
            if (!committed) state.Release(held);
            await ShowMapAsync(site, held.Character, state);
        }
    }

    /// <summary>Overlay the normal map snapshot with this viewer's actual availability.</summary>
    internal static void ApplyDeclarations(long map, List<InteractiveElement> elements, List<StatedElement> states)
    {
        var session = SessionContext.Actual;
        if (session == null) return;
        foreach (var site in Sites().Where(s => s.Map == map))
        {
            var fight = Encounter(session, site);
            if (fight == null) continue;
            var native = Interactives.ByElementId(map, site.Element);
            if (native.Id == 0) continue;
            var status = State.StateOf(site, session.CharacterId);
            elements.RemoveAll(e => e.ElementId == site.Element);
            states.RemoveAll(s => s.ElementId == site.Element);
            elements.Add(Declaration(site, fight, status));
            states.Add(MapInteractiveMessages.Placement(native, (int)status));
        }
    }

    private static InteractiveElement Declaration(Site site, NpcFights.Fight fight, ResourceState status)
        => MapInteractiveMessages.Declaration(site.Element,
            fight.ElementType != 0 ? fight.ElementType : QuestBinding.DefaultType,
            [new(QuestBinding.DefaultSkill, Interactives.SkillInstanceOf(site.Element), null)],
            status == ResourceState.Full);

    private static async Task ShowToAsync(GameSession session, Site site, HarvestState state)
    {
        if (session.MapId != site.Map || !SessionRegistry.StandsOnTheMap(session)) return;
        using var context = SessionContext.Push(session);
        var native = Interactives.ByElementId(site.Map, site.Element);
        if (native.Id == 0) return;
        var fight = Encounter(session, site);
        var status = state.StateOf(site, session.CharacterId);
        await session.SendAsync(new StatedElementUpdatedEvent(MapInteractiveMessages.Placement(native, (int)status)));
        // A quest completed while the resource was spent must not regain its old skill.
        var declaration = fight != null ? Declaration(site, fight, status)
            : MapInteractiveMessages.Declaration(site.Element, Interactives.TypeOfGfx(native.Gfx), [], true);
        await session.SendAsync(new InteractiveElementUpdatedEvent(declaration));
    }

    private static Task ShowMapAsync(Site site, long character, HarvestState state)
        => SessionRegistry.SendToAsync(SessionRegistry.OnMap(site.Map)
            .Where(s => SessionRegistry.StandsOnTheMap(s) &&
                (site.Scope == CooldownScope.World || s.CharacterId == character)).ToArray(),
            s => ShowToAsync(s, site, state));

    private static async Task RegrowAsync(HarvestState.Reservation held, HarvestState state)
    {
        try
        {
            while (state.OwnsSpent(held))
            {
                var delay = state.Remaining(held);
                if (delay > TimeSpan.Zero) await Task.Delay(delay);
                if (state.Expire(held))
                {
                    await ShowMapAsync(held.Site, held.Character, state);
                    return;
                }
            }
        }
        catch (Exception ex) { Console.WriteLine($"[ScriptedHarvest] Regrowth: {ex.Message}"); }
    }

    /// <summary>
    /// Atomic ownership survives a reconnect and definition reload. As Resources, memory
    /// lasts until server restart. A timer may expire only its own reservation.
    /// This state takes a clock per instance, not a mutable global QA clock.
    /// </summary>
    internal sealed class HarvestState(Func<DateTimeOffset> clock)
    {
        internal sealed class Reservation(Site site, long character)
        {
            internal Site Site { get; } = site;
            internal long Character { get; } = character;
            internal (long, long, int) Key =>
                (Site.Scope == CooldownScope.World ? 0 : Character, Site.Map, Site.Element);
            internal DateTimeOffset Until { get; set; }
        }
        private readonly object _gate = new();
        private readonly Dictionary<(long, long, int), Reservation> _busy = new();
        private readonly Dictionary<(long, long, int), Reservation> _spent = new();
        private static (long, long, int) Key(Site site, long character) =>
            (site.Scope == CooldownScope.World ? 0 : character, site.Map, site.Element);
        private ResourceState StateLocked((long, long, int) key)
        {
            if (_busy.ContainsKey(key)) return ResourceState.Busy;
            if (!_spent.TryGetValue(key, out var spent)) return ResourceState.Full;
            // Leave ownership for the real timer to notify observers, even when a fresh
            // map snapshot notices expiry first. A newer spend safely replaces this token.
            return clock() < spent.Until ? ResourceState.Depleted : ResourceState.Full;
        }
        internal ResourceState StateOf(Site site, long character)
        { lock (_gate) return StateLocked(Key(site, character)); }
        internal Reservation? TryHold(Site site, long character)
        {
            lock (_gate)
            {
                var key = Key(site, character);
                if (StateLocked(key) != ResourceState.Full) return null;
                var held = new Reservation(site, character);
                _busy[key] = held;
                return held;
            }
        }
        internal bool Spend(Reservation held)
        {
            lock (_gate)
            {
                if (_busy.GetValueOrDefault(held.Key) != held) return false;
                held.Until = clock().AddSeconds(held.Site.RegrowthSeconds);
                _busy.Remove(held.Key);
                _spent[held.Key] = held;
                return true;
            }
        }
        internal void Release(Reservation held)
        { lock (_gate) if (_busy.GetValueOrDefault(held.Key) == held) _busy.Remove(held.Key); }
        internal bool OwnsSpent(Reservation held)
        { lock (_gate) return _spent.GetValueOrDefault(held.Key) == held; }
        internal TimeSpan Remaining(Reservation held)
        { lock (_gate) return held.Until - clock(); }
        internal bool Expire(Reservation held)
        {
            lock (_gate)
            {
                if (_spent.GetValueOrDefault(held.Key) != held || clock() < held.Until) return false;
                _spent.Remove(held.Key);
                return true;
            }
        }
    }
}
