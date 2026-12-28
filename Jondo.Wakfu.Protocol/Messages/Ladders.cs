using System.Text;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Which runs a ladder has, by the numbers the client asks with.</summary>
public enum LadderTime { ThisMonth = 0, LastMonth = 1, AllTime = 2 }

/// <summary>One of those who have done a dungeon together.</summary>
/// <param name="Best">Whether it has done it no better in another run.</param>
public sealed record LadderMember(long Id, int Breed, int Sex, string Name, bool Best)
{
    public long Blazon { get; init; }
    public string Guild { get; init; } = "";

    /// <summary>Whose it is; the client is not told.</summary>
    public long Account { get; init; }
}

/// <summary>A run of a dungeon among the others.</summary>
/// <param name="Rank">How many players are better: the first team is the 1st, and after six of them the next is the 7th.</param>
/// <param name="Turns">Those of all its fights, and those of the one with its boss.</param>
public sealed record LadderTeam(long Id, int Rank, int Dungeon, LadderTime Time, int Stasis, DateTimeOffset At, int Turns, int BossTurns, IReadOnlyList<LadderMember> Members)
{
    /// <summary>What each of them has got against Ogrest; the client is told of that of all together, and shares it out itself.</summary>
    public long Score { get; init; }

    internal ProtoWriter Pack()
    {
        var together = new ProtoWriter();
        foreach (LadderMember member in Members)
        {
            ProtoWriter who = new ProtoWriter().Number(1, member.Breed).Flag(2, member.Best).Text(3, member.Name).Number(4, member.Sex);
            if (member.Guild.Length > 0)
                who.Number(5, member.Blazon).Text(6, member.Guild);
            together.Message(1, new ProtoWriter().Number(1, member.Id).Message(2, who));
        }

        int time = Time switch { LadderTime.ThisMonth => 1, LadderTime.LastMonth => 2, _ => 3 };
        var packed = new ProtoWriter().Number(1, Dungeon).Number(2, time).Number(3, Id).Number(4, Stasis)
            .Number(5, At.ToUnixTimeMilliseconds()).Number(6, Turns).Number(7, BossTurns).Message(8, together);
        if (Score > 0)
            packed.Number(9, Score * Members.Count);
        return packed;
    }
}

/// <summary>Some of a ladder. It counts players, not teams: each one has a line, with the best it has done.</summary>
/// <param name="Start">The line it starts at.</param>
/// <param name="Total">How many lines there are.</param>
/// <param name="Skipped">The lines of its first team that come before.</param>
public sealed record LadderPart(int Start, int Total, int Skipped, IReadOnlyList<LadderTeam> Teams)
{
    public static readonly LadderPart Empty = new(0, 0, 0, []);

    internal byte[] Pack()
    {
        ProtoWriter all = new ProtoWriter().Number(1, Start).Number(2, Total).Number(3, Skipped);
        foreach (LadderTeam team in Teams)
            all.Message(4, new ProtoWriter().Number(1, team.Rank).Message(2, team.Pack()));
        return all.ToArray();
    }
}

/// <summary>A page of the ladder of a dungeon, and what the characters of the account have done in it.</summary>
public sealed record LadderPage(LadderPart Page, LadderPart Own) : IToClient
{
    public void Write(WireWriter writer) => writer.Block(Page.Pack()).Block(Own.Pack());
}

/// <summary>The ladder of a dungeon among those of a guild.</summary>
public sealed record GuildLadder(LadderPart Page, LadderPart Own) : IToClient
{
    public void Write(WireWriter writer) => writer.Block(Page.Pack()).Block(Own.Pack());
}

/// <summary>Where somebody is in the ladder of a dungeon.</summary>
public sealed record PlayerLadder(long CharacterId, LadderPart Page, LadderPart Own) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Block(Page.Pack()).Block(Own.Pack());
}

/// <summary>The player and the others with it come into a ladder.</summary>
public sealed record LadderEntered(LadderTeam Team) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Team.Rank).Block(Team.Pack().ToArray());
}

/// <summary>The dungeons a character has come into the ladder of this month in.</summary>
public sealed record DungeonsDone(long CharacterId, IReadOnlyCollection<int> Dungeons) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId).Short(Dungeons.Count);
        foreach (int dungeon in Dungeons)
            writer.Int(dungeon);
    }
}

/// <summary>The hardest a character has ever done a dungeon at: its crown in the window of the dungeons.</summary>
public sealed record DungeonRecord(long CharacterId, int Dungeon, int Stasis) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Dungeon).Int(Stasis);
}

/// <summary>One of the best runs of an account in a dungeon this month, which its chests go by.</summary>
public readonly record struct ChestPlace(long CharacterId, int Stasis);

/// <summary>The places that an account has taken this month in each dungeon.</summary>
public sealed record KnownDungeonChests(DateOnly Month, IReadOnlyDictionary<int, IReadOnlyList<ChestPlace>> Places) : IToClient
{
    /// <summary>The place of this among all that the client keeps with the account.</summary>
    private const int Block = 19;

    public void Write(WireWriter writer)
    {
        writer.Int(1).Int(Block).Short(Month.Year).Byte(Month.Month).Short(Places.Count);
        foreach (var (dungeon, places) in Places)
        {
            writer.Int(dungeon).Byte(places.Count);
            foreach (ChestPlace place in places)
                writer.Long(place.CharacterId).Byte(place.Stasis);
        }
    }
}

/// <summary>A character takes one of those places, that was worth less before.</summary>
public readonly record struct ChestGain(long CharacterId, int Before, int Stasis);

/// <summary>The notice of the chests that a run has given; the client works out how many by itself.</summary>
public sealed record DungeonChestsWon(int Dungeon, IReadOnlyList<ChestGain> Gains) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Dungeon).Byte(Gains.Count);
        foreach (ChestGain gain in Gains)
            writer.Long(gain.CharacterId).Int(gain.Before).Int(gain.Stasis);
    }
}

public sealed record ProgrestBar(int Dungeon, long Score) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Dungeon).Long(Score);
}

public readonly record struct ProgrestRequest(LadderTime Time, int Dungeon)
{
    public static ProgrestRequest Read(WireReader body) => new((LadderTime)body.Byte(), body.Int());
}

public readonly record struct LadderPageRequest(LadderTime Time, int Dungeon, int Start)
{
    public static LadderPageRequest Read(WireReader body) => new((LadderTime)body.Byte(), body.Int(), body.Int());
}

public readonly record struct GuildLadderRequest(LadderTime Time, long GuildId, int Dungeon)
{
    public static GuildLadderRequest Read(WireReader body) => new((LadderTime)body.Byte(), body.Long(), body.Int());
}

public readonly record struct LadderSearchRequest(LadderTime Time, int Dungeon, string Name)
{
    public static LadderSearchRequest Read(WireReader body) => new((LadderTime)body.Byte(), body.Int(), Encoding.UTF8.GetString(body.Block()));
}
