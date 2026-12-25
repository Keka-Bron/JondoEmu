using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Handlers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The rules of the 2.07 guilds: levels, rights, ranks, members, and what collectors cost and become.</summary>
internal static class Dofus2GuildRules
{
    // ----- levels ---------------------------------------------------------------------------------------------

    /// <summary>A guild's level asks for ten times the experience a character's does.</summary>
    private const int CurveScale = 10;

    public static long Floor(int level) => Dofus2Experience.Floor(level) * CurveScale;
    public static long NextFloor(int level) => Dofus2Experience.NextFloor(level) * CurveScale;
    public static int LevelFor(long experience) => Dofus2Experience.LevelFor(experience / CurveScale);

    /// <summary>What a level gives to spend on the collectors.</summary>
    public const int PointsPerLevel = 5;

    public static int MaxMembers(int level) => 40 + level;

    /// <summary>What part of the experience given reaches the guild, by how far the giver is above its level.</summary>
    private static readonly (int Gap, double Percent)[] GivenShare =
        [(70, 1), (60, 1.5), (50, 2), (40, 3), (30, 4), (20, 6), (10, 8)];

    public static long Reaches(long given, int giverLevel, int guildLevel)
    {
        int gap = giverLevel - guildLevel;
        double percent = GivenShare.Where(s => gap > s.Gap).Select(s => s.Percent).DefaultIfEmpty(10).First();
        return (long)(given * percent / 100);
    }

    /// <summary>Adds to the guild's experience; returns the levels gained, whose points it has got.</summary>
    public static int Gain(Dofus2Guild guild, long experience)
    {
        int before = guild.Level;
        guild.Experience = Math.Min(guild.Experience + Math.Max(0, experience), Floor(Dofus2Experience.MaxLevel));
        int gained = guild.Level - before;
        guild.BoostPoints += gained * PointsPerLevel;
        return gained;
    }

    // ----- rights and ranks (GuildWrapper.as, RankNames.d2o) ---------------------------------------------------

    public const uint Boss = 1, ManageBoosts = 2, ManageRights = 4, Invite = 8, Ban = 0x10, ManageAllShares = 0x20, ManageRanks = 0x40,
        HireCollector = 0x80, ManageOwnShare = 0x100, Collect = 0x200, ManageLightRights = 0x400, UsePaddocks = 0x1000, OrganizePaddocks = 0x2000,
        TakeOthersMounts = 0x4000, PrioritizeDefence = 0x8000, CollectOwn = 0x10000;

    private const uint Known = 0x1F7FF;
    public const uint AllButBoss = Known & ~Boss;

    /// <summary>The leader and who manages the rights hold them all, except being the leader.</summary>
    public static bool Has(uint rights, uint right) =>
        (rights & right) != 0 || right != Boss && (rights & (Boss | ManageRights)) != 0;

    public const int LeaderRank = 1, SecondRank = 2, NoviceRank = 0;
    private static Dictionary<int, int> _ranks = [];
    private static HashSet<int> _symbols = [], _backgrounds = [];
    private static int[] _firstNames = [1], _lastNames = [1];

    public static int OrderOf(int rank) => _ranks.GetValueOrDefault(rank, int.MaxValue);
    public static bool IsRank(int rank) => _ranks.ContainsKey(rank);

    /// <summary>The ranks, shields and collectors' names the client knows. Called again it does nothing.</summary>
    public static void Open(string clientFolder)
    {
        if (_ranks.Count > 0) return;
        IEnumerable<IReadOnlyDictionary<string, object?>> Rows(string file) =>
            D2oFile.Open(Path.Combine(clientFolder, "data", "common", file + ".d2o")).ReadAll().Select(r => (IReadOnlyDictionary<string, object?>)r);
        int[] Ids(string file) => Rows(file).Select(r => Convert.ToInt32(r["id"])).ToArray();
        _symbols = [.. Ids("EmblemSymbols")];
        _backgrounds = [.. Ids("EmblemBackgrounds")];
        _firstNames = Ids("TaxCollectorFirstnames");
        _lastNames = Ids("TaxCollectorNames");
        _ranks = Rows("RankNames").ToDictionary(r => Convert.ToInt32(r["id"]), r => Convert.ToInt32(r["order"]));
    }

    /// <summary>What a member's window may set: the asked rank, rights and share, cut to what the asker may change.</summary>
    public static (int Rank, uint Rights, int Percent, bool HandOver) Change(Dofus2GuildMember asker, Dofus2GuildMember target,
        int rank, uint rights, int percent)
    {
        bool self = asker.CharacterId == target.CharacterId;
        bool leader = asker.Rank == LeaderRank;
        int newPercent = asker.May(ManageAllShares) || self && asker.May(ManageOwnShare) ? Math.Clamp(percent, 0, MaxShare) : target.ExperiencePercent;
        // Nobody touches the leader's rank or rights, the leader included: handing over is naming another.
        if (target.Rank == LeaderRank) return (target.Rank, target.Rights, newPercent, false);
        if (leader && rank == LeaderRank) return (LeaderRank, Boss, newPercent, true);
        int newRank = asker.May(ManageRanks) && rank != LeaderRank && IsRank(rank) ? rank : target.Rank;
        uint newRights = target.Rights;
        rights &= AllButBoss;
        if (leader) newRights = rights;
        else if (asker.May(ManageRights)) newRights = rights & ~ManageRights | target.Rights & ManageRights;
        else if (asker.May(ManageLightRights))
        {
            uint own = asker.Rights & ~(Boss | ManageRights | ManageLightRights);
            newRights = target.Rights & ~own | rights & own;
        }
        return (newRank, newRights, newPercent, false);
    }

    public const int MaxShare = 90;

    // ----- creation -------------------------------------------------------------------------------------------

    public const uint Ok = 1, NameInvalid = 2, AlreadyInGuild = 3, NameTaken = 4, EmblemTaken = 5, Left = 6, Cancelled = 7, Unmet = 8, EmblemInvalid = 9;

    public static bool IsName(string name) => GuildHandler.IsValidGuildName(name) && name.Trim() == name && name.Any(char.IsLetter);

    public static bool IsEmblem(GuildEmblem e) => _symbols.Contains(e.SymbolShape) && _backgrounds.Contains(e.BackgroundShape)
        && e.SymbolColor is >= 0 and <= 0xFFFFFF && e.BackgroundColor is >= 0 and <= 0xFFFFFF;

    /// <summary>What the creator's answer is worth; <paramref name="guildId"/> is the guild that changes, 0 for a new one.</summary>
    public static uint Check(string? name, GuildEmblem? emblem, long guildId = 0)
    {
        if (name is not null && !IsName(name)) return NameInvalid;
        if (emblem is not null && !IsEmblem(emblem)) return EmblemInvalid;
        if (name is not null && Dofus2GuildStore.NameTaken(name, guildId)) return NameTaken;
        if (emblem is not null && Dofus2GuildStore.EmblemTaken(emblem, guildId)) return EmblemTaken;
        return Ok;
    }

    // ----- collectors -----------------------------------------------------------------------------------------

    public const int StartPods = 1000, StartProspecting = 100;
    public const int FirstSpell = 451, LastSpell = 462, MaxSpellLevel = 5, SpellCost = 5;
    private const int MaxPods = 5000, MaxProspecting = 500, MaxWisdom = 400, MostCollectors = 50, CollectorCost = 10, PodsStep = 20;

    public static int HireCost(int level) => 1000 + 100 * level;
    public static int CollectorLife(int level) => 100 * level;

    /// <summary>The wait before the guild may have another collector in the same territory.</summary>
    public static TimeSpan HireDelay(int level) => TimeSpan.FromMinutes(10 * level);

    public static (int First, int Last) Names() =>
        (_firstNames[Random.Shared.Next(_firstNames.Length)], _lastNames[Random.Shared.Next(_lastNames.Length)]);

    /// <summary>Spends the points on a characteristic (pods 0, prospecting 1, wisdom 2, collectors 3); false when it cannot.</summary>
    public static bool Upgrade(Dofus2Guild g, int target)
    {
        int cost = target == 3 ? CollectorCost : 1;
        if (g.BoostPoints < cost) return false;
        switch (target)
        {
            case 0 when g.Pods < MaxPods: g.Pods = Math.Min(MaxPods, g.Pods + PodsStep); break;
            case 1 when g.Prospecting < MaxProspecting: g.Prospecting++; break;
            case 2 when g.Wisdom < MaxWisdom: g.Wisdom++; break;
            case 3 when g.MaxCollectors < MostCollectors: g.MaxCollectors++; break;
            default: return false;
        }
        g.BoostPoints -= cost;
        return true;
    }

    public static bool UpgradeSpell(Dofus2Guild g, int spell)
    {
        int level = g.Spells.GetValueOrDefault(spell);
        if (spell is < FirstSpell or > LastSpell || level >= MaxSpellLevel || g.BoostPoints < SpellCost) return false;
        g.Spells[spell] = level + 1;
        g.BoostPoints -= SpellCost;
        return true;
    }

    // ----- the forget potions (their item texts) ---------------------------------------------------------------

    private const int FirstForgetPotion = 7314;

    /// <summary>The potions that make collectors forget: 7314-7325 a spell each, 7326-7329 a characteristic each.</summary>
    public static bool IsForgetPotion(int gid) => gid is >= FirstForgetPotion and <= 7329;

    /// <summary>Undoes one step of what the potion names and gives its points back; false when there is nothing to undo.</summary>
    public static bool Forget(Dofus2Guild g, int gid)
    {
        int spell = FirstSpell + gid - FirstForgetPotion;
        if (spell <= LastSpell)
        {
            int level = g.Spells.GetValueOrDefault(spell);
            if (level == 0) return false;
            if (level == 1) g.Spells.Remove(spell); else g.Spells[spell] = level - 1;
            g.BoostPoints += SpellCost;
            return true;
        }
        switch (gid)
        {
            case 7326 when g.Pods > StartPods: g.Pods -= PodsStep; g.BoostPoints++; return true;
            case 7327 when g.MaxCollectors > 1: g.MaxCollectors--; g.BoostPoints += CollectorCost; return true;
            case 7328 when g.Prospecting > StartProspecting: g.Prospecting--; g.BoostPoints++; return true;
            case 7329 when g.Wisdom > 0: g.Wisdom--; g.BoostPoints++; return true;
            default: return false;
        }
    }
}
