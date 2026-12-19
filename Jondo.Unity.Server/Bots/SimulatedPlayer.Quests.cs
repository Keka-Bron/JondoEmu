using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Maps;
using Jondo.Unity.World.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Bots;

/// <summary>
/// A quest reader and native client driver. Reading a journal never advances it: every action
/// goes through this player's socket and the ordinary handlers decide progress and rewards.
/// Unsupported content remains pending, with a reason and a retry delay.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    private const int QuestRouteBudget = 512;
    private const int QuestPageSize = 24;
    private const int QuestActiveLimit = 12;
    private static readonly TimeSpan QuestRetryDelay = TimeSpan.FromMinutes(2);

    // Shared once per server, never a world scan per player decision. These are locations and
    // content, not a global mutable journal; eligibility is always checked for the current session.
    private static readonly Lazy<Dictionary<int, long[]>> QuestNpcMaps = new(() =>
        Npcs.Maps.SelectMany(map => Npcs.Of(map).ToArray())
            .GroupBy(npc => npc.NpcId)
            .ToDictionary(group => group.Key, group => group.Select(npc => npc.MapId).Distinct().ToArray()));
    private static readonly Lazy<Dictionary<int, Resources.Resource[]>> QuestResources = new(() =>
        // A neighbour's plant drawn over a border is gathered on its own map, where its cell is.
        Interactives.MapIds.SelectMany(map => Resources.On(map)).Where(resource => !resource.IsCopy)
            .GroupBy(resource => resource.ItemId)
            .ToDictionary(group => group.Key, group => group.ToArray()));

    private enum QuestAction { Talk, Enter, Walk, Click, Gather, Kill, Use, Emote }

    private sealed record QuestPlan(
        int Quest, int Objective, QuestAction Action, long[] Maps,
        int Npc = 0, int Item = 0, int Element = 0, int Cell = -1,
        int Monster = 0, int Needed = 1, QuestBinding? Binding = null, int Area = 0)
    {
        internal (int Quest, int Objective) Key => (Quest, Objective);
    }

    private readonly Dictionary<(int Quest, int Objective), DateTime> _questBlocked = new();
    private readonly Dictionary<(int Quest, int Objective), int> _questAttempts = new();
    private readonly Dictionary<(int Item, long Map), DateTime> _questDryResources = new();
    private readonly HashSet<(long From, long To)> _questFailedEdges = new();
    private readonly HashSet<(int Quest, int Objective, long Question, long Reply)> _questDialogueVisited = new();
    private List<Step>? _questRoute;
    private long _questRouteFrom;
    private (int Quest, int Objective) _questRouteFor;
    private int _questPreferred, _questPage, _questChanged, _questProgress;
    private string _questGoalText = "No quest action selected";

    internal string QuestGoalDescription => _questGoalText;
    internal int QuestProgressCount => Volatile.Read(ref _questProgress);

    // Called by the socket reader, never by the planner to fabricate a completion. A step's
    // last objective produces idz instead of ieb. The count describes progress this connection.
    private Task OnQuestFrameAsync(string op, byte[] payload)
    {
        if (!IsPlayerbotManaged) return Task.CompletedTask;
        var frame = QuestFrameKind(Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion, op);
        if (frame.Progress) Interlocked.Increment(ref _questProgress);
        if (frame.Changed) Interlocked.Exchange(ref _questChanged, 1);
        return Task.CompletedTask;
    }

    internal static (bool Progress, bool Changed) QuestFrameKind(string profile, string opcode)
        => (profile, opcode) switch
        {
            ("3.6.10.10", "ieb" or "idz") => (true, true),
            ("3.6.10.10", "ief" or "ied") => (false, true),
            ("3.8.1.2", "ifb" or "iff") => (true, true),
            ("3.8.1.2", "iek" or "ifi") => (false, true),
            ("3.8.2.5", "ieb" or "iex") => (true, true),
            ("3.8.2.5", "iej" or "idq") => (false, true),
            _ => (false, false),
        };

    private async Task<bool> TryQuestAsync(GameSession session, CancellationToken stop)
    {
        if (!IsPlayerbotManaged || PlayerbotOptions?.EnableQuests != true || session.State.IsInFight || HasPartyCommitment)
            return false;

        if (Interlocked.Exchange(ref _questChanged, 0) != 0)
        {
            _questBlocked.Clear();
            _questAttempts.Clear();
            _questRoute = null;
            _questFailedEdges.Clear();
            _questDialogueVisited.Clear();
        }

        QuestPlan? plan;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            plan = ChooseQuestPlan(session);
        if (plan == null || HasPartyCommitment) return false;
        _questPreferred = plan.Quest;
        _questGoalText = $"Quest {plan.Quest}, objective {plan.Objective}: {plan.Action}";

        if (!QuestAtDestination(session.State.MapId, plan))
        {
            if (PlayerbotOptions?.EnableWorldTravel != true)
                return DeferQuest(plan, "world travel disabled");
            return await QuestTravelAsync(session, plan, stop);
        }

        // Do not hammer a broken handler, a puzzle or a reply that has a real-world waiting
        // period. Native quest notifications reset this count after actual progress.
        int attempts = _questAttempts.GetValueOrDefault(plan.Key);
        if (attempts >= 3) return DeferQuest(plan, "no native progress after three attempts");
        _questAttempts[plan.Key] = attempts + 1;

        int before;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            before = QuestEvidence(plan);
        bool acted = plan.Action switch
        {
            QuestAction.Talk => await QuestTalkAsync(session, plan, stop),
            QuestAction.Enter => await QuestReenterAsync(session, plan, stop),
            QuestAction.Walk => await QuestWalkAsync(session, plan, stop),
            QuestAction.Click => await QuestClickAsync(session, plan, stop),
            QuestAction.Gather => await QuestGatherAsync(session, plan, stop),
            QuestAction.Kill => await QuestFightAsync(session, plan, stop),
            QuestAction.Use => await QuestUseAsync(session, plan, stop),
            QuestAction.Emote => await QuestEmoteAsync(session, plan, stop),
            _ => false,
        };
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            if (QuestEvidence(plan) != before) _questAttempts.Remove(plan.Key);
        if (!acted && !HasPartyCommitment && !_questBlocked.ContainsKey(plan.Key)
            && !(plan.Action == QuestAction.Gather && _questDryResources.ContainsKey((plan.Item, session.State.MapId))))
            DeferQuest(plan, "action unavailable under the current game rules");
        return acted;
    }

    // All callers hold the session turn. These methods read exactly the log, inventory,
    // criteria and NPC visibility of this character; no administrator or world-state setters.
    private QuestPlan? ChooseQuestPlan(GameSession session)
    {
        var book = Quests.Book;
        var log = Quests.Log;
        if (book == null || log == null) return null;
        DateTime now = DateTime.UtcNow;
        foreach (var key in _questBlocked.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToArray())
        {
            _questBlocked.Remove(key);
            _questAttempts.Remove(key);
        }

        var runs = log.Doing().Take(48).OrderBy(run => run.QuestId == _questPreferred ? 0 : 1).ToArray();
        foreach (var run in runs)
        {
            var step = book.Step(run.StepId);
            if (step == null) continue;
            foreach (var objective in step.Objectives)
            {
                if (run.Done.Contains(objective.Id) || _questBlocked.ContainsKey((run.QuestId, objective.Id))
                    || Quests.NotYetRevealed(objective.Id)) continue;
                var plan = PlanQuestObjective(session, run.QuestId, objective);
                if (plan != null) return plan;
            }
        }

        if (runs.Length >= QuestActiveLimit) return null;

        // First notice the NPCs actually on the map. This also discovers dynamically spawned
        // quest givers, which are deliberately not assumed to exist from the static location index.
        foreach (var npc in Npcs.OnMap(session.State.MapId).Take(32))
        {
            foreach (int quest in Quests.OfferedRightNowBy(npc.NpcId, npc.MapId))
            {
                if (_questBlocked.ContainsKey((quest, 0)) || !UsefulQuestStart(book.Of(quest))) continue;
                return new(quest, 0, QuestAction.Talk, new[] { npc.MapId }, Npc: npc.NpcId);
            }
        }

        // Advance a small catalogue page, not a scan of every quest for every bot every tick.
        var all = book.All();
        if (all.Count == 0) return null;
        if (_questPage == 0) _questPage = (_number * QuestPageSize) % all.Count;
        for (int i = 0; i < Math.Min(QuestPageSize, all.Count); i++)
        {
            var quest = all[_questPage++ % all.Count];
            if (log.Active(quest.Id) || _questBlocked.ContainsKey((quest.Id, 0))
                || !UsefulQuestStart(quest) || !Quests.MayTake(quest.Id)) continue;
            foreach (var giver in quest.Givers)
            {
                var maps = QuestMapsForNpc(giver.NpcId, giver.MapId);
                if (maps.Length > 0) return new(quest.Id, 0, QuestAction.Talk, maps, Npc: giver.NpcId);
            }
        }
        return null;
    }

    private static bool UsefulQuestStart(Quest? quest)
        => quest?.Steps.FirstOrDefault()?.Objectives.Any(objective =>
            objective.NpcId != 0 || objective.DiscoverMapId != 0 || objective.DiscoverAreaId != 0 || objective.MonsterId != 0
            || Quests.Bindings.Of(objective.Id)?.Kind is QuestBindingKind.Click or QuestBindingKind.Talk
                or QuestBindingKind.Reply or QuestBindingKind.Enter or QuestBindingKind.Gather
                or QuestBindingKind.Walk or QuestBindingKind.Use or QuestBindingKind.Read or QuestBindingKind.Emote) == true;

    private QuestPlan? PlanQuestObjective(GameSession session, int quest, QuestObjective objective)
    {
        var binding = Quests.Bindings.Of(objective.Id);
        QuestPlan Basic(QuestAction action, long[] maps, int npc = 0, int item = 0,
            int element = 0, int cell = -1, int monster = 0, int needed = 1)
            => new(quest, objective.Id, action, maps, npc, item, element, cell, monster, needed, binding);

        QuestPlan? Missing(int item, int count)
        {
            if (PlayerbotOptions?.EnableGathering == true && QuestResources.Value.TryGetValue(item, out var resources))
            {
                var maps = resources.Where(resource => session.State.JobLevel(resource.JobId) >= resource.LevelMin
                    && (binding?.Kind != QuestBindingKind.Gather || item != binding.ItemId
                        || binding.MapId == 0 || resource.MapId == binding.MapId)
                    && (!_questDryResources.TryGetValue((item, resource.MapId), out var until) || until <= DateTime.UtcNow))
                    .Select(resource => resource.MapId).Distinct().ToArray();
                if (maps.Length > 0) return Basic(QuestAction.Gather, maps, item: item, needed: count);
            }
            BlockQuest(quest, objective.Id, $"needs {count} of item {item}; awaiting ordinary acquisition");
            return null;
        }

        if (binding != null)
        {
            if (binding.Criterion.Length > 0 && !ItemCriteria.Holds(binding.Criterion))
            {
                BlockQuest(quest, objective.Id, "objective criterion is not satisfied");
                return null;
            }
            if (binding.Lost || binding.Unarmed || binding.Worn.Any(piece => Equipment.HowManyWorn(session, piece.Item) < piece.Count)
                || binding.Wears.Any(item => Equipment.HowManyWorn(session, item) == 0)
                || Quests.Bindings.TrailOf(objective.Id) != null)
            {
                BlockQuest(quest, objective.Id, "requires a specialised fight, outfit or timed trail");
                return null;
            }
            foreach (var requirement in binding.Requires)
            {
                int missing = requirement.Count - Equipment.HowMany(session, requirement.Item);
                if (missing > 0) return Missing(requirement.Item, missing);
            }
        }
        if (binding?.Kind == QuestBindingKind.Beat && binding.Elements.Count > 0)
        {
            int monster = binding.MonsterId != 0 ? binding.MonsterId : binding.SpawnsMonster;
            if (monster != 0 && binding.Elements.Any(element => element.MapId == session.State.MapId)
                && MobSpawnManager.GetMobsForMap(session.State.MapId)
                    .Any(group => MobSpawnManager.SeenBy(session, group, session.State.MapId)
                        && group.Members.Any(member => member.Monster.Id == monster)))
                return Basic(QuestAction.Kill, new[] { session.State.MapId }, monster: monster);
        }

        bool deliveredItemsReady = objective.ItemId > 0
            && objective.TypeId is QuestCatalogue.BringItems or QuestCatalogue.ShowItems
            && Equipment.HowMany(session, objective.ItemId) >= Math.Max(1, objective.ItemCount);
        if (binding?.Kind is QuestBindingKind.Click or QuestBindingKind.Beat or QuestBindingKind.Read
            && binding.Elements.Count > 0 && !(binding.OnlyGives && deliveredItemsReady))
        {
            var choices = binding.Elements.Where(element => Quests.PickCounts(binding,
                QuestPicks.ElementKey(element.MapId, element.ElementId))).ToArray();
            if (binding.AfterElement != 0 && !session.State.ElementsUsed.Contains(binding.AfterElement))
                choices = binding.Props.Where(element => element.ElementId == binding.AfterElement).ToArray();
            if (binding.AllElements)
            {
                var ordered = binding.Elements.Distinct().OrderBy(element => element.MapId)
                    .ThenBy(element => element.ElementId).ToArray();
                int mask = Quests.Log?.Run(quest)?.Counted.GetValueOrDefault(objective.Id) ?? 0;
                choices = choices.Where(element => Array.IndexOf(ordered, element) is int index
                    && index >= 0 && index < 30 && (mask & (1 << index)) == 0).ToArray();
            }
            else if (binding.AllMaps)
            {
                var taken = session.State.QuestElementsTaken;
                choices = choices.Where(element => !binding.Elements.Any(other => other.MapId == element.MapId
                    && taken.Contains((objective.Id, other.ElementId)))).ToArray();
            }
            else if (binding.GivesEach)
                choices = choices.Where(element => !session.State.QuestElementsTaken.Contains((objective.Id, element.ElementId))).ToArray();
            else if (binding.Kind == QuestBindingKind.Read)
                choices = choices.Where(element => !session.State.ElementsUsed.Contains(element.ElementId)).ToArray();
            var chosen = choices.OrderBy(element => element.MapId == session.State.MapId ? 0 : 1).FirstOrDefault();
            if (chosen.ElementId != 0)
            {
                if (binding.ElementItems.TryGetValue(chosen, out int required) && Equipment.HowMany(session, required) == 0)
                    return Missing(required, 1);
                return Basic(QuestAction.Click, new[] { chosen.MapId }, element: chosen.ElementId);
            }
        }

        if (objective.ItemId > 0 && objective.TypeId is QuestCatalogue.BringItems or QuestCatalogue.ShowItems)
        {
            int missing = Math.Max(1, objective.ItemCount) - Equipment.HowMany(session, objective.ItemId);
            if (missing > 0) return Missing(objective.ItemId, missing);
        }

        if (binding?.Kind is QuestBindingKind.Talk or QuestBindingKind.Reply || objective.NpcId != 0
            || binding?.Kind == QuestBindingKind.Beat && binding.NpcId > 0)
        {
            if (objective.TypeId == QuestCatalogue.BringSouls)
            {
                BlockQuest(quest, objective.Id, "soul capture and stone selection require a specialised plan");
                return null;
            }
            int npc = binding?.NpcId > 0 ? binding.NpcId : objective.NpcId;
            long map = binding?.MapId > 0 ? binding.MapId : objective.MapId;
            var maps = QuestMapsForNpc(npc, map);
            if (npc > 0 && maps.Length > 0) return Basic(QuestAction.Talk, maps, npc: npc,
                monster: binding?.Kind == QuestBindingKind.Beat ? binding.MonsterId : 0);
        }

        if (objective.DiscoverAreaId > 0)
            return Basic(QuestAction.Enter, Array.Empty<long>()) with { Area = objective.DiscoverAreaId };

        if (binding?.Kind is QuestBindingKind.Enter or QuestBindingKind.Walk || objective.DiscoverMapId != 0)
        {
            var maps = binding?.PickMaps.Count > 0
                ? binding.PickMaps.Where(map => Quests.PickCounts(binding, QuestPicks.MapKey(map))).ToArray()
                : new[] { binding?.MapId > 0 ? binding.MapId : objective.DiscoverMapId };
            maps = maps.Where(map => map > 0).ToArray();
            if (maps.Length > 0)
            {
                if (binding?.Kind == QuestBindingKind.Walk)
                    return Basic(QuestAction.Walk, maps, cell: binding.Cells.FirstOrDefault(-1));
                return Basic(QuestAction.Enter, maps);
            }
        }

        if (binding?.Kind == QuestBindingKind.Gather && binding.ItemId > 0)
            return Missing(binding.ItemId, Math.Max(1, binding.GatherCount));

        if (binding?.Kind is QuestBindingKind.Read or QuestBindingKind.Use && binding.ItemId > 0)
        {
            if (Equipment.HowMany(session, binding.ItemId) == 0) return Missing(binding.ItemId, 1);
            return Basic(QuestAction.Use, binding.MapId > 0 ? new[] { binding.MapId } : Array.Empty<long>(), item: binding.ItemId);
        }

        if (binding?.Kind == QuestBindingKind.Emote && binding.MapId > 0)
        {
            int emote = binding.Emotes.FirstOrDefault(emote => session.State.Emotes.Contains(emote)
                && (session.State.MapEmotesMap != binding.MapId || !session.State.MapEmotes.Contains(emote)));
            if (emote > 0) return Basic(QuestAction.Emote, new[] { binding.MapId }, item: emote,
                cell: binding.Cells.Count > 0 ? binding.Cells[0] : -1);
        }

        if (binding?.Kind == QuestBindingKind.Beat || objective.MonsterId > 0)
        {
            if (objective.UnderAlteration != 0 || binding?.Fight != null || binding?.AllMonsters == true)
            {
                BlockQuest(quest, objective.Id, "combat has a specialised quest constraint");
                return null;
            }
            int monster = objective.MonsterId != 0 ? objective.MonsterId
                : binding?.MonsterId > 0 ? binding.MonsterId : binding?.AnyOfMonsters.FirstOrDefault() ?? 0;
            long where = objective.OnMap != 0 ? objective.OnMap : binding?.MapId > 0 ? binding.MapId : objective.MapId;
            var maps = binding?.FightMaps.Count > 0 ? binding.FightMaps.ToArray()
                : where > 0 ? new[] { where } : Array.Empty<long>();
            foreach (long fightMap in maps.Take(16))
            {
                var challenge = NpcFights.OnMap(fightMap).FirstOrDefault(fight => fight.NpcId > 0
                    && fight.Monsters.Concat(fight.MonsterPool).Any(member => member.Monster == monster));
                if (challenge != null) return Basic(QuestAction.Talk, new[] { fightMap }, npc: challenge.NpcId, monster: monster);
            }
            if (monster > 0) return Basic(QuestAction.Kill, maps, monster: monster,
                needed: objective.InOneFight ? Math.Max(1, objective.Needed) : 1);
        }

        BlockQuest(quest, objective.Id, $"objective type {objective.TypeId}, binding {binding?.Kind.ToString() ?? "none"} needs a specialised plan");
        return null;
    }

    private static long[] QuestMapsForNpc(int npc, long preferred)
    {
        if (npc <= 0) return Array.Empty<long>();
        // Some catalogue map fields refer to an earlier placement. Prefer it only when that
        // NPC is actually placed there, exactly as the native talking objective does.
        if (preferred > 0 && Npcs.Of(preferred).Any(spawn => spawn.NpcId == npc)) return new[] { preferred };
        return QuestNpcMaps.Value.TryGetValue(npc, out var maps) ? maps : Array.Empty<long>();
    }

    private bool DeferQuest(QuestPlan plan, string reason)
    {
        BlockQuest(plan.Quest, plan.Objective, reason);
        _questRoute = null;
        return false;
    }

    private void BlockQuest(int quest, int objective, string reason)
    {
        _questBlocked[(quest, objective)] = DateTime.UtcNow + QuestRetryDelay;
        _questDialogueVisited.RemoveWhere(turn => turn.Quest == quest && turn.Objective == objective);
        _questGoalText = $"Quest {quest}, objective {objective}: waiting — {reason}";
    }

    private static bool QuestAtDestination(long map, QuestPlan plan)
        => plan.Area > 0 ? MapManager.GetMapInfo(map)?.SubAreaId == plan.Area
            : plan.Maps.Length > 0 ? plan.Maps.Contains(map)
            : plan.Action != QuestAction.Kill || MobSpawnManager.RosterOfMap(map).Contains(plan.Monster);

    /// <summary>A bounded, testable search. It does not load or enumerate unrelated world maps.</summary>
    internal static List<Step>? QuestRouteTo(long from, Func<long, bool> goal,
        Func<long, IReadOnlyList<Step>> neighbours, int maximumMaps = QuestRouteBudget,
        ISet<(long From, long To)>? avoid = null)
    {
        if (goal(from)) return new();
        var costs = new Dictionary<long, int> { [from] = 0 };
        var previous = new Dictionary<long, (long Map, Step Step)>();
        var open = new PriorityQueue<long, int>();
        open.Enqueue(from, 0);
        int visited = 0;
        while (open.TryDequeue(out long at, out int cost) && visited < maximumMaps)
        {
            if (cost != costs[at]) continue;
            visited++;
            if (goal(at))
            {
                var route = new List<Step>();
                while (at != from)
                {
                    var prior = previous[at];
                    route.Add(prior.Step);
                    at = prior.Map;
                }
                route.Reverse();
                return route;
            }
            foreach (var step in neighbours(at))
            {
                if (step.To <= 0 || avoid?.Contains((at, step.To)) == true) continue;
                int next = cost + (step.Kind == StepKind.Zaap ? ZaapCost : 1);
                if (costs.TryGetValue(step.To, out int old) && old <= next) continue;
                costs[step.To] = next;
                previous[step.To] = (at, step);
                open.Enqueue(step.To, next);
            }
        }
        return null;
    }

    private async Task<bool> QuestTravelAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long from = session.State.MapId;
        if (_questRoute == null || _questRouteFor != plan.Key || _questRouteFrom != from || _questRoute.Count == 0
            || !QuestAtDestination(_questRoute[^1].To, plan))
        {
            if (_questRouteFor != plan.Key) _questFailedEdges.Clear();
            _questRoute = QuestRouteTo(from, map => QuestAtDestination(map, plan), map => StepsFrom(map),
                QuestRouteBudget, _questFailedEdges);
            _questRouteFor = plan.Key;
            _questRouteFrom = from;
        }
        if (_questRoute == null || _questRoute.Count == 0)
            return DeferQuest(plan, $"no supported route within {QuestRouteBudget} maps");

        // One segment per scheduled activity, so a distant quest cannot own an activity slot
        // for the length of an entire continent. Doors, costs and arrival all remain native.
        var next = _questRoute[0];
        if (HasPartyCommitment) return false;
        if (QuestAtDestination(next.To, plan) && plan.Binding?.SpawnsAttack == true && !MayStartAutonomousFight())
            return false;
        bool moved;
        try { moved = await TakeAsync(session, next, stop); }
        catch (TimeoutException) { moved = false; }
        if (moved)
        {
            _questRoute.RemoveAt(0);
            _questRouteFrom = next.To;
            return true;
        }
        _questFailedEdges.Add((from, next.To));
        _questRoute = null;
        return DeferQuest(plan, "a passage refused the ordinary movement request");
    }

    private async Task<bool> QuestReenterAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        // A discovery accepted while already on its map needs a genuine new arrival. Never call
        // OnMapEntered/Tick directly. Take a supported exit; the next decision returns normally.
        if (PlayerbotOptions?.EnableWorldTravel != true || HasPartyCommitment) return false;
        var exit = StepsFrom(session.State.MapId).FirstOrDefault(step => step.Kind == StepKind.Border
            && !QuestAtDestination(step.To, plan));
        return exit != null && await TakeAsync(session, exit, stop);
    }

    private async Task<bool> QuestWalkAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        var floor = WalkableOf(session.State.MapId);
        int target = plan.Cell >= 0 ? plan.Cell
            : MapGeometry.GetNeighbors(session.State.CellId).FirstOrDefault(floor.Contains, -1);
        if (target < 0 || !floor.Contains(target) || HasPartyCommitment) return false;
        if (session.State.CellId == target)
        {
            var beside = MapGeometry.GetNeighbors(target).FirstOrDefault(floor.Contains, -1);
            if (beside < 0 || !await WalkToAsync(session, beside, stop)) return false;
        }
        return !HasPartyCommitment && await WalkToAsync(session, target, stop);
    }

    private async Task<bool> QuestClickAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long map = session.State.MapId;
        int cell, instance;
        bool startsFight;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
        {
            if (!QuestStillPending(plan)) return false;
            var visible = MapInteractiveMessages.Snapshot(map, session.AccountId).Elements
                .FirstOrDefault(element => element.ElementId == plan.Element);
            var enabled = visible?.EnabledSkills.FirstOrDefault(skill => plan.Binding == null
                || skill.SkillId == plan.Binding.SkillId) ?? visible?.EnabledSkills.FirstOrDefault();
            if (enabled == null) return false;
            instance = enabled.SkillInstanceUid;
            cell = Interactives.ByElementId(map, plan.Element).Cell;
            startsFight = plan.Binding?.Kind == QuestBindingKind.Beat || plan.Binding?.SpawnsAttack == true
                || plan.Binding?.ElementSpawns.ContainsKey((map, plan.Element)) == true
                || NpcFights.OnMap(map).Any(fight => fight.ElementId == plan.Element);
        }
        if (HasPartyCommitment) return false;
        await WalkNextToAsync(session, cell, stop);
        if (session.State.MapId != map || session.State.IsInFight || HasPartyCommitment) return false;
        if (startsFight && !MayStartAutonomousFight()) return false;
        await UseInteractiveAsync(instance, plan.Element);
        await Task.Delay(500, stop);
        await QuestCloseReadingAsync(session, plan, stop);
        return true;
    }

    private async Task<bool> QuestGatherAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long map = session.State.MapId;
        Resources.Resource? resource;
        int before;
        using (await session.EnterTurnAsync())
        {
            before = Equipment.HowMany(session, plan.Item);
            resource = Resources.On(map).FirstOrDefault(candidate => candidate.ItemId == plan.Item
                && !candidate.IsCopy
                && session.State.JobLevel(candidate.JobId) >= candidate.LevelMin
                && Resources.StateOf(map, candidate.ElementId) == ResourceState.Full);
        }
        if (resource == null)
        {
            _questDryResources[(plan.Item, map)] = DateTime.UtcNow.AddMinutes(1);
            // Exhaustion is not a failed quest; another location may have the same resource.
            _questAttempts.Remove(plan.Key);
            return false;
        }
        if (HasPartyCommitment) return false;
        await WalkNextToAsync(session, resource.Cell, stop);
        if (session.State.MapId != map || session.State.IsInFight || HasPartyCommitment) return false;
        await UseInteractiveAsync(Interactives.SkillInstanceOf(resource.ElementId), resource.ElementId);
        await Task.Delay(TimeSpan.FromSeconds(Resources.GatherTenths / 10.0 + 1), stop);
        using (await session.EnterTurnAsync())
            if (Equipment.HowMany(session, plan.Item) > before)
            {
                _questAttempts.Remove(plan.Key); // more than three real harvests may be required
                return true;
            }
        return false;
    }

    private async Task<bool> QuestUseAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long uid;
        using (await session.EnterTurnAsync())
            uid = Equipment.All(session).FirstOrDefault(item => item.Template == plan.Item && item.Quantity > 0)?.Uid ?? 0;
        if (uid <= 0 || uid > int.MaxValue || HasPartyCommitment || session.State.IsInFight) return false;
        if (plan.Binding?.SpawnsAttack == true && !MayStartAutonomousFight()) return false;
        await WriteFrameAsync(GameCodec.Encode(new(new Game.ObjectUseRequest((int)uid), -1)));
        await Task.Delay(400, stop);
        await QuestCloseReadingAsync(session, plan, stop);
        return true;
    }

    private async Task QuestCloseReadingAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        int accept = 0;
        bool open;
        using (await session.EnterTurnAsync())
        {
            open = session.State.DocumentOpen || session.State.NoticeOffer.HasValue;
            if (plan.Binding?.Kind == QuestBindingKind.Read && session.State.NoticeOffer is { } notice
                && notice.Element == plan.Element) accept = notice.Accept;
        }
        // A notice's native offer explicitly identifies its accept button. It is not inferred
        // from a numerical first reply, and other NPC dialogues cannot be answered behind it.
        if (accept > 0 && !HasPartyCommitment)
        {
            await WriteFrameAsync(GameCodec.Encode(new(new Game.NpcDialogReplyRequest(accept), -1)));
            await Task.Delay(300, stop);
        }
        else if (open)
            await WriteFrameAsync(GameCodec.Encode(new(new Game.DialogLeaveRequest(), -1)));
    }

    private async Task<bool> QuestEmoteAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        if (plan.Cell >= 0 && session.State.CellId != plan.Cell && !await QuestWalkAsync(session, plan, stop)) return false;
        bool learned;
        using (await session.EnterTurnAsync()) learned = session.State.Emotes.Contains(plan.Item);
        if (!learned || !QuestAtDestination(session.State.MapId, plan) || session.State.IsInFight || HasPartyCommitment) return false;
        await SendAsync(Op.Khl, Pb.New().Var(1, plan.Item).Build());
        await Task.Delay(400, stop);
        return true;
    }

    private async Task<bool> QuestFightAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long map = session.State.MapId;
        MobSpawnManager.MobGroup? group;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            group = MobSpawnManager.GetMobsForMap(map)
                .Where(candidate => MobSpawnManager.SeenBy(session, candidate, map)
                    && !FightHandler.IsGroupFighting(candidate.MobId)
                    && candidate.Members.Count(member => member.Monster.Id == plan.Monster) >= plan.Needed
                    && candidate.Members.Sum(member => member.Level) <= Math.Max(12, session.State.CharacterLevel * 3 / 2))
                .OrderBy(candidate => candidate.Members.Sum(member => member.Level)).FirstOrDefault();
        if (group == null || HasPartyCommitment) return false;
        await WalkNextToAsync(session, group.CellId, stop);
        if (session.State.MapId != map || session.State.IsInFight || HasPartyCommitment || !MayStartAutonomousFight()) return false;
        await SendAsync(Op.Hqa, Pb.New().Var(1, group.MobId).Build());
        for (int i = 0; i < 40 && !session.State.IsInFight; i++) await Task.Delay(100, stop);
        return session.State.IsInFight;
    }

    private static bool QuestStillPending(QuestPlan plan)
        => plan.Objective == 0 ? Quests.Log?.Active(plan.Quest) != true && Quests.MayTake(plan.Quest)
            : Quests.Log?.ObjectivePending(plan.Objective) == true;

    private static int QuestEvidence(QuestPlan plan)
    {
        var run = Quests.Log?.Run(plan.Quest);
        var hash = new HashCode();
        hash.Add(run?.StepId ?? 0);
        hash.Add(run?.Finished ?? false);
        hash.Add(run?.Done.Contains(plan.Objective) ?? false);
        hash.Add(run?.Counted.GetValueOrDefault(plan.Objective) ?? 0);
        hash.Add(SessionContext.State.QuestElementsTaken.Count(element => element.Objective == plan.Objective));
        if (plan.Binding?.Kind == QuestBindingKind.Read)
            hash.Add(plan.Binding.Elements.Count(element => SessionContext.State.ElementsUsed.Contains(element.ElementId)));
        if (plan.Action == QuestAction.Gather || plan.Action == QuestAction.Use) hash.Add(Equipment.HowMany(SessionContext.Current, plan.Item));
        if (plan.Action == QuestAction.Emote) hash.Add(SessionContext.State.MapEmotes.Count);
        return hash.ToHashCode();
    }

    private async Task<bool> QuestTalkAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long map = session.State.MapId;
        Npcs.Spawn? npc;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            npc = Npcs.OnMap(map).FirstOrDefault(candidate => candidate.NpcId == plan.Npc);
        if (npc == null || npc.ContextualId < int.MinValue || npc.ContextualId > int.MaxValue || HasPartyCommitment) return false;
        await WalkNextToAsync(session, npc.Cell, stop);
        if (session.State.MapId != map || session.State.IsInFight || HasPartyCommitment) return false;
        if (session.State.OpenDialogueNpcId != npc.NpcId || session.State.OpenDialogueMapId != map)
        {
            await WriteFrameAsync(GameCodec.Encode(new(new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)npc.ContextualId), -1)));
            await Task.Delay(400, stop);
        }

        int sent = 0;
        for (int turns = 0; turns < 8 && !session.State.IsInFight && !HasPartyCommitment && session.State.MapId == map; turns++)
        {
            long question = 0, reply = 0;
            bool completed, startsFight = false;
            using (await session.EnterTurnAsync())
            using (SessionContext.Push(session))
            {
                completed = !QuestStillPending(plan);
                if (!completed && session.State.OpenDialogueNpcId == npc.NpcId && session.State.OpenDialogueMapId == map)
                {
                    question = session.State.LastNpcQuestion;
                    var offered = session.State.LastNpcReplies;
                    var tree = NpcDialogues.For(npc.NpcId, map);
                    if (tree != null)
                        reply = QuestDialogueReply(tree, question, offered, choice => QuestChoiceHelps(plan, npc.NpcId, map, choice),
                            currentChoice: NpcHandler.SeLeOfrece);
                    else if (plan.Objective == 0 && offered.Count == 1
                        && Quests.Book?.Of(plan.Quest)?.Steps.FirstOrDefault()?.DialogId == question)
                        reply = offered[0]; // native legacy acceptance on its exact authored start question
                    startsFight = reply != 0 && NpcFights.For(npc.NpcId, map, reply) != null;
                }
            }
            if (completed)
            {
                if (session.State.OpenDialogueNpcId != 0)
                    await WriteFrameAsync(GameCodec.Encode(new(new Game.DialogLeaveRequest(), -1)));
                return true;
            }
            if (reply == 0 || reply > int.MaxValue || reply < int.MinValue
                || !_questDialogueVisited.Add((plan.Quest, plan.Objective, question, reply))) break;
            if (startsFight && !MayStartAutonomousFight()) break;

            bool stillOffered;
            using (await session.EnterTurnAsync())
                stillOffered = session.State.OpenDialogueNpcId == npc.NpcId
                    && session.State.OpenDialogueMapId == map && session.State.LastNpcQuestion == question
                    && session.State.LastNpcReplies.Contains(reply);
            if (!stillOffered || HasPartyCommitment) break;
            await WriteFrameAsync(GameCodec.Encode(new(new Game.NpcDialogReplyRequest((int)reply), -1)));
            await Task.Delay(400, stop);
            sent++;
        }
        if (sent == 8 && !HasPartyCommitment && session.State.OpenDialogueNpcId == npc.NpcId && session.State.MapId == map)
        {
            // Continue a long, advancing conversation on the next activity. Visited replies are
            // retained across activities, so a long dialogue loop still stops instead of spinning.
            _questAttempts.Remove(plan.Key);
            return true;
        }
        if (session.State.OpenDialogueNpcId != 0 && !session.State.IsInFight)
            await WriteFrameAsync(GameCodec.Encode(new(new Game.DialogLeaveRequest(), -1)));
        if (HasPartyCommitment) return false;
        if (session.State.IsInFight) return true;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            if (!QuestStillPending(plan)) return true;
        return DeferQuest(plan, "no offered dialogue branch reaches the current quest goal");
    }

    private static bool QuestChoiceHelps(QuestPlan plan, int npc, long map, DialogueChoice choice)
    {
        if (plan.Objective == 0) return choice.QuestsItStarts().Contains(plan.Quest);
        if (choice.Objectives().Contains(plan.Objective) || plan.Binding?.Replies.Contains((int)choice.Reply) == true)
            return true;
        if (plan.Monster > 0 && NpcFights.For(npc, map, choice.Reply) is { } fight)
            return fight.Monsters.Concat(fight.MonsterPool).Any(member => member.Monster == plan.Monster);
        return false;
    }

    /// <summary>
    /// Finds the shortest useful dialogue branch, but returns only a reply the server just offered.
    /// Refusal/end branches are never chosen just because they are first or the only button.
    /// The search is bounded even for a cyclic or malformed authored tree.
    /// </summary>
    internal static long QuestDialogueReply(NpcDialogue tree, long question, IReadOnlyList<long> offered,
        Func<DialogueChoice, bool> goal, int maximumLines = 64, Func<DialogueChoice, bool>? currentChoice = null)
    {
        var first = tree.Line(question);
        if (first == null || offered.Count == 0 || maximumLines <= 0) return 0;
        var queue = new Queue<(DialogueChoice Choice, long First)>();
        foreach (var choice in first.Choices)
            if (offered.Contains(choice.Reply) && QuestChoiceSafe(choice) && (currentChoice?.Invoke(choice) ?? true))
                queue.Enqueue((choice, choice.Reply));
        var visited = new HashSet<(long Line, long First)>();
        int lines = 0;
        while (queue.TryDequeue(out var candidate) && lines < maximumLines)
        {
            if (goal(candidate.Choice)) return candidate.First;
            long next = candidate.Choice.Next;
            if (next == 0 || !visited.Add((next, candidate.First))) continue;
            lines++;
            var line = tree.Line(next);
            if (line == null) continue;
            foreach (var choice in line.Choices)
                if (QuestChoiceSafe(choice)) queue.Enqueue((choice, candidate.First));
        }
        return 0;
    }

    private static bool QuestChoiceSafe(DialogueChoice choice)
        => !choice.Dies && choice.Forfeits == 0 && !choice.OpensShop && choice.Trades == 0
            && choice.BuysItem == 0 && !choice.Duel;

    /// <summary>
    /// Inventory reservations used by the optional economy. Called with the caller's session
    /// context/turn, even before the first quest activity. Future steps count, so selling today's
    /// drops cannot silently make a later hand-in impossible.
    /// </summary>
    private int QuestReserveFor(int gid) => QuestReservedItems().GetValueOrDefault(gid);

    private IReadOnlyDictionary<int, int> QuestWantedItems()
        => QuestReservedItems().Select(pair => (pair.Key, Missing: Math.Max(0, pair.Value - Equipment.HowMany(SessionContext.Current, pair.Key))))
            .Where(pair => pair.Missing > 0).ToDictionary(pair => pair.Key, pair => pair.Missing);

    private Dictionary<int, int> QuestReservedItems()
    {
        var book = Quests.Book;
        var log = Quests.Log;
        if (!IsPlayerbotManaged || PlayerbotOptions?.EnableQuests != true || book == null || log == null)
            return new();
        var needs = new List<(int Item, int Count, bool Consumed)>();
        foreach (var run in log.Doing())
        {
            var quest = book.Of(run.QuestId);
            if (quest == null) continue;
            needs.AddRange(QuestRequirements(quest, run.StepId, run.Done, Quests.Bindings));
        }
        return QuestReserveCounts(needs);
    }

    internal static IEnumerable<(int Item, int Count, bool Consumed)> QuestRequirements(
        Quest quest, int currentStep, IReadOnlySet<int> done, QuestBindingBook bindings)
    {
        bool reached = false;
        foreach (var step in quest.Steps)
        {
            reached |= step.Id == currentStep;
            if (!reached) continue;
            foreach (var objective in step.Objectives)
            {
                if (step.Id == currentStep && done.Contains(objective.Id)) continue;
                if (objective.ItemId > 0 && objective.TypeId is QuestCatalogue.BringItems or QuestCatalogue.ShowItems)
                    yield return (objective.ItemId, objective.ItemCount, objective.ConsumesItems);
                var binding = bindings.Of(objective.Id);
                if (binding == null) continue;
                foreach (var item in binding.Requires) yield return (item.Item, item.Count, binding.SpendsRequired);
                foreach (var item in binding.Worn) yield return (item.Item, item.Count, false);
                foreach (int item in binding.Wears) yield return (item, 1, false);
                foreach (int item in binding.ElementItems.Values.Distinct()) yield return (item, 1, false);
                if (binding.ItemId > 0 && binding.Kind is QuestBindingKind.Read or QuestBindingKind.Use)
                    yield return (binding.ItemId, 1, false);
                if (binding.ItemId > 0 && binding.Kind == QuestBindingKind.Gather)
                    yield return (binding.ItemId, Math.Max(1, binding.GatherCount), false);
            }
        }
    }

    internal static Dictionary<int, int> QuestReserveCounts(IEnumerable<(int Item, int Count, bool Consumed)> needs)
    {
        var consumed = new Dictionary<int, long>();
        var retained = new Dictionary<int, int>();
        foreach (var need in needs)
        {
            if (need.Item <= 0 || need.Count <= 0) continue;
            if (need.Consumed) consumed[need.Item] = Math.Min(int.MaxValue, consumed.GetValueOrDefault(need.Item) + need.Count);
            else retained[need.Item] = Math.Max(retained.GetValueOrDefault(need.Item), need.Count);
        }
        return consumed.Keys.Concat(retained.Keys).Distinct().ToDictionary(item => item,
            item => (int)Math.Min(int.MaxValue, consumed.GetValueOrDefault(item) + retained.GetValueOrDefault(item)));
    }
}
