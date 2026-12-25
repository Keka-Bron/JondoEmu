namespace Jondo.Unity.Server.Dofus2;

/// <summary>What the alignment quests add to the NPCs' dialogs: their conditions, their actions and the messages worth hearing.</summary>
internal static partial class Dofus2Npcs
{
    internal static bool Meets(Dofus2Player player, string? condition) => Holds(player, condition);

    /// <summary>Where that NPC stands.</summary>
    internal static List<(long Map, Npc Npc)> PlacesOf(int npcId) =>
        _byMap.SelectMany(m => m.Value.Where(n => n.NpcId == npcId).Select(n => (m.Key, n))).ToList();

    internal static Task RunAsync(Dofus2Player player, string action) => DoAsync(player, action);

    /// <summary>
    /// align.next:Q (the city would give that quest now), align.awaits:Q:O (that objective is to be done now),
    /// align.hour:A:B (from A to B o'clock), align.sex:S, align.seen:Q:O (its place was visited), align.won:Q:O and
    /// align.lost:Q:O (its last fight), align.worn:G (equipped), align.souls:M:N (N souls of the monster in the
    /// stones of the bag), align.late:Q:M (under way for more than M minutes),
    /// align.rank:R (that AlignmentRank), align.order (has one), align.mayLeaveOrder (and may leave it by now).
    /// </summary>
    private static bool AlignHolds(Dofus2Player player, string[] parts)
    {
        int Arg(int i) => parts.Length > i && int.TryParse(parts[i], out int v) ? v : 0;
        return parts[0] switch
        {
            "align.next" => Dofus2AlignQuests.Next(player, Arg(1)),
            "align.awaits" => Dofus2Quests.Awaits(player, Arg(1), Arg(2)),
            "align.hour" => Dofus2AlignSpots.Within(Dofus2AlignSpots.Hour(), Arg(1), Arg(2)),
            "align.sex" => player.Character.Sex == Arg(1),
            "align.seen" => Dofus2AlignFights.Seen(player, Arg(1), Arg(2)),
            "align.won" => Dofus2AlignFights.Ended(player, Arg(1), Arg(2), won: true),
            "align.lost" => Dofus2AlignFights.Ended(player, Arg(1), Arg(2), won: false),
            "align.worn" => player.Inventory.Any(i => i.Gid == Arg(1) && i.Position != Dofus2Items.Bag),
            "align.souls" => StonesWith(player, Arg(1)).Sum(s => s.Souls) >= Arg(2),
            "align.late" => Dofus2AlignQuests.Late(player, Arg(1), Arg(2)),
            "align.rank" => Dofus2Alignment.RankOf(player) == Arg(1),
            "align.order" => Dofus2AlignOrders.HasOrder(player),
            "align.mayLeaveOrder" => Dofus2AlignOrders.MayLeave(player),
            _ => false,
        };
    }

    /// <summary>align.fight:NAME (once the dialog is over), align.souls:M:N (takes the stones holding N souls of the monster), align.leaveOrder.</summary>
    private static async Task AlignDoAsync(Dofus2Player player, string action)
    {
        switch (action.Split(':'))
        {
            case ["align.fight", var name]:
                await Dofus2AlignFights.StartAsync(player, name);
                break;
            case ["align.souls", var monster, var count]:
                int left = int.Parse(count);
                foreach (var (stone, souls) in StonesWith(player, int.Parse(monster)).ToList())
                {
                    if (left <= 0) break;
                    left -= souls;
                    await Dofus2Inventory.DestroyAsync(player, stone.Uid, 1);
                }
                break;
            case ["align.leaveOrder"]:
                await Dofus2AlignOrders.LeaveAsync(player);
                break;
            default:
                Dofus2Log.Warn(Tag, $"unknown dialog action {action}");
                break;
        }
    }

    private static IEnumerable<(Dofus2Item Stone, int Souls)> StonesWith(Dofus2Player player, int monster) =>
        player.Inventory.Where(i => i.Position == Dofus2Items.Bag)
            .Select(i => (Stone: i, Souls: Dofus2Captures.SoulsIn(i).Count(s => s.Value == monster) * i.Quantity))
            .Where(s => s.Souls > 0);

    private static IEnumerable<Dofus2AlignQuests.Heard> HeardIn(Dofus2Player player, int npc, int message) =>
        Dofus2AlignQuests.Heards.Where(h => h.Npc == npc && h.Message == message
            && h.Objectives.Any(o => Dofus2Quests.Awaits(player, h.Quest, o))
            && h.Take.All(t => Dofus2AlignFights.Holds(player, t.Item, t.Count)) && Holds(player, h.If));

    /// <summary>A message is about to be shown: what hearing it does for the quests.</summary>
    private static async Task HearAsync(Dofus2Player player, int message)
    {
        foreach (var heard in HeardIn(player, player.DialogNpc, message).ToList())
        {
            // What changes hands goes with the first of its objectives that was waiting.
            Func<Task>? handover = async () =>
            {
                foreach (var (item, count) in heard.Take) await Dofus2Jobs.TakeAsync(player, item, count);
                foreach (var (item, count) in heard.Give) await DoAsync(player, $"item.give:{item}:{count}");
            };
            foreach (int objective in heard.Objectives.Where(o => Dofus2Quests.Awaits(player, heard.Quest, o)))
            {
                await Dofus2Quests.ValidateObjectiveAsync(player, heard.Quest, objective, handover);
                handover = null;
            }
            if (heard.Start > 0) await Dofus2Quests.StartAsync(player, heard.Start);
        }
    }
}
