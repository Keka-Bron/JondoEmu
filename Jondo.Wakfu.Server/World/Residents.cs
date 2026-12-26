using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>Somebody to talk to: its kind and its words are the client's, its place is ours.</summary>
/// <param name="Dialog">What it says when there is nothing better; 0 is nothing.</param>
public sealed record Npc(string Name, int Kind, long World, int X, int Y, short Altitude, byte Direction, int Dialog)
{
    /// <summary>What it begins with when their conditions hold, the first ones before the others.</summary>
    public IReadOnlyList<int> Dialogs { get; init; } = [];
}

/// <summary>What our own content file says of them: where each one stands and what is said after each reply.</summary>
public sealed record NpcContent(IReadOnlyList<Npc> Npcs, IReadOnlyDictionary<int, int> Replies, IReadOnlyList<int> Endings)
{
    public static NpcContent Read(string file) =>
        JsonSerializer.Deserialize<NpcContent>(File.ReadAllText(file), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException($"{file} is empty");

    /// <summary>What the emulator ships, the people of the quests with the others; without it there is simply nobody.</summary>
    public static NpcContent Load(string contentFolder)
    {
        var all = new NpcContent([], new Dictionary<int, int>(), []);
        foreach (string name in (string[])["npcs.json", "quest_npcs.json"])
            if (Path.Combine(contentFolder, name) is var file && File.Exists(file) && Read(file) is var more)
                all = new NpcContent([.. all.Npcs, .. more.Npcs], all.Replies.Concat(more.Replies.Where(each => !all.Replies.ContainsKey(each.Key))).ToDictionary(), [.. all.Endings, .. more.Endings]);
        return all;
    }
}

/// <summary>Those who live in the worlds: they are there when a player arrives, and they talk.</summary>
public sealed class Residents(NpcContent content, QuestHandler quests, Action<string> log)
{
    /// <summary>Theirs go down from here, away from those of the characters.</summary>
    private const long FirstId = -1_000_001;

    private const short Level = 1;

    /// <summary>How far one can be from somebody and still talk; the client walks up first.</summary>
    private const int Earshot = 6;

    /// <summary>What they say. Until the client's folder is at hand there is nothing, and nobody is there.</summary>
    private IReadOnlyDictionary<int, Dialog> _dialogs = new Dictionary<int, Dialog>();

    /// <summary>What each kind of people begin with, by the client's own word, when something holds.</summary>
    private ILookup<int, Dialog> _bySpeaker = Enumerable.Empty<Dialog>().ToLookup(dialog => dialog.Speaker);

    private IReadOnlyList<Npc> _npcs = content.Npcs;

    /// <summary>Which of them looks after each territory.</summary>
    private ILookup<long, ProtectorSheet> _protectors = Enumerable.Empty<ProtectorSheet>().ToLookup(_ => 0L);

    public IReadOnlyList<ProtectorSheet> ProtectorsIn(long world) => [.. _protectors[world]];

    /// <summary>Ours: who looks after a territory when the client's quests put nobody there, by its nation.</summary>
    private static readonly Dictionary<int, int> _keepers = new() { [30] = 4862, [31] = 4863, [32] = 4864, [33] = 4865 };

    private const int KeeperOfNobody = 4862, Beside = 12;

    /// <summary>Puts in its place whoever looks after each territory, when nobody of ours is there.</summary>
    public void UseTerritories(Territories territories, WorldMaps maps)
    {
        List<Npc> all = [.. content.Npcs];
        List<(long World, ProtectorSheet Sheet)> protectors = [];
        HashSet<int> taken = [];
        foreach (var (world, protector) in territories.All)
        {
            int index = all.FindIndex(npc => npc.World == world && npc.Kind is >= 4790 and <= 4835 && Math.Abs(npc.X - protector.X) <= Beside && Math.Abs(npc.Y - protector.Y) <= Beside);
            if (index < 0 || !taken.Add(index))
            {
                if (maps.Nearest(world, protector.X, protector.Y, Beside) is not { } place)
                    continue;
                index = all.Count;
                all.Add(new Npc("", _keepers.GetValueOrDefault(protector.Nation, KeeperOfNobody), world, place.X, place.Y, place.Altitude, 3, 0));
            }

            protectors.Add((world, new ProtectorSheet(protector.Id, protector.Nation == 0 ? ProtectorSheet.Nobody : protector.Nation, protector.Zone, FirstId - index)));
        }

        (_npcs, _protectors) = (all, protectors.ToLookup(each => each.World, each => each.Sheet));
    }

    public void UseClient(string folder)
    {
        _dialogs = Dialog.All(folder);
        _bySpeaker = _dialogs.Values.Where(dialog => dialog.Speaker != 0 && dialog.When.Length > 0).ToLookup(dialog => dialog.Speaker);
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["NpcActionRequest"] = TalkAsync;
        handlers["DialogReplyRequest"] = ReplyAsync;
        handlers["DialogCloseRequest"] = (_, _) => Task.CompletedTask;
    }

    /// <summary>Somebody does something to a creature that is none of ours; false when it cannot.</summary>
    public Func<WakfuConnection, long, long, Task<bool>> Touched { get; set; } = (_, _, _) => Task.FromResult(false);

    public async Task ArriveAsync(WakfuConnection client)
    {
        List<SpawnedActor> here = [.. _npcs.Index().Where(npc => npc.Item.World == client.Character?.Place.World).Select(Spawn)];
        if (_dialogs.Count > 0 && here.Count > 0)
            await client.SendAsync(new ActorSpawn(here));
    }

    private static SpawnedActor Spawn((int Index, Npc Npc) one)
    {
        (long id, Npc npc) = (FirstId - one.Index, one.Npc);
        return new SpawnedActor(ActorKind.Npc, id, new NpcSheet(id, npc.Kind, Level)
        {
            World = npc.World, X = npc.X, Y = npc.Y, Altitude = npc.Altitude, Direction = npc.Direction,
        }.ToBytes());
    }

    private async Task TalkAsync(WakfuConnection client, WireReader body)
    {
        (long id, long action) = NpcActionRequest.Read(body);
        long index = FirstId - id;
        if (index < 0 || index >= _npcs.Count || _npcs[(int)index] is not { } npc
            || client.Character is not { Place: var place } || place.World != npc.World
            || Math.Abs(place.X - npc.X) > Earshot || Math.Abs(place.Y - npc.Y) > Earshot)
        {
            if (!await Touched(client, id, action))
                log($"character {client.Character?.Id} cannot talk to {id}");
            return;
        }

        int dialog = Beginning(client, npc);
        if (dialog != 0)
            await client.SendAsync(new DialogOpen(dialog, id));
        await quests.TalkedAsync(client, npc.Kind);
    }

    /// <summary>What somebody says first to a player: what goes with its quests, or else what it always says.</summary>
    private int Beginning(WakfuConnection client, Npc npc) =>
        quests.QuestionsOf(client) is { } questions
            ? npc.Dialogs.Select(dialog => _dialogs.GetValueOrDefault(dialog)).OfType<Dialog>().Concat(_bySpeaker[npc.Kind])
                .FirstOrDefault(dialog => questions.Holds(dialog.When))?.Id ?? npc.Dialog
            : npc.Dialog;

    /// <summary>A reply nobody wrote what follows ends the conversation, so that no window stays open for ever.</summary>
    private async Task ReplyAsync(WakfuConnection client, WireReader body)
    {
        DialogReplyRequest request = DialogReplyRequest.Read(body);
        DialogReply? reply = _dialogs.GetValueOrDefault(request.DialogId)?.Replies.FirstOrDefault(each => each.Id == request.ReplyId);
        bool allowed = reply is not null && quests.QuestionsOf(client)?.Holds(reply.Criterion) != false;
        await client.SendAsync(new DialogStep(allowed && content.Replies.TryGetValue(request.ReplyId, out int next) ? next : DialogStep.End));
        if (allowed)
            await quests.RepliedAsync(client, request.ReplyId);
    }
}
