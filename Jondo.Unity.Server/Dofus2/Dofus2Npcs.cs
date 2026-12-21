using System.Collections;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.07 world's NPCs. Their places come from the later world (the official placements captured on its maps,
/// and the authored ones that need no condition), kept where the 2.07 client has the same map, the same NPC and a
/// cell one can stand on; their looks, names and words come from the 2.07 Npcs.d2o. Talking shows the NPC's first
/// message.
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
        Dofus2Log.Info(Tag, $"{byMap.Values.Sum(l => l.Count)} NPCs on {byMap.Count} maps");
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

    /// <summary>An action chosen on an NPC: talking opens the dialog on its first message.</summary>
    public static async Task ActAsync(Dofus2Player player, int actorId, int action)
    {
        var npc = On(player.MapId).FirstOrDefault(n => n.ActorId == actorId);
        if (npc is null || action != TalkAction || npc.FirstMessage <= 0) return;
        if (!_templates.TryGetValue(npc.NpcId, out var template) || !template.Actions.Contains(TalkAction)) return;
        player.Dialog = NpcDialog;
        await player.Connection.SendAsync(
            new NpcDialogCreationMessage { MapId = (int)player.MapId, NpcId = npc.ActorId },
            new NpcDialogQuestionMessage { MessageIdValue = (uint)npc.FirstMessage, DialogParams = [], VisibleReplies = [] });
    }
}
