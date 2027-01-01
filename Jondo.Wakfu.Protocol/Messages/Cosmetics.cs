using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What a cosmetic is worn as, by the client's numbers.</summary>
public enum CosmeticKind
{
    Mount = 1, Pet = 2, Costume = 3, Sprint = 4, Finisher = 5, Aura = 6, Title = 7,
    Head = 8, Chest = 9, Shoulders = 10, Back = 11, Boots = 12, FirstWeapon = 13, SecondWeapon = 14,
    HavenBag = 15, Accessory = 16,
}

/// <summary>A cosmetic somebody has on, with the colour and the detail chosen for it when it has some.</summary>
/// <param name="Id">The item it was learnt from; for a title, its own number.</param>
public sealed record CosmeticPiece(int Id, int? Colour = null, int? Detail = null)
{
    internal ProtoWriter Pack()
    {
        ProtoWriter all = new ProtoWriter().Number(1, Id);
        if (Colour is { } colour)
            all.Number(2, colour);
        if (Detail is { } detail)
            all.Number(3, detail);
        return all;
    }

    internal static CosmeticPiece Read(ProtoReader from) => new((int)(from.Number(1) ?? 0), (int?)from.Number(2), (int?)from.Number(3));
}

/// <summary>A look the player has put together and may choose for any of its characters.</summary>
public sealed record CosmeticPreset(int Id, int Icon, string Name)
{
    /// <summary>When it was changed last, in milliseconds since 1970.</summary>
    public long Changed { get; init; }

    public bool HidesHat { get; init; }
    public IReadOnlyDictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>> Worn { get; init; } = new Dictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>>();

    public CosmeticPiece? First(CosmeticKind kind) => Worn.GetValueOrDefault(kind)?.FirstOrDefault();

    public byte[] Pack()
    {
        ProtoWriter all = new ProtoWriter().Number(1, Id).Number(2, Icon).Text(3, Name).Moment(4, Changed);
        foreach (var (kind, pieces) in Worn)
        {
            var active = new ProtoWriter();
            foreach (CosmeticPiece piece in pieces)
                active.Message(1, piece.Pack());
            all.Message(5, new ProtoWriter().Number(1, (int)kind).Message(2, active));
        }

        return all.Flag(6, HidesHat).ToArray();
    }

    public static CosmeticPreset Read(byte[] packed)
    {
        var from = new ProtoReader(packed);
        return new CosmeticPreset((int)(from.Number(1) ?? 0), (int)(from.Number(2) ?? 0), from.Text(3) ?? "")
        {
            Changed = from.Number(4) ?? 0,
            HidesHat = from.Number(6) is > 0,
            Worn = from.Messages(5).GroupBy(entry => (CosmeticKind)(entry.Number(1) ?? 0))
                .ToDictionary(entry => entry.Key, IReadOnlyList<CosmeticPiece> (entry) => [.. entry.Last().Messages(2).SelectMany(active => active.Messages(1)).Select(CosmeticPiece.Read)]),
        };
    }
}

/// <summary>What everybody sees on a character besides what it wears.</summary>
public sealed record OutfitSheet
{
    public static OutfitSheet None { get; } = new();

    public int Costume { get; init; }
    public bool ShowsHat { get; init; } = true;
    public int Sprint { get; init; }
    public int Aura { get; init; }
    public int Title { get; init; }
    public IReadOnlyList<int> Accessories { get; init; } = [];

    internal void Write(WireWriter writer)
    {
        writer.Bool(true).Int(Costume).Bool(ShowsHat).Int(Sprint).Int(Aura).Short(Title).Short(Accessories.Count);
        foreach (int accessory in Accessories)
            writer.Int(accessory);
    }
}

/// <summary>The looks of the account: all it has learnt, how it has put them together and which of those its characters have on.</summary>
public sealed record KnownLooks(
    IEnumerable<(CosmeticKind Kind, int Id)> Learnt, IEnumerable<CosmeticPreset> Presets, IEnumerable<(long Character, int Preset)> InUse, IEnumerable<int> Emotes, IEnumerable<int> Furniture) : IToClient
{
    /// <summary>Those that the player has not looked at yet, which are shown as new.</summary>
    public ILookup<CosmeticKind, int>? Unseen { get; init; }

    /// <summary>The guides that have come up already, which are those of its list, and which of them it has not read.</summary>
    public (IReadOnlyList<int> Shown, IReadOnlyList<int> Unread) Guides { get; init; } = ([], []);

    private const int CosmeticsBlock = 8, PresetsBlock = 9, EmotesBlock = 10, FurnitureBlock = 11, GuidesBlock = 13;

    public void Write(WireWriter writer)
    {
        var cosmetics = new ProtoWriter();
        foreach (var kind in Learnt.GroupBy(each => each.Kind))
        {
            var category = new ProtoWriter();
            foreach (var (_, id) in kind)
                category.Message(1, new CosmeticPiece(id).Pack());
            foreach (int id in Unseen?[kind.Key] ?? [])
                category.Number(3, id);
            cosmetics.Message(1, new ProtoWriter().Number(1, (int)kind.Key).Message(2, category));
        }

        var presets = new ProtoWriter();
        foreach (CosmeticPreset preset in Presets)
            presets.Bytes(1, preset.Pack());
        foreach (var (character, preset) in InUse)
            presets.Message(2, new ProtoWriter().Number(1, character).Number(2, preset));

        var emotes = new ProtoWriter();
        foreach (int emote in Emotes)
            emotes.Message(1, new ProtoWriter().Number(1, emote));

        var furniture = new ProtoWriter();
        foreach (int piece in Furniture)
            furniture.Message(1, new ProtoWriter().Number(1, piece));

        var guides = new ProtoWriter();
        foreach (int guide in Guides.Shown)
            guides.Number(1, guide);
        foreach (int guide in Guides.Unread)
            guides.Number(2, guide);

        writer.Int(5);
        writer.Int(CosmeticsBlock).Block(cosmetics.ToArray());
        writer.Int(PresetsBlock).Block(presets.ToArray());
        writer.Int(EmotesBlock).Block(emotes.ToArray());
        writer.Int(FurnitureBlock).Block(furniture.ToArray());
        writer.Int(GuidesBlock).Block(guides.ToArray());
    }
}

/// <summary>New cosmetics for the account.</summary>
public sealed record CosmeticsLearnt(CosmeticKind Kind, params IReadOnlyList<int> Ids) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int((int)Kind).Int(Ids.Count);
        foreach (int id in Ids)
            writer.Int(id);
    }
}

/// <param name="IsNew">False when the account had it already.</param>
public sealed record EmoteLearnt(int Emote, bool IsNew) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Emote).Bool(IsNew);
}

/// <summary>The player makes its character do an emote, perhaps to somebody.</summary>
public sealed record EmoteRequest(int Emote, long Target)
{
    public static EmoteRequest Read(WireReader body) => new(body.Int(), body.Long());
}

/// <summary>Somebody sits down on the ground, or gets up.</summary>
public sealed record Rests(long CharacterId, byte State = Occupation.Begins) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(State).Short(Occupation.Resting).Long(CharacterId).Block([]);
}

/// <summary>Somebody does an emote, or leaves it.</summary>
/// <param name="Target">Whom it is done to; the script of the emote looks for it by this name.</param>
public sealed record Emotes(long CharacterId, int Emote, long Target = 0) : IToClient
{
    public byte State { get; init; } = Occupation.Begins;

    public void Write(WireWriter writer)
    {
        var how = new WireWriter().Int(Emote).Byte(Target == 0 ? 0 : 1);
        if (Target != 0)
            how.LongText("targetId").Long(Target);
        writer.Byte(State).Short(Occupation.Emoting).Long(CharacterId).Block(how.ToArray());
    }
}

public sealed record RecipeLearnt(int Craft, int Recipe) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Craft).Int(Recipe);
}

/// <summary>What a character is seen with now.</summary>
public sealed record OutfitSeen(long CharacterId, OutfitSheet Outfit) : IToClient
{
    public void Write(WireWriter writer)
    {
        WireWriter part = new WireWriter().Byte((int)CharacterForm.Outfit).Long(CharacterId);
        Outfit.Write(part);
        writer.Long(CharacterId).Short(part.Length).Raw(part.ToArray());
    }
}

/// <summary>Which of the looks of a character are others: its windows show them again.</summary>
public sealed record LooksChanged(long CharacterId, IReadOnlyCollection<CosmeticKind> Kinds) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId).Short(Kinds.Count);
        foreach (CosmeticKind kind in Kinds)
            writer.Int((int)kind);
    }
}

/// <summary>What came of doing something with a preset, by the client's numbers.</summary>
public enum PresetResult { Done = 0, NoRoom = 1, UnknownCosmetic = 2, Failed = 3, UnknownPreset = 4, NeedsOne = 5, TooFast = 6, InFight = 7 }

public sealed record PresetMade(PresetResult Result, int Id, string Name) : IToClient
{
    public void Write(WireWriter writer) => writer.Int((int)Result).Int(Id).ShortText(Name);
}

public sealed record PresetCopied(PresetResult Result, CosmeticPreset? Preset) : IToClient
{
    public void Write(WireWriter writer) => writer.Int((int)Result).Raw(Preset?.Pack() ?? []);
}

public sealed record PresetDropped(PresetResult Result, int Id) : IToClient
{
    public void Write(WireWriter writer) => writer.Int((int)Result).Int(Id);
}

public sealed record PresetInUse(PresetResult Result, int Id, long CharacterId) : IToClient
{
    public void Write(WireWriter writer) => writer.Int((int)Result).Int(Id).Long(CharacterId);
}

public sealed record PresetChanged(CosmeticPreset Preset) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Preset.Id).Int(Preset.Icon).ShortText(Preset.Name).Bool(Preset.HidesHat);
}

public sealed record PresetFilled(PresetResult Result, CosmeticPreset? Preset) : IToClient
{
    public void Write(WireWriter writer) => writer.Int((int)Result).Raw(Preset?.Pack() ?? []);
}

/// <summary>To change the icon, the name or the hat of a preset: null is as it was.</summary>
public sealed record PresetChangeRequest(int Id, int? Icon, string? Name, bool? HidesHat)
{
    public static PresetChangeRequest Read(WireReader body) =>
        new(body.Int(), body.Bool() ? body.Int() : null, body.Bool() ? body.ShortText() : null, body.Bool() ? body.Bool() : null);
}

public sealed record PresetCopyRequest(int Id, int Icon, string Name)
{
    public static PresetCopyRequest Read(WireReader body) => new(body.Int(), body.Int(), body.ShortText());
}

/// <summary>To put one cosmetic in a preset, or take it out.</summary>
/// <param name="Piece">Null, to take out, is all there are of that kind.</param>
public sealed record PresetPieceRequest(int Id, CosmeticKind Kind, bool Puts, CosmeticPiece? Piece)
{
    public static PresetPieceRequest Read(WireReader body) =>
        new(body.Int(), (CosmeticKind)body.Int(), body.Bool(), body.Bool() ? CosmeticPiece.Read(new ProtoReader(body.Rest())) : null);
}

/// <summary>To put in a preset all that another has.</summary>
public sealed record PresetFillRequest(int Id, CosmeticPreset Preset)
{
    public static PresetFillRequest Read(WireReader body) => new(body.Int(), CosmeticPreset.Read(body.Raw((ushort)body.Short())));
}

/// <summary>To do with an item what it is for.</summary>
/// <param name="Action">The number of what it does, for it may do several things.</param>
/// <param name="Cell">Where, for those that are used somewhere.</param>
public sealed record ItemUseRequest(int Action, long Uid, (int X, int Y) Cell)
{
    /// <summary>The cell that the player has picked for what is thrown somewhere, a firework for one; null for all the others.</summary>
    public (int X, int Y, short Altitude)? At { get; init; }

    /// <summary>What asks for a cell has a mark first, whether there is one, and its floor last (bJy.aF): the rest is even, and without any mark.</summary>
    public static ItemUseRequest Read(WireReader body)
    {
        var (action, uid) = (body.Int(), body.Long());
        (int, int, short)? at = body.Left % 2 != 0 && body.Bool() ? (body.Int(), body.Int(), body.Short()) : null;
        return new(action, uid, body.Left >= 8 ? (body.Int(), body.Int()) : default) { At = at };
    }
}
