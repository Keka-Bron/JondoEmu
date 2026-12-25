using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a won fight lets its winners catch: the souls of the whole group in an empty soul stone, and a wild mount in
/// a net. Both ask for the state of their spell when the fight ends, and for the stone or the net in the hand.
/// </summary>
internal static class Dofus2Captures
{
    /// <summary>The states the two spells give (Capture of souls 413, Taming of mounts 414).</summary>
    public const int SoulSeeker = 2, Tamer = 10;

    public const int Net = 597, FullStone = 7010, GuardianStone = 10417, ArchmonsterStone = 10418, FullStoneType = 85;
    public const int SoulEffect = 623, PowerEffect = 705;

    /// <summary>MapPositions capabilities: souls may be caught there, and called there (the two arenas).</summary>
    private const int AllowCapture = 128, AllowCall = 256;

    private const int GiantKralove = 423, KraloveStone = 9718, HandSlot = 1, ArchmonsterRace = 78, GradesPerMonster = 16;

    /// <summary>The players tell of about one wild mount in ten with the simple net.</summary>
    internal const int NetChance = 10;

    /// <summary>How long a group called out of a stone waits for its caller alone.</summary>
    internal static readonly TimeSpan OwnersTime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The empty stones: the highest level each takes and its chance in a hundred. 2.7.6 does not have them; they are
    /// those of the 3.6 stones (effect 705), and by the names for the sizes 3.6 no longer has.
    /// </summary>
    private static readonly Dictionary<int, (int Power, int Chance)> Stones = new()
    {
        [6987] = (50, 25), [7007] = (50, 50), [7332] = (50, 75), [9686] = (50, 100),
        [7004] = (100, 25), [7008] = (100, 50), [7333] = (100, 75), [9687] = (100, 100),
        [7005] = (150, 25), [7009] = (150, 50), [7334] = (150, 75), [9688] = (150, 100),
        [7006] = (200, 25), [7331] = (200, 50), [7335] = (200, 75), [9689] = (190, 100),
        [7336] = (500, 25), [7337] = (500, 50), [7338] = (500, 75), [9690] = (1000, 100),
        [9474] = (2000, 25), [9475] = (2000, 50), [9476] = (2000, 75), [KraloveStone] = (2000, 100),
    };

    /// <summary>What the next copy of an item given to a character carries: it is made after the end screen named it.</summary>
    private static readonly ConcurrentDictionary<(long Character, int Gid), List<(int, int)>> Waiting = new();

    public static (int Power, int Chance)? StoneOf(int gid) => Stones.TryGetValue(gid, out var stone) ? stone : null;

    public static bool MayCapture(long map) => Dofus2Maps.Allows(map, AllowCapture);

    public static bool MayCall(long map) => Dofus2Maps.Allows(map, AllowCall);

    /// <summary>Whether a stone takes a group: strong enough for the highest, and the giant kralove only in its own.</summary>
    internal static bool Takes(int stone, IReadOnlyList<(int Monster, int Grade)> souls)
    {
        if (StoneOf(stone) is not { } about || souls.Count == 0) return false;
        if (souls.Any(s => s.Monster == GiantKralove)) return stone == KraloveStone;
        return stone != KraloveStone && souls.All(s => LevelOf(s) <= about.Power);
    }

    private static int LevelOf((int Monster, int Grade) soul) =>
        Dofus2Monsters.Kind(soul.Monster) is { } kind ? Dofus2Monsters.GradeOf(kind, soul.Grade).Level : int.MaxValue;

    /// <summary>The full stone a group fills: one name for guardians' groups, one for archmonsters', one for the rest.</summary>
    internal static int FullStoneFor(IReadOnlyList<(int Monster, int Grade)> souls)
    {
        var kinds = souls.Select(s => Dofus2Monsters.Kind(s.Monster)).OfType<Dofus2MonsterKind>().ToList();
        return kinds.Any(k => k.Race == ArchmonsterRace) ? ArchmonsterStone : kinds.Any(k => k.Boss) ? GuardianStone : FullStone;
    }

    // ----- the end of a fight ---------------------------------------------------------------------------------

    /// <summary>A winner still standing, with the states of the two spells it has on.</summary>
    internal sealed record Hunter(Dofus2Player Player, bool SeeksSouls, bool TamesMounts, Dictionary<int, int> Loot, bool There = true);

    /// <summary>
    /// Every hunter tries in turn, and one capture of each kind is all a fight gives. The catch goes with the loot, so
    /// the end screen shows it; the stone or the net is spent by it, and stays when it fails.
    /// </summary>
    public static async Task SettleAsync(long map, IEnumerable<Hunter> winners, IReadOnlyList<(int Monster, int Grade)> beaten,
        bool called, Random dice)
    {
        bool souls = !called && MayCapture(map), mounts = !called;
        foreach (var hunter in winners.ToList())
        {
            if (hunter.Player.Inventory.FirstOrDefault(i => i.Position == HandSlot) is not { } held) continue;
            if (souls && hunter.SeeksSouls && Takes(held.Gid, beaten) && dice.Next(100) < StoneOf(held.Gid)!.Value.Chance)
            {
                souls = false;
                var full = beaten.Select(b => (SoulEffect, b.Monster * GradesPerMonster + b.Grade)).ToList();
                await CatchAsync(hunter, held, FullStoneFor(beaten), () => full);
            }
            else if (mounts && hunter.TamesMounts && held.Gid == Net && WildOf(beaten) is { } wild
                     && Dofus2MountStore.Equipped(hunter.Player.Character.Id) is null && dice.Next(100) < NetChance)
            {
                mounts = false;
                await CatchAsync(hunter, held, wild.WildCertificate, () =>
                    [(Dofus2MountItems.MountEffect, (int)Dofus2MountItems.CreateFor(hunter.Player.Character.Id, wild.Certificate, wild: true).Id)]);
            }
        }
    }

    /// <summary>The mount one of the beaten monsters is, when it is a wild one with a certificate for it.</summary>
    internal static MountModel? WildOf(IEnumerable<(int Monster, int Grade)> beaten) => beaten
        .Select(b => Breeding.RideOfWild(b.Monster)).OfType<Breeding.Ride>()
        .Select(r => Dofus2EstateData.Mounts.GetValueOrDefault(r.Id)).FirstOrDefault(m => m is { WildCertificate: > 0 });

    private static async Task CatchAsync(Hunter hunter, Dofus2Item held, int caught, Func<List<(int, int)>> effects)
    {
        var messages = new List<NetworkMessage>();
        Waiting[(hunter.Player.Character.Id, caught)] = Dofus2Ledger.Together(() =>
        {
            Dofus2Inventory.Take(hunter.Player, held, 1, messages);
            return effects();
        }, hunter.Player);
        hunter.Loot[caught] = 1;
        if (hunter.There) await hunter.Player.Connection.SendAsync([.. messages]);
        Dofus2Log.Info("fight", $"character {hunter.Player.Character.Id} catches {caught} with {held.Gid}");
    }

    /// <summary>Puts in a new item what was caught for it; false when nothing was.</summary>
    public static bool Fill(long character, int gid, List<(int EffectId, int Value)> effects)
    {
        if (!Waiting.TryRemove((character, gid), out var caught)) return false;
        effects.AddRange(caught);
        return true;
    }

    // ----- full stones ----------------------------------------------------------------------------------------

    /// <summary>The souls of a full stone, as lines that call monsters.</summary>
    public static List<Dofus2EffectLine> SoulsIn(Dofus2Item item) => item.Effects.Where(e => e.EffectId == SoulEffect)
        .Select(e => new Dofus2EffectLine(Dofus2ItemUseEffects.SoulStone, e.Value % GradesPerMonster, 0, e.Value / GradesPerMonster)).ToList();

    /// <summary>A soul as the client reads it: the monster in the third number, its grade in the first.</summary>
    public static ObjectEffect Soul(int value) => new ObjectEffectDice
        { ActionId = SoulEffect, DiceNum = (uint)(value % GradesPerMonster), DiceSide = 0, DiceConst = (uint)(value / GradesPerMonster) };

    /// <summary>What an empty stone says of itself.</summary>
    public static ObjectEffect? PowerOf(int gid) => StoneOf(gid) is not { } stone ? null
        : new ObjectEffectDice { ActionId = PowerEffect, DiceNum = (uint)stone.Chance, DiceSide = 0, DiceConst = (uint)stone.Power };
}
