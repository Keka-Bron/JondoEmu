using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Prizes;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Ladders;

/// <summary>
/// What the runs in competition give. The chests of a dungeon come as soon as it is done and go by the best runs of the
/// account in the month, one of each character at most; the shards are for the podium, when the month is over.
/// </summary>
internal sealed class SeasonRewards(IWakfuFeats feats, IWakfuPrizes prizes)
{
    /// <summary>
    /// How many runs count for an account that has the Booster, and one without it (options 3051 and 3050 of the client).
    /// Everybody has it here: the server tells every character with subscription 107, the one that gives heroes and Zinit,
    /// and the client opens the three places by that same number.
    /// </summary>
    internal const int WithBooster = 3, WithoutBooster = 1;

    /// <summary>The last of those that the client crowns; teams are placed by how many players go before them.</summary>
    private const int Podium = 13;

    private readonly Dictionary<(int Dungeon, int Stasis), (int Chest, int Quantity)> _chests = [];
    private readonly Dictionary<int, double> _worth = [];

    public void Load(string folder, ItemBook book)
    {
        foreach (var (dungeon, stasis, chest, quantity) in GameTable.Open(folder, TableId.DungeonLadderReward).Rows(ReadReward, whole: true))
            if (book.Items.ContainsKey(chest))
                _chests[(dungeon, stasis)] = (chest, quantity);
        var values = book.Items.Values.Where(item => item.BreaksInto == Item.Shard && item.Rarity == Item.Legendary && item.Worth > 0)
            .GroupBy(item => item.Level).ToDictionary(group => group.Key, group => group.GroupBy(item => item.Worth).MaxBy(same => same.Count())!.Key);
        foreach (var dungeon in Dungeon.All(folder).Values.Where(dungeon => dungeon.HasStasis && _chests.ContainsKey((dungeon.Id, 1))))
            _worth[dungeon.Id] = values.GetValueOrDefault(dungeon.HighestLevel);
    }

    private static (int Dungeon, int Stasis, int Chest, int Quantity) ReadReward(RowReader row)
    {
        row.Int();
        return (row.Int(), row.Short(), row.Int(), row.Int());
    }

    /// <summary>All the chests that a place in a dungeon is worth.</summary>
    internal (int Chest, int Quantity) ChestsOf(int dungeon, int stasis) => _chests.GetValueOrDefault((dungeon, stasis));

    /// <summary>
    /// Some characters of an account take their places with a run, as the client works it out: one that has a place betters
    /// it, and any other takes the one that is worth least, if it is worth less.
    /// </summary>
    internal static List<ChestGain> Take(List<ChestPlace> places, IEnumerable<long> characters, int stasis, int open = WithBooster)
    {
        while (places.Count < open)
            places.Add(default);
        List<ChestGain> gains = [];
        foreach (long character in characters)
        {
            int at = places.FindIndex(0, open, place => place.CharacterId == character);
            if (at < 0)
                at = Enumerable.Range(0, open).MinBy(each => places[each].Stasis);
            if (places[at].Stasis >= stasis)
                continue;
            gains.Add(new ChestGain(character, places[at].Stasis, stasis));
            places[at] = new ChestPlace(character, stasis);
        }

        places.Sort((one, other) => one.Stasis != other.Stasis ? other.Stasis.CompareTo(one.Stasis) : one.CharacterId.CompareTo(other.CharacterId));
        return gains;
    }

    private static IEnumerable<long> Of(DungeonFeat feat, long account) => feat.Members.Where(member => member.Account == account).Select(member => member.Character);

    /// <summary>The places that an account has in the dungeons of a month.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<ChestPlace>> PlacesOf(long account, DateOnly month) =>
        InMonth(account, month).GroupBy(feat => feat.Dungeon).ToDictionary(group => group.Key, group =>
        {
            List<ChestPlace> places = [];
            foreach (DungeonFeat feat in group)
                Take(places, Of(feat, account), feat.Stasis);
            return (IReadOnlyList<ChestPlace>)places;
        });

    private IReadOnlyList<DungeonFeat> InMonth(long account, DateOnly month) =>
        feats.OfAccount(account, GameCalendar.StartOf(month), GameCalendar.StartOf(month.AddMonths(1)));

    /// <summary>
    /// Counts the runs of an account that have not been counted, and keeps for each character the chests it has got. A run
    /// is marked together with its prizes, so that it gives them once whatever happens in between.
    /// </summary>
    public IReadOnlyList<(int Dungeon, IReadOnlyList<ChestGain> Gains, IReadOnlyList<Prize> Prizes)> Open(long account)
    {
        List<(int, IReadOnlyList<ChestGain>, IReadOnlyList<Prize>)> opened = [];
        if (_chests.Count == 0)
            return opened;
        foreach (var fresh in feats.Uncounted(account).GroupBy(feat => (feat.Dungeon, Month: GameCalendar.Month(feat.At))))
        {
            HashSet<long> pending = [.. fresh.Select(feat => feat.Id)];
            List<ChestPlace> places = [];
            foreach (DungeonFeat feat in InMonth(account, fresh.Key.Month).Where(feat => feat.Dungeon == fresh.Key.Dungeon))
            {
                List<ChestGain> gains = Take(places, Of(feat, account), feat.Stasis);
                if (!pending.Contains(feat.Id))
                    continue;
                // Before this rule each character was given its chests when the month was over.
                bool paid = Of(feat, account).Any(character => prizes.HasSeason(character, feat.Dungeon, fresh.Key.Month));
                var (chest, all) = ChestsOf(feat.Dungeon, feat.Stasis);
                Prize[] won = paid || all == 0 ? [] : [.. gains.Select(gain => (gain.CharacterId, More: all - ChestsOf(feat.Dungeon, gain.Before).Quantity)).Where(each => each.More > 0)
                    .Select(each => new Prize(0, each.CharacterId, PrizeOrigin.DungeonLadder, feat.Dungeon, [(chest, each.More)]))];
                if (prizes.GrantChests(feat.Id, account, won) is { Count: > 0 } kept)
                    opened.Add((feat.Dungeon, gains, kept));
            }
        }

        return opened;
    }

    /// <summary>The characters of a ladder with how many go before the team of each; those too far for a prize are left out.</summary>
    internal static IEnumerable<(long Character, int Before)> Standings(IEnumerable<DungeonFeat> ordered)
    {
        HashSet<long> seen = [];
        foreach (var feat in ordered)
        {
            int before = seen.Count;
            if (before >= Podium)
                yield break;
            foreach (var member in feat.Members.Where(member => seen.Add(member.Character)).ToArray())
                yield return (member.Character, before);
        }
    }

    /// <summary>The shards of the podium, by the places of the client.</summary>
    internal static int Shards(double worth, int before) =>
        (int)Math.Round(worth * (before switch { < 1 => 10, < 7 => 6, < Podium => 3, _ => 0 }), MidpointRounding.AwayFromZero);

    /// <summary>Gives a character its shards of the months that are over.</summary>
    /// <returns>Whether there were any.</returns>
    public bool Settle(long character, DateTimeOffset now)
    {
        if (_worth.Count == 0)
            return false;
        bool added = false;
        foreach (var (dungeon, month) in feats.Unpaid(character, now))
        {
            if (!_worth.TryGetValue(dungeon, out double worth))
                continue;
            var place = Standings(feats.Of(dungeon, GameCalendar.StartOf(month), GameCalendar.StartOf(month.AddMonths(1))))
                .Where(row => row.Character == character).Select(row => (int?)row.Before).FirstOrDefault();
            int shards = place is { } before ? Shards(worth, before) : 0;
            added |= prizes.GrantSeason(new Prize(0, character, PrizeOrigin.DungeonLadder, dungeon, shards > 0 ? [(Item.Shard, shards)] : []), month) && shards > 0;
        }

        return added;
    }
}
