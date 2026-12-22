using System.Collections;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.07 world's NPCs. Their places come from the later world (the official placements captured on its maps,
/// and the authored ones that need no condition), kept where the 2.07 client has the same map, the same NPC and a
/// cell one can stand on, and from content/dofus2/npcs.json for the 2.07 world's own places (old Incarnam and Astrub
/// were rebuilt later). Their looks, names and words come from the 2.07 Npcs.d2o. Talking follows the NPC's dialog
/// tree in content/dofus2/dialogs (which message opens, the replies each one shows, what a reply does and where it
/// leads); an NPC without one shows its first message.
/// </summary>
internal static class Dofus2Npcs
{
    private const string Tag = "npcs";
    private const int TalkAction = 3;
    private const uint NpcDialog = 1;

    internal sealed record Npc(int ActorId, int NpcId, int Cell, int Direction, EntityLook Look, bool Female, int FirstMessage);

    private sealed record Template(string Look, bool Female, int FirstMessage, IReadOnlyList<int> Actions);

    private static Dictionary<int, Template> _templates = [];
    private static Dictionary<long, List<Npc>> _byMap = [];

    private sealed record Reply(int Id, string? If, IReadOnlyList<string> Do, int Next);

    private sealed record Dialog(IReadOnlyList<(string? If, int Message)> Start, Dictionary<int, List<Reply>> Messages);

    private static Dictionary<int, Dialog> _dialogs = [];

    public static void Open(string clientFolder)
    {
        var templates = new Dictionary<int, Template>();
        foreach (var npc in D2oFile.Open(Path.Combine(clientFolder, "data", "common", "Npcs.d2o")).ReadAll())
        {
            var messages = (npc.GetValueOrDefault("dialogMessages") as IList)?.Cast<IList>().ToList() ?? [];
            int first = messages.Count > 0 && messages[0].Count > 0 ? Convert.ToInt32(messages[0][0]) : 0;
            var actions = (npc.GetValueOrDefault("actions") as IList)?.Cast<object>().Select(Convert.ToInt32).ToList() ?? [];
            templates[Convert.ToInt32(npc["id"])] = new Template(
                npc.GetValueOrDefault("look") as string ?? "", Convert.ToInt32(npc.GetValueOrDefault("gender") ?? 0) == 1, first, actions);
        }
        _templates = templates;

        var spawns = new List<(long Map, int Npc, int Cell, int Direction)>();
        try
        {
            // The 2.07 world's own places come first, so they win a cell over the later world's.
            var own = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/npcs.json"))).RootElement;
            foreach (var spawn in own.GetProperty("spawns").EnumerateArray())
                spawns.Add((spawn.GetProperty("map").GetInt64(), spawn.GetProperty("npc").GetInt32(),
                    spawn.GetProperty("cell").GetInt32(), spawn.GetProperty("direction").GetInt32()));
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the 2.07 NPC placements could not be read: {ex.Message}");
        }
        try
        {
            var official = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/official.json"))).RootElement;
            foreach (var map in official.GetProperty("maps").EnumerateArray())
                foreach (var spawn in map.GetProperty("spawns").EnumerateArray())
                    spawns.Add((map.GetProperty("map").GetInt64(), spawn.GetProperty("npc").GetInt32(),
                        spawn.GetProperty("cell").GetInt32(), spawn.GetProperty("orientation").GetInt32()));
            var authored = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/spawns.json"))).RootElement;
            foreach (var spawn in authored.GetProperty("spawns").EnumerateArray())
            {
                long map = spawn.GetProperty("map").GetInt64();
                int npc = spawn.GetProperty("npc").GetInt32();
                if (spawn.TryGetProperty("remove", out var remove) && remove.ValueKind == JsonValueKind.True)
                {
                    spawns.RemoveAll(s => s.Map == map && s.Npc == npc);
                    continue;
                }
                if (spawn.TryGetProperty("criterion", out var criterion) && criterion.GetString() is { Length: > 0 }) continue;
                int direction = spawn.TryGetProperty("orientation", out var o) ? o.GetInt32() : 1;
                spawns.Add((map, npc, spawn.GetProperty("cell").GetInt32(), direction));
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the NPC placements could not be read: {ex.Message}");
        }

        var byMap = new Dictionary<long, List<Npc>>();
        foreach (var (map, npcId, cell, direction) in spawns)
        {
            if (!templates.TryGetValue(npcId, out var template) || template.Look.Length == 0) continue;
            if (Dofus2Maps.Map(map) is not { } file || cell is < 0 or >= 560 || !file.Cells[cell].Mov) continue;
            if (!byMap.TryGetValue(map, out var list)) byMap[map] = list = [];
            if (list.Any(n => n.Cell == cell)) continue;
            // Negative ids, below the monster groups' range.
            int actorId = -1_000_000 - list.Count;
            list.Add(new Npc(actorId, npcId, cell, Math.Clamp(direction, 0, 7), Dofus2Looks.Parse(template.Look),
                template.Female, template.FirstMessage));
        }
        _byMap = byMap;
        _dialogs = LoadDialogs();
        Dofus2Log.Info(Tag, $"{byMap.Values.Sum(l => l.Count)} NPCs on {byMap.Count} maps, {_dialogs.Count} dialog trees");
    }

    /// <summary>
    /// The dialog trees: one file per NPC, with the messages that open the dialog (the first whose condition holds)
    /// and, for each message, its replies in the order the client shows them.
    /// </summary>
    private static Dictionary<int, Dialog> LoadDialogs()
    {
        var dialogs = new Dictionary<int, Dialog>();
        string folder = Paths.ContentFile("dofus2/dialogs");
        if (!Directory.Exists(folder)) return dialogs;
        foreach (var file in Directory.GetFiles(folder, "*.json").Order())
        {
            try
            {
                var root = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
                var start = root.GetProperty("start").EnumerateArray()
                    .Select(s => (If(s), s.GetProperty("message").GetInt32())).ToList();
                var messages = new Dictionary<int, List<Reply>>();
                foreach (var message in root.GetProperty("messages").EnumerateObject())
                    messages[int.Parse(message.Name)] = message.Value.EnumerateArray().Select(r => new Reply(
                        r.GetProperty("reply").GetInt32(), If(r),
                        r.TryGetProperty("do", out var actions) ? actions.EnumerateArray().Select(a => a.GetString() ?? "").ToList() : [],
                        r.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.Number ? next.GetInt32() : 0)).ToList();
                dialogs[root.GetProperty("npc").GetInt32()] = new Dialog(start, messages);
            }
            catch (Exception ex)
            {
                Dofus2Log.Warn(Tag, $"the dialog {Path.GetFileName(file)} could not be read: {ex.Message}");
            }
        }
        return dialogs;

        static string? If(JsonElement e) => e.TryGetProperty("if", out var c) ? c.GetString() : null;
    }

    public static IReadOnlyList<Npc> On(long mapId) => _byMap.GetValueOrDefault(mapId) ?? [];

    public static GameRolePlayActorInformations Actor(Npc npc) => new GameRolePlayNpcInformations
    {
        ContextualId = npc.ActorId,
        Look = npc.Look,
        Disposition = new EntityDispositionInformations { CellId = npc.Cell, Direction = (uint)npc.Direction },
        NpcId = (uint)npc.NpcId,
        Sex = npc.Female,
        SpecialArtworkId = 0,
    };

    /// <summary>An action chosen on an NPC: talking opens its dialog.</summary>
    public static async Task ActAsync(Dofus2Player player, int actorId, int action)
    {
        var npc = On(player.MapId).FirstOrDefault(n => n.ActorId == actorId);
        if (npc is not null && action == Dofus2Shops.BuySellAction && Dofus2Shops.Sells(player.MapId, npc.NpcId))
        {
            await Dofus2Shops.OpenAsync(player, npc);
            return;
        }
        if (npc is null || action != TalkAction) return;
        if (!_templates.TryGetValue(npc.NpcId, out var template) || !template.Actions.Contains(TalkAction)) return;
        int message = _dialogs.TryGetValue(npc.NpcId, out var dialog)
            ? dialog.Start.FirstOrDefault(s => Holds(player, s.If)).Message
            : npc.FirstMessage;
        if (message <= 0) return;
        player.Dialog = NpcDialog;
        player.DialogNpc = npc.NpcId;
        await player.Connection.SendAsync(new NpcDialogCreationMessage { MapId = (int)player.MapId, NpcId = npc.ActorId });
        await AskAsync(player, message);
    }

    /// <summary>A reply chosen in an NPC dialog: its actions, then the message it leads to or the end of the dialog.</summary>
    public static async Task ReplyAsync(Dofus2Player player, int replyId)
    {
        if (player.Dialog != NpcDialog || !_dialogs.TryGetValue(player.DialogNpc, out var dialog)) return;
        var reply = Visible(player, dialog, player.DialogMessage).FirstOrDefault(r => r.Id == replyId);
        if (reply is null) return;
        foreach (var action in reply.Do) await DoAsync(player, action);
        if (reply.Next > 0)
        {
            await AskAsync(player, reply.Next);
            return;
        }
        player.Dialog = 0;
        player.DialogNpc = 0;
        player.DialogMessage = 0;
        await player.Connection.SendAsync(new LeaveDialogMessage { DialogType = NpcDialog });
    }

    private static Task AskAsync(Dofus2Player player, int message)
    {
        player.DialogMessage = message;
        var replies = _dialogs.TryGetValue(player.DialogNpc, out var dialog) ? Visible(player, dialog, message) : [];
        // The texts that speak to somebody say their name as #1.
        return player.Connection.SendAsync(new NpcDialogQuestionMessage
        {
            MessageIdValue = (uint)message, DialogParams = [player.Character.Name], VisibleReplies = replies.Select(r => (uint)r.Id).ToList(),
        });
    }

    private static List<Reply> Visible(Dofus2Player player, Dialog dialog, int message) =>
        dialog.Messages.TryGetValue(message, out var replies) ? replies.Where(r => Holds(player, r.If)).ToList() : [];

    /// <summary>
    /// A condition: terms joined by "&amp;", each one possibly negated with "!": quest.active:Q, quest.finished:Q,
    /// quest.canStart:Q, objective.done:Q:O, dungeon.keys:D (the dungeon's keys in the bag),
    /// map:M (the character stands on that map, for an NPC with several places). No condition always holds.
    /// </summary>
    private static bool Holds(Dofus2Player player, string? condition)
    {
        if (string.IsNullOrWhiteSpace(condition)) return true;
        foreach (var raw in condition.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            bool negated = raw.StartsWith('!');
            var parts = raw.TrimStart('!').Split(':');
            int Arg(int i) => parts.Length > i && int.TryParse(parts[i], out int v) ? v : 0;
            bool value = parts[0] switch
            {
                "quest.active" => Dofus2Quests.IsActive(player, Arg(1)),
                "quest.finished" => Dofus2Quests.IsFinished(player, Arg(1)),
                "quest.canStart" => Dofus2Quests.CanStart(player, Arg(1)),
                "objective.done" => Dofus2Quests.IsObjectiveDone(player, Arg(1), Arg(2)),
                "dungeon.keys" => Dofus2Dungeons.HasKeys(player, Arg(1)),
                "map" => player.MapId == Arg(1),
                _ => false,
            };
            if (value == negated) return false;
        }
        return true;
    }

    /// <summary>
    /// An action of a reply: quest.start:Q, quest.objective:Q:O, xp:N, dungeon.enter:D, dungeon.room:M (one of the
    /// boss rooms chosen in the dungeon's hall), dungeon.leave:D, balloon.astrub, tutorial.quit.
    /// </summary>
    private static async Task DoAsync(Dofus2Player player, string action)
    {
        var parts = action.Split(':');
        int Arg(int i) => parts.Length > i && int.TryParse(parts[i], out int v) ? v : 0;
        switch (parts[0])
        {
            case "quest.start":
                await Dofus2Quests.StartAsync(player, Arg(1));
                break;
            case "quest.objective":
                await Dofus2Quests.ValidateObjectiveAsync(player, Arg(1), Arg(2));
                break;
            case "balloon.astrub" when Dofus2Interactives.StatueOf(player.Character.Breed) is { } statue:
                // The balloon lands by the statue of the character's god.
                await Dofus2World.TeleportAsync(player, statue.Map, Dofus2Maps.NearestWalkable(statue.Map, statue.Cell));
                break;
            case "tutorial.quit":
                await Dofus2Tutorial.QuitAsync(player);
                break;
            case "dungeon.enter":
                await Dofus2Dungeons.EnterAsync(player, Arg(1));
                break;
            case "dungeon.room":
                await Dofus2Dungeons.BranchAsync(player, Arg(1));
                break;
            case "dungeon.leave":
                await Dofus2Dungeons.LeaveAsync(player, Arg(1));
                break;
            case "xp" when Arg(1) > 0:
                await Dofus2World.GainExperienceAsync(player, Arg(1));
                await player.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 8, Parameters = [Arg(1).ToString()] });
                break;
            default:
                Dofus2Log.Warn(Tag, $"unknown dialog action {action}");
                break;
        }
    }
}
