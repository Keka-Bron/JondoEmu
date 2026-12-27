using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Prizes;

namespace Jondo.Wakfu.Server.Ladders;

/// <summary>Settles completed UTC seasons on the character's next visit, including missed months.</summary>
internal sealed class SeasonRewards(IWakfuFeats feats, IWakfuPrizes prizes)
{
    // Dungeon ids (text family 137) paired with usable reward chests (item action 28).
    // No generic substitute for ultimate bosses or variants with an unknown chest.
    internal static readonly IReadOnlyDictionary<int, int> Chests = new Dictionary<int, int>
    {
        [3] = 30129, [4] = 30128, [5] = 30130, [6] = 30130, [8] = 30068, [9] = 30073,
        [10] = 30074, [11] = 30066, [12] = 30049, [13] = 30060, [25] = 30040, [26] = 30037,
        [27] = 30033, [34] = 30046, [41] = 30045, [46] = 30056, [47] = 30055, [48] = 30057,
        [49] = 30059, [53] = 30071, [57] = 30131, [62] = 30067, [63] = 30072, [65] = 30034,
        [67] = 30082, [68] = 30061, [69] = 30069, [72] = 30088, [73] = 30080, [74] = 30089,
        [79] = 30065, [80] = 30044, [81] = 30043, [82] = 30076, [83] = 30075, [84] = 30084,
        [85] = 30083, [86] = 30090, [87] = 30091, [88] = 30051, [89] = 30036, [90] = 30032,
        [95] = 30094, [96] = 30095, [99] = 30050, [100] = 30132, [101] = 30058, [104] = 30104,
        [106] = 30103, [109] = 30102, [110] = 30101, [111] = 30133, [115] = 30087, [117] = 30134,
        [121] = 30096, [122] = 30062, [123] = 30077, [124] = 30085, [125] = 30035, [126] = 30107,
        [127] = 30108, [128] = 30110, [129] = 30109, [131] = 30134, [133] = 30041, [134] = 30111,
        [136] = 30039, [137] = 30038, [138] = 30070, [139] = 30097, [140] = 30048, [141] = 30047,
        [142] = 30078, [143] = 30079, [144] = 30098, [145] = 30053, [146] = 30052, [147] = 30054,
        [148] = 30086, [149] = 30099, [150] = 30064, [151] = 30063, [152] = 30092, [153] = 30100,
        [154] = 30093, [155] = 30105, [156] = 30113, [157] = 30112, [158] = 30106, [159] = 30114,
        [160] = 30119, [161] = 30118, [162] = 30117, [163] = 30116, [164] = 30115, [165] = 30122,
        [166] = 30120, [167] = 30121, [176] = 30123, [177] = 30124, [178] = 30125, [179] = 30126,
        [180] = 30127, [181] = 30135, [184] = 30811, [185] = 30820, [186] = 30821, [187] = 30822,
        [188] = 30823, [189] = 30937, [192] = 31452, [193] = 31451, [194] = 31507, [196] = 31574,
        [197] = 32320, [198] = 32468, [199] = 32469, [200] = 32470, [201] = 32471, [202] = 32418,
        [203] = 32624, [226] = 33597, [227] = 33596,
    };

    private readonly Dictionary<int, (int Chest, double Worth)> _catalog = [];

    public void Load(string folder, ItemBook book)
    {
        var values = book.Items.Values.Where(item => item.BreaksInto == Item.Shard && item.Rarity == Item.Legendary && item.Worth > 0)
            .GroupBy(item => item.Level).ToDictionary(group => group.Key, group => group.GroupBy(item => item.Worth).MaxBy(same => same.Count())!.Key);
        foreach (var dungeon in Dungeon.All(folder).Values.Where(dungeon => dungeon.HasStasis))
        {
            int chest = Chests.GetValueOrDefault(dungeon.Id);
            if (book.Items.GetValueOrDefault(chest)?.Actions.Any(action => action.Kind == 28) != true)
                chest = 0;
            if (chest > 0)
                _catalog[dungeon.Id] = (chest, values.GetValueOrDefault(dungeon.HighestLevel));
        }
    }

    internal static IEnumerable<(long Character, int Rank, int Stasis)> Standings(IEnumerable<DungeonFeat> ordered)
    {
        HashSet<long> seen = [];
        int rank = 0;
        foreach (var feat in ordered)
        {
            var members = feat.Members.Where(member => seen.Add(member.Character)).ToArray();
            if (members.Length == 0)
                continue;
            if (++rank > 200)
                yield break;
            foreach (var member in members)
                yield return (member.Character, rank, feat.Stasis);
        }
    }

    internal static List<(int Item, int Quantity)> Award(int chest, double worth, int stasis, int rank)
    {
        List<(int, int)> result = [];
        if (rank is < 1 or > 200 || stasis is < 1 or > 10)
            return result;
        if (chest > 0)
            result.Add((chest, stasis));
        int count = rank switch { 1 => 10, 2 => 6, 3 => 3, _ => 0 };
        int shards = (int)Math.Round(worth * count, MidpointRounding.AwayFromZero);
        if (shards > 0)
            result.Add((Item.Shard, shards));
        return result;
    }

    public bool Settle(long character, DateTimeOffset month)
    {
        if (_catalog.Count == 0)
            return false;
        bool added = false;
        foreach (var (dungeon, start) in feats.Unpaid(character, month))
        {
            if (!_catalog.TryGetValue(dungeon, out var reward))
                continue;
            var best = Standings(feats.Of(dungeon, start, start.AddMonths(1))).FirstOrDefault(row => row.Character == character);
            var items = Award(reward.Chest, reward.Worth, best.Stasis, best.Rank);
            if (items.Count > 0)
                added |= prizes.GrantSeason(new Prize(0, character, PrizeOrigin.DungeonLadder, dungeon, items), start);
        }
        return added;
    }
}
