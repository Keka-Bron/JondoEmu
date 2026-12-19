using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Tests.World;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>The appearance window's outfits list: keeping, renaming, putting on, copying and throwing away.</summary>
    [Collection("forgemagic")]
    public sealed class OutfitTests
    {
        private const long Account = 8_900_000_080;
        private const int Base = 26, Retro = 110, RetroIdle = 24;

        [Fact]
        public async Task An_outfit_kept_is_renamed_put_on_copied_and_thrown_away()
        {
            Wardrobe.Initialize();
            Outfits.Initialize();
            long character = DatabaseManager.CreateCharacter(Account, 1, "Atuendo-Uno", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_080, "Atuendo-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    // The first outfit, the worn one: the breed's base body and the plain idle.
                    var me = DatabaseManager.GetCharacterById(character)!;
                    var first = Assert.Single(WardrobeMessages.Live.Snapshot(pipe.Session, me, Outfits.Of(character)).Outfits);
                    string firstId = first.Uuid;
                    Assert.Equal(AppearanceIds.DefaultOutfit(character), firstId);
                    Assert.Equal(Base, first.BodyId);
                    Assert.Equal(me.HeadId, first.HeadId);
                    Assert.Equal(IdleTable.Plain, first.IdleId);

                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                    async Task ChangeLook(int body, int idle)
                    {
                        await pipe.DispatchAsync(new OutfitEquipBodyRequest(body), entry, 1);
                        await pipe.NextEvent<OutfitLookUpdatedEvent>();
                        Assert.True((await pipe.NextResponse<OutfitEquipBodyResponse>(1)).Success);
                        await pipe.DispatchAsync(new OutfitEquipIdleRequest(idle), entry, 2);
                        Assert.True((await pipe.NextResponse<OutfitEquipIdleResponse>(2)).Success);
                        await pipe.NextEvent<GameRolePlayShowActorsEvent>();
                    }

                    // Dressed «retro», kept as a new outfit with its name and icon.
                    await ChangeLook(Retro, RetroIdle);
                    await pipe.DispatchAsync(new OutfitCreateEmptyRequest(1, 7, "Ceremonia", null), entry, -3);
                    var created = await pipe.NextResponse<OutfitCreationResponse>(-3);
                    Assert.True(created.Success);
                    var outfit = created.OutfitCreated!;
                    string kept = outfit.Uuid;
#if !JONDO_MODERN_PROTOCOL
                    Assert.Equal(kept, created.OutfitUuid);
#endif
                    Assert.Equal("Ceremonia", outfit.Name);
                    Assert.Equal(7, outfit.PictogramId);
                    Assert.Equal(Retro, outfit.BodyId);
                    Assert.Equal(RetroIdle, outfit.IdleId);

                    // Back to the base body; the kept outfit stays as it was kept.
                    await ChangeLook(Base, IdleTable.Plain);

                    // Renamed, starred and given another icon.
                    await pipe.DispatchAsync(new OutfitUpdateRequest(kept, "Fiesta", 9, true), entry, 4);
                    Assert.True((await pipe.NextResponse<OutfitUpdateResponse>(4)).Success);
                    var stored = Outfits.Of(character).Single(o => o.Uuid == kept);
                    Assert.Equal(("Fiesta", 9, true), (stored.Name, stored.Icon, stored.Favorite));
                    Assert.Equal(Retro, stored.Kept!.Body);

                    // Put on: the live tables take the kept look, the first outfit keeps what was worn.
                    await pipe.DispatchAsync(new OutfitEquipRequest(kept), entry, -5);
                    await pipe.NextEvent<TitleSelectedEvent>();
                    await pipe.NextEvent<OrnamentSelectedEvent>();
                    await pipe.NextEvent<GameRolePlayShowActorsEvent>();
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    await pipe.NextEvent<GameRolePlayShowActorsEvent>();
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.True((await pipe.NextResponse<OutfitEquipResponse>(-5)).Success);
                    Assert.Equal(kept, Outfits.EquippedOf(character));
                    Assert.Equal(Retro, Wardrobe.BodyOf(character));
                    Assert.Equal(RetroIdle, Wardrobe.IdleOf(character));
                    var before = Outfits.Of(character).Single(o => o.Uuid == firstId);
                    Assert.Equal(Base, before.Kept!.Body);
                    Assert.StartsWith("5881,", CharacterLookBuilder.Drawable(DatabaseManager.GetCharacterById(character)!).Split('|')[1]);

                    // The worn one is not thrown away; the other one is.
                    await pipe.DispatchAsync(new OutfitRemoveRequest(kept), entry, 6);
                    Assert.False((await pipe.NextResponse<OutfitRemoveResponse>(6)).Success);
                    await pipe.DispatchAsync(new OutfitRemoveRequest(firstId), entry, 7);
                    Assert.True((await pipe.NextResponse<OutfitRemoveResponse>(7)).Success);
                    Assert.Single(Outfits.Of(character));

                    // A copy of the worn one, under its own name.
                    await pipe.DispatchAsync(new OutfitDuplicateRequest(kept, "Copia", 3), entry, 8);
                    var copy = (await pipe.NextResponse<OutfitCreationResponse>(8)).OutfitCreated!;
                    Assert.Equal("Copia", copy.Name);
                    Assert.Equal(Retro, copy.BodyId);
                    Assert.Equal(2, Outfits.Of(character).Count);

                    // An outfit that is not one's own cannot be put on.
                    await pipe.DispatchAsync(new OutfitEquipRequest(Guid.NewGuid().ToString()), entry);
                    Assert.Equal(new OutfitEquipResponse(false, null), await pipe.NextResponse<OutfitEquipResponse>(0));
                    Assert.Equal(kept, Outfits.EquippedOf(character));
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }

        /// <summary>
        /// A build given an outfit (ihg) names it in its f9 and puts it on with itself (iio); an
        /// outfit that is not the character's is not linked.
        /// </summary>
        [Fact]
        public async Task A_build_puts_on_the_outfit_it_was_given()
        {
            Wardrobe.Initialize();
            Outfits.Initialize();
            long character = DatabaseManager.CreateCharacter(Account + 1, 1, "Atuendo-Dos", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            CharacterPresets.Forget(character);
            try
            {
                var actions = new PresetActions();
                await using var pipe = await ClientPipe.OpenAsync(Account + 1, character, 990_100_081, "Atuendo-Dos", actions);
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 50;
                    pipe.Session.State.Breed = 11;
                    var me = DatabaseManager.GetCharacterById(character)!;
                    var retro = Outfits.Create(character, "Retro", 2, Outfits.Worn(me) with { Body = Retro, Idle = RetroIdle })!;

                    var created = await actions.Ask<CharacterPresetCreateResponse>(pipe, new CharacterPresetCreateRequest(null, 4, "Conjunto"));
                    string build = Assert.IsType<CharacterPresetCreateResultSuccess>(created.ResultCase).Value.PresetInfo!.Uuid;
                    var linked = await actions.Ask<PresetOutfitUpdateResponse>(pipe, new PresetOutfitUpdateRequest(retro.Uuid, build), -5);
                    Assert.True(linked.IsSuccess);
                    Assert.NotNull(linked.UpdatedLook);

                    // Someone else's outfit is not linked.
                    var refused = await actions.Ask<PresetOutfitUpdateResponse>(pipe, new PresetOutfitUpdateRequest(Guid.NewGuid().ToString(), build));
                    Assert.Equal(new PresetOutfitUpdateResponse(false, null), refused);
                    Assert.Equal(retro.Uuid, CharacterPresets.Find(character, build)!.Outfit);

                    // Put on, the build puts the outfit on.
                    var frames = await actions.Send(pipe, new PresetUseRequest(build), 5);
                    PresetActions.AssertEquipped(frames[^1], 5);
                    Assert.Equal(retro.Uuid, Outfits.EquippedOf(character));
                    Assert.Equal(Retro, Wardrobe.BodyOf(character));
                    Assert.Equal(RetroIdle, Wardrobe.IdleOf(character));
                    var unlinked = await actions.Ask<PresetOutfitUpdateResponse>(pipe, new PresetOutfitUpdateRequest("", build));
                    Assert.True(unlinked.IsSuccess);
                    Assert.NotNull(unlinked.UpdatedLook);
                    Assert.Empty(CharacterPresets.Find(character, build)!.Outfit);
                }
            }
            finally
            {
                CharacterPresets.Forget(character);
                DatabaseManager.DeleteCharacter(character, Account + 1);
            }
        }
    }
}
