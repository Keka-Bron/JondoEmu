using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Closes the quests' objectives that no reply closes: coming to an NPC (with what it asks for), beating monsters,
/// reaching a map, using an element, harvesting or crafting, finishing other quests. It also puts on the map what a
/// quest needs there -- its elements to click, its monsters that wait -- and gives what monsters and resources hold for it.
/// </summary>
internal sealed class Dofus2QuestWatch : IDofus2System
{
    /// <summary>The plain "use", for an element that only answers to a quest.</summary>
    private const int UseSkill = 114;

    private static readonly TimeSpan LurkersTime = TimeSpan.FromMinutes(10);

    public bool Handles(Dofus2Player player, NetworkMessage message) => false;

    public Task HandleAsync(Dofus2Player player, NetworkMessage message) => Task.CompletedTask;

    public Task MapShownAsync(Dofus2Player player) => MovedAsync(player);

    // ----- the objectives -------------------------------------------------------------------------------------

    /// <summary>Whether a closer has everything but what closes it.</summary>
    internal static bool Ready(Dofus2Player player, Dofus2QuestContent.Closer closer) =>
        (closer.Objective > 0 ? Dofus2Quests.Awaits(player, closer.Quest, closer.Objective) : Dofus2Quests.CanStart(player, closer.Starts))
        && closer.After.All(o => Dofus2Quests.Behind(player, o))
        && closer.Need.All(n => Held(player, n.Item) >= n.Count)
        && (closer.Soul is not { } soul || StonesWith(player, soul.Monster).Sum(i => i.Quantity) >= soul.Count)
        && Dofus2QuestContent.Holds(player, closer.Criterion);

    private static IEnumerable<Dofus2QuestContent.Closer> Waiting(Dofus2Player player, string kind) =>
        Dofus2QuestContent.Closers.Where(c => c.Kind == kind && Ready(player, c));

    private static async Task CloseAsync(Dofus2Player player, Dofus2QuestContent.Closer closer)
    {
        if (!closer.Only && closer.Objective > 0)
            await Dofus2Quests.ValidateObjectiveAsync(player, closer.Quest, closer.Objective, HandOverAsync);
        else await HandOverAsync();
        if (closer.Starts > 0 && Dofus2Quests.CanStart(player, closer.Starts)) await Dofus2Quests.StartAsync(player, closer.Starts);
        if (closer.Fight.Count > 0) await Dofus2QuestFights.AmbushAsync(player, closer.Fight, closer.Objective.ToString());

        async Task HandOverAsync()
        {
            foreach (var (item, count) in closer.Take) await Dofus2Jobs.TakeAsync(player, item, count);
            if (closer.Soul is { } soul) await TakeStonesAsync(player, soul.Monster, soul.Count);
            foreach (var (item, count) in closer.Give) await GiveAsync(player, item, count);
            if (closer.OneOf.Count > 0) await GiveAsync(player, closer.OneOf[Random.Shared.Next(closer.OneOf.Count)], 1);
        }
    }

    private static async Task TakeStonesAsync(Dofus2Player player, int monster, int count)
    {
        foreach (var stone in StonesWith(player, monster).ToList())
        {
            int part = Math.Min(count, stone.Quantity);
            if (part <= 0) break;
            count -= part;
            await Dofus2Inventory.DestroyAsync(player, stone.Uid, part);
        }
    }

    private static async Task GiveAsync(Dofus2Player player, int item, int count)
    {
        const int received = 21;
        if (await Dofus2Inventory.GiveAsync(player, item, count))
            await player.Connection.SendAsync(Dofus2Jobs.Info(0, received, count, item));
    }

    internal static int Held(Dofus2Player player, int item) =>
        player.Inventory.Where(i => i.Gid == item && Dofus2Boosts.InHand(i)).Sum(i => i.Quantity);

    private static IEnumerable<Dofus2Item> StonesWith(Dofus2Player player, int monster) => player.Inventory
        .Where(i => i.Position == Dofus2Items.Bag && Dofus2Captures.SoulsIn(i).Any(s => s.Value == monster));

    // ----- the NPCs -------------------------------------------------------------------------------------------

    public static bool Concerns(int npc) => Dofus2QuestContent.Closers.Any(c => c.Kind == "talk" && c.Npc == npc);

    /// <summary>The quests that talking to the NPC would move.</summary>
    public static IEnumerable<int> WaitingFor(Dofus2Player player, int npc) =>
        Dofus2QuestContent.Closers.Where(c => c.Kind == "talk" && c.Npc == npc && Ready(player, c)).Select(c => c.Quest).Distinct();

    /// <summary>Closes what talking to the NPC closes. Returns what it has to say about the last of it, or 0.</summary>
    public static async Task<int> TalkedAsync(Dofus2Player player, int npc)
    {
        int says = 0;
        foreach (var closer in Dofus2QuestContent.Closers.Where(c => c.Kind == "talk" && c.Npc == npc))
        {
            if (!Ready(player, closer)) continue;
            await CloseAsync(player, closer);
            if (closer.Says > 0) says = closer.Says;
        }
        return says;
    }

    /// <summary>One of several things an NPC takes one by one: only if the bag holds it all.</summary>
    public static async Task HandAsync(Dofus2Player player, int quest, int objective)
    {
        if (!Dofus2Quests.Awaits(player, quest, objective)) return;
        Func<Task>? handover = null;
        if (Dofus2Quests.SoulsFor(objective) is { } souls)
        {
            if (StonesWith(player, souls.Monster).Sum(i => i.Quantity) < souls.Count) return;
            handover = () => TakeStonesAsync(player, souls.Monster, souls.Count);
        }
        else if (Dofus2Quests.ShownFor(objective) is { } shown)
        {
            if (Held(player, shown.Item) < shown.Count) return;
        }
        else
        {
            if (Dofus2Quests.BroughtFor(objective) is not { } asked || Held(player, asked.Item) < asked.Count) return;
            handover = () => Dofus2Jobs.TakeAsync(player, asked.Item, asked.Count);
        }
        await Dofus2Quests.ValidateObjectiveAsync(player, quest, objective, handover);
    }

    // ----- the map --------------------------------------------------------------------------------------------

    /// <summary>The character has come to a map, or one of its quests has moved while it stands on it.</summary>
    public static async Task MovedAsync(Dofus2Player player)
    {
        if (!player.InWorld || player.Fight is not null) return;
        foreach (var closer in Waiting(player, "quests").Where(c => c.Quests.All(q => Dofus2Quests.IsFinished(player, q))).ToList())
            if (Ready(player, closer)) await CloseAsync(player, closer);
        foreach (var closer in Waiting(player, "enter").Where(c => c.Maps.Contains(player.MapId))
                     .Concat(Waiting(player, "area").Where(c => c.Area == Dofus2Interactives.AreaOf(player.MapId))).ToList())
            if (Ready(player, closer)) await CloseAsync(player, closer);
        // What only waits for its conditions: the things in the bag, what the character has done.
        foreach (var closer in Waiting(player, "auto").ToList())
            if (Ready(player, closer)) await CloseAsync(player, closer);
        await LurkAsync(player);
        var elements = ElementsFor(player);
        if (elements.Count > 0) await player.Connection.SendAsync(elements.Select(e => (NetworkMessage)new InteractiveElementUpdatedMessage { InteractiveElement = e }).ToArray());
    }

    /// <summary>A quest has just been finished: an objective that asks to finish one of several quests counts it once.</summary>
    public static async Task FinishedAsync(Dofus2Player player, int quest)
    {
        foreach (var closer in Waiting(player, "finish").Where(c => c.Quests.Contains(quest)).ToList()) await CountAsync(player, closer, 1);
    }

    /// <summary>An item of the bag has been used: whether a quest was waiting for it.</summary>
    public static async Task<bool> ItemUsedAsync(Dofus2Player player, int item)
    {
        var closers = Waiting(player, "use").Where(c => c.Item == item && (c.Maps.Count == 0 || c.Maps.Contains(player.MapId))).ToList();
        foreach (var closer in closers)
            if (Ready(player, closer)) await CloseAsync(player, closer);
        return closers.Count > 0;
    }

    /// <summary>The monsters that wait there for the character's quest, unless they already do.</summary>
    private static async Task LurkAsync(Dofus2Player player)
    {
        foreach (var lurk in Dofus2QuestContent.Lurks.Where(l => l.Map == player.MapId))
        {
            if (!Dofus2Quests.Awaits(player, Dofus2Quests.QuestOfObjective(lurk.Objective), lurk.Objective)) continue;
            var wanted = lurk.Monsters.Select(m => m.Monster).Order().ToList();
            var there = Dofus2Monsters.On(lurk.Map);
            lock (there) if (there.Any(g => g.OpenTo(player) && g.Monsters.Select(m => m.Kind.Id).Order().SequenceEqual(wanted))) continue;
            if (Dofus2Monsters.RoomFor(lurk.Map) is not (>= 0 and var cell)) continue;
            var monsters = lurk.Monsters.Where(m => Dofus2Monsters.Kind(m.Monster) is not null).Select(m => (Dofus2Monsters.Kind(m.Monster)!, m.Grade)).ToList();
            if (monsters.Count == 0) continue;
            var group = Dofus2Monsters.Summon(lurk.Map, cell, monsters);
            group.Owner = (player.Character.Id, DateTime.UtcNow + LurkersTime);
            await Dofus2World.BroadcastAsync(lurk.Map, new GameRolePlayShowActorMessage { Informations = Dofus2Monsters.Actor(group) });
        }
    }

    // ----- its elements ---------------------------------------------------------------------------------------

    /// <summary>A number no skill of the map's own elements has (Dofus2Interactives.SkillUid).</summary>
    private static uint UidOf(int element) => (uint)(element * 8 + 8);

    /// <summary>The elements a quest asks to use here that the map would not let one use otherwise.</summary>
    private static List<InteractiveElement> ElementsFor(Dofus2Player player) => Waiting(player, "click")
        .SelectMany(c => c.Elements).Where(e => e.Map == player.MapId).Select(e => e.Element).Distinct()
        .Where(e => !Dofus2Interactives.On(player.MapId).Any(own => own.Id == e && own.Skills.Any(s => s.Enabled)))
        .Select(e => new InteractiveElement
        {
            ElementId = (uint)e, ElementTypeId = -1, DisabledSkills = [],
            EnabledSkills = [new InteractiveElementSkill { SkillId = UseSkill, SkillInstanceUid = UidOf(e) }],
        }).ToList();

    public void Furnish(Dofus2Player player, MapComplementaryInformationsDataMessage map)
    {
        foreach (var element in ElementsFor(player))
        {
            map.InteractiveElements.RemoveAll(e => e.ElementId == element.ElementId);
            map.InteractiveElements.Add(element);
        }
    }

    public async Task<bool> UseAsync(Dofus2Player player, int element, uint skillInstance)
    {
        bool its = skillInstance == UidOf(element);
        var closers = Waiting(player, "click").Where(c => c.Elements.Contains((player.MapId, element))).ToList();
        if (its && closers.Count > 0)
            await player.Connection.SendAsync(new InteractiveUsedMessage
                { EntityId = (uint)player.ActorId, ElemId = (uint)element, SkillId = UseSkill, Duration = 0 });
        if (closers.Count > 0) Dofus2QuestMemory.Remember(player, element);
        foreach (var closer in closers)
            if (Ready(player, closer) && (!closer.All || closer.Elements.All(e => Dofus2QuestMemory.Has(player, e.Element)))) await CloseAsync(player, closer);
        if (its && closers.Count > 0)
            await player.Connection.SendAsync(new InteractiveUseEndedMessage { ElemId = (uint)element, SkillId = UseSkill });
        return its;
    }

    // ----- fights ---------------------------------------------------------------------------------------------

    public static async Task FightOverAsync(Dofus2Player player, Dofus2Fight fight, bool won, long map, List<(int Monster, int Grade)> beaten)
    {
        // Those the fight was for: the next step's do not count what has already fallen.
        var closers = Waiting(player, "kill").Where(c => (won || c.OrDefeat) && (c.Maps.Count == 0 || c.Maps.Contains(map))).ToList();
        if (won) await Dofus2QuestFights.WonAsync(player, fight, GiveAsync);
        foreach (var closer in closers)
        {
            var its = beaten.Select(b => b.Monster).Where(closer.Monsters.Contains).ToList();
            await CountAsync(player, closer, !closer.Every ? its.Count : closer.Together ? its.Distinct().Count()
                : its.Distinct().Count(m => Dofus2QuestMemory.IsNew(player, closer.Objective, m)));
        }
    }

    private static async Task CountAsync(Dofus2Player player, Dofus2QuestContent.Closer closer, int more)
    {
        if (more <= 0) return;
        int total = closer.Together ? more : Dofus2QuestMemory.Add(player, closer.Objective, more);
        if (total >= closer.Count) await CloseAsync(player, closer);
    }

    /// <summary>What the beaten monsters give besides their own drops while a quest wants it.</summary>
    public static void Drop(Dofus2Player player, List<(int Monster, int Grade)> monsters, Dictionary<int, int> loot)
    {
        var fallenItems = new HashSet<int>(); // Two lines can ask for the same item: it falls for one of them.
        foreach (var drop in Dofus2QuestContent.Loots.Where(l => l.Monsters.Count > 0 && !fallenItems.Contains(l.Item)))
        {
            int chances = monsters.Count(m => drop.Monsters.Contains(m.Monster));
            if (chances == 0 || !Dofus2QuestContent.Holds(player, drop.Criterion)) continue;
            double percent = drop.Percent * Math.Max(100, player.Total("prospecting")) / 100;
            int fallen = Enumerable.Range(0, chances).Count(_ => Random.Shared.NextDouble() * 100 < percent) * drop.Count;
            if (fallen == 0) continue;
            fallenItems.Add(drop.Item);
            loot[drop.Item] = loot.GetValueOrDefault(drop.Item) + fallen;
        }
    }

    // ----- jobs -----------------------------------------------------------------------------------------------

    public static async Task GatheredAsync(Dofus2Player player, int item, int quantity)
    {
        foreach (var hidden in Dofus2QuestContent.Loots.Where(l => l.Resource == item && l.Resource > 0))
            if (Dofus2QuestContent.Holds(player, hidden.Criterion) && Random.Shared.NextDouble() * 100 < hidden.Percent)
                await GiveAsync(player, hidden.Item, hidden.Count);
        await MadeAsync(player, "gather", item, quantity);
    }

    public static Task CraftedAsync(Dofus2Player player, int item, int quantity) => MadeAsync(player, "craft", item, quantity);

    private static async Task MadeAsync(Dofus2Player player, string kind, int item, int quantity)
    {
        foreach (var closer in Waiting(player, kind).Where(c => c.Item == item).ToList()) await CountAsync(player, closer, quantity);
    }
}
