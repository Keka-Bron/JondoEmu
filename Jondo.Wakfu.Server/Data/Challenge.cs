using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Jondo.Wakfu.Server.Data;

public enum ChallengeKind
{
    /// <summary>One strong monster comes, and there is nothing else to it.</summary>
    Archmonster = 4,

    /// <summary>Things or creatures to do something to.</summary>
    Touch = 5,
    Beat = 6,
    Hordes = 7,
    Invasion = 8,
}

/// <summary>Whom a challenge is against.</summary>
public enum Rivalry
{
    None = 0,
    Solo = 1,

    /// <summary>Whoever is first wins it.</summary>
    Race = 2,

    /// <summary>Whoever does most.</summary>
    Competitive = 3,

    /// <summary>All of them together.</summary>
    Collaborative = 4,
}

/// <summary>What a challenge gives.</summary>
/// <param name="Rank">To whom of those who compete, from 0; the last one is for all the others.</param>
/// <param name="Citizenship">What it counts for as a citizen, when the territory is of its nation.</param>
public sealed record ChallengeReward(int Rank, int Item, int Quantity, int Experience, int Kamas, int Citizenship);

/// <summary>One of the challenges that come up in the territories of the world.</summary>
/// <param name="Steps">The steps of it that the client shows.</param>
/// <param name="Variables">Its counts, by the names the client knows them by.</param>
public sealed record Challenge(int Id, ChallengeKind Kind, Rivalry Rivalry, TimeSpan Lasts, IReadOnlyList<int> Steps, IReadOnlyList<string> Variables, IReadOnlyList<ChallengeReward> Rewards)
{
    private const int KeptAs = 62, HeadSize = 10;

    private IReadOnlyDictionary<string, int> Numbers { get; init; } = new Dictionary<string, int>();

    /// <summary>A number of its own, by the client's name for it.</summary>
    public int Of(string name) => Numbers.GetValueOrDefault(name);

    public int MinLevel => Of("challengeLevelMin");
    public int MaxLevel => Of("challengeLevelMax") is > 0 and var most ? most : int.MaxValue;

    /// <summary>How many players it takes to open a time rift, in the events that have them; 0 in all the others.</summary>
    public int PlayersForRift => Of("nbplayerforportalactivation");

    /// <summary>
    /// Whether it is an event with time rifts, and the client says who comes: it does not of the one of the Stasis Dimension (-2105), that cannot be held.
    /// It begins when the players have filled an offering.
    /// </summary>
    public bool HasRifts => PlayersForRift > 0 && Of("bossbreedid") > 0;

    /// <summary>The monsters it says; none when it only has the number of a group.</summary>
    public IReadOnlyList<int> Breeds => [.. Enumerable.Range(1, 6).Select(index => Of($"breedId{index}")).Where(breed => breed > 0)];

    public static IReadOnlyDictionary<int, Challenge> All(string clientFolder)
    {
        string folder = Path.Combine(clientFolder, "contents", "bdata");
        if (!File.Exists(Path.Combine(folder, "indexes.bdat")))
            return new Dictionary<int, Challenge>();
        byte[] data = File.ReadAllBytes(Path.Combine(folder, "data.bdat"));
        var index = new Reader(File.ReadAllBytes(Path.Combine(folder, "indexes.bdat")));
        Dictionary<int, Challenge> all = [];
        while (!index.Ended)
        {
            int kind = index.Int();
            string key = index.Name();
            index.Name();
            int at = (int)index.Long();
            if (kind != KeptAs || key != "id")
                continue;
            int size = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at + HeadSize - sizeof(int)));
            Challenge challenge = Read(new Reader(data.AsSpan(at + HeadSize, size).ToArray()));
            all[challenge.Id] = challenge;
        }

        return all;
    }

    /// <summary>Which challenges come up together, and when each one can.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<(int Challenge, string When)>> Lists(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.ChallengeList).Rows(row => (Id: row.Int(), Of: row.Many(() => (row.Int(), row.Text()))), whole: true)
            .ToDictionary(list => list.Id, list => (IReadOnlyList<(int, string)>)list.Of);

    private sealed record Groups(IReadOnlyDictionary<int, IReadOnlyList<int>>? groups);

    /// <summary>Whom the groups are of that the client only has a number for.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<int>> GroupsIn(string contentFolder)
    {
        string file = Path.Combine(contentFolder, "challenges.json");
        return (File.Exists(file) ? JsonSerializer.Deserialize<Groups>(File.ReadAllText(file), JsonSerializerOptions.Web)?.groups : null) ?? new Dictionary<int, IReadOnlyList<int>>();
    }

    private static Challenge Read(Reader row)
    {
        int id = row.Int();
        (int kind, int rivalry) = (row.Byte(), row.Byte());
        row.Skip(3);
        int seconds = row.Short();
        row.Skip(2 + 2 + 8);                             // how many take part, and until when it is good
        string numbers = row.Text();
        string[] variables = [.. Enumerable.Range(0, row.Int()).Select(_ => row.Text().Trim('\''))];
        row.Text();
        row.Text();
        List<int> steps = [];
        for (int left = row.Int(); left > 0; left--)
        {
            var step = new Reader(row.Block());
            int number = step.Int();
            if (step.Byte() == 1)
                steps.Add(number);
        }

        List<ChallengeReward> rewards = [];
        for (int left = row.Int(); left > 0; left--)
        {
            var reward = new Reader(row.Block());
            reward.Int();
            int rank = reward.Byte();
            reward.Int();
            reward.Text();
            reward.Byte();
            rewards.Add(new ChallengeReward(rank, reward.Int(), reward.Short(), reward.Int(), reward.Int(), reward.Int()));
        }

        return new Challenge(id, (ChallengeKind)kind, (Rivalry)rivalry, TimeSpan.FromSeconds(seconds), steps, variables, [.. rewards.OrderBy(reward => reward.Rank)])
        {
            // name|which|value|how much, and a wave between each two of them
            Numbers = numbers.Split('~').Select(each => each.Split('|')).Where(each => each.Length == 4 && int.TryParse(each[3], CultureInfo.InvariantCulture, out _))
                .ToDictionary(each => each[1], each => int.Parse(each[3], CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase),
        };
    }

    /// <summary>The older way the client keeps things in.</summary>
    private sealed class Reader(byte[] data)
    {
        private int _at;

        public bool Ended => _at >= data.Length;
        public int Byte() => data[_at++];
        public void Skip(int bytes) => _at += bytes;

        public int Short()
        {
            _at += sizeof(short);
            return BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(_at - sizeof(short)));
        }

        public int Int()
        {
            _at += sizeof(int);
            return BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(_at - sizeof(int)));
        }

        public long Long()
        {
            _at += sizeof(long);
            return BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(_at - sizeof(long)));
        }

        public byte[] Block()
        {
            int size = Int();
            _at += size;
            return data[(_at - size).._at];
        }

        public string Text() => Encoding.UTF8.GetString(Block());

        public string Name()
        {
            int size = Short();
            _at += size;
            return Encoding.UTF8.GetString(data, _at - size, size);
        }
    }
}
