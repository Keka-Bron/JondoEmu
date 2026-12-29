using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>The inventory's sorting boxes: made with the "+" under the padlock, filled from an item's menu.</summary>
/// <remarks>
/// Every request is answered, refused ones too: the client remembers what it asked for and sends nothing
/// more of that kind until the answer comes, which is how the "+" died after one try. An empty uuid, or a
/// list without items, is the refusal. The 3.8 clients keep their boxes to themselves and never ask.
/// </remarks>
internal static class InventoryBoxHandler
{
    internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request, int uid)
    {
        if (request is not (TagStorageCreateRequest or TagStorageUpdateRequest or TagStorageDeleteRequest
            or TagObjectsAddRequest or TagObjectsRemoveRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(session, request)) return true;

        long character = session.State.CharacterId;
        await session.SendAsync(request switch
        {
            TagStorageCreateRequest create => new TagStorageCreateResponse(InventoryBoxes.Create(character, create.Name, create.Picto)),
            TagStorageUpdateRequest { TagStorageData: { } box } => new TagStorageUpdateResponse(
                InventoryBoxes.Update(character, box.TagStorageUuid, box.Name, box.Picto) ? box.TagStorageUuid : ""),
            TagStorageUpdateRequest => new TagStorageUpdateResponse(""),
            TagStorageDeleteRequest delete => new TagStorageDeleteResponse(
                InventoryBoxes.Delete(character, delete.TagStorageUuid) ? delete.TagStorageUuid : ""),
            TagObjectsAddRequest add => new TagObjectsAddResponse(InventoryBoxes.Put(character, Links(session, add.TagObjects))),
            TagObjectsRemoveRequest remove => new TagObjectsRemoveResponse(InventoryBoxes.Take(character, Links(session, remove.TagObjects))),
            _ => (GameResponse)null!,
        }, uid);
        return true;
    }

    /// <summary>His boxes with what he still carries: the client looks every item of the list up in its bag.</summary>
    internal static TagStoragesRefreshEvent Snapshot(SessionState state)
    {
        var shown = Shown(state);
        return new(InventoryBoxes.Of(state.CharacterId).Select(box => new TagInformation(
            new TagObjectData(box.Items.Where(shown.Contains).ToArray()),
            new TagStorageData(box.Uuid, box.Name, box.Picto))).ToArray());
    }

    /// <summary>Follows every inventory sent again: with it the client's items forget their boxes.</summary>
    internal static async Task RefreshAsync(GameSession session)
    {
        if (!GameBindings.Carries(new TagStoragesRefreshEvent([]))) return;
        await session.SendAsync(Snapshot(session.State));
    }

    private static IEnumerable<(int, string)> Links(GameSession session, IReadOnlyList<TagObject> objects)
    {
        var shown = Shown(session.State);
        return objects.Where(one => shown.Contains(one.ObjectUid)).Select(one => (one.ObjectUid, one.TagStorageUuid));
    }

    /// <summary>The uids the client was told about: the invisible items of the bag are not among them.</summary>
    private static HashSet<int> Shown(SessionState state) => state.EquipmentItems.Values
        .Where(item => !Equipment.IsInvisible(item.Template)).Select(item => (int)item.Uid).ToHashSet();
}
