using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>Somebody to talk to: its kind and its words are the client's, its place is ours.</summary>
public sealed record Npc(string Name, int Kind, long World, int X, int Y, short Altitude, byte Direction, int Dialog);

/// <summary>What our own content file says of them: where each one stands and what is said after each reply.</summary>
public sealed record NpcContent(IReadOnlyList<Npc> Npcs, IReadOnlyDictionary<int, int> Replies, IReadOnlyList<int> Endings)
{
    public static NpcContent Read(string file) =>
        JsonSerializer.Deserialize<NpcContent>(File.ReadAllText(file), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException($"{file} is empty");

    /// <summary>What the emulator ships; without it there is simply nobody.</summary>
    public static NpcContent Load(string contentFolder) =>
        Path.Combine(contentFolder, "npcs.json") is var file && File.Exists(file) ? Read(file) : new NpcContent([], new Dictionary<int, int>(), []);
}

/// <summary>Those who live in the worlds: they are there when a player arrives, and they talk.</summary>
public sealed class Residents(NpcContent content, Action<string> log)
{
    /// <summary>Theirs go down from here, away from those of the characters.</summary>
    private const long FirstId = -1_000_001;

    private const short Level = 1;

    /// <summary>How far one can be from somebody and still talk; the client walks up first.</summary>
    private const int Earshot = 6;

    /// <summary>What they say. Until the client's folder is at hand there is nothing, and nobody is there.</summary>
    private IReadOnlyDictionary<int, Dialog> _dialogs = new Dictionary<int, Dialog>();

    public void UseClient(string folder) => _dialogs = Dialog.All(folder);

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["NpcActionRequest"] = TalkAsync;
        handlers["DialogReplyRequest"] = ReplyAsync;
        handlers["DialogCloseRequest"] = (_, _) => Task.CompletedTask;
    }

    public async Task ArriveAsync(WakfuConnection client)
    {
        List<SpawnedActor> here = [.. content.Npcs.Index().Where(npc => npc.Item.World == client.Character?.Place.World).Select(Spawn)];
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

    private Task TalkAsync(WakfuConnection client, WireReader body)
    {
        long id = NpcActionRequest.Read(body).NpcId, index = FirstId - id;
        if (index < 0 || index >= content.Npcs.Count || content.Npcs[(int)index] is not { } npc
            || client.Character is not { Place: var place } || place.World != npc.World
            || Math.Abs(place.X - npc.X) > Earshot || Math.Abs(place.Y - npc.Y) > Earshot)
        {
            log($"character {client.Character?.Id} cannot talk to {id}");
            return Task.CompletedTask;
        }

        return client.SendAsync(new DialogOpen(npc.Dialog, id));
    }

    /// <summary>A reply nobody wrote what follows ends the conversation, so that no window stays open for ever.</summary>
    private Task ReplyAsync(WakfuConnection client, WireReader body)
    {
        DialogReplyRequest request = DialogReplyRequest.Read(body);
        bool known = _dialogs.TryGetValue(request.DialogId, out Dialog? dialog)
            && dialog.Replies.Any(reply => reply.Id == request.ReplyId);
        return client.SendAsync(new DialogStep(
            known && content.Replies.TryGetValue(request.ReplyId, out int next) ? next : DialogStep.End));
    }
}
