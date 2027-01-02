using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>A spell as a fighter has it, with the numbers of its level.</summary>
public sealed record FightSpell(long Uid, int Id, int Level, int Cost, int MinRange, int MaxRange, IReadOnlyList<SpellEffect> Effects)
{
    /// <summary>Whether the client has no such spell, and has to be told of all it does.</summary>
    public bool IsOurs { get; init; }

    public Element? Element { get; init; }

    /// <summary>Finds the effects inside another.</summary>
    public Func<SpellEffect, IEnumerable<SpellEffect>> Inside { get; init; } = _ => [];

    public Func<int, SpellEffect?> EffectOf { get; init; } = _ => null;
    public Func<int, SpellState?> StateOf { get; init; } = _ => null;
    public Func<int, GroundArea?> AreaOf { get; init; } = _ => null;

    /// <summary>Makes ready a kind of monster at a level, zero being its lowest, to be called to the fight.</summary>
    public Func<int, int, Challenger?> SummonOf { get; init; } = (_, _) => null;

    /// <summary>Another spell, at a level.</summary>
    public Func<int, int, FightSpell?> SpellOf { get; init; } = (_, _) => null;

    /// <summary>What it does when the blow is a critical one; empty when that changes nothing.</summary>
    public IReadOnlyList<SpellEffect> CriticalEffects { get; init; } = [];

    /// <summary>What it is in place of this while something holds: another cost, another reach. The last one that holds counts.</summary>
    public IReadOnlyList<(string Criterion, FightSpell Cast)> Others { get; init; } = [];

    /// <summary>What has to hold for it to be cast. Those of the breeds do not say it here: their client asks for it by itself.</summary>
    public string Criterion { get; init; } = "";

    /// <summary>What its blow takes away when nothing special happens, for the server to choose by.</summary>
    public int Power { get; init; }

    public int MovementCost { get; init; }
    public int WakfuCost { get; init; }
    public int StasisCost { get; init; }

    /// <summary>What it does to the breeze of a Huppermage: below zero it takes some, above it gives some.</summary>
    public int Breeze { get; init; }

    /// <summary>How many times it goes in a turn, and at the same one; zero is no limit.</summary>
    public int PerTurn { get; init; }
    public int PerTarget { get; init; }

    /// <summary>Turns from a cast to the next one; -1 is once in a fight.</summary>
    public int Cooldown { get; init; }

    public bool InLineOnly { get; init; }
    public bool OnFreeCellOnly { get; init; }

    /// <summary>On the diagonal: besides in line, for those that go in line, and in no other way for the rest (fgy.a of the client).</summary>
    public bool Diagonally { get; init; }

    /// <summary>Whether a cell is in one of the ways it goes.</summary>
    public bool IsAligned(Cell from, Cell target)
    {
        bool line = from.X == target.X || from.Y == target.Y, diagonal = Math.Abs(from.X - target.X) == Math.Abs(from.Y - target.Y);
        return InLineOnly ? line || Diagonally && diagonal : !Diagonally || diagonal;
    }

    /// <summary>Its caster has to see where it goes.</summary>
    public bool NeedsSight { get; init; }

    /// <summary>Whether it goes on oneself however far it has to be from the others.</summary>
    public bool OnItself { get; init; }

    /// <summary>Whether it reaches farther with more range.</summary>
    public bool RangeCanGrow { get; init; }

    /// <summary>Whether it is not a spell but a weapon or something else that is used; its id is then the item's.</summary>
    public bool IsItem { get; init; }

    /// <summary>Whether it is never cast: it is just there.</summary>
    public bool IsPassive { get; init; }

    public bool Hurts => Power > 0;
}

/// <summary>Who comes to a fight, before it has a place in it.</summary>
/// <param name="Kind">One of <see cref="ActorKind"/>.</param>
public sealed record Challenger(long Id, int Kind, int Breed, int Level, World.Place Place)
{
    public string Name { get; init; } = "";

    /// <summary>The ways it may look and still be seen.</summary>
    public string Ways { get; init; } = DrawnSides.Ways;

    /// <summary>Nobody sees it in the world: it comes to the fight out of nowhere.</summary>
    public bool FromWave { get; init; }

    public bool IsLowered { get; init; }

    /// <summary>How many cells its body takes on each side of its own; those that are not big take just that one.</summary>
    public int Radius { get; init; }

    /// <summary>How tall it is, in the steps of the ground: it says how far it sees over things, and is seen.</summary>
    public int Height { get; init; } = 6;

    public bool Female { get; init; }

    /// <summary>How the client draws a player, for whoever is made like it.</summary>
    public byte[] Appearance { get; init; } = [];

    public int Health { get; init; }
    public int ActionPoints { get; init; }
    public int MovementPoints { get; init; }
    public int WakfuPoints { get; init; }
    public int Initiative { get; init; }
    public IReadOnlyList<FightSpell> Spells { get; init; } = [];

    /// <summary>What it wears that can be used on somebody.</summary>
    public IReadOnlyList<FightSpell> Weapons { get; init; } = [];

    /// <summary>The families of what it wears in its hands, with those above them: a shield, a dagger, two hands…</summary>
    public IReadOnlySet<int> WeaponTypes { get; init; } = new HashSet<int>();

    /// <summary>Those that are not cast: they work by being there.</summary>
    public IReadOnlyList<FightSpell> Passives { get; init; } = [];

    /// <summary>What it has of everything else: masteries, resistances…</summary>
    public Func<FighterStat, int> Stat { get; init; } = _ => 0;

    /// <summary>What its blows are of what they would be, in hundredths: dungeons make them harder.</summary>
    public int Strength { get; init; } = 100;

    /// <summary>What it can do in a fight, or cannot, whatever happens; by the client's numbers.</summary>
    public IReadOnlyList<int> Properties { get; init; } = [];

    /// <summary>What a monster is in the world, such as the boss of a dungeon; by the client's numbers.</summary>
    public IReadOnlyList<int> WorldProperties { get; init; } = [];

    /// <summary>The creatures it can call, for an Osamodas.</summary>
    public Gobgobs.Gobgob? Gobgob { get; init; }

    /// <summary>The player behind it; null when the server plays it.</summary>
    public WakfuConnection? Client { get; init; }

    /// <summary>Which of the companions of its player it is; 0 when it is none.</summary>
    public long Companion { get; init; }

    /// <summary>Whether it is a player itself, and not something of one.</summary>
    public bool IsPlayer => Kind == ActorKind.Player && Client is not null && Hero is null;

    /// <summary>The character it is, when it goes along with another one of its player's.</summary>
    public Characters.WakfuCharacter? Hero { get; init; }

    /// <summary>What the other players see of a hero, who is not in the world but in its fights.</summary>
    public CharacterSheet? Look { get; init; }

    /// <summary>A following hero shares its leader's connection, but carries its own items.</summary>
    public Func<int, int>? HeroItems { get; init; }
}

/// <summary>What somebody can do in a fight, or cannot; by the client's numbers.</summary>
public static class FightProperty
{
    public const int SkipsTurn = 1, Rooted = 3, KeepsMovement = 4, Stabilized = 11, CannotBeMoved = 56, UsesSummonerMastery = 81,
        DoesNotMove = 88, CannotTeleport = 57, CannotBeTurned = 51, CannotTurnItself = 112, CannotCast = 95, CannotBeCarried = 70, CannotBeRaised = 66, Invulnerable = 75, CannotUseGates = 105, CannotComeNearer = 71;

    /// <summary>What heals it hurts it (UNDEAD of the client).</summary>
    public const int Undead = 20;

    /// <summary>For whoever the server plays: it sees the traps, and it does not take the edge of the fight for something to keep off (fjt of the client).</summary>
    public const int SeesTraps = 39, LovesBorder = 113;

    /// <summary>Walking costs it twice as much, or half as much.</summary>
    public const int Lame = 35, GreatStrides = 36;

    /// <summary>It goes only where there are rails; and a way over them costs it one point, however long.</summary>
    public const int OnlyOnRails = 77, RidesForOne = 98;

    /// <summary>Those by which the client works out where one can go and for how much, who stops it on its way among them: it has to be told of them.</summary>
    internal static bool IsForWalking(int property) => property is OnlyOnRails or RidesForOne or Lame or GreatStrides or DoesNotMove or CannotLock or CannotBeLocked;

    public const int CanBeCaptured = 40, CannotBeCaptured = 28;

    /// <summary>For stopping those who go away, and for being seen.</summary>
    public const int Invisible = 5, Revealed = 6, CannotLock = 15, WellHidden = 18, SeenThrough = 54, CannotBeLocked = 69;

    /// <summary>
    /// Those by which the client draws somebody half through for its own side and not at all for the other (bke.a and cZk.n): the state that
    /// brings them does not do it by itself.
    /// </summary>
    internal static bool IsForSeeing(int property) => property is Invisible or Revealed or WellHidden;

    /// <summary>It never has a turn: what it does is set off by others.</summary>
    public const int HasNoTurns = 114;
}

/// <summary>Somebody in a fight.</summary>
public sealed class Fighter(Challenger who, int team, Cell cell)
{
    public Challenger Who { get; internal set; } = who;
    public long Id => Who.Id;
    public int Team { get; set; } = team;

    /// <summary>Whom it has taken up, and who has taken it up; both are on one cell.</summary>
    public Fighter? Carries { get; set; }

    /// <summary>The effect it has taken it up with.</summary>
    public int CarriesBy { get; set; }
    public Fighter? CarriedBy { get; set; }
    public Cell Cell { get; set; } = cell;

    /// <summary>The way it looks, which is always one that its client can show.</summary>
    public int Direction { get; set => field = Who.Ways == DrawnSides.Ways ? value : DrawnSides.Nearest(Who.Ways, value); }

    /// <summary>Whether it looks where it has walked to, having done nothing to anybody in its turn since.</summary>
    internal bool HasWalkedLast { get; set; }

    public int Radius => Who.Radius;

    /// <summary>How many steps it can pay for (dbZ.ffV of the client).</summary>
    public int Reach => MovementPoints * (Has(FightProperty.GreatStrides) ? 2 : 1) / (Has(FightProperty.Lame) ? 2 : 1);

    /// <summary>What some steps cost it.</summary>
    public int CostOf(int steps)
    {
        int cost = steps * (Has(FightProperty.Lame) ? 2 : 1);
        return Has(FightProperty.GreatStrides) ? (cost + 1) / 2 : cost;
    }

    /// <summary>Whether its body is on a cell.</summary>
    public bool Covers(Cell at) => Covers(at.X, at.Y);
    public bool Covers(int x, int y) => Math.Abs(x - Cell.X) <= Radius && Math.Abs(y - Cell.Y) <= Radius;

    /// <summary>The cells its body takes, or would take somewhere else.</summary>
    public IEnumerable<(int X, int Y)> Body(Cell at)
    {
        for (int x = at.X - Radius; x <= at.X + Radius; x++)
            for (int y = at.Y - Radius; y <= at.Y + Radius; y++)
                yield return (x, y);
    }

    /// <summary>How far it is from a cell or from another: a big body counts from its edge.</summary>
    public int DistanceTo(Cell at) => Arena.Distance(Cell, at, Radius);
    public int DistanceTo(Fighter other) => Arena.Distance(Cell, other.Cell, Radius + other.Radius);

    /// <summary>Who has called it to the fight; null for those who came by themselves.</summary>
    public Fighter? Summoner { get; init; }

    // The parasite leaves its dead host. Keep its summon identity for the client and loot.
    internal bool ReleasedParasite => Who.Breed == 3837 && Summoner is { Who.Breed: 3813 or 3836, Alive: false };

    // The second phase replaces the Ancient Egg, but retains the summon link on the wire.
    internal bool IndependentSummon => ReleasedParasite || Who.Breed == 4211 && Summoner is { Who.Breed: 4400, Alive: false };

    /// <summary>Its place in the Gobgob it was called from; null for the others.</summary>
    public int? Captive { get; init; }

    /// <summary>The round in which each creature last came back to its Gobgob, by its place.</summary>
    public Dictionary<int, int> CameBack { get; } = [];

    /// <summary>Whether it is the server that plays it.</summary>
    internal bool IsPlayedByServer => ActsAlone ?? Who.Client is null;

    /// <summary>Whether it has been told to act by itself, or not to; null when nothing says it.</summary>
    public bool? ActsAlone => Lasting.FindLast(each => each.Effect.Action is EffectAction.PlaysItself or EffectAction.TakesControl) is { } told ? told.Value != 0 : null;
    public bool Ready { get; set; } = who.Client is null;

    /// <summary>Its player has gone away and the fight goes on without it.</summary>
    public bool Gone { get; set; }

    /// <summary>Whether it has been brought back in this fight after it was knocked out.</summary>
    public bool Raised { get; set; }

    public int Health { get; private set; } = who.Health;

    /// <summary>
    /// The health it had over the most it can have now, when what gave it room goes. The client keeps it underneath (fju.i, for the gauges of
    /// fjL.gdl): it is not to be seen, but blows take from it first, and it is gone once anything gives health back.
    /// </summary>
    internal int HealthBeyond { get; private set; }

    /// <summary>What takes the blows before health does.</summary>
    public int Armor { get; set; }

    /// <summary>In hundredths of its health, unless it has a characteristic that says something else.</summary>
    private const int ArmorShare = 50;

    /// <summary>How much more armour it can have; only a player's has a limit.</summary>
    private int ArmorCapacity => Who.Kind != ActorKind.Player ? int.MaxValue
        : Math.Max(0, Blow.Percent(MostHealth, ArmorShare + Stat(FighterStat.ArmorLimit)));

    public int RoomForArmor => Math.Max(0, ArmorCapacity - Armor);

    internal void SetArmor(int amount) => Armor = Math.Clamp(amount, 0, ArmorCapacity);

    private int _mostHealth = who.Health;

    /// <summary>The most health it can have, but for the shares over it.</summary>
    private int HealthBefore => (int)Math.Clamp((long)_mostHealth + Boost(EffectAction.HealthBoost, EffectAction.HealthLower), 1, int.MaxValue);

    public int MostHealth
    {
        get
        {
            long basis = (long)_mostHealth + Boost(EffectAction.HealthBoost, EffectAction.HealthLower);
            long share = Boost(EffectAction.HealthShare, 0);
            if (basis <= 0 || share <= -100)
                return 1;
            return (int)Math.Clamp(basis + basis * share / 100, 1, int.MaxValue);   // cut, not rounded: fju.aYl of the client
        }
    }
    public int MostWakfuPoints => Math.Max(0, _ownWakfuPoints + WakfuPointsBoost);
    public int ActionPoints { get; set; } = who.ActionPoints;
    public int MovementPoints { get; set; } = who.MovementPoints;
    public int WakfuPoints { get; set; } = who.WakfuPoints;
    internal bool CarriesConvoyCrate { get; set; }
    public bool Alive => Health > 0;
    internal bool Present => Alive && !Gone;
    internal bool Visible => !Has(FightProperty.WellHidden) && (!Has(FightProperty.Invisible) || Has(FightProperty.Revealed));

    /// <summary>What has been put on it and stays.</summary>
    public List<Lasting> Lasting { get; } = [];

    /// <summary>What it has of a characteristic now, with all that lasts on it.</summary>
    public int Stat(FighterStat stat) => Stat(stat, null);

    private int Stat(FighterStat stat, HashSet<(Fighter, FighterStat)>? path)
    {
        int value = Lasting.FindLast(each => EffectAction.Sets(each.Effect.Action) == stat)?.Value ?? Own(stat) + Added(stat, path);
        return IsStore(stat) ? Math.Clamp(value, 0, MostOf(stat)) : value;
    }

    /// <summary>What goes up and down in a fight and is never below nothing.</summary>
    internal static bool IsStore(FighterStat stat) => stat is FighterStat.OuginakResource or FighterStat.StasisPoints or FighterStat.QuadramentalBreeze
        or FighterStat.Charge or >= FighterStat.FecaResource and <= FighterStat.FoggernautResource;

    /// <summary>
    /// Whether the client draws it beside the heart and does not look at it when it changes: what each breed gathers, but for the breeze of the Huppermage and the fury of the
    /// Ouginak (bmp.aD, that lists what the bar listens to).
    /// </summary>
    internal static bool IsDrawnWithStates(FighterStat stat) => stat is >= FighterStat.FecaResource and <= FighterStat.FoggernautResource;

    /// <summary>The breeze goes by the wakfu points there is room for (fjJ of the client); the others have no end.</summary>
    internal int MostOf(FighterStat stat) => stat == FighterStat.QuadramentalBreeze ? 50 + 75 * MostWakfuPoints : int.MaxValue;

    /// <summary>What a spell gives or takes of its breeze, with what changes that (fDc of the client).</summary>
    internal int BreezeOf(FightSpell spell)
    {
        int more = spell.Breeze == 0 ? 0 : Stat(spell.Breeze < 0 ? FighterStat.BreezeSpent : FighterStat.BreezeGiven);
        float part = spell.Breeze * more / 100f;
        return spell.Breeze + (int)(more > 0 ? Math.Floor(part) : Math.Ceiling(part));
    }

    /// <summary>Whether it has the breeze a spell asks for.</summary>
    internal bool HasBreezeFor(FightSpell spell) => spell.Breeze == 0 || Stat(FighterStat.QuadramentalBreeze) + BreezeOf(spell) >= 0;

    private int Added(FighterStat stat, HashSet<(Fighter, FighterStat)>? path = null)
    {
        // The same stat on another fighter is valid. Skip only a dependency already on this path.
        int From(Fighter source, FighterStat from, StatCopy? copy = null)
        {
            path ??= [(this, stat)];
            if (!path.Add((source, from)))
                return 0;
            int amount = source.Stat(from, path);
            path.Remove((source, from));
            return copy?.ShareOf(amount) ?? amount;
        }

        int inherited = stat == FighterStat.ElementalMastery && Summoner is { } by && Has(FightProperty.UsesSummonerMastery)
            ? From(by, stat) : 0;
        return inherited + Lasting.Sum(each =>
        {
            if (each.Copy is { } copy)
                return copy.To == stat ? From(copy.Whose, copy.From, copy) : 0;
            return StatChange.Of(each.Effect) is { } change && change.Stat == stat ? change.Sign * each.Value : each.Adds?.GetValueOrDefault(stat) ?? 0;
        });
    }

    /// <summary>The spells it can cast: its own, and those lent to it for a while.</summary>
    public IEnumerable<FightSpell> Castable => Lasting.FindLast(each => each.Instead is not null)?.Instead ?? Who.Spells.Concat(Lasting.Select(each => each.Lends).OfType<FightSpell>());

    public int MostActionPoints => Math.Max(0, _ownActionPoints + ActionPointsBoost);
    public int MostMovementPoints => Math.Max(0, _ownMovementPoints + MovementPointsBoost);

    private int _ownActionPoints = who.ActionPoints, _ownMovementPoints = who.MovementPoints, _ownWakfuPoints = who.WakfuPoints;
    private int ActionPointsBoost => Boost(EffectAction.ActionPointsBoost, EffectAction.ActionPointsLower);
    private int MovementPointsBoost => Boost(EffectAction.MovementPointsBoost, EffectAction.MovementPointsLower)
        + Lasting.Where(each => each.Effect.Action == EffectAction.ActionIsMovement).Sum(each => each.Value);
    private int WakfuPointsBoost => Boost(EffectAction.WakfuPointsBoost, EffectAction.WakfuPointsLower);

    /// <summary>Leaves it with some points now, and in each of its turns when told so.</summary>
    public void SetPoints(bool ofAction, int amount, bool everyTurn)
    {
        if (ofAction)
            (ActionPoints, _ownActionPoints) = (amount, everyTurn ? amount - ActionPointsBoost : _ownActionPoints);
        else
            (MovementPoints, _ownMovementPoints) = (amount, everyTurn ? amount - MovementPointsBoost : _ownMovementPoints);
    }

    /// <summary>Leaves it with some wakfu points, and with no room for more when told so.</summary>
    public void SetWakfuPoints(int amount, bool most)
    {
        if (most)
            _ownWakfuPoints = amount - WakfuPointsBoost;
        WakfuPoints = Math.Clamp(amount, 0, MostWakfuPoints);
    }

    /// <summary>What it has of its own in place of what it came with.</summary>
    private readonly Dictionary<FighterStat, int> _own = [];

    private int Own(FighterStat stat) => _own.TryGetValue(stat, out int own) ? own : Who.Stat(stat);

    /// <summary>Has so much of a characteristic from now on; what lasts on it goes on counting.</summary>
    public void SetStat(FighterStat stat, int amount) => _own[stat] = amount - Added(stat);

    private int Boost(int more, int less)
    {
        int total = 0;
        foreach (Lasting each in Lasting)
        {
            int action = each.Effect.Action;
            if (action == more || more == EffectAction.HealthBoost && action == EffectAction.HealthBoostByCaster)
                total += each.Value;
            else if (action == less && less != 0)
                total -= each.Value;
            else if (action is EffectAction.MostGain or EffectAction.MostLoss
                && EffectAction.Boosts(more) is { } stat && each.Effect.Values.Count > 1
                && each.Effect.Values[0].Rounded(1) == (int)stat)
                total += action == EffectAction.MostGain ? each.Value : -each.Value;
        }
        return total;
    }

    /// <summary>What it can do, or cannot, for as long as something says so.</summary>
    public bool Has(int property) => Who.Properties.Contains(property) && !_lost.Contains(property) || Lasting.Exists(each => each.Effect.Action == EffectAction.Property && each.Value == property && !each.Undone);

    /// <summary>Some of what it can do of its own that has been taken from it.</summary>
    private readonly HashSet<int> _lost = [];

    /// <summary>One of those that give it a property no longer does.</summary>
    public void Lose(int property)
    {
        if (Lasting.Find(each => each.Effect.Action == EffectAction.Property && each.Value == property && !each.Undone) is { } given)
            given.Undone = true;
        else
            _lost.Add(property);
    }

    /// <summary>How much it has of something now, and how much it can have.</summary>
    public (int Now, int Most) Gauge(FighterStat stat) => stat switch
    {
        FighterStat.Health => (Health, MostHealth),
        FighterStat.ActionPoints => (ActionPoints, MostActionPoints),
        FighterStat.MovementPoints => (MovementPoints, MostMovementPoints),
        FighterStat.WakfuPoints => (WakfuPoints, MostWakfuPoints),
        FighterStat.Armor => (Armor, Armor + (Who.Kind == ActorKind.Player ? RoomForArmor : 0)),
        FighterStat.QuadramentalBreeze => (Stat(stat), MostOf(stat)),
        FighterStat.KnockOutTurns => (RoundsDown ?? 1, RoundsDown ?? 1),
        _ => (Stat(stat), Stat(stat)),
    };

    public Lasting? InState(int id) => Lasting.Find(each => each.State?.Id == id);

    /// <summary>The four elements go one after another in the client's list, from fire on.</summary>
    internal int Own(Element element, FighterStat ofFire) => element switch
    {
        Element.Fire => Stat(ofFire),
        Element.Water => Stat(ofFire + 1),
        Element.Earth => Stat(ofFire + 2),
        Element.Air => Stat(ofFire + 3),
        Element.Stasis or Element.Light => Best(ofFire),
        _ => 0,
    };

    /// <summary>The element it is best at, the first one of the client's list when several are.</summary>
    internal Element BestElement() => new[] { Element.Fire, Element.Water, Element.Earth, Element.Air }.MaxBy(element => Own(element, FighterStat.FireMastery));

    /// <summary>Stasis and light go with the best of the four when they hit, and with the worst when they are hit.</summary>
    private int Best(FighterStat ofFire)
    {
        IEnumerable<int> four = Enumerable.Range(0, 4).Select(at => Stat(ofFire + at));
        return ofFire == FighterStat.FireMastery ? four.Max() : four.Min();
    }

    private readonly Dictionary<long, int> _lastCast = [];
    private readonly Dictionary<long, int> _spellOf = [];
    // A cast on a fighter follows it when it moves. Empty ground is still counted by cell.
    private readonly List<(long Spell, Cell Cell, Fighter? Target, bool InTurn, bool OnTarget)> _casts = [];
    private int _turns;

    /// <summary>Whether a spell has not gone as many times as it may.</summary>
    public bool HasLeft(FightSpell spell, Cell cell, Fighter? target = null) =>
        (spell.PerTurn == 0 || _casts.Count(cast => cast.InTurn && cast.Spell == spell.Uid) < spell.PerTurn)
        && (spell.PerTarget == 0 || _casts.Count(cast => cast.OnTarget && cast.Spell == spell.Uid && cast.Target == target
            && (target is not null || cast.Cell == cell)) < spell.PerTarget)
        && (spell.Cooldown == 0 || !_lastCast.TryGetValue(spell.Uid, out int last)
            || (spell.Cooldown > 0 && _turns - last >= spell.Cooldown));

    internal void Pay(FightSpell spell)
    {
        ActionPoints -= spell.Cost;
        MovementPoints -= spell.MovementCost;
        WakfuPoints -= spell.WakfuCost;
        if (Lasting.Exists(each => each.Effect.Action == EffectAction.ActionIsMovement))
            MovementPoints = Math.Max(0, MovementPoints - spell.Cost);
        SpendStasis(spell.StasisCost);
        if (spell.Breeze != 0)
            SetStat(FighterStat.QuadramentalBreeze, Math.Clamp(Stat(FighterStat.QuadramentalBreeze) + BreezeOf(spell), 0, MostOf(FighterStat.QuadramentalBreeze)));
    }

    /// <summary>
    /// Pays for a spell and remembers that it went. As in the client (fDi.a), it only counts against the limits it has as it is cast: the
    /// Double is called without any, and taken over once a turn, which can be in the very turn it comes.
    /// </summary>
    public void Spend(FightSpell spell, Cell cell, Fighter? target = null)
    {
        Pay(spell);
        if (spell.Cooldown != 0)
            _lastCast[spell.Uid] = _turns;
        if (!spell.IsItem)
            _spellOf[spell.Uid] = spell.Id;
        if (spell.PerTurn > 0 || spell.PerTarget > 0)
            _casts.Add((spell.Uid, cell, target, spell.PerTurn > 0, spell.PerTarget > 0));
    }

    public void SpendStasis(int amount)
    {
        if (amount > 0)
            SetStat(FighterStat.StasisPoints, Math.Max(0, Stat(FighterStat.StasisPoints) - amount));
    }

    /// <summary>What it has cast, by the number of each spell: in which round it went last, and how many times in this turn.</summary>
    public (IReadOnlyDictionary<int, int> LastRound, IReadOnlyDictionary<int, int> ThisTurn) CastsBy(int round) =>
        (_lastCast.Where(each => _spellOf.ContainsKey(each.Key)).GroupBy(each => _spellOf[each.Key]).ToDictionary(same => same.Key, same => round - (_turns - same.Max(each => each.Value))),
            _casts.Where(each => each.InTurn && _spellOf.ContainsKey(each.Spell)).GroupBy(each => _spellOf[each.Spell]).ToDictionary(same => same.Key, same => same.Count()));

    public void StartTurn()
    {
        _turns++;
        _casts.Clear();
    }

    /// <summary>What it has spent, or lost, comes back once its turn is over; its wakfu lasts the fight.</summary>
    public void Rest(int actionLost = 0, int movementLost = 0)
    {
        ActionPoints = Math.Max(0, MostActionPoints - actionLost);
        MovementPoints = Math.Max(0, MostMovementPoints - movementLost);
    }

    /// <summary>What it lacks of its points.</summary>
    internal (int Action, int Movement) Spent => (MostActionPoints - ActionPoints, MostMovementPoints - MovementPoints);

    /// <summary>All it has been hurt in the fight.</summary>
    public long Suffered { get; private set; }

    /// <summary>Takes health away, once armour is gone, and gives back how much really went of both.</summary>
    public int Hurt(int amount, bool throughArmor = false)
    {
        // The Kelba carriers leave only when their escorts fall or they escape.
        if (!Alive || amount <= 0 || CarriesConvoyCrate || Has(FightProperty.Invulnerable))
            return 0;
        int least = Lasting.Where(each => each.Effect.Action == EffectAction.LeastHealth).Select(each => each.Value).DefaultIfEmpty(0).Max();
        int stopped = throughArmor ? 0 : Math.Min(amount, Armor), taken = Math.Min(amount - stopped, Math.Max(0, Health - least));
        Armor -= stopped;
        if (taken < Health)
            HaveHealth(Health + HealthBeyond - taken);
        else
            Fall();
        Suffered += taken;
        return stopped + taken;
    }

    /// <summary>Dies, whatever would keep it alive.</summary>
    public void Fall() => Health = HealthBeyond = 0;

    private void HaveHealth(int all)
    {
        Health = Math.Min(all, MostHealth);
        HealthBeyond = all - Health;
    }

    /// <summary>Is alive again with so much health.</summary>
    public void Rise(int health) => (Health, HealthBeyond) = (Math.Clamp(health, 1, MostHealth), 0);

    /// <summary>Has so much health and no other, and may have no more room for it than that.</summary>
    public void SetHealth(int amount, bool most)
    {
        if (most)
        {
            _mostHealth = amount;
            Armor = Math.Min(Armor, ArmorCapacity);
        }
        Health = Math.Clamp(amount, 1, MostHealth);
        HealthBeyond = 0;
    }

    /// <summary>All its action and movement points, as at the start of a turn.</summary>
    internal void SetPoints() => (ActionPoints, MovementPoints) = (MostActionPoints, MostMovementPoints);

    /// <summary>More or less of something at once; its health does not go for that.</summary>
    public void Give(FighterStat what, int amount)
    {
        switch (what)
        {
            case FighterStat.Health:
                if (Alive)
                    HaveHealth((int)Math.Clamp((long)Health + HealthBeyond + amount, 1, amount > 0 ? MostHealth : int.MaxValue));
                break;
            case FighterStat.ActionPoints:
                ActionPoints = Math.Max(0, ActionPoints + amount);
                break;
            case FighterStat.MovementPoints:
                MovementPoints = Math.Max(0, MovementPoints + amount);
                break;
            case FighterStat.WakfuPoints:
                WakfuPoints = Math.Max(0, WakfuPoints + amount);
                break;
        }
    }

    internal void FitHealth()
    {
        if (Alive)
            HaveHealth(Health + HealthBeyond);
        Armor = Math.Min(Armor, ArmorCapacity);
    }

    /// <summary>Has no more of anything than it can have, once something that gave it room is gone.</summary>
    public void Fit(int previousAction = int.MaxValue, int previousMovement = int.MaxValue)
    {
        FitHealth();
        // A one-off gain can exceed the normal allowance until the turn ends.
        if (MostActionPoints < previousAction)
            ActionPoints = Math.Min(ActionPoints, MostActionPoints);
        if (MostMovementPoints < previousMovement)
            MovementPoints = Math.Min(MovementPoints, MostMovementPoints);
        WakfuPoints = Math.Min(WakfuPoints, MostWakfuPoints);
    }

    public int Heal(int amount)
    {
        if (!Alive)
            return 0;
        int given = Math.Clamp(amount, 0, Math.Max(0, MostHealth - Health));
        Health += given;
        if (given > 0)
            HealthBeyond = 0;
        return given;
    }

    /// <summary>What its client reckons with, to tell the player beforehand what will happen.</summary>
    private static readonly FighterStat[] Shown = [.. Enum.GetValues<FighterStat>().Where(stat => stat is not (FighterStat.Health or FighterStat.ActionPoints
        or FighterStat.MovementPoints or FighterStat.WakfuPoints or FighterStat.Initiative or FighterStat.Armor or FighterStat.VirtualHealth or FighterStat.Barrier))];

    /// <summary>A companion or a summon as somebody sees it come: it was not in the world before the fight.</summary>
    public SpawnedActor? Arrival(long world) => Who is { FromWave: true } || Summoner is not null
        ? new SpawnedActor(ActorKind.Monster, Id, new MonsterSheet(Id, Who.Breed, Who.Level, Id)
        {
            Name = Called?.Name ?? "",
            World = world, X = Cell.X, Y = Cell.Y, Altitude = (short)Cell.Altitude, Direction = Direction, Group = [(Who.Breed, Who.Level)],
        }.Pack())
        : Who.Hero is not null ? Who.Look is not { } look ? null
            : new SpawnedActor(ActorKind.Player, Id, (look with { World = world, X = Cell.X, Y = Cell.Y, Altitude = (short)Cell.Altitude, Direction = Direction }).ForOthers())
        : Who is not { Kind: ActorKind.Companion, Client.Character: { } character } ? null
        : new SpawnedActor(ActorKind.Monster, Id, new MonsterSheet(Id, Who.Breed, Who.Level, Id)
        {
            Kind = ActorKind.Companion, OwnerId = character.AccountId, BroughtBy = character.Id, Companion = Who.Companion,
            World = world, X = Cell.X, Y = Cell.Y, Altitude = (short)Cell.Altitude, Direction = Direction, Group = [(Who.Breed, Who.Level)],
        }.Pack());

    private Gauge CurrentGauge(FighterStat stat)
    {
        var (now, most) = Gauge(stat);
        return new Gauge((Characteristic)stat, now, most);
    }

    /// <summary>Its sheet as it will be when its passives are on.</summary>
    /// <param name="then">The same one with them.</param>
    internal FighterSheet SheetLike(Fighter then, int fight, long world)
    {
        then.Lasting.RemoveAll(each => each.Shown);      // of these it is told when they are put on
        FighterSheet sheet = Sheet(fight, world), later = then.Sheet(fight, world);
        int share = then.Lasting.Where(each => each.Effect.Action == EffectAction.HealthShare).Sum(each => each.Value);
        return sheet with
        {
            Properties = later.Properties,
            Gauges = [new Gauge(Characteristic.Health, Math.Clamp(then.MostHealth + Health - MostHealth, 1, then.MostHealth), then.HealthBefore) { More = share }, .. later.Gauges.Skip(1)],
        };
    }

    /// <summary>How many rounds more it can lie there and still be raised, once knocked out; null, for ever.</summary>
    internal int? RoundsDown { get; set; } = who.Stat(FighterStat.KnockOutTurns) is > 0 and var rounds ? rounds : who.Kind == ActorKind.Monster ? 0 : 3;

    /// <summary>What was told of it when it was called, if it was.</summary>
    internal SummonSheet? Called { get; set; }

    public FighterSheet Sheet(int fight, long world) =>
        new(Id, Who.Kind, Who.Client?.Account?.Id ?? 0, Who.Breed, Cell, Direction, world, fight)
        {
            Dead = !Alive,
            Properties = [.. Who.Properties.Except(_lost).Union(Lasting
                .Where(each => each.Effect.Action == EffectAction.Property && !each.Undone)
                .Select(each => each.Value))],
            Level = Who.Level,
            Called = Called is { } called ? called with { Health = Math.Max(1, Health), Direction = Direction } : null,
            ActsAlone = Summoner is not null && Fight.PlayerOf(this) is null,
            Gauges =
            [
                CurrentGauge(FighterStat.Health),
                CurrentGauge(FighterStat.ActionPoints),
                CurrentGauge(FighterStat.MovementPoints),
                CurrentGauge(FighterStat.WakfuPoints),
                new Gauge(Characteristic.Initiative, Who.Initiative, Who.Initiative),
                .. Armor > 0 ? [CurrentGauge(FighterStat.Armor)] : Array.Empty<Gauge>(),
                .. Shown.Select(stat => Jondo.Wakfu.Protocol.Messages.Gauge.Of((int)stat, Stat(stat))).Where(gauge => gauge.Now != 0),
            ],
        };
}
