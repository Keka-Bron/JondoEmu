using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What stands guard on a map and is fought for: a guild's collector or a side's prism. It says who fights in its
/// place, who comes to its help, and what is won with it.
/// </summary>
internal abstract class Dofus2FightGuardian
{
    /// <summary>FightTypeEnum: 2 an attack on a prism, 5 on a collector.</summary>
    public abstract int FightType { get; }

    public abstract Dofus2Fighter Fighter(int cell);

    /// <summary>The time to sign up is over: the defenders that come in.</summary>
    public abstract Task<IReadOnlyList<Dofus2Player>> CloseListAsync();

    /// <summary>Its line of the results window.</summary>
    public virtual FightResultFighterListEntry Line(Dofus2Fighter fighter) => new() { Id = fighter.Id };

    /// <summary>The honour won and lost, worked out and kept; null when the fight is not for honour.</summary>
    public virtual Dictionary<long, Dofus2Alignment.Outcome>? Settle(IReadOnlyList<Dofus2Player> attackers,
        IReadOnlyList<Dofus2Player> defenders, bool attackersWon) => null;

    /// <summary>What it held, by character, for the attackers that have beaten it.</summary>
    public virtual IReadOnlyDictionary<long, (Dictionary<int, int> Loot, long Kamas)> Spoils(IReadOnlyList<Dofus2Player> attackers) =>
        new Dictionary<long, (Dictionary<int, int>, long)>();

    /// <summary>The fight is over and everybody back on its map.</summary>
    public abstract Task OverAsync(bool defended);
}

/// <summary>
/// The fights over a collector or a prism: the attacker waits on the placement cells while the defenders sign up in
/// their window, then those come in from wherever they are and have a moment to place themselves.
/// </summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>What the defenders have to sign up, and then to place themselves.</summary>
    internal static TimeSpan HelpTime { get; set; } = TimeSpan.FromSeconds(45);
    internal static TimeSpan EntryTime { get; set; } = TimeSpan.FromSeconds(15);

    private Dofus2FightGuardian? _guardian;

    /// <summary>The defenders are still signing up: the fight does not begin, ready or not.</summary>
    private bool _holding;

    private IReadOnlyDictionary<long, (Dictionary<int, int> Loot, long Kamas)> _spoils = new Dictionary<long, (Dictionary<int, int>, long)>();

    /// <summary>What each fighter gave its guild out of its experience.</summary>
    private readonly Dictionary<int, long> _givenToGuild = [];

    /// <summary>A fight against monsters, with what those give: not one over a collector or a prism.</summary>
    private bool Hunt => _fightType == FightTypePvM;

    public static async Task StartGuardedAsync(Dofus2Player attacker, Dofus2FightGuardian guardian)
    {
        if (attacker.Fight is not null) return;
        var fight = new Dofus2Fight(attacker.MapId, guardian.FightType, attacker.CellId) { _guardian = guardian, _holding = true };
        fight.AddPlayer(attacker, 0, fullLife: false);
        fight._fighters.Add(guardian.Fighter(fight.FreeCell(1)));
        attacker.Fight = fight;
        Dofus2World.LeaveMapForArena(attacker);
        Dofus2Log.Info(Tag, $"character {attacker.Character.Id} attacks a guardian (type {guardian.FightType}) on {attacker.MapId}");
        await fight.BringInAsync(attacker);
        _ = Task.Run(fight.WaitForHelpAsync);
    }

    /// <summary>What the client's bar counts before the fight begins, in tenths of a second.</summary>
    private uint TimeBeforeStart => _guardian is not null
        ? (uint)Math.Max(1, (_started + HelpTime + EntryTime - DateTime.UtcNow).TotalMilliseconds / 100)
        : (uint)Math.Max(0, (_placementEnds - DateTime.UtcNow).TotalMilliseconds / 100);

    private async Task WaitForHelpAsync()
    {
        await Task.Delay(HelpTime);
        await _lock.WaitAsync();
        try
        {
            _holding = false;
            if (_phase != Phase.Placement) return;
            var coming = new List<Dofus2Player>();
            foreach (var helper in await _guardian!.CloseListAsync())
            {
                if (helper.Fight is not null || !helper.InWorld || _defenderCells.All(c => _fighters.Any(f => f.Alive && f.Cell == c))) continue;
                AddPlayer(helper, 1, fullLife: false);
                helper.Fight = this;
                coming.Add(helper);
            }
            if (coming.Count == 0)
            {
                await BeginAsync();
                return;
            }
            foreach (var helper in coming)
            {
                await SendAsync(new GameFightShowFighterMessage { Informations = FighterOf(helper).Informations() });
                await Dofus2World.LeaveMapForDefenceAsync(helper);
                await BringInAsync(helper);
            }
        }
        catch (Exception e) { Dofus2Log.Warn(Tag, $"the defenders of {_mapId} could not come in: {e.Message}"); }
        finally { _lock.Release(); }

        Later(EntryTime, () => _phase == Phase.Placement ? BeginAsync() : Task.CompletedTask);
    }

    /// <summary>The family bonus each winner had, which the results window shows ("XP x2").</summary>
    private readonly Dictionary<int, int> _family = [];

    /// <summary>
    /// What a fight won gives a character: the monsters' experience (their grade's, from the client's data) raised by
    /// wisdom and by the conquests of its side, less what it gives its guild; and the drops, or the guardian's spoils.
    /// </summary>
    private async Task<(long Experience, Dictionary<int, int> Loot)> PrizeOf(Dofus2Fighter human)
    {
        var player = human.Player!;
        if (_guardian is not null) return (0, _spoils.TryGetValue(player.Character.Id, out var spoils) ? spoils.Loot : []);
        var monsters = Beaten;
        int bonus = Dofus2Guilds.ConquestBonusOf(player);
        long experience = ExperienceOf(human) * (100 + ChallengeBonus) / 100 * (100 + bonus) / 100 * (_family[human.Id] = Dofus2Family.FactorOf(player));
        experience = ServerSettings.WithBonus(experience, Dofus2Rules.Current.ExperienceBonusPercent);
        (experience, long given) = await Dofus2Guilds.ShareAsync(player, experience);
        if (given > 0) _givenToGuild[human.Id] = given;
        var loot = Dofus2Inventory.Roll(player.Total("prospecting") * (100 + bonus) / 100, player.Level, monsters,
            (1 + ChallengeBonus / 100.0) * (100 + Dofus2Rules.Current.DropBonusPercent) / 100, job => Dofus2Jobs.LevelOf(player, job) > 0);
        if (Dofus2Rules.Current is { RandomLoot: true } rules)
            Dofus2RandomLoot.Add(loot, monsters.Select(m => Dofus2Monsters.Kind(m.Monster) is { } kind ? Dofus2Monsters.GradeOf(kind, m.Grade).Level : 1),
                ServerSettings.ChanceWithBonus(rules.RandomLootChancePercent, rules.DropBonusPercent), Random.Shared);
        Dofus2QuestWatch.Drop(player, monsters, loot);
        return (experience, loot);
    }

    /// <summary>For the tests: what it would give one of its players.</summary>
    internal Task<(long Experience, Dictionary<int, int> Loot)> PrizeOf(Dofus2Player player) => PrizeOf(_fighters.First(f => f.Player == player));

    /// <summary>For the tests: its monsters.</summary>
    internal IEnumerable<Dofus2Fighter> Monsters => _fighters.Where(f => f.Kind is not null);

    private List<(int Monster, int Grade)> Beaten => Main.Where(f => f.Kind is not null && f.Team == 1).Select(f => (f.Kind!.Id, f.Grade)).ToList();

    private static long ExperienceOf(IEnumerable<(int Monster, int Grade)> monsters) =>
        monsters.Sum(m => Dofus2Monsters.Kind(m.Monster) is { } kind ? Dofus2Monsters.GradeOf(kind, m.Grade).Experience : 0);
}
