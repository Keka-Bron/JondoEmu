using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using CharacterColors = Jondo.Unity.Server.CharacterColors;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>The cosmetics window's draft switch: the preview, then the outfit being drafted.</summary>
    public sealed class AppearanceDraftTests
    {
        private const long Account = 8_900_000_072;

        [Fact]
        public async Task The_draft_switch_sends_the_preview_and_the_outfit_the_window_shows()
        {
            long character = DatabaseManager.CreateCharacter(Account, 1, "Borrador-Uno", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 120, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_072, "Borrador-Uno");
                await using var observer = await ClientPipe.OpenAsync(Account + 100, character + 100, pipe.Session.MapId);
                using (SessionContext.Push(observer.Session))
                {
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                    await pipe.DispatchAsync(new OutfitRefreshLookRequest(), entry);
                    var preview = await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.Equal(AppearanceIds.Look(character), preview.OutfitId);
                    await pipe.DispatchAsync(new OutfitEquipRequest(""), entry, -12);
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    var state = (await pipe.NextResponse<OutfitEquipResponse>(-12)).Outfit!;

                    await pipe.DispatchAsync(new OutfitDraftRequest(OutfitDraftTarget.Draft), entry, -13);
                    Assert.Equal(preview.OutfitId, (await pipe.NextEvent<OutfitLookUpdatedEvent>()).OutfitId);
                    var draft = (await pipe.NextEvent<OutfitDraftResponse>()).Outfit!;
                    Assert.Equal(AppearanceIds.Draft(character), draft.Uuid);
                    Assert.Equal(state.Uuid, draft.Uuid);
                    Assert.Equal(state.EntityLook!.Skins, draft.EntityLook!.Skins);
                    Assert.Equal(state.EntityLook.Colors, draft.EntityLook.Colors);
                    Assert.Same(observer.Session, SessionContext.Actual);
                    await observer.Quiet();
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }

        /// <summary>
        /// The colours tab (lyl): the palette is kept in six RGB columns, -1 for the breed's own colour,
        /// and answered lxc and lxd f1 1; more colours than the breed has get lxd without it.
        /// </summary>
        [Fact]
        public async Task The_colours_tab_keeps_the_six_palette_choices()
        {
            long character = DatabaseManager.CreateCharacter(Account + 4, 1, "Color-Uno", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account + 4, character, 990_100_076, "Color-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());

                    var defaults = CharacterLookBuilder.PlainColors(11, 0, null);
                    var picked = new long[] { 0x112233, -1, 0x445566, -1, 0x778899 }
                        .Concat(Enumerable.Repeat(-1L, Math.Max(0, defaults.Count - 5))).Take(defaults.Count).ToArray();

                    await pipe.DispatchAsync(new OutfitEquipColorsRequest(new(picked.Select(c => (int)c).ToArray())), entry, -1);
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.True((await pipe.NextResponse<OutfitEquipColorsResponse>(-1)).Success);

                    var kept = CharacterLookBuilder.PlainColors(11, 0, CharacterLookBuilder.SavedColors(DatabaseManager.GetCharacterById(character)!));
                    Assert.Equal(CharacterColors.FromRgb(picked), DatabaseManager.GetCharacterById(character)!.Colors);
                    var expected = picked.Select((c, i) => c >= 0 ? c : defaults[i]).ToList();
                    Assert.Equal(expected, kept);

                    // More colours than the breed has slots for: refused, the palette as it was.
                    await pipe.DispatchAsync(new OutfitEquipColorsRequest(new(Enumerable.Repeat(0x010101, defaults.Count + 1).ToArray())), entry);
                    Assert.False((await pipe.NextResponse<OutfitEquipColorsResponse>(0)).Success);
                    Assert.Equal(expected, CharacterLookBuilder.PlainColors(11, 0, CharacterLookBuilder.SavedColors(DatabaseManager.GetCharacterById(character)!)));
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account + 4);
            }
        }

        /// <summary>
        /// The idles tab (lwu): the Sacrier's «Retro» idle (24) and the plain one (3) are taken with
        /// lwn f2 1 and the character redrawn with it in his look's f2; its «NewAge» one (25), not
        /// known, and a Feca's (4) get lwn without it.
        /// </summary>
        [Fact]
        public async Task The_idles_tab_takes_the_known_idle_of_ones_breed()
        {
            const int Retro = 24, NewAge = 25, Feca = 4;
            Wardrobe.Initialize();
            long character = DatabaseManager.CreateCharacter(Account + 3, 1, "Espera-Uno", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account + 3, character, 990_100_075, "Espera-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());

                    foreach (int taken in new[] { Retro, IdleTable.Plain })
                    {
                        await pipe.DispatchAsync(new OutfitEquipIdleRequest(taken), entry);
                        Assert.True((await pipe.NextResponse<OutfitEquipIdleResponse>(0)).Success);
                        Assert.Equal(taken, Wardrobe.IdleOf(character));

                        // Redrawn for the map with it: the idle is the look's f2 (jsn f1 → actor f2 → f3 look).
                        var actor = Assert.Single((await pipe.NextEvent<GameRolePlayShowActorsEvent>()).Actors);
                        Assert.Equal(taken, actor.ActorInformation!.Look.LookType);
                    }
                    foreach (int refused in new[] { NewAge, Feca })
                    {
                        await pipe.DispatchAsync(new OutfitEquipIdleRequest(refused), entry);
                        Assert.False((await pipe.NextResponse<OutfitEquipIdleResponse>(0)).Success);
                        Assert.Equal(IdleTable.Plain, Wardrobe.IdleOf(character));
                    }
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account + 3);
            }
        }

        /// <summary>
        /// The bodies tab (lyo): the Sacrier's «retro» body (110, skin 5881) is taken and goes first
        /// in the look; its payable one (66) and a Feca's (2) are answered lyz without f1.
        /// </summary>
        [Fact]
        public async Task The_bodies_tab_puts_the_body_first_in_the_look()
        {
            const int Retro = 110, RetroSkin = 5881, Payable = 66, Feca = 2;
            Wardrobe.Initialize();
            long character = DatabaseManager.CreateCharacter(Account + 2, 1, "Cuerpo-Uno", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account + 2, character, 990_100_074, "Cuerpo-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                    await pipe.DispatchAsync(new OutfitEquipBodyRequest(Retro), entry);
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.True((await pipe.NextResponse<OutfitEquipBodyResponse>(0)).Success);
                    Assert.Equal(Retro, Wardrobe.BodyOf(character));
                    string look = CharacterLookBuilder.Drawable(DatabaseManager.GetCharacterById(character)!);
                    Assert.StartsWith(RetroSkin + ",", look.Split('|')[1]);

                    int expectedBody = Retro;
                    foreach (var (body, accepted) in new[] { (Payable, AppearanceCatalogue.CreationBody(Payable)), (Feca, false) })
                    {
                        await pipe.DispatchAsync(new OutfitEquipBodyRequest(body), entry);
                        if (accepted) await pipe.NextEvent<OutfitLookUpdatedEvent>();
                        Assert.Equal(accepted, (await pipe.NextResponse<OutfitEquipBodyResponse>(0)).Success);
                        if (accepted) expectedBody = body;
                        Assert.Equal(expectedBody, Wardrobe.BodyOf(character));
                    }
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account + 2);
            }
        }

        /// <summary>
        /// The faces tab (lwl): a creation head of one's breed and sex is taken (lxc and lye f2 1);
        /// a payable one, or another breed's, is answered lye without f2 and leaves the face as it was.
        /// </summary>
        [Fact]
        public async Task The_faces_tab_takes_a_creation_head_of_ones_breed_and_sex()
        {
            const int Creation = 162, Payable = 620, OtherBreed = 1;
            long character = DatabaseManager.CreateCharacter(Account + 1, 1, "Cara-Uno", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account + 1, character, 990_100_073, "Cara-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                    await pipe.DispatchAsync(new OutfitEquipFaceRequest(Creation), entry);
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.True((await pipe.NextResponse<OutfitEquipFaceResponse>(0)).Success);
                    Assert.Equal(Creation, DatabaseManager.GetCharacterById(character)!.HeadId);

                    int expectedHead = Creation;
                    foreach (var (head, accepted) in new[] { (Payable, AppearanceCatalogue.CreationHead(Payable)), (OtherBreed, false) })
                    {
                        await pipe.DispatchAsync(new OutfitEquipFaceRequest(head), entry);
                        if (accepted) await pipe.NextEvent<OutfitLookUpdatedEvent>();
                        Assert.Equal(accepted, (await pipe.NextResponse<OutfitEquipFaceResponse>(0)).Success);
                        if (accepted) expectedHead = head;
                        Assert.Equal(expectedHead, DatabaseManager.GetCharacterById(character)!.HeadId);
                    }
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account + 1);
            }
        }
    }
}
