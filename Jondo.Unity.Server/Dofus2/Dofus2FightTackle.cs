using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

internal sealed partial class Dofus2Fighter
{
    private const int Rooted = 6, HoldsNobody = 95, HeldByNobody = 96;

    /// <summary>A stat: its sheet, its items or its grade, and what the fight has changed.</summary>
    public int Stat(string stat) => Bonus(stat) + Own(stat);

    /// <summary>A stat without what the fight has changed.</summary>
    public int Own(string stat)
    {
        if (Double && Original != this) return Original.Own(stat);
        if (Player is { } player)
            return stat is "strength" or "intelligence" or "chance" or "agility" or "wisdom" ? player.Total(stat) : player.Gear.GetValueOrDefault(stat);
        if (Bot?.Sheet is { } sheet) return sheet.Total(stat);
        if (Bot is { } bot) return stat == "power" ? bot.Power : 0;
        if (Kind is not { } kind) return 0;
        return stat switch
        {
            "power" => Power,
            "strength" => Raised(Dofus2Monsters.GradeOf(kind, Grade).Blows?.Strength ?? 0),
            "intelligence" => Raised(Dofus2Monsters.GradeOf(kind, Grade).Blows?.Intelligence ?? 0),
            "chance" => Raised(Dofus2Monsters.GradeOf(kind, Grade).Blows?.Chance ?? 0),
            "agility" => Raised(Dofus2Monsters.GradeOf(kind, Grade).Blows?.Agility ?? 0),
            "wisdom" => Math.Max(0, Dofus2Monsters.GradeOf(kind, Grade).Wisdom),
            "dodgeAp" => Dofus2Monsters.GradeOf(kind, Grade).ApDodge,
            "dodgeMp" => Dofus2Monsters.GradeOf(kind, Grade).MpDodge,
            _ => 0,
        };
    }

    /// <summary>
    /// A character's summons are the stronger the higher its level, by as much as they are tougher (SummonAt). The level of
    /// those of a class is the spell's, 1 to 6: with nothing else to go by, INFERRED, it is the level of who calls that counts.
    /// </summary>
    private int Raised(int characteristic) => Summoner is { Strengthens: true } master
        ? Math.Max(characteristic + characteristic * master.Level / 100,
                   Dofus2Monsters.GradeOf(Kind!, Grade).Blows is { Guessed: true } ? Dofus2MonsterCharacteristics.OfLevel(master.Level) : 0)
        // So many times as hard (Dofus2Rules.Hardcore) is so many times the characteristic besides the power it gets.
        : characteristic * (100 + Power) / 100;

    /// <summary>A monster, or what one calls: not what a character or a simulated player has with it.</summary>
    public bool Wild => Summoner is { } master ? master.Wild : Kind is not null;

    /// <summary>Its summons are the stronger for its level: a character's, and those of whoever copies one.</summary>
    public bool Strengthens => Kind is null || Kind.Race == Dofus2Dopeuls.Race;

    // Not the one of their blows: that one is brought to the level they have here.
    private int TackleAgility => Double && Original != this ? Original.TackleAgility
        : Player is { } player ? player.Total("agility")
        : Bot?.Sheet is { } sheet ? sheet.Total("agility")
        : Kind is { } kind ? Dofus2Monsters.GradeOf(kind, Grade).Agility ?? Level
        : Level;

    /// <summary>How well it gets away, and how well it holds: a tenth of the agility and what items and spells add.
    /// The client counts its agility buffs by tenths of their own, so the sum is made the same way.</summary>
    public int TackleEvade => Math.Max(0, TackleAgility / 10 + Bonus("agility") / 10 + Stat("tackleEvade"));
    public int TackleBlock => Math.Max(0, TackleAgility / 10 + Bonus("agility") / 10 + Stat("tackleBlock"));

    public int ApDodge => Math.Max(0, Stat("wisdom") / 10 + Stat("dodgeAp"));
    public int MpDodge => Math.Max(0, Stat("wisdom") / 10 + Stat("dodgeMp"));

    /// <summary>TackleUtil.canBeTackled: not the invisible, the rooted, nor who starts off carrying somebody.</summary>
    public bool CanBeHeld(int cell) => Visibility == 3 && !Holds(HeldByNobody) && !Holds(Rooted) && !(Holds(Carrier) && cell == Cell);

    /// <summary>TackleUtil.canBeTackler: a foe in sight that is free to.</summary>
    public bool CanHold(Dofus2Fighter other) => Alive && Team != other.Team && Visibility == 3 && CarriedBy is null
        && !Holds(HoldsNobody) && !Holds(Rooted) && Kind is not { CanTackle: false };

    private const int Carrier = 3;
}

/// <summary>
/// Tackling, by the client's own rule (TackleUtil, FightTurnFrame.drawPath): leaving a cell next to a foe costs part
/// of the MP and AP left, the more the better that foe holds; the client foresees it on the path it draws.
/// </summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>What part of its points a fighter keeps when it leaves a cell, and who takes the rest.</summary>
    internal (double Kept, List<Dofus2Fighter> By) Held(Dofus2Fighter fighter, int cell)
    {
        double kept = 1;
        var by = new List<Dofus2Fighter>();
        if (!fighter.CanBeHeld(cell)) return (kept, by);
        foreach (var foe in _fighters.Where(f => f.CanHold(fighter) && Dofus2Maps.Distance(f.Cell, cell) == 1))
        {
            double rate = (fighter.TackleEvade + 2.0) / (foe.TackleBlock + 2.0) / 2;
            if (rate >= 1) continue;
            kept *= rate;
            by.Add(foe);
        }
        return (kept, by);
    }

    private static int Taken(int points, double kept) => Math.Max(0, (int)(points * (1 - kept) + 0.5));

    /// <summary>One stop on the way: at which step, what it cost and who by.</summary>
    internal sealed record Hold(int Step, int Mp, int Ap, List<Dofus2Fighter> By);

    /// <summary>The holds a walk goes through, and how many of its steps are left to walk after them.</summary>
    internal (int Steps, List<Hold> Holds) HoldsOn(Dofus2Fighter fighter, IReadOnlyList<int> path)
    {
        var holds = new List<Hold>();
        int mp = fighter.Mp, ap = fighter.Ap;
        for (int step = 0; step < path.Count - 1; step++)
        {
            var (kept, by) = Held(fighter, path[step]);
            if (by.Count > 0)
            {
                var hold = new Hold(step, Taken(mp, kept), Taken(ap, kept), by);
                mp -= hold.Mp;
                ap -= hold.Ap;
                holds.Add(hold);
            }
            if (mp < 1) return (step, holds);
            mp--;
        }
        return (path.Count - 1, holds);
    }

    /// <summary>The path up to the first cell somebody or something stands in the way: only an unseen foe can, the
    /// client goes around the rest.</summary>
    private List<int> UpToObstacle(List<int> path, out Dofus2Fighter? unseen)
    {
        unseen = null;
        for (int i = 1; i < path.Count; i++)
        {
            if (Free(path[i])) continue;
            unseen = _fighters.FirstOrDefault(f => f.Alive && f.Cell == path[i] && f.Visibility != 3);
            return path[..i];
        }
        return path;
    }

    /// <summary>What a walk plays: every stretch, and between two of them the hold that takes the points.</summary>
    private static IEnumerable<NetworkMessage> WalkOf(Dofus2Fighter fighter, List<int> path, int from, List<Hold> holds)
    {
        int at = from;
        foreach (var hold in holds)
        {
            if (hold.Step > at)
            {
                yield return new GameMapMovementMessage { KeyMovements = Keys(path[at..(hold.Step + 1)]), ActorId = fighter.Id };
                at = hold.Step;
            }
            yield return new GameActionFightTackledMessage { ActionId = 104, SourceId = fighter.Id, TacklersIds = [.. hold.By.Select(f => f.Id)] };
            if (hold.Ap > 0) yield return new GameActionFightPointsVariationMessage { ActionId = 101, SourceId = fighter.Id, TargetId = fighter.Id, Delta = -hold.Ap };
            if (hold.Mp > 0) yield return new GameActionFightPointsVariationMessage { ActionId = 127, SourceId = fighter.Id, TargetId = fighter.Id, Delta = -hold.Mp };
        }
        if (path.Count - 1 > at) yield return new GameMapMovementMessage { KeyMovements = Keys(path[at..]), ActorId = fighter.Id };
    }
}
