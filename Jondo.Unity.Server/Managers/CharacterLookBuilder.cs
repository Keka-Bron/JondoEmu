using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// Resolves character state into a body, mount and root attachments, then composes one semantic
/// look. Byte messages and launcher portraits are output formats of that same pipeline.
/// Breed defaults belong to <see cref="BreedLookCatalog"/>; stored colors remain plain RGB.
/// </summary>
public static class CharacterLookBuilder
{
    private const int LookType = 3;

    // Equipment slots use different numbering from the appearance window's slots.
    private const int SlotHat = 6;
    private const int SlotCape = 7;
    private const int SlotShield = 15;

    /// <summary>A skin added by hand with .skin, by character, to try one live. Gone on restart.</summary>
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<long, int> TrialSkins = new();

    private sealed record LookPolicy(bool Equipment = true, bool Garments = true,
        bool Mount = false, bool Pets = false, bool MountedPets = false, bool Aura = false);

    private sealed record ResolvedLook(EntityLook Body, EntityLook? Mount,
        IReadOnlyList<SubEntityInformation> Attachments);

    private enum LookWireFormat { Standard, PresetEquipment }

    private static LookPolicy PolicyFor(CharacterLookPurpose purpose) => purpose switch
    {
        CharacterLookPurpose.Normal or CharacterLookPurpose.Map => new(Mount: true, Pets: true, Aura: true),
        CharacterLookPurpose.AppearancePreview => new(Mount: true, Pets: true, MountedPets: true),
        CharacterLookPurpose.Bare => new(Equipment: false, Garments: false),
        CharacterLookPurpose.SavedOutfit => new(Pets: true),
        CharacterLookPurpose.PresetEquipment => new(Garments: false),
        CharacterLookPurpose.PresetAppearance or CharacterLookPurpose.Portrait => new(),
        _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
    };

    /// <summary>Builds a stored appearance, without a selected character.</summary>
    public static EntityLook Build(DbCharacter character,
        CharacterLookPurpose purpose = CharacterLookPurpose.Normal, CharacterLookOverrides? overrides = null)
        => Build(null, character, purpose, overrides);

    /// <summary>Only a matching character session supplies live gear. Null resolves from storage.</summary>
    public static EntityLook Build(GameSession? session, DbCharacter character,
        CharacterLookPurpose purpose = CharacterLookPurpose.Normal, CharacterLookOverrides? overrides = null)
    {
        var resolved = Resolve(session, character, purpose, overrides ?? new());
        return Compose(resolved.Body, resolved.Mount, resolved.Attachments);
    }

    /// <summary>Rebuilds the map appearance, including phantom, mutation and disguise precedence.</summary>
    public static byte[] MapLook(DbCharacter character, GameSession? session = null)
        => WriteLook(SemanticMapLook(session, character)).Build();

    public static EntityLook SemanticMapLook(GameSession? session, DbCharacter character)
        => Build(session, character, CharacterLookPurpose.Map);

    public static byte[] BuildLook(DbCharacter character,
        bool paraLaVentana = false, bool onFoot = false, GameSession? session = null)
        => WriteLook(SemanticLook(session, character, paraLaVentana, onFoot)).Build();

    public static EntityLook SemanticLook(GameSession? session, DbCharacter character,
        bool paraLaVentana = false, bool onFoot = false)
        => Build(session, character, paraLaVentana ? CharacterLookPurpose.AppearancePreview : CharacterLookPurpose.Normal,
            new() { OnFoot = onFoot });

    /// <summary>A saved outfit's body and garments over the character's current equipment, on foot.</summary>
    public static byte[] OutfitLook(DbCharacter character, int headId, int bodyId,
        IReadOnlyList<long> colors, IReadOnlyList<Wardrobe.Worn> garments, GameSession? session = null)
        => WriteLook(SemanticOutfitLook(session, character, headId, bodyId, colors, garments)).Build();

    internal static EntityLook SemanticOutfitLook(GameSession? session, DbCharacter character, int headId, int bodyId,
        IReadOnlyList<long> colors, IReadOnlyList<Wardrobe.Worn> garments)
        => Build(session, character, CharacterLookPurpose.SavedOutfit, new()
        {
            HeadId = headId, BodyId = bodyId, Garments = garments,
            Colors = colors.Count > 0 ? colors : IndexColors(BreedLookCatalog.Get(character.Breed, character.Sex)?.Colors),
        });

    /// <summary>The selected body and head at the character's size, without equipment or attachments.</summary>
    public static byte[] BareLook(DbCharacter character)
        => WriteLook(Build(character, CharacterLookPurpose.Bare)).Build();

    /// <summary>
    /// A preset's supplied equipment, first alone and then covered by the current garments.
    /// Both are on foot without attachments; only the equipment wire format omits look type.
    /// </summary>
    public static (byte[] Equipment, byte[] Appearance) PresetLooks(DbCharacter character,
        IReadOnlyList<(int Slot, int Template)> worn)
    {
        var (equipment, appearance) = SemanticPresetLooks(character, worn);
        return (WriteLook(equipment, LookWireFormat.PresetEquipment).Build(), WriteLook(appearance).Build());
    }

    public static (EntityLook Equipment, EntityLook Appearance) SemanticPresetLooks(DbCharacter character,
        IReadOnlyList<(int Slot, int Template)> worn)
    {
        var overrides = new CharacterLookOverrides { Equipment = worn, Colors = SavedColors(character) };
        return (Build(character, CharacterLookPurpose.PresetEquipment, overrides) with { LookType = 0 },
            Build(character, CharacterLookPurpose.PresetAppearance, overrides));
    }

    private static ResolvedLook Resolve(GameSession? session, DbCharacter character, CharacterLookPurpose purpose,
        CharacterLookOverrides overrides)
    {
        var policy = PolicyFor(purpose);
        if (ReplacementFor(session, character, purpose) is { } replacement) return new(replacement, null, []);

        // Preserve the legacy selected-session fallback for unowned normal/preview looks.
        var fallback = policy.Mount && character.Id == 0 ? session : null;
        long owner = fallback?.CharacterId ?? character.Id;
        var breed = BreedLookCatalog.Get(character.Breed, character.Sex);
        var colors = Ints(overrides.Colors ?? character.Colors.ToIndexed(breed?.Colors));
        var scales = breed != null ? Ints(CharacterSize.Applied(breed.Scales, owner)) : [];
        var equipment = policy.Equipment ? overrides.Equipment ?? Equipment.WornOf(session, owner) : [];
        var garments = policy.Garments ? overrides.Garments ?? Wardrobe.AppearanceOf(owner) : [];
        int bodyId = overrides.BodyId ?? (owner > 0 ? Wardrobe.BodyOf(owner) : 0);
        var body = BuildBodyLook(breed, BodyTable.SkinFor(bodyId, character.Breed, character.Sex),
            HeadTable.SkinFor(overrides.HeadId ?? character.HeadId, character.Breed, character.Sex),
            colors, scales, equipment, garments, character.Sex);

        // Apply custom skin with admin-only .skin command, if provided
        if (owner > 0 && TrialSkins.TryGetValue(owner, out int trial) && !body.Skins.Contains(trial))
            body = body with { Skins = [.. body.Skins, trial] };

        // The look's f2 ("LookType", 3 in every capture) is the idle the character plays: the client
        // copies it into its look (vd::bqd) and EntityAnimator looks it up in IdlesDataRoot, 3 being
        // the plain one. In game it is the one the appearance window picked.
        if (purpose is CharacterLookPurpose.Normal or CharacterLookPurpose.Map
            && owner > 0 && Wardrobe.IdleOf(owner) is var idle && idle > 0)
            body = body with { LookType = idle };

        EntityLook? mount = null;
        if (policy.Mount && !overrides.OnFoot)
        {
            var ridden = fallback != null ? Mounts.Ridden(fallback) : Mounts.RiddenBy(character.Id);
            var appearance = AppearanceMountFor(garments);
            // A player needs an actual ridden mount and usable bones. A cosmetic alone does not mount them.
            if (ridden != null && (appearance is { Bones: not 0 } ? appearance.Bones : ridden.Bones) != 0)
                mount = BuildMountLook(ridden, appearance);
        }

        int auraLevel = fallback?.State.CharacterLevel ?? character.Level;
        int auraBones = policy.Aura ? Cosmetics.AuraBones(Wardrobe.ShownBy(owner), auraLevel) : 0;
        bool includePets = policy.Pets && (mount == null || policy.MountedPets);
        var attachments = AttachmentsFor(includePets ? EffectivePetGarments(equipment, garments) : [], colors, auraBones);
        // A Beliade's dragon, of the lineage he follows: beside him wherever his pet would be.
        if (policy.Pets && Lineages.For(owner, character.Breed) is { Current: { Bones: > 0 } lineage })
            attachments = [.. attachments, Attachment(new(lineage.Colors, LookType, lineage.Bones, [], lineage.Skin > 0 ? [lineage.Skin] : [], []), DragonHook)];
        return new(body, mount, attachments);
    }

    /// <summary>
    /// Where a Beliade's dragon hangs: the lineage's look is "15@0={...}", and the client's creation
    /// screen (CharacterCreation.AddDragon) hangs it on the character's hook 15 with the lineage's
    /// colour 15.
    /// </summary>
    private const int DragonHook = 15;

    /// <summary>A look hung on a numbered hook the named categories do not cover.</summary>
    private static SubEntityInformation Attachment(EntityLook look, int hook)
#if JONDO_MODERN_PROTOCOL
        => new(look, 0, HookOf(hook), hook);
#else
        => new(look, 0, HookOf(hook) ?? SubEntityBindingPointCategory.HookPointCategoryUnused);
#endif

    private static EntityLook? ReplacementFor(GameSession? session, DbCharacter character, CharacterLookPurpose purpose)
    {
        if (purpose == CharacterLookPurpose.Map && Phantoms.Is(character.Id))
            return MonsterMessages.Look(Phantoms.LookOf(character.Sex), false);
        if (purpose is not (CharacterLookPurpose.Normal or CharacterLookPurpose.Map)) return null;
        // The ten chocolates turn the visitor into the gull (NPC 3718)
        // until the toy at the bar identifies Droupik's hiding place.
        var visitor = session ?? SessionContext.Actual;
        if (purpose == CharacterLookPurpose.Map && visitor?.CharacterId == character.Id
            && visitor.State.Quests?.Active(2091) == true && visitor.State.ElementsUsed.Contains(-2091034)
            && !visitor.State.ElementsUsed.Contains(-2091035))
            return MonsterMessages.Look("{1291}", false);
        if (Mutations.OfCharacter(session, character.Id) is { } mutation)
            return MonsterMessages.Look(mutation.Look, false);
        if (purpose == CharacterLookPurpose.Map)
        {
            string? disguise = DragonTransformations.Look(DragonTransformations.Current(character.Id))
                ?? SlotLooks.DisguiseLook(SlotLooks.Of(session, character.Id));
            if (disguise != null) return MonsterMessages.Look(disguise, false);
        }
        return null;
    }

    /// <summary>All state is explicit here: no session, wardrobe, equipment or size queries.</summary>
    private static EntityLook BuildBodyLook(BreedLookCatalog.BreedLook? breed, int bodySkin, int headSkin,
        IReadOnlyList<int> colors, IReadOnlyList<int> scales,
        IReadOnlyList<(int Slot, int Template)> equipment, IReadOnlyList<Wardrobe.Worn> garments, int sex)
    {
        var skins = breed != null ? Ints(breed.Skins).ToList() : new List<int>();
        // The first skin selects the humanoid rig; the selected body must replace it in place.
        if (bodySkin > 0)
        {
            if (skins.Count > 0) skins[0] = bodySkin;
            else skins.Add(bodySkin);
        }
        if (headSkin > 0) skins.Add(headSkin);

        var covered = new HashSet<int>();
        foreach (var garment in garments)
        {
            // Even a hidden garment covers the real item underneath.
            switch (garment.Slot)
            {
                case Cosmetics.SlotHat: covered.Add(SlotHat); break;
                case Cosmetics.SlotCape: covered.Add(SlotCape); break;
                case Cosmetics.SlotShield: covered.Add(SlotShield); break;
            }
        }

        foreach (var (slot, template) in equipment)
        {
            if (covered.Contains(slot)) continue;
            int skin = EquipmentSkins.SkinOf(template);
            if (skin > 0 && !skins.Contains(skin)) skins.Add(skin);
        }
        foreach (var garment in garments)
        {
            if (garment.Hidden || garment.Slot is Cosmetics.SlotMount or Cosmetics.SlotPet) continue;
            foreach (int skin in Cosmetics.SkinsOf(garment.Gid, GarmentVariant(garment), sex))
                if (skin > 0 && !skins.Contains(skin)) skins.Add(skin);
        }
        return new(colors, LookType, breed?.Bones ?? 1, scales, skins, []);
    }

    /// <summary>Mounts own the root; pets and aura precede the rider and stay on that root.</summary>
    internal static EntityLook Compose(EntityLook body, EntityLook? mount,
        IReadOnlyList<SubEntityInformation> attachments)
    {
        if (mount == null)
            return attachments.Count == 0 ? body : body with { SubEntities = [.. body.SubEntities, .. attachments] };
        return mount with
        {
            SubEntities = [.. mount.SubEntities, .. attachments,
                Attachment(body with { Bones = Mounts.RiderBones }, SubEntityBindingPointCategory.HookPointCategoryMountDriver)],
        };
    }

    /// <summary>Already-resolved parts, used by server-dressed bot fighters.</summary>
    public static byte[] Composed(long bones, IReadOnlyList<long> skins, IReadOnlyList<long> colors,
        IReadOnlyList<long> scales, Mounts.Look? mount = null, Cosmetics.PieceLook? appearanceMount = null)
        => WriteLook(Compose(bones, skins, colors, scales, mount, appearanceMount)).Build();

    internal static EntityLook Compose(long bones, IReadOnlyList<long> skins, IReadOnlyList<long> colors,
        IReadOnlyList<long> scales, Mounts.Look? mount = null, Cosmetics.PieceLook? appearanceMount = null)
    {
        bool riding = mount != null || appearanceMount is { Bones: not 0 };
        var body = new EntityLook(Ints(colors), LookType, riding ? Mounts.RiderBones : checked((int)bones),
            Ints(scales), Ints(skins), []);
        var root = riding ? BuildMountLook(mount ?? new Mounts.Look
            { Bones = appearanceMount!.Bones, Scale = appearanceMount.Scale }, appearanceMount) : null;
        return Compose(body, root, []);
    }

    private static Cosmetics.PieceLook? AppearanceMountFor(IReadOnlyList<Wardrobe.Worn> garments)
    {
        Cosmetics.PieceLook? appearance = null;
        foreach (var garment in garments)
            if (garment.Slot == Cosmetics.SlotMount && !garment.Hidden && Cosmetics.MountLookOf(garment.Gid) is { } look)
                appearance = look;
        return appearance;
    }

    private static EntityLook BuildMountLook(Mounts.Look mount, Cosmetics.PieceLook? appearance)
    {
        int scale = appearance is { Scale: > 0 } ? appearance.Scale : mount.Scale;
        return new(appearance?.Colors != null ? PackedColors(appearance.Colors) : Ints(mount.Colors),
            LookType, appearance is { Bones: not 0 } ? appearance.Bones : mount.Bones,
            scale > 0 ? [scale] : [], appearance is { Skin: > 0 } ? [appearance.Skin] : [], []);
    }

    /// <summary>
    /// The cosmetic pet collection and the real inventory are independent.
    /// Slot 8 is the *real* pet slot, while the appearance window uses slot 11.
    /// A real equipped pet must still be attached when no appearance pet is
    /// chosen; a hidden appearance pet intentionally hides the underlying one.
    /// </summary>
    internal static IReadOnlyList<Wardrobe.Worn> EffectivePetGarments(
        IReadOnlyList<(int Slot, int Template)> equipment,
        IReadOnlyList<Wardrobe.Worn> garments)
    {
        if (garments.Any(g => g.Slot == Cosmetics.SlotPet)) return garments;
        foreach (var (slot, gid) in equipment)
        {
            if (slot != 8 || Cosmetics.PetOf(gid) is not { Bones: > 0 }) continue;
            var result = new List<Wardrobe.Worn>(garments)
            {
                new(Cosmetics.SlotPet, 0, gid, false)
            };
            return result;
        }
        return garments;
    }

    private static IReadOnlyList<SubEntityInformation> AttachmentsFor(IReadOnlyList<Wardrobe.Worn> garments,
        IReadOnlyList<int> wearerColors, int auraBones)
    {
        var attachments = new List<SubEntityInformation>();
        foreach (var garment in garments)
        {
            if (garment.Slot != Cosmetics.SlotPet || garment.Hidden || Cosmetics.PetOf(garment.Gid) is not { } pet) continue;
            var look = new EntityLook(pet.ColorsFromWearer ? wearerColors
                : pet.Colors != null ? PackedColors(pet.Colors) : [],
                LookType, pet.Bones, pet.Scale > 0 ? [pet.Scale] : [], [], []);
            attachments.Add(Attachment(look, SubEntityBindingPointCategory.HookPointCategoryPet));
        }
        if (auraBones > 0)
            attachments.Add(Attachment(new([], LookType, auraBones, [], [], []),
                SubEntityBindingPointCategory.HookPointCategoryBaseForeground));
        return attachments;
    }

    // November carries the hook number as an integer; its profile ignores the enum.
    internal static SubEntityInformation Attachment(EntityLook look, SubEntityBindingPointCategory category)
#if JONDO_MODERN_PROTOCOL
        => new(look, 0, category, HookNumber(category));
#else
        => new(look, 0, category);
#endif

    /// <summary>What hangs from a look of the client's data -- an NPC's pet, a monster's rider --, as the wire carries it.</summary>
    internal static SubEntityInformation[] Attached(Npcs.LookVariant look) => look.Attached
        .Where(child => HookOf(child.Category) != null)
        .Select(child => new SubEntityInformation(new(Integers(child.Look.Colors), 3, checked((int)child.Look.Bones),
                Integers(child.Look.Scales), Integers(child.Look.Skins), Attached(child.Look)), child.Index, HookOf(child.Category)!.Value
#if JONDO_MODERN_PROTOCOL
            , child.Category
#endif
            )).ToArray();

    private static int[] Integers(long[] values) => values.Select(value => checked((int)value)).ToArray();

    /// <summary>The hook of a category number: 5 and 8 are no hook of the client's.</summary>
    private static SubEntityBindingPointCategory? HookOf(int number) => number switch
    {
        1 => SubEntityBindingPointCategory.HookPointCategoryPet,
        2 => SubEntityBindingPointCategory.HookPointCategoryMountDriver,
        3 => SubEntityBindingPointCategory.HookPointCategoryLiftedEntity,
        4 => SubEntityBindingPointCategory.HookPointCategoryBaseBackground,
        6 => SubEntityBindingPointCategory.HookPointCategoryBaseForeground,
        7 => SubEntityBindingPointCategory.HookPointCategoryUnderwaterBubbles,
        9 => SubEntityBindingPointCategory.Unknown9,
        10 => SubEntityBindingPointCategory.Unknown10,
        11 => SubEntityBindingPointCategory.Unknown11,
        12 => SubEntityBindingPointCategory.Unknown12,
        13 => SubEntityBindingPointCategory.Unknown13,
        14 => SubEntityBindingPointCategory.Unknown14,
        _ => null,
    };

    /// <summary>
    /// The category number of a hook, the inverse of <see cref="HookOf"/>: every hook a look of the
    /// client's data can carry (a lifted entity, a background, the bubbles...), not only the three a
    /// character's own look builds. A look written for a party member's sheet carried one of the
    /// others and the exception closed the client's connection.
    /// </summary>
    internal static int? HookNumberOf(SubEntityBindingPointCategory? category) => category switch
    {
        SubEntityBindingPointCategory.HookPointCategoryPet => 1,
        SubEntityBindingPointCategory.HookPointCategoryMountDriver => 2,
        SubEntityBindingPointCategory.HookPointCategoryLiftedEntity => 3,
        SubEntityBindingPointCategory.HookPointCategoryBaseBackground => 4,
        SubEntityBindingPointCategory.HookPointCategoryBaseForeground => 6,
        SubEntityBindingPointCategory.HookPointCategoryUnderwaterBubbles => 7,
        SubEntityBindingPointCategory.Unknown9 => 9,
        SubEntityBindingPointCategory.Unknown10 => 10,
        SubEntityBindingPointCategory.Unknown11 => 11,
        SubEntityBindingPointCategory.Unknown12 => 12,
        SubEntityBindingPointCategory.Unknown13 => 13,
        SubEntityBindingPointCategory.Unknown14 => 14,
        _ => null,
    };

    private static int HookNumber(SubEntityBindingPointCategory? category)
        => HookNumberOf(category) ?? throw new InvalidOperationException("Unsupported composed appearance attachment.");

    /// <summary>The portrait is the shared on-foot body, formatted for the sprite reader.</summary>
    public static string Drawable(DbCharacter character)
    {
        if (BreedLookCatalog.Get(character.Breed, character.Sex) == null) return "";
        var body = Build(character, CharacterLookPurpose.Portrait);
        if (body.Skins.Count == 0) return "";
        var colors = body.Colors.Select((color, index) => $"{index + 1}=#{color & 0xFFFFFF:X6}");
        int scale = body.Scales.Count > 0 ? body.Scales[0] : 100;
        return $"{{{body.Bones}|{string.Join(",", body.Skins)}|{string.Join(",", colors)}|{scale}}}";
    }

    /// <summary>Resolve creation RGB choices and -1 defaults without moving slots.</summary>
    public static List<long> CreationColors(int breedId, int sex, IReadOnlyList<long> colors)
        => CharacterColors.FromRgb(colors).ToIndexed(BreedLookCatalog.Get(breedId, sex)?.Colors);

    public static List<long> SavedColors(DbCharacter character)
        => character.Colors.ToIndexed(BreedLookCatalog.Get(character.Breed, character.Sex)?.Colors);

    public static List<long> IndexedColors(int breedId, int sex)
        => default(CharacterColors).ToIndexed(BreedLookCatalog.Get(breedId, sex)?.Colors);

    /// <summary>Outfit palettes carry plain RGB; entity looks carry slot indices in the high byte.</summary>
    public static List<long> PlainColors(int breedId, int sex, IReadOnlyList<long>? customColors)
    {
        var colors = customColors is { Count: > 0 } ? customColors : BreedLookCatalog.Get(breedId, sex)?.Colors;
        return colors?.Select(color => color & 0xFFFFFF).ToList() ?? [];
    }

    private static List<long> IndexColors(IReadOnlyList<long>? rgb)
        => rgb?.Select((color, index) => ((long)(index + 1) << 24) | (color & 0xFFFFFF)).ToList() ?? [];

    // AppearanceHandler encodes a living garment's variant as gid*1000+variant in its uid.
    private static int GarmentVariant(Wardrobe.Worn garment)
    {
        long variant = garment.Uid - garment.Gid * 1000L;
        return variant is >= 0 and < 1000 ? (int)variant : 0;
    }

    private static int[] Ints(IReadOnlyList<long> values)
        => values.Select(value => checked((int)value)).ToArray();

    // Catalogue palettes are stored as packed varints; this does not parse a built packet.
    private static int[] PackedColors(byte[] bytes)
    {
        var colors = new List<int>();
        using var input = new Google.Protobuf.CodedInputStream(bytes);
        while (!input.IsAtEnd) colors.Add(input.ReadInt32());
        return colors.ToArray();
    }

    /// <summary>Compatibility serializer for gameplay paths still consuming look bytes.</summary>
    internal static Pb WriteLook(EntityLook look) => WriteLook(look, LookWireFormat.Standard);

    private static Pb WriteLook(EntityLook look, LookWireFormat format)
    {
        var pb = Pb.New();
        if (look.Colors.Count > 0) pb.Packed(1, look.Colors.Select(value => (long)value).ToArray());
        if (format == LookWireFormat.PresetEquipment) pb.Var(3, look.Bones);
        else pb.Var(2, look.LookType).VarIfNotZero(3, look.Bones);
        if (look.Scales.Count > 0) pb.Packed(5, look.Scales.Select(value => (long)value).ToArray());
        if (look.Skins.Count > 0) pb.Packed(6, look.Skins.Select(value => (long)value).ToArray());
        foreach (var child in look.SubEntities)
        {
            // A hook the client does not have (unused) is left out rather than failing the frame.
#if JONDO_MODERN_PROTOCOL
            int? number = child.BindingPointCategoryValue != 0 ? child.BindingPointCategoryValue
                : HookNumberOf(child.BindingPointCategory);
#else
            int? number = HookNumberOf(child.BindingPointCategory);
#endif
            if (number is not int category) continue;
            pb.Msg(7, Pb.New().Msg(1, WriteLook(child.SubEntityLook))
                .VarIfNotZero(3, child.BindingPointIndex).Var(4, category));
        }
        return pb;
    }
}
