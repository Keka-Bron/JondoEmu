using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The shortcut bars, the use of objects, living objects and the equipment presets.</summary>
internal sealed partial class Dofus2Belongings : IDofus2System
{
    private const int RefusedFood = 8;

    private static HashSet<int> _documents = [];

    /// <summary>The client's own tables, read once the items are.</summary>
    public static void Open(string clientFolder)
    {
        Dofus2ItemSets.Open(clientFolder);
        Dofus2Pets.Open(clientFolder);
        Dofus2ItemNames.Open(clientFolder);
        Dofus2AlignmentGifts.Open(clientFolder);
        _documents = D2oFile.Open(Path.Combine(clientFolder, "data", "common", "Documents.d2o")).ReadAll()
            .Select(d => Convert.ToInt32(d["id"])).ToHashSet();
    }

    public static bool HasDocument(int id) => _documents.Contains(id);

    /// <summary>A line of the client's own texts (InfoMessages.d2o) in the chat: type 0 informs, type 1 refuses.</summary>
    public static TextInformationMessage Line(int type, int line, params object[] values) => new()
    {
        MsgType = (uint)type, MsgId = (uint)line, Parameters = values.Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)!).ToList(),
    };

    /// <summary>The spells a character has: its class's at its level, and those a scroll taught it.</summary>
    public static List<int> SpellsOf(Dofus2Player player) =>
        Dofus2Spells.Known(player.Character.Breed, player.Level).Union(Dofus2CharacterExtras.Of(player.Character.Id).Learnt).ToList();

    // The client offers all of these in a fight too: each rule answers for itself there.
    // Guild potions and prisms open the guild block's own windows, and the estates place a paddock's objects: those items are left to them.
    public bool Handles(Dofus2Player player, NetworkMessage message) =>
        !(message is ObjectUseMessage asked && Dofus2Guilds.Uses(player, asked.ObjectUID)) && !Dofus2Estates.TakesItem(player, message) && message is
        ShortcutBarAddRequestMessage or ShortcutBarRemoveRequestMessage or ShortcutBarSwapRequestMessage
        or ObjectUseMessage or ObjectDropMessage or ObjectFeedMessage or ObjectSetPositionMessage or ObjectDeleteMessage
        or LivingObjectChangeSkinRequestMessage or LivingObjectDissociateMessage or LivingObjectMessageRequestMessage
        or InventoryPresetSaveMessage or InventoryPresetDeleteMessage or InventoryPresetUseMessage or InventoryPresetItemUpdateRequestMessage;

    public Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        ShortcutBarAddRequestMessage add => Dofus2ShortcutBars.AddAsync(player, add),
        ShortcutBarRemoveRequestMessage remove => Dofus2ShortcutBars.RemoveAsync(player, remove),
        ShortcutBarSwapRequestMessage swap => Dofus2ShortcutBars.SwapAsync(player, swap),
        ObjectUseMultipleMessage use => Dofus2ItemUse.UseAsync(player, use.ObjectUID, (int)Math.Min(use.Quantity, int.MaxValue)),
        ObjectUseOnCellMessage use => Dofus2ItemUse.UseAsync(player, use.ObjectUID, cell: (int)use.Cells),
        ObjectUseOnCharacterMessage use => Dofus2ItemUse.UseAsync(player, use.ObjectUID, target: use.CharacterId),
        ObjectUseMessage use => Dofus2ItemUse.UseAsync(player, use.ObjectUID),
        ObjectDropMessage drop => Dofus2Ground.DropAsync(player, drop.ObjectUID, (int)drop.Quantity),
        ObjectFeedMessage feed => FeedAsync(player, feed),
        ObjectSetPositionMessage set => Dofus2Inventory.SetPositionAsync(player, set.ObjectUID, (int)set.Position, (int)set.Quantity),
        ObjectDeleteMessage delete => Dofus2Inventory.DestroyAsync(player, delete.ObjectUID, (int)delete.Quantity),
        // What lies on a trade's table stays as the other has seen it.
        LivingObjectChangeSkinRequestMessage or LivingObjectDissociateMessage when Dofus2Trades.Busy(player) => Task.CompletedTask,
        LivingObjectChangeSkinRequestMessage skin => Dofus2LivingObjects.ChangeSkinAsync(player, skin.LivingUID, (int)skin.SkinId),
        LivingObjectDissociateMessage apart => Dofus2LivingObjects.DissociateAsync(player, apart.LivingUID),
        LivingObjectMessageRequestMessage said => Dofus2LivingObjects.TalkAsync(player, said),
        InventoryPresetSaveMessage save => Dofus2Presets.SaveAsync(player, save),
        InventoryPresetDeleteMessage delete => Dofus2Presets.DeleteAsync(player, (int)delete.PresetId),
        InventoryPresetUseMessage use => Dofus2Presets.UseAsync(player, (int)use.PresetId),
        InventoryPresetItemUpdateRequestMessage update => Dofus2Presets.UpdateItemAsync(player, update),
        _ => Task.CompletedTask,
    };

    private static Task FeedAsync(Dofus2Player player, ObjectFeedMessage feed)
    {
        if (player.Fight is not null) return player.Connection.SendAsync(Line(1, 91));
        var eater = player.Inventory.FirstOrDefault(i => i.Uid == feed.ObjectUID);
        var food = player.Inventory.FirstOrDefault(i => i.Uid == feed.FoodUID);
        return eater is null || food is null || Dofus2Trades.Busy(player) ? player.Connection.SendAsync(new ObjectErrorMessage { Reason = RefusedFood })
            : Dofus2LivingObjects.LivingOn(eater) != 0 ? Dofus2LivingObjects.FeedAsync(player, eater, food)
            : Dofus2Pets.IsPet(eater) ? Dofus2Pets.FeedAsync(player, eater, food, (int)Math.Min(feed.FoodQuantity, int.MaxValue))
            : player.Connection.SendAsync(new ObjectErrorMessage { Reason = RefusedFood });
    }

    public Task EnterAsync(Dofus2Player player) =>
        player.Connection.SendAsync(Dofus2ItemSets.Worn(player.Inventory).Select(s => (NetworkMessage)Dofus2ItemSets.Update(s.Key, s.Value)).ToArray());

    public async Task MapShownAsync(Dofus2Player player)
    {
        if (Dofus2Ground.ListOf(player.MapId) is { } lying) await player.Connection.SendAsync(lying);
        // Whatever else may have changed since the last map: an item given away, a level.
        await Dofus2Wearing.CheckAsync(player);
    }

    public void Dress(Dofus2Player player, GameRolePlayCharacterInformations actor)
    {
        if (Dofus2Boosts.Followers(player) is { Count: > 0 } followers) actor.HumanoidInfo.FollowingCharactersLook = followers;
        Dofus2Transformations.Dress(player, actor);
    }
}
