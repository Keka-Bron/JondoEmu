using System.Text.Json;
using Google.Protobuf;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class CharacterLookBuilderTests
{
    [Fact]
    public void Catalog_keeps_each_breed_sex_body_scale_and_exactly_six_RGB_defaults()
    {
        using var source = JsonDocument.Parse(File.ReadAllText(Paths.BreedLooksJson));
        foreach (var breed in source.RootElement.EnumerateObject())
        foreach (var sex in breed.Value.EnumerateObject())
        {
            var look = BreedLookCatalog.Get(int.Parse(breed.Name), sex.Name == "female" ? 1 : 0)!;
            Assert.Equal(sex.Value.GetProperty("bones").GetInt32(), look.Bones);
            Assert.Equal(sex.Value.GetProperty("skins").EnumerateArray().Select(item => item.GetInt64()), look.Skins);
            Assert.Equal(sex.Value.GetProperty("scales").EnumerateArray().Select(item => item.GetInt64()), look.Scales);
            Assert.Equal(sex.Value.GetProperty("colors").EnumerateArray().Select(item => item.GetInt64()), look.Colors);
            Assert.Equal(6, look.Colors.Count);
            Assert.All(look.Colors, color => Assert.InRange(color, 0, 0xFFFFFF));
        }
        Assert.Null(BreedLookCatalog.Get(int.MaxValue, 0));
    }

    [Fact]
    public async Task Concurrent_catalog_readers_get_complete_immutable_defaults()
    {
        var readers = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => BreedLookCatalog.Get(18, 1)!)));
        Assert.All(readers, look =>
        {
            Assert.Same(readers[0], look);
            Assert.Equal(6, look.Colors.Count);
            Assert.NotEmpty(look.Skins);
            Assert.NotEmpty(look.Scales);
        });
        Assert.Throws<NotSupportedException>(() => ((IList<long>)readers[0].Colors)[0] = 0);
        Assert.Throws<NotSupportedException>(() => ((IList<long>)readers[0].Skins).Clear());
    }

    [Fact]
    public void Look_serializer_preserves_recursive_appearance_and_keeps_skins_out_of_look_type()
    {
        var rider = new EntityLook([0x01112233, 0x02000000, 0x06FFFFFF], 3, 2, [55], [110, 2172, 5044], []);
        var root = new EntityLook([0x01445566], 3, 200, [120], [800],
            [new(new([], 3, 77, [80], [], []), 0, SubEntityBindingPointCategory.HookPointCategoryPet),
             new(rider, 0, SubEntityBindingPointCategory.HookPointCategoryMountDriver)]);
        var wire = ProtoMessage.Parse(CharacterLookBuilder.WriteLook(root).Build());
        Assert.Equal(3, Assert.Single(wire.Fields, field => field.FieldNumber == 2).VarIntValue);
        Assert.Equal(new[] { 800 }, Packed(wire, 6));
        Assert.Equal(new[] { 120 }, Packed(wire, 5));
        Assert.Equal(200, Assert.Single(wire.Fields, field => field.FieldNumber == 3).VarIntValue);
        var children = wire.Fields.Where(field => field.FieldNumber == 7).Select(field => ProtoMessage.Parse(field.BytesValue)).ToArray();
        Assert.Equal(new long[] { 1, 2 }, children.Select(child => child.Fields.Single(field => field.FieldNumber == 4).VarIntValue));
        var riderWire = ProtoMessage.Parse(children[1].Fields.Single(field => field.FieldNumber == 1).BytesValue);
        Assert.Equal(new[] { 110, 2172, 5044 }, Packed(riderWire, 6));
        Assert.Equal(new[] { 0x01112233, 0x02000000, 0x06FFFFFF }, Packed(riderWire, 1));
    }

    [Fact]
    public void Composition_attaches_pets_and_aura_to_the_root_and_preserves_the_body()
    {
        var body = new EntityLook([0x01112233], 3, 1, [55], [110, 2172], []);
        var mount = new EntityLook([0x01445566], 3, 200, [120], [800], []);
        SubEntityInformation[] attachments =
        [
            CharacterLookBuilder.Attachment(new([0x01112233], 3, 77, [80], [], []), SubEntityBindingPointCategory.HookPointCategoryPet),
            CharacterLookBuilder.Attachment(new([], 3, 170, [], [], []), SubEntityBindingPointCategory.HookPointCategoryBaseForeground),
        ];

        var mounted = CharacterLookBuilder.Compose(body, mount, attachments);
#if JONDO_MODERN_PROTOCOL
        var codec = new GameCodec();
        var decoded = Assert.IsType<OutfitLookUpdatedEvent>(codec.Decode(codec.Encode(new(new OutfitLookUpdatedEvent("fixture", mounted)))).Content);
        Assert.Equal(new[] { 1, 6, 2 }, decoded.Look!.SubEntities.Select(child => child.BindingPointCategoryValue));
#endif
        Assert.Equal(new SubEntityBindingPointCategory?[] { SubEntityBindingPointCategory.HookPointCategoryPet,
            SubEntityBindingPointCategory.HookPointCategoryBaseForeground,
            SubEntityBindingPointCategory.HookPointCategoryMountDriver },
            mounted.SubEntities.Select(child => (SubEntityBindingPointCategory?)child.BindingPointCategory));
        Assert.Equal(body with { Bones = 2 }, mounted.SubEntities[2].SubEntityLook);
        Assert.Empty(body.SubEntities);
        Assert.Empty(mount.SubEntities);

        var onFoot = CharacterLookBuilder.Compose(body, null, attachments);
        Assert.Equal(1, onFoot.Bones);
        Assert.Equal(attachments, onFoot.SubEntities);
        Assert.Same(body, CharacterLookBuilder.Compose(body, null, []));
    }

    [Fact]
    public void Equipped_real_pet_appears_even_without_a_cosmetic_pet_and_hidden_style_stays_hidden()
    {
        const int equippedPet = 1728; // real pet measured in equipment_skins.json
        Assert.True(Cosmetics.PetOf(equippedPet)?.Bones > 0);
        var actual = CharacterLookBuilder.EffectivePetGarments([(8, equippedPet)], []);
        var pet = Assert.Single(actual);
        Assert.Equal((Cosmetics.SlotPet, equippedPet, false), (pet.Slot, pet.Gid, pet.Hidden));

        var hiddenStyle = new Wardrobe.Worn(Cosmetics.SlotPet, 123, 8071, true);
        var preserved = CharacterLookBuilder.EffectivePetGarments([(8, equippedPet)], [hiddenStyle]);
        Assert.Equal(hiddenStyle, Assert.Single(preserved));
        Assert.Empty(CharacterLookBuilder.EffectivePetGarments([(2, equippedPet)], []));
    }

    [Fact]
    public void Bot_composition_allows_an_appearance_mount_without_a_real_mount()
    {
        var mounted = CharacterLookBuilder.Compose(1, [110, 2172], [0x01112233], [55],
            appearanceMount: new Cosmetics.PieceLook { Bones = 300, Skin = 800, Scale = 90 });
        Assert.Equal(300, mounted.Bones);
        Assert.Equal(new[] { 800 }, mounted.Skins);
        Assert.Equal(new[] { 90 }, mounted.Scales);
        Assert.Empty(mounted.Colors);
        Assert.Equal(2, Assert.Single(mounted.SubEntities).SubEntityLook.Bones);
    }

    [Fact]
    public async Task Placement_board_uses_each_fighters_look_without_an_ambient_selected_character()
    {
        using var context = SessionContext.Push(GameSession.SinSocket());
        var fight = new FightInstance(701, 702) { Reglas = FightRules.Desafio };
        var codec = new GameCodec();
        var shown = new List<ActorPositionInformation>();
        var session = new GameSession(codec, payload =>
        {
            if (codec.Decode(payload).Content is FightFighterShowEvent appearance) shown.Add(appearance.Information);
            return Task.CompletedTask;
        });
        session.State.CharacterId = 9_000_000_200;
        foreach (int bones in new[] { 200, 300 })
        {
            var fighter = KoliseoBots.BuildFighter(new()
            {
                Id = 9_000_000_000 + bones, Breed = 8, Name = $"Bot {bones}",
                LooksLike = new Npcs.Spawn { Bones = bones, Skins = [800 + bones], Colors = [0x01112233, 0x06FFFFFF], Scales = [120] },
            });
            fight.AddPlayer(fighter);
        }

        await FightHandler.SendPreparationAsync(session, fight);

        Assert.Collection(shown, actor => CheckLook(actor, 200), actor => CheckLook(actor, 300));

        static void CheckLook(ActorPositionInformation actor, int bones)
        {
            Assert.Equal(9_000_000_000 + bones, actor.ActorId);
            Assert.NotNull(actor.ActorInformation);
            var look = actor.ActorInformation.Look;
            Assert.Equal(bones, look.Bones);
            Assert.Equal(800 + bones, Assert.Single(look.Skins));
            Assert.Equal(new[] { 0x01112233, 0x06FFFFFF }, look.Colors);
        }
    }

    internal static int[] Packed(ProtoMessage message, int tag)
    {
        using var input = new CodedInputStream(message.Fields.Single(field => field.FieldNumber == tag).BytesValue);
        var values = new List<int>();
        while (!input.IsAtEnd) values.Add(input.ReadInt32());
        return values.ToArray();
    }
}
