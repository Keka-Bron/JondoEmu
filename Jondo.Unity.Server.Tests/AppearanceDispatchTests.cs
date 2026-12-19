using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class AppearanceDispatchTests
{
    private static readonly GameCodec Wire = new();

    private static async Task Dispatch(GameSession owner, GameRequest request, int uid = 0)
    {
        var result = await GameNodeProxy.DispatchPacketAsync(owner, Wire.Encode(new(request, uid)),
            new(owner, new GameEntryBackend()), () => throw new InvalidOperationException("Legacy dispatch"));
        Assert.Equal(GameEntryResult.Handled, result);
    }

    [Fact]
    public async Task Before_world_entry_all_appearance_actions_are_consumed_without_delivery()
    {
        var owner = new GameSession(Wire, _ => throw new InvalidOperationException("Unexpected send"));
        GameRequest[] requests = [new OutfitRefreshLookRequest(), new OutfitEquipRequest("worn"),
            new OutfitCreateEmptyRequest(1, 7, "name", new([-1, 0])), new OutfitDuplicateRequest("id", "copy", 1),
            new OutfitUpdateRequest("id", "name", 3, true), new OutfitRemoveRequest("id"),
            new OutfitEquipObjectBestSlotRequest(123, 2), new OutfitEquipObjectRequest(ObjectSlot.Hat, null, null),
            new OutfitInvisibilityActivationRequest(ObjectSlot.Amulet, true), new OutfitEquipAuraRequest(null),
            new OutfitEquipColorsRequest(new([0x123456])), new OutfitEquipIdleRequest(3), new OutfitEquipBodyRequest(1),
            new OutfitEquipFaceRequest(1), new OutfitDraftRequest(OutfitDraftTarget.Draft), new OutfitEquipTitleRequest(null),
            new OutfitEquipOrnamentRequest(null), new OutfitSaveRequest(), new CosmeticInventoryAddObjectsRequest([1, 2]),
            new CosmeticInventoryPopObjectsRequest([3]), new MimicryRequest(4, 5)];
        foreach (var request in requests) await Dispatch(owner, request);
        owner.BindAccount(99_806_021, 1);
        owner.State.CharacterId = owner.AccountId;
        foreach (var request in requests) await Dispatch(owner, request);
        Assert.False(owner.State.IsWardrobeDraftLoaded);
    }

    [Fact]
    public async Task Clearing_draft_choices_is_private_and_correlated_while_mimicry_failure_has_no_uid()
    {
        List<GameFrame> frames = [];
        var owner = new GameSession(Wire, packet => { frames.Add(Wire.Decode(packet)); return Task.CompletedTask; });
        owner.BindAccount(99_806_022, 1);
        owner.State.CharacterId = owner.AccountId;
        owner.EnterWorld();
        owner.State.IsWardrobeDraftLoaded = true;
        owner.State.WardrobeDraftTitle = 77;
        owner.State.WardrobeDraftOrnament = 135;
        var other = new GameSession(Wire, _ => throw new InvalidOperationException("Wrong recipient"));
        using var unrelated = SessionContext.Push(other);
        await Dispatch(owner, new OutfitEquipTitleRequest(null), int.MinValue);
        Assert.Equal((0, 135), (owner.State.WardrobeDraftTitle, owner.State.WardrobeDraftOrnament));
        await Dispatch(owner, new OutfitEquipOrnamentRequest(null), 0);
        await Dispatch(owner, new MimicryRequest(1, 2), -74);
        Assert.Equal(0, owner.State.WardrobeDraftOrnament);
        Assert.Same(other, SessionContext.Actual);
        Assert.Collection(frames,
            title => { Assert.Equal(int.MinValue, title.Uid); Assert.True(Assert.IsType<OutfitEquipTitleResponse>(title.Content).Success); },
            ornament => { Assert.Equal(0, ornament.Uid); Assert.True(Assert.IsType<OutfitEquipOrnamentResponse>(ornament.Content).Success); },
            error => { Assert.Null(error.Uid); Assert.Equal(MimicryResult.Error, Assert.IsType<MimicryResponse>(error.Content).Result); });
    }
}
