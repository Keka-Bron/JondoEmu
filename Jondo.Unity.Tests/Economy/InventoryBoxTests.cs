using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

/// <summary>
/// The sorting boxes a player makes in the inventory. The client asks for one thing at a time and waits:
/// a request left without its answer -- a refusal too -- kills that button until the next login.
/// </summary>
[Collection("forgemagic")]
public sealed class InventoryBoxTests : IDisposable
{
    private const long Account = 8_299_301, Character = 8_299_311, Other = 8_299_312;

    public InventoryBoxTests() => Forget();
    public void Dispose() => Forget();

#if JONDO_MODERN_PROTOCOL
    [Fact]
    public async Task A_client_that_keeps_its_own_boxes_is_sent_none()
    {
        InventoryBoxes.Create(Character, "Ores", 1);
        await using var pipe = await ClientPipe.OpenAsync(Account, Character, 191105026);
        await InventoryBoxHandler.RefreshAsync(pipe.Session);
        await pipe.Quiet();
    }
#else
    [Fact]
    public async Task A_box_is_made_filled_emptied_renamed_and_deleted_each_with_its_answer()
    {
        int ore = Give(Character, 303, 7), wood = Give(Character, 2411, 1);
        await using var pipe = await Enter(Character);

        await pipe.DispatchAsync(new TagStorageCreateRequest("Ores", 3), uid: 41);
        string box = (await pipe.NextResponse<TagStorageCreateResponse>(41)).TagStorageUuid;
        Assert.NotEmpty(box);

        await pipe.DispatchAsync(new TagObjectsAddRequest([new(ore, box), new(wood, box)]), uid: 42);
        Assert.Equal([ore, wood], (await pipe.NextResponse<TagObjectsAddResponse>(42)).ObjectUids);
        await pipe.DispatchAsync(new TagObjectsRemoveRequest([new(wood, box)]), uid: 43);
        Assert.Equal([wood], (await pipe.NextResponse<TagObjectsRemoveResponse>(43)).ObjectUids);
        await pipe.DispatchAsync(new TagStorageUpdateRequest(new(box, "Iron", 5)), uid: 44);
        Assert.Equal(box, (await pipe.NextResponse<TagStorageUpdateResponse>(44)).TagStorageUuid);

        // What the next entry into the world tells the client.
        var kept = Assert.Single(AfterSelectionMessages.Live.Tags(pipe.Session.State).TagInformation);
        Assert.Equal(new TagStorageData(box, "Iron", 5), kept.TagStorageData);
        Assert.Equal([ore], kept.TagObjectData!.TagObjectUuids);

        await pipe.DispatchAsync(new TagStorageDeleteRequest(box), uid: 45);
        Assert.Equal(box, (await pipe.NextResponse<TagStorageDeleteResponse>(45)).TagStorageUuid);
        Assert.Empty(AfterSelectionMessages.Live.Tags(pipe.Session.State).TagInformation);
        Assert.Equal(2, pipe.Session.State.EquipmentItems.Count);
        await pipe.Quiet();
    }

    [Fact]
    public async Task There_is_room_for_eight_and_deleting_one_makes_room_again()
    {
        await using var pipe = await Enter(Character);
        var boxes = Enumerable.Range(1, 8).Select(n => InventoryBoxes.Create(Character, "Box " + n, n)).ToArray();
        await pipe.DispatchAsync(new TagStorageCreateRequest("Ninth", 1), uid: 1);
        Assert.Equal("", (await pipe.NextResponse<TagStorageCreateResponse>(1)).TagStorageUuid);

        InventoryBoxes.Delete(Character, boxes[2]);
        await pipe.DispatchAsync(new TagStorageCreateRequest("Ninth", 1), uid: 2);
        Assert.NotEmpty((await pipe.NextResponse<TagStorageCreateResponse>(2)).TagStorageUuid);
        Assert.Equal(["Box 1", "Box 2", "Box 4", "Box 5", "Box 6", "Box 7", "Box 8", "Ninth"],
            InventoryBoxes.Of(Character).Select(box => box.Name));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("1234567890123456789012345", true)]
    [InlineData("12345678901234567890123456", false)]
    public async Task A_name_has_the_length_the_client_lets_one_type(string name, bool taken)
    {
        await using var pipe = await Enter(Character);
        await pipe.DispatchAsync(new TagStorageCreateRequest(name, 1), uid: 1);
        Assert.Equal(taken, (await pipe.NextResponse<TagStorageCreateResponse>(1)).TagStorageUuid != "");

        string box = InventoryBoxes.Create(Character, "Ores", 1);
        await pipe.DispatchAsync(new TagStorageUpdateRequest(new(box, name, 1)), uid: 2);
        Assert.Equal(taken ? box : "", (await pipe.NextResponse<TagStorageUpdateResponse>(2)).TagStorageUuid);
        Assert.Equal(taken ? name : "Ores", InventoryBoxes.Of(Character)[^1].Name);
    }

    [Fact]
    public async Task Another_characters_box_and_items_he_does_not_carry_are_refused()
    {
        int his = Give(Character, 303, 1), others = Give(Other, 303, 1);
        string mine = InventoryBoxes.Create(Character, "Ores", 1), theirs = InventoryBoxes.Create(Other, "Theirs", 2);
        await using var pipe = await Enter(Character);

        await pipe.DispatchAsync(new TagStorageUpdateRequest(new(theirs, "Mine now", 1)), uid: 1);
        Assert.Equal("", (await pipe.NextResponse<TagStorageUpdateResponse>(1)).TagStorageUuid);
        await pipe.DispatchAsync(new TagStorageUpdateRequest(null), uid: 2);
        Assert.Equal("", (await pipe.NextResponse<TagStorageUpdateResponse>(2)).TagStorageUuid);
        await pipe.DispatchAsync(new TagStorageDeleteRequest(theirs), uid: 3);
        Assert.Equal("", (await pipe.NextResponse<TagStorageDeleteResponse>(3)).TagStorageUuid);
        await pipe.DispatchAsync(new TagObjectsAddRequest([new(his, theirs), new(others, mine), new(int.MaxValue, mine)]), uid: 4);
        Assert.Empty((await pipe.NextResponse<TagObjectsAddResponse>(4)).ObjectUids);
        await pipe.DispatchAsync(new TagObjectsRemoveRequest([new(his, theirs), new(others, mine)]), uid: 5);
        Assert.Empty((await pipe.NextResponse<TagObjectsRemoveResponse>(5)).ObjectUids);

        // The refused ones do not take the good one with them.
        await pipe.DispatchAsync(new TagObjectsAddRequest([new(others, mine), new(his, mine)]), uid: 6);
        Assert.Equal([his], (await pipe.NextResponse<TagObjectsAddResponse>(6)).ObjectUids);
        var untouched = Assert.Single(InventoryBoxes.Of(Other));
        Assert.Equal("Theirs", untouched.Name);
        Assert.Empty(untouched.Items);
    }

    [Fact]
    public async Task An_item_that_leaves_the_bag_leaves_its_box_and_one_in_two_boxes_is_in_both()
    {
        int gone = Give(Character, 303, 1), stays = Give(Character, 2411, 3);
        string first = InventoryBoxes.Create(Character, "First", 1), second = InventoryBoxes.Create(Character, "Second", 2);
        InventoryBoxes.Put(Character, [(gone, first), (stays, first), (stays, second)]);
        await using var pipe = await Enter(Character);

        Assert.True(DatabaseManager.DestroyCharacterItem(Character, gone, 1));
        Equipment.LoadFrom(pipe.Session);
        Assert.Equal([stays], InventoryBoxes.Of(Character)[0].Items);

        // The window that sends the inventory again sends the boxes behind it, not an empty list.
        await WorkshopHandler.InventoryAsync(pipe.Session);
        await pipe.NextEvent<InventoryContentEvent>();
        var boxes = (await pipe.NextEvent<TagStoragesRefreshEvent>()).TagInformation;
        Assert.Equal(["First", "Second"], boxes.Select(box => box.TagStorageData!.Name));
        Assert.All(boxes, box => Assert.Equal([stays], box.TagObjectData!.TagObjectUuids));
    }

    private static async Task<ClientPipe> Enter(long character)
    {
        var pipe = await ClientPipe.OpenAsync(Account, character, 191105026);
        Equipment.LoadFrom(pipe.Session);
        return pipe;
    }

    private static int Give(long character, int template, int quantity)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, character, template, quantity, Equipment.Bag, null));
        return (int)uid;
    }
#endif

    private static void Forget()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        foreach (string table in new[] { "CharacterItems", "CharacterInventoryBoxItems", "CharacterInventoryBoxes" })
        {
            cmd.CommandText = $"DELETE FROM {table} WHERE CharacterId IN ({Character}, {Other});";
            cmd.ExecuteNonQuery();
        }
    }
}
