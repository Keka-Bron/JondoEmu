using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.Tests.World;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>The aura: one of the character's aura emotes, kept, told to him and hung on his map look.</summary>
    public sealed class AuraTests
    {
        private const long Account = 8_900_000_082;
        // The character below is level 100: the power aura's level 100 bones.
        private const int Power = 22, PowerBones = 169, Other = 23, Sit = 1;

        private static ProtoField? Field(byte[] message, int number)
            => ProtoMessage.Parse(message).Fields.FirstOrDefault(f => f.FieldNumber == number);

        /// <summary>The bones hanging at binding point 6 of a look's root; 0 for none.</summary>
        private static long AuraBonesOf(byte[] look)
        {
            foreach (var sub in ProtoMessage.Parse(look).Fields.Where(f => f.FieldNumber == 7))
            {
                if (Field(sub.BytesValue, 4)?.VarIntValue != 6) continue;
                return (long)(Field(Field(sub.BytesValue, 1)!.BytesValue, 3)?.VarIntValue ?? 0);
            }
            return 0;
        }

        [Fact]
        public async Task An_aura_of_ones_own_is_kept_and_hangs_on_the_map_look()
        {
            Wardrobe.Initialize();
            Emotes.Load();
            long character = DatabaseManager.CreateCharacter(Account, 1, "Aura-Uno", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 100, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_082, "Aura-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.Emotes = new HashSet<int> { Sit, Power };
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());

                    // Taken: lym tells the client its main aura, answered lwx f1, and on the look
                    // others see.
                    await pipe.DispatchAsync(new OutfitEquipAuraRequest(Power), entry, -11);
                    Assert.Equal(Power, (await pipe.NextEvent<OutfitAuraChangedEvent>()).AuraEmoteId);
                    Assert.True((await pipe.NextResponse<OutfitEquipAuraResponse>(-11)).Success);
                    await pipe.NextEvent<GameRolePlayShowActorsEvent>();
                    Assert.Equal(Power, Wardrobe.AuraOf(character));
                    var me = DatabaseManager.GetCharacterById(character)!;
                    Assert.Equal(PowerBones, AuraBonesOf(CharacterLookBuilder.MapLook(me)));
                    Assert.Equal(0, AuraBonesOf(CharacterLookBuilder.BuildLook(me, paraLaVentana: true)));
                    var actor = MapActorMessages.Player(me, 300, 1, Account);
                    Assert.Equal(Power, Assert.IsType<HumanOptionCaseEmoteOption>(MapActorAssertions.Human(actor).Options[0].OptionCase).Value.EmoteId);

                    // An aura not known, and an emote that is no aura: refused, the aura as it was.
                    foreach (int refused in new[] { Other, Sit })
                    {
                        await pipe.DispatchAsync(new OutfitEquipAuraRequest(refused), entry);
                        Assert.False((await pipe.NextResponse<OutfitEquipAuraResponse>(0)).Success);
                        Assert.Equal(Power, Wardrobe.AuraOf(character));
                    }

                    // The outfit carries it in its f9.
                    var outfit = WardrobeMessages.Live.Snapshot(pipe.Session, me, Outfits.Of(character)).Current!;
                    Assert.Equal(Power, outfit.AuraEmoteId);

                    // Taken off: lym without its aura.
                    await pipe.DispatchAsync(new OutfitEquipAuraRequest(null), entry);
                    Assert.Null((await pipe.NextEvent<OutfitAuraChangedEvent>()).AuraEmoteId);
                    Assert.True((await pipe.NextResponse<OutfitEquipAuraResponse>(0)).Success);
                    Assert.Equal(0, Wardrobe.AuraOf(character));
                    Assert.Equal(0, AuraBonesOf(CharacterLookBuilder.MapLook(DatabaseManager.GetCharacterById(character)!)));
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }

        [Theory]
        [InlineData(100, 169)]
        [InlineData(199, 169)]
        [InlineData(200, 170)]
        [InlineData(204, 170)]
        public void The_power_aura_is_the_level_100_one_until_200(int level, int bones)
            => Assert.Equal(bones, Cosmetics.AuraBones(Power, level));
    }
}
