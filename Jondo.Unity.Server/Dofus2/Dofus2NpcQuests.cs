namespace Jondo.Unity.Server.Dofus2;

/// <summary>What the NPCs' dialogs have for the quests, read off the dialog trees themselves.</summary>
internal static partial class Dofus2Npcs
{
    private const string StartsQuest = "quest.start:", ValidatesObjective = "quest.objective:", BeginsQuest = "quest.begin:",
        HandsOver = "quest.hand:", QuestFight = "quest.fight:", DropsQuest = "quest.drop:";

    /// <summary>Whether it starts or moves any quest at all, for anybody.</summary>
    public static bool HasQuests(Npc npc) => _overlays.ContainsKey(npc.NpcId) || Dofus2AlignQuests.Heards.Any(h => h.Npc == npc.NpcId)
        || Dofus2QuestWatch.Concerns(npc.NpcId)
        || (_dialogs.TryGetValue(npc.NpcId, out var dialog)
            && dialog.Messages.Values.Any(replies => replies.Any(r => r.Do.Any(a => a.StartsWith(StartsQuest) || a.StartsWith(ValidatesObjective)))));

    /// <summary>
    /// The quests the character would start, and those it would move, talking to the NPC now: by coming to it, and by
    /// every reply it could reach from the message the NPC would greet it with.
    /// </summary>
    public static (List<int> Start, List<int> Validate) QuestsOf(Dofus2Player player, Npc npc)
    {
        var (start, validate, _) = Explore(player, npc.NpcId, GreetingOf(player, npc));
        validate.UnionWith(Dofus2QuestWatch.WaitingFor(player, npc.NpcId));
        return ([.. start], [.. validate]);
    }

    /// <summary>What the replies reached from a message do; More is whether one does anything else for a quest.</summary>
    private static (SortedSet<int> Start, SortedSet<int> Validate, bool More) Explore(Dofus2Player player, int npc, int message, bool others = true)
    {
        var (start, validate, more) = (new SortedSet<int>(), new SortedSet<int>(), false);
        // Some replies ask which one led to them, so they are looked at as if it had just been given.
        int given = player.DialogReply;
        var seen = new HashSet<(int Message, int After)>();
        var open = new Queue<(int Message, int After)>([(message, 0)]);
        try
        {
            while (open.TryDequeue(out var place))
            {
                if (place.Message <= 0 || !seen.Add(place)) continue;
                player.DialogReply = place.After;
                foreach (var heard in HeardIn(player, npc, place.Message)) validate.Add(heard.Quest);
                foreach (var reply in Visible(player, npc, place.Message, others))
                {
                    foreach (var action in reply.Do)
                    {
                        var parts = action.Split(':');
                        int Arg(int i) => parts.Length > i && int.TryParse(parts[i], out int v) ? v : 0;
                        if (action.StartsWith(StartsQuest) && Dofus2Quests.CanStart(player, Arg(1))) start.Add(Arg(1));
                        if (action.StartsWith(BeginsQuest) && Startable(player, action) is > 0 and var quest) start.Add(quest);
                        if ((action.StartsWith(ValidatesObjective) || action.StartsWith(HandsOver)) && Dofus2Quests.Awaits(player, Arg(1), Arg(2)))
                            validate.Add(Arg(1));
                        if (action.StartsWith(DropsQuest)) more |= Dofus2Quests.IsActive(player, Arg(1));
                        if (action.StartsWith(QuestFight)) more |= Dofus2QuestFights.May(player, parts[1]);
                    }
                    // What a quest's reply gives or marks without closing anything yet.
                    more |= reply.Criterion is not null && reply.Do.Count > 0 && !reply.Do.Any(a => a.StartsWith("quest."));
                    open.Enqueue((reply.Next, reply.Id));
                }
            }
        }
        finally { player.DialogReply = given; }
        return (start, validate, more);
    }
}
