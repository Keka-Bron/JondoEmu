using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What the server knows of a character, whatever message tells it.</summary>
public sealed record CharacterSheet(long Id, long OwnerId, string Name, int Breed, byte[] Appearance)
{
    public long Experience { get; init; }

    /// <summary>The level the others see of it: its own, or that of the build it plays with when it is lower. They have no other: with 0 their client writes "Lvl. 0".</summary>
    public int ShownLevel { get; init; }
    public int Nation { get; init; }
    public Pact Pact { get; init; }

    /// <summary>What it is in the government of its nation; 0 for nothing.</summary>
    public long Rank { get; init; }
    public Ballot Ballot { get; init; }

    /// <summary>What it has done for each nation.</summary>
    public IReadOnlyDictionary<int, int> Scores { get; init; } = new Dictionary<int, int>();
    public long World { get; init; }

    /// <summary>The pictures it can mark the map with, besides the one that everybody has.</summary>
    public IReadOnlyList<int> MapMarks { get; init; } = [];

    /// <summary>The world it was in before this one; null when it has been in no other.</summary>
    public long? CameFrom { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public short Altitude { get; init; }
    public int Direction { get; init; }
    public int Index { get; init; }
    public int Health { get; init; }
    public SpellSheet Spells { get; init; } = SpellSheet.None;
    public IReadOnlyList<BagSheet> Bags { get; init; } = [];
    public QuestSheet Quests { get; init; } = QuestSheet.Fresh;

    /// <summary>Whether its account has the amulet to swim with.</summary>
    public bool CanSwim { get; init; }

    /// <summary>What it has for quests, by its kind.</summary>
    public IReadOnlyDictionary<int, int> QuestItems { get; init; } = new Dictionary<int, int>();
    public GuildMark Guild { get; init; } = GuildMark.None;

    /// <summary>The effects on it of what its guild has learnt.</summary>
    public IReadOnlyList<int> FromGuild { get; init; } = [];

    /// <summary>The hardest it has ever done each dungeon at.</summary>
    public IReadOnlyDictionary<int, int> DungeonRecords { get; init; } = new Dictionary<int, int>();
    public HavenBagSheet? HavenBag { get; init; }

    /// <summary>What it is seen to wear.</summary>
    public IReadOnlyList<WornPiece> Worn { get; init; } = [];
    public OutfitSheet Outfit { get; init; } = OutfitSheet.None;

    /// <summary>The pet and the mount it goes with, and whether it is on the mount.</summary>
    public PetSheet? Pet { get; init; }
    public PetSheet? Mount { get; init; }
    public bool Rides { get; init; }

    /// <summary>The creatures of an Osamodas; null for the other breeds.</summary>
    public GobgobSheet? Gobgob { get; init; }

    /// <summary>The dragons of a Bellaphone; null for the other breeds.</summary>
    public LineageSheet? Lineage { get; init; }

    private const int BaseHealth = 50;
    private const int HealthPerLevel = 10;

    /// <summary>The health of a character of that level with nothing on.</summary>
    public static int HealthAt(int level) => BaseHealth + HealthPerLevel * level;

    /// <summary>True until the character has entered the world for the first time.</summary>
    public bool IsNew { get; init; }

    /// <summary>It goes along with another character of its player, who may not be the one that is told of it.</summary>
    public bool IsHero { get; init; }

    /// <summary>What it may change of itself before it is played again, by <see cref="LookChange"/>; 0 is nothing.</summary>
    public int Change { get; init; }

    /// <summary>What it has in its bars, by <see cref="Shortcut.PlaceOf"/>.</summary>
    public IReadOnlyDictionary<int, Shortcut> Shortcuts { get; init; } = new Dictionary<int, Shortcut>();

    /// <summary>Whether it wants to learn faster for there being others of its account that know more.</summary>
    public bool LearnsFaster { get; init; } = true;

    /// <summary>What it has made of life, less what it has destroyed.</summary>
    public int WakfuGauge { get; init; }

    /// <summary>The statue it comes back to life at; -1 is none.</summary>
    public int Phoenix { get; init; } = -1;

    /// <summary>The level of an account that has paid: with a lower one the client does not let it fight nor go far.</summary>
    private const int FullSubscription = 107;

    /// <summary>What follows the level in the account of the player and in the one of others: nothing special.</summary>
    private const int AccountInformationRest = 35, BeforePact = 12, AfterPact = 5;

    /// <summary>The bag of a character that has none: no owner, no rooms and nobody allowed in.</summary>
    private const int NoBagSize = 48;

    /// <summary>A character of the choice screen, its parts in the client's order.</summary>
    public byte[] ForTheList()
    {
        var writer = new WireWriter().Byte((int)CharacterForm.List);
        Identity(writer);
        writer.Byte(0);                                  // equipment sheet in use
        Look(writer);
        Seen(writer);
        Creation(writer);
        writer.Long(Experience);
        writer.Int(Nation);
        writer.Long(Guild.Id).Long(Guild.Blazon).ShortText(Guild.Name);
        writer.Long(World);
        writer.Short(Index);
        return writer.ToArray();
    }

    /// <summary>Everything the player's own client keeps of its character.</summary>
    public byte[] ForItsPlayer()
    {
        var writer = new WireWriter().Byte((int)CharacterForm.Local);
        Identity(writer);
        writer.Long(Guild.Blazon).Long(Guild.Id);
        writer.Int(Health);
        Position(writer);
        Look(writer);
        Shortcut.WriteAll(writer, Shortcuts);
        writer.Short(MapMarks.Count);
        foreach (int mark in MapMarks)
            writer.Byte(mark);
        writer.Int(Phoenix);
        Spells.WriteAll(writer);
        writer.Short(QuestItems.Count);
        foreach ((int kind, int quantity) in QuestItems)
            writer.Int(kind).Short(quantity);
        writer.Short(0).Short(0);                        // what is only for a while
        writer.Short(Bags.Count);
        foreach (BagSheet each in Bags)
            each.Write(writer);
        writer.Short(0);                                 // items about to be lost
        writer.Bool(Gobgob is not null);
        Gobgob?.Write(writer);
        writer.Bool(Lineage is not null);
        Lineage?.Write(writer);
        writer.Bool(false).Bool(false);                  // running effects, in a fight and out of it
        if (HavenBag is { } bag)
            bag.Write(writer);
        else
            writer.Raw(new byte[NoBagSize]);
        writer.Bool(false).Bool(false).Short(0);         // challenges: going on, offered and past
        writer.Long(Experience);
        writer.Int(WakfuGauge).Bool(LearnsFaster);
        writer.Int(Nation);
        CitizenScore.Pack(writer, Scores);
        writer.Bool(false);                              // passport
        writer.Bool(false).Bool(false);                  // away, do not disturb
        PetSheet.WriteSeen(writer, Pet);
        PetSheet.WriteSeen(writer, Mount);
        Quests.Write(writer);
        writer.Short(0).Int(FullSubscription).Raw(new byte[AccountInformationRest]); // no staff rights
        writer.Short(0);                                 // locks
        GuildEffects.Pack(writer, FromGuild);
        writer.Bool(false);                              // playing time limits
        SwimmingAbility.Pack(writer, CanSwim);
        writer.Bool(true);                               // visible
        writer.Bool(false);                              // occupation
        Spells.WriteDecks(writer);
        var records = new ProtoWriter();
        foreach (var (dungeon, stasis) in DungeonRecords)
            records.Message(1, new ProtoWriter().Number(1, dungeon).Number(2, stasis));
        writer.Short(records.ToArray().Length).Raw(records.ToArray());
        Seen(writer);
        Outfit.Write(writer);
        writer.Short(Index);
        writer.Bool(false).Bool(Rides);                  // path being walked
        return writer.ToArray();
    }

    /// <summary>What the clients around keep of it.</summary>
    public byte[] ForOthers()
    {
        var writer = new WireWriter().Byte((int)CharacterForm.OtherPlayer);
        Identity(writer);
        writer.Long(Guild.Blazon).Long(Guild.Id);
        Position(writer);
        Look(writer);
        writer.Bool(false).Bool(Lineage is not null);    // the others need nothing of a Gobgob
        Lineage?.Write(writer);
        writer.Short(0);                                 // characteristics anybody may know
        writer.Bool(false);                              // properties in a fight
        writer.Int(NoFight).Bool(false).Bool(false).Bool(false).Bool(false).Byte(NoObstacle).Bool(false);
        Seen(writer);
        writer.Bool(false).Bool(false);                  // running effects, in a fight and out of it
        writer.Bool(false);                              // properties in the world
        writer.Long(0);                                  // group
        PetSheet.WriteSeen(writer, Pet);
        PetSheet.WriteSeen(writer, Mount);
        writer.Bool(false).Bool(Rides);                  // path being walked
        writer.Bool(false);                              // occupation
        writer.Long(Experience);
        writer.Int(WakfuGauge).Bool(true);               // and whether it may be rolled again
        writer.Int(Nation);
        CitizenScore.Pack(writer, Scores);
        writer.Long(Guild.Id).Long(Guild.Blazon).Short(Guild.Level).Text(Guild.Name);
        Minister.WriteRank(writer, Rank, Ballot);
        writer.Bool(false).Bool(false);                  // away, do not disturb
        writer.Int(FullSubscription).Raw(new byte[BeforePact]).Byte((int)Pact).Bool(Pact != Pact.None).Raw(new byte[AfterPact]);
        writer.Bool(true);                               // visible
        Outfit.Write(writer);
        writer.Short(ShownLevel);
        writer.Bool(IsHero);
        return writer.ToArray();
    }

    private const int NoObstacle = -1, NoFight = -1;

    /// <summary>Who it is and where it stands: what opens a world.</summary>
    public byte[] ForItsPosition()
    {
        var writer = new WireWriter().Byte((int)CharacterForm.Position);
        writer.Long(Id).Byte(PlayerKind).Long(OwnerId);
        Position(writer);
        return writer.ToArray();
    }

    private const int PlayerKind = 0;

    /// <summary>Id, kind and owner, name and breed: how every big form starts.</summary>
    private void Identity(WireWriter writer) =>
        writer.Long(Id).Byte(PlayerKind).Long(OwnerId).Text(Name).Short(Breed);

    private void Seen(WireWriter writer)
    {
        writer.Byte(Worn.Count);
        foreach (WornPiece piece in Worn)
            piece.Write(writer);
    }

    private void Look(WireWriter writer) => writer.Short(Appearance.Length).Raw(Appearance);

    private void Position(WireWriter writer)
    {
        writer.Int(X).Int(Y).Short(Altitude).Long(World).Byte(Direction);
        writer.Bool(false);                              // where it left its own bag
        writer.Int(X).Int(Y).Short(Altitude).Long(CameFrom ?? World); // where it was before: some doors lead back there
    }

    private void Creation(WireWriter writer)
    {
        bool any = IsNew || Change != 0;
        writer.Bool(any);
        if (any) writer.Bool(IsNew).Bool(Change != 0).Short(Change).Bool(false);
    }
}

/// <summary>The first byte of a serialized character: which parts follow.</summary>
public enum CharacterForm
{
    Creation = 1,
    Fighter = 2,
    List = 5,
    Local = 10,
    OtherPlayer = 11,
    NationAndGuildOfOther = 12,
    CitizenScore = 15,
    Worth = 16,
    OwnNationAndGuild = 22,
    WorldProperties = 27,
    Position = 28,
    Pets = 29,
    Outfit = 30,
    OfItsBreed = 31,
    PersonalEffects = 32,
}

/// <summary>
/// The effects on a character of what its guild has learnt. The client adds them to it by itself and calls them the bonuses of its guild (bkS, bes.a and bSr.getName),
/// but only when it is given them here: those of the guild itself it just writes in its window.
/// </summary>
public sealed record GuildEffects(long CharacterId, IReadOnlyList<int> Effects) : IToClient
{
    public void Write(WireWriter writer)
    {
        WireWriter part = Pack(new WireWriter().Byte((int)CharacterForm.PersonalEffects), Effects);
        writer.Long(CharacterId).Short(part.Length).Raw(part.ToArray());
    }

    internal static WireWriter Pack(WireWriter writer, IReadOnlyList<int> effects)
    {
        writer.Short(effects.Count);
        foreach (int effect in effects)
            writer.Int(effect);
        return writer.Short(0).Short(0);                 // those of the haven world, and those against playing too much
    }
}

/// <summary>World abilities on login and when an account obtains the Luminescent Amulet.</summary>
public sealed record SwimmingAbility(long CharacterId, bool Enabled) : IToClient
{
    public const int Amulet = 21599;

    public void Write(WireWriter writer)
    {
        var part = new WireWriter().Byte((int)CharacterForm.WorldProperties);
        Pack(part, Enabled, refresh: true);
        writer.Long(CharacterId).Short(part.Length).Raw(part.ToArray());
    }

    internal static void Pack(WireWriter writer, bool enabled, bool refresh = false)
    {
        // eKh.SPECIAL_SWIM_ITEM_ID grants eMa.RELIC_SPECIAL_SWIM. An empty list clears a previous grant.
        writer.Bool(enabled || refresh);
        if (enabled)
            writer.Short(1).Byte(118).Byte(1);
        else if (refresh)
            writer.Short(0);
    }
}
