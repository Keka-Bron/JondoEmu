using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// «Ça sent le gaz»: Rathrosk hands himself over as a follower with a last sentence to say. His place on the
/// map asks for the follower not to be owned, so he was taken off it in the middle of that sentence.
/// </summary>
[Collection("MapManager")]
public sealed class RathroskHeldTests
{
    private const long Room = 188486152, Who = 8_810_131_260;
    private const int Rathrosk = 4357, Pickaxe = 19676, Follower = 19661;

    [Fact]
    public async Task He_stays_until_his_last_sentence_is_closed_and_leaves_then()
    {
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize();
        await using var pipe = await ClientPipe.OpenAsync(Who, Who, Room);
        using var scope = SessionContext.Push(pipe.Session);
        pipe.Session.State.CharacterLevel = 200;
        QuestEngine.LoadFrom(Who);
        QuestEngine.Log!.Restore(1960, 2632, "13898,13901,13932,13933,13934,13935,13936,13995,13937,13938", finished: false);
        pipe.Session.State.EquipmentItems[1] = new() { Uid = 1, Template = Pickaxe, Quantity = 1, Position = Equipment.Bag };
        var spawn = Assert.Single(Npcs.OnMap(Room), npc => npc.NpcId == Rathrosk);

        await NpcHandler.InteractAsync(pipe.Session, new NpcGenericActionRequest(Npcs.Talk, Room, (int)spawn.ContextualId));
        foreach (int reply in new[] { 37483, 37482, 37485 }) await NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(reply));
        Assert.Equal(1, Equipment.HowMany(pipe.Session, Follower));
        Assert.Equal(31045, pipe.Session.State.OpenDialogueMessage);

        await NpcHandler.CloseAsync(pipe.Session);
        var seen = new List<GameEvent>();
        var codec = new GameCodec();
        while (!seen.OfType<ContextRemoveElementEvent>().Any(gone => gone.ElementId == spawn.ContextualId))
            if (codec.Decode(await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(10))).Content is GameEvent sent) seen.Add(sent);
        Assert.Contains(new DialogLeaveEvent(DialogType.DialogDialog), seen);   // taken off only behind the close
    }
}
