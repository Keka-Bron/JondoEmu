using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What everybody sees of the guild of a character.</summary>
/// <param name="Blazon">Its two shapes and its colours, in the client's own way.</param>
public sealed record GuildMark(long Id, long Blazon, int Level, string Name)
{
    public static readonly GuildMark None = new(0, 0, 0, "");
}

/// <param name="Rights">A bit for each, by the numbers of <see cref="GuildRight"/>.</param>
/// <param name="Position">0 is the first of all.</param>
public sealed record GuildRankSheet(long Id, string Name, long Rights, int Position)
{
    internal ProtoWriter Pack() => new ProtoWriter().Number(1, Id).Text(2, Name).Number(3, Rights).Number(4, Position);
}

public sealed record GuildMemberSheet(long Id, long Account, string Name, long Rank, int Points, long Experience, int Breed, bool Online)
{
    public int Nation { get; init; }
    public byte Sex { get; init; }
    public byte Languages { get; init; }
    public sbyte Community { get; init; } = -1;

    /// <summary>The face it has chosen for the others to see how it feels.</summary>
    public byte Mood { get; init; }

    /// <summary>When it was last here, in milliseconds.</summary>
    public long LastSeen { get; init; }

    /// <summary>The same with its time so many milliseconds later, for a clock that goes by another date.</summary>
    public GuildMemberSheet Later(long by) => LastSeen == 0 ? this : this with { LastSeen = LastSeen + by };

    internal ProtoWriter Pack() =>
        new ProtoWriter().Number(1, Id).Number(2, Account).Number(3, Points).Number(4, Rank).Number(5, Experience).Flag(6, Online)
            .Bytes(7, [Mood]).Bytes(8, [Sex]).Number(9, Breed).Number(10, Nation).Text(11, Name).Number(12, LastSeen)
            .Bytes(13, [Languages]).Bytes(14, [unchecked((byte)Community)]);
}

/// <summary>Something the guild has bought; it works once it has been learnt.</summary>
/// <param name="Active">When it was learnt, in milliseconds; 0 while it is not.</param>
public sealed record GuildBonusSheet(int Id, long Bought, long Active)
{
    /// <summary>The same with its times so many milliseconds later, for a clock that goes by another date.</summary>
    public GuildBonusSheet Later(long by) => this with { Bought = Bought + by, Active = Active == 0 ? 0 : Active + by };

    internal ProtoWriter Pack() => new ProtoWriter().Number(1, Id).Number(2, Active).Number(3, Bought);
}

/// <summary>All of a guild, for its members.</summary>
public sealed record GuildSheet(GuildMark Mark, string Description, string Message, int Points, int TotalPoints,
    IReadOnlyList<GuildRankSheet> Ranks, IReadOnlyList<GuildMemberSheet> Members, IReadOnlyList<GuildBonusSheet> Bonuses)
{
    /// <summary>The most it can earn in a week, what it has earned in one, and which: the client shows none of another week than its own.</summary>
    public (int Limit, int Earned, int Week) Weekly { get; init; }

    internal byte[] Pack()
    {
        ProtoWriter guild = new ProtoWriter().Number(1, Mark.Id).Number(2, Mark.Level).Number(3, Mark.Blazon).Text(5, Mark.Name)
            .Text(6, Description).Text(7, Message).Number(8, Points).Number(9, TotalPoints).Number(10, Weekly.Limit).Number(11, Weekly.Earned).Number(12, Weekly.Week);
        foreach (GuildRankSheet rank in Ranks)
            guild.Message(13, rank.Pack());
        foreach (GuildMemberSheet member in Members)
            guild.Message(14, member.Pack());
        foreach (GuildBonusSheet bonus in Bonuses)
            guild.Message(15, bonus.Pack());
        return guild.ToArray();
    }
}

/// <summary>What a rank may do, by the client's numbers.</summary>
public enum GuildRight
{
    AddMember = 1,
    RemoveMember = 2,
    ChangeRankOfMember = 3,
    EditRanks = 4,
    TakeFromChest = 5,
    ChangeDescription = 6,
    ChangeMessage = 7,
    TakeMoney = 8,
    ManageHavenWorld = 9,
    BuyBonus = 10,
    FirstChest = 11,
}

/// <summary>The guild of the player, whole; null is that it has none now.</summary>
public sealed record OwnGuild(long CharacterId, int Nation, GuildSheet? Guild) : IToClient
{
    /// <summary>
    /// What the client multiplies the time of whatever a guild learns by (bmW.ey and byM.b). With nothing there all that is bought was learnt at once for it: it was neither
    /// in the queue nor to be bought again.
    /// </summary>
    private const float LearningTime = 1;

    /// <summary>What it is in the government of its nation; 0 for nothing.</summary>
    public long Rank { get; init; }
    public Ballot Ballot { get; init; }

    /// <summary>What it is against others, and the orbs of glory it has: the client keeps both with its nation.</summary>
    public (byte Rank, long Orbs) Worth { get; init; }

    public void Write(WireWriter writer)
    {
        var part = new WireWriter().Byte((int)CharacterForm.OwnNationAndGuild).Int(Nation);
        Minister.WriteRank(part, Rank, Ballot, Worth.Rank);
        byte[] guild = Guild?.Pack() ?? [];
        part.Short(guild.Length).Raw(guild).Float(LearningTime).Long(Worth.Orbs);
        writer.Long(CharacterId).Short(part.Length).Raw(part.ToArray());
    }
}

/// <summary>The guild of somebody around.</summary>
public sealed record GuildSeen(long CharacterId, int Nation, GuildMark Guild) : IToClient
{
    public long Rank { get; init; }

    public void Write(WireWriter writer)
    {
        var part = new WireWriter().Byte((int)CharacterForm.NationAndGuildOfOther).Int(Nation);
        Minister.WriteRank(part, Rank);
        part.Long(Guild.Id).Long(Guild.Blazon).Short(Guild.Level).Text(Guild.Name);
        writer.Long(CharacterId).Short(part.Length).Raw(part.ToArray());
    }
}

/// <summary>One thing that has changed in a guild.</summary>
public abstract record GuildChange(byte Kind)
{
    internal abstract byte[] Pack();

    private protected static byte[] Of(Action<WireWriter> write)
    {
        var writer = new WireWriter();
        write(writer);
        return writer.ToArray();
    }
}

public sealed record GuildMemberAdded(GuildMemberSheet Member) : GuildChange(0)
{
    internal override byte[] Pack() => Member.Pack().ToArray();
}

public sealed record GuildMemberGone(long Id) : GuildChange(1)
{
    internal override byte[] Pack() => Of(writer => writer.Long(Id));
}

public sealed record GuildMemberChanged(GuildMemberSheet Member) : GuildChange(2)
{
    internal override byte[] Pack() => Member.Pack().ToArray();
}

public sealed record GuildBonusAdded(GuildBonusSheet Bonus) : GuildChange(3)
{
    internal override byte[] Pack() => Bonus.Pack().ToArray();
}

/// <summary>One that only worked for a while is over: the client tells its members so, and it can be bought again.</summary>
public sealed record GuildBonusGone(int Id) : GuildChange(4)
{
    internal override byte[] Pack() => Of(writer => writer.Int(Id));
}

public sealed record GuildBonusChanged(GuildBonusSheet Bonus) : GuildChange(5)
{
    internal override byte[] Pack() => Bonus.Pack().ToArray();
}

public sealed record GuildRankAdded(GuildRankSheet Rank) : GuildChange(6)
{
    internal override byte[] Pack() => Rank.Pack().ToArray();
}

public sealed record GuildRankGone(long Id) : GuildChange(7)
{
    internal override byte[] Pack() => Of(writer => writer.Long(Id));
}

public sealed record GuildRankChanged(GuildRankSheet Rank) : GuildChange(8)
{
    internal override byte[] Pack() => Rank.Pack().ToArray();
}

public sealed record GuildRankMoved(GuildRankSheet Rank) : GuildChange(9)
{
    internal override byte[] Pack() => Rank.Pack().ToArray();
}

public sealed record GuildPointsEarned(int More) : GuildChange(10)
{
    internal override byte[] Pack() => Of(writer => writer.Int(More));
}

public sealed record GuildLevelChanged(int Level) : GuildChange(11)
{
    internal override byte[] Pack() => Of(writer => writer.Short(Level));
}

public sealed record GuildDescriptionChanged(string Text) : GuildChange(12)
{
    internal override byte[] Pack() => Of(writer => writer.LongText(Text));
}

public sealed record GuildMessageChanged(string Text) : GuildChange(13)
{
    internal override byte[] Pack() => Of(writer => writer.LongText(Text));
}

public sealed record GuildNameChanged(string Name) : GuildChange(14)
{
    internal override byte[] Pack() => Of(writer => writer.LongText(Name));
}

public sealed record GuildBlazonChanged(long Blazon) : GuildChange(15)
{
    internal override byte[] Pack() => Of(writer => writer.Long(Blazon));
}

public sealed record GuildNews(long GuildId, params IReadOnlyList<GuildChange> Changes) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(GuildId).Int(Changes.Count);
        foreach (GuildChange change in Changes)
        {
            byte[] what = change.Pack();
            writer.Int(what.Length).Byte(change.Kind).Raw(what);
        }
    }
}

/// <summary>The rank a character of the player has now; without a guild it is in none.</summary>
public sealed record GuildRankOfCharacter(long CharacterId, long GuildId, long Rank) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Long(GuildId).Long(Rank);
}

public enum GuildProblem
{
    None = 0,
    WrongName = 1,
    NotMade = 2,
    AlreadyInGuild = 3,
    NameTaken = 4,
    BlazonTaken = 5,
    NotFound = 6,
    OtherInGuild = 7,
    OtherAsked = 8,
    NoFee = 9,
    NoItem = 10,
    NameNotChanged = 13,
    BlazonNotChanged = 14,
}

public sealed record GuildError(GuildProblem Problem) : IToClient
{
    public void Write(WireWriter writer) => writer.Int((int)Problem).Bool(false);
}

public sealed record GuildCreated(string Name) : IToClient
{
    public void Write(WireWriter writer) => writer.ShortText(Name);
}

public sealed record GuildRenamed(string Name) : IToClient
{
    public void Write(WireWriter writer) => writer.ShortText(Name);
}

public sealed record GuildRepainted : IToClient
{
    public void Write(WireWriter writer)
    {
    }
}

/// <summary>A character of the player is not in its guild any more.</summary>
public sealed record GuildLeft(string Name, long CharacterId) : IToClient
{
    public void Write(WireWriter writer) => writer.ShortText(Name).Long(CharacterId);
}

public sealed record GuildDisbanded(string Name, long CharacterId) : IToClient
{
    public void Write(WireWriter writer) => writer.ShortText(Name).Long(CharacterId);
}

public sealed record GuildInvitation(string From, string Guild) : IToClient
{
    public void Write(WireWriter writer) => writer.LongText(From).LongText(Guild);
}

/// <summary>Who was asked into the guild does not want to: one of the notices of its client (clj), by its number.</summary>
public sealed record GuildInvitationDeclined(string By) : IToClient
{
    private const int Notice = 500;

    public void Write(WireWriter writer) => writer.Short(Notice).Text(By);
}

public sealed record GuildBonusLearnt(int Bonus) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Bonus);
}

public sealed record GuildChat(Speaker From, string Text) : ChatLine(From, Text);

/// <summary>A guild in the list of all of them.</summary>
public sealed record GuildListed(GuildMark Mark, string Description, int Points);

/// <summary>A page of the guilds, and how many there are in all.</summary>
public sealed record GuildList(int Page, int All, IReadOnlyList<GuildListed> Guilds) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Short(Page).Int(All);
        foreach (GuildListed guild in Guilds)
            writer.Long(guild.Mark.Id).Long(guild.Mark.Blazon).LongText(guild.Mark.Name).LongText(guild.Description)
                .Int(guild.Points).Int(0).Short(guild.Mark.Level);                       // 0 points of the wars
    }
}

/// <summary>Founds a guild. The client names its first and its last rank in its own language.</summary>
public sealed record FoundGuildRequest(long Blazon, string Name, string FirstRank, string LastRank)
{
    public static FoundGuildRequest Read(WireReader body) => new(body.Long(), body.LongText(), body.LongText(), body.LongText());
}

/// <summary>Somebody has taken something out of the chest of the guild.</summary>
public sealed record GuildChestMove(string Player, long At, ItemSheet Item, int Quantity)
{
    internal ProtoWriter Pack() => new ProtoWriter().Text(1, Player).Number(2, At).Message(3, Item.Pack()).Number(4, Quantity);
}

public sealed record GuildMoneyMove(string Player, long At, long Kamas)
{
    internal ProtoWriter Pack() => new ProtoWriter().Text(1, Player).Number(2, At).Number(3, Kamas);
}

/// <summary>The last things taken out of the chest of a guild, and what has been done with its money.</summary>
public sealed record GuildChestHistory(IReadOnlyList<GuildChestMove> Items, IReadOnlyList<GuildMoneyMove> Money)
{
    internal ProtoWriter Pack()
    {
        var all = new ProtoWriter();
        foreach (GuildChestMove move in Items)
            all.Message(1, move.Pack());
        foreach (GuildMoneyMove move in Money)
            all.Message(2, move.Pack());
        return all;
    }
}

/// <summary>Opens the chest of the guild: which of its boxes it has, its money and what has been done with it.</summary>
public sealed record GuildChestOpened(IReadOnlyList<bool> Tabs, long Kamas, GuildChestHistory History) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Tabs.Count);
        for (int tab = 0; tab < Tabs.Count; tab++)
            writer.Int(tab).Bool(Tabs[tab]);
        writer.Long(Kamas).Raw(History.Pack().ToArray());
    }
}

/// <summary>A box of the chest of a guild; some tabs are made of several.</summary>
/// <param name="Open">Whether the guild has it.</param>
public sealed record GuildChestBox(int Id, bool Open, IReadOnlyList<(int Place, ItemSheet Item)> Items);

/// <summary>What there is in a tab of the chest of the guild.</summary>
public sealed record GuildChestContent(IReadOnlyList<GuildChestBox> Boxes, GuildChestHistory History) : IToClient
{
    public void Write(WireWriter writer)
    {
        var all = new ProtoWriter();
        foreach (GuildChestBox box in Boxes)
        {
            ProtoWriter one = new ProtoWriter().Number(1, box.Id).Flag(2, box.Open);
            foreach (var (place, item) in box.Items)
                one.Message(3, new ProtoWriter().Message(1, item.Pack()).Number(2, place));
            all.Message(1, one);
        }

        writer.Raw(all.Message(2, History.Pack()).ToArray());
    }
}

public sealed record GuildChestMoney(long Kamas, GuildChestHistory History) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Kamas).Block(History.Pack().ToArray());
}

public enum GuildChestAct : byte
{
    Put = 0,
    Take = 1,
    Move = 2,
}

/// <summary>Something for or from a tab of the chest of the guild.</summary>
/// <param name="Bag">Where it goes when it is taken.</param>
/// <param name="Place">In the bag then, in the chest otherwise.</param>
public sealed record GuildChestRequest(int Tab, GuildChestAct Act, long Uid, int Quantity, long Bag, int Place)
{
    public static GuildChestRequest Read(WireReader body)
    {
        int tab = body.Int();
        var act = (GuildChestAct)body.Byte();
        long uid = body.Long();
        if (act == GuildChestAct.Move)
            return new(tab, act, uid, int.MaxValue, 0, body.Byte());
        body.Int();                                      // the kind of item, which is known
        int quantity = body.Short();
        return new(tab, act, uid, quantity, act == GuildChestAct.Take ? body.Long() : 0, body.Byte());
    }
}

/// <summary>Moves something of the chest of the guild from one tab to another.</summary>
public sealed record GuildChestShiftRequest(int Tab, int Place, int ToTab, int ToPlace)
{
    public static GuildChestShiftRequest Read(WireReader body) => new(body.Int(), body.Byte(), body.Int(), body.Byte());
}
