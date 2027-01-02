using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// Carries out what a spell does, the way the client goes about it: each effect finds by itself whom it falls on, and
/// those that only gather others hand on to them the target they have found. What waits for something to happen is put
/// on somebody, and carried out from here when it does.
/// </summary>
internal sealed partial class SpellRun(Fight fight, FightSpell spell, bool critical = false)
{
    /// <summary>How deep effects are followed inside others; those of the Bellaphone go down to the tenth.</summary>
    private const int Deepest = 16;

    // State application starts a fresh effect traversal, including across nested casts.
    private const int DeepestState = 8;

    /// <summary>An amount that says to take the one of what set this off.</summary>
    private const int TheSame = -1;

    /// <param name="Forced">The amount an effect hands on to another in place of its own.</param>
    /// <param name="State">The state that does it, when it is one.</param>
    /// <param name="Cause">What set it off, when something did.</param>
    /// <param name="IsOwn">Whether it is a passive spell, of which the client knows by itself.</param>
    /// <param name="From">What on the ground does it, when it is that.</param>
    private readonly record struct Scene(
        Fighter Caster, Cell Cell, Fighter? Target, int Level, int? Forced = null, Lasting? State = null, Happening? Cause = null, Zone? From = null, bool IsOwn = false, int? Facing = null)
    {
        /// <summary>The level of the spell, the state or whatever it is that all of it comes from.</summary>
        public int Container { get; init; } = Level;

        /// <summary>What the caster had, as what is carried out now began to wait, of what it copies.</summary>
        public (int Now, int Most)? Had { get; init; }

        /// <summary>Whether what is called may come to the cell of its caster, to take it up.</summary>
        public bool Beneath { get; init; }

        /// <summary>Whether the group it is in goes by cells: then it has been given nobody (fcv.a of the client).</summary>
        public bool ByCells { get; init; }

        /// <summary>The group with an area of its own that has found the target, or the cell, there is now.</summary>
        public SpellEffect? FoundBy { get; init; }

        /// <summary>The marks of the group that has found the target there is now among all those of the fight, wherever they are; null when it looked in an area.</summary>
        public EffectTargets? FoundAnywhere { get; init; }

        /// <summary>Whether a group has given the part of the caster to somebody else.</summary>
        public bool IsHanded { get; init; }

        /// <summary>Whether the target there is now is no more than somebody a group has turned to by who it is, such as who has called the caster.</summary>
        public bool IsTurnedTo { get; init; }

        /// <summary>
        /// Who does it for the client: a trap or a glyph acts by itself and from where it is, until a group hands
        /// it on to whoever has put it. The one who has put it is still <see cref="Caster"/>, whose strength counts.
        /// </summary>
        public Fighter Doer => From is { ActsByItself: true } && !IsHanded ? From.Body : Caster;

        /// <summary>Whether it is not the spell itself that does it, but something it has left behind.</summary>
        public bool Indirect => State is not null || From is not null;
    }

    /// <summary>Whether what an effect does is indirect. What a passive spell does is too: only spells that are cast and items are not (fbI.fSl of the client).</summary>
    private bool IsIndirect(SpellEffect effect, Scene scene) => (scene.Indirect || spell.IsPassive) && !effect.Has(EffectMark.AlwaysDirect);

    /// <summary>What came of an effect: whether there was somebody, or somewhere, for it, and how much it came to.</summary>
    private readonly record struct Outcome(bool Done, int Value = 0, Fighter? Created = null)
    {
        public static Outcome operator +(Outcome one, Outcome other) => new(one.Done || other.Done, one.Value + other.Value);
    }

    public FightSpell Spell => spell;

    // Callers exclude random conditions before comparing possible centres.
    // Use the same geometry, target masks and limit as a direct effect in Run.
    internal IEnumerable<Fighter> ProjectedTargets(Fighter caster, Cell cell, SpellEffect effect, int? facing = null) =>
        ProjectedTargets(effect, new Scene(caster, cell, null, spell.Level), facing);

    private IEnumerable<Fighter> ProjectedTargets(SpellEffect effect, Scene scene, int? facing = null)
    {
        var targets = InOrder(effect, scene, TargetsOf(effect, scene, areaFacing: facing));
        if (effect.Action == EffectAction.GroupOnTargets && ValueOf(effect, 0, scene.Level) is > 0 and var most)
        {
            int order = ValueOf(effect, 3, scene.Level) ?? 0;
            var ordered = Drawn(targets, other => fight.NearestOf(other, scene.Caster.Cell), scene.Caster, 0, order);
            if (ValueOf(effect, 2, scene.Level) is not (null or 1))
                return ordered.Take(most);
            var candidates = ordered.ToList();
            if (candidates.Count <= most)
                return candidates;
            if (order is not (1 or 2))
                return [];
            // The shuffle breaks distance ties. Only a tie spanning the cutoff
            // can displace an otherwise selected fighter.
            int outside = candidates[most].DistanceTo(scene.Caster.Cell);
            return candidates.Take(most).TakeWhile(other => other.DistanceTo(scene.Caster.Cell) != outside);
        }
        return effect.MostTargets > 0 ? targets.Take(effect.MostTargets) : targets;
    }

    internal int NetTargets(Fighter caster, Cell cell, IEnumerable<SpellEffect> blows, int? facing = null)
    {
        // A single spell can have a central hit and a ring around it.
        return blows.SelectMany(blow => ProjectedTargets(caster, cell, blow, facing)).Distinct()
            .Where(other => other.Visible && !other.Gone && other.Who.Kind != ActorKind.Ground)
            .Sum(other => other.Team == caster.Team ? -1 : 1);
    }

    public void Go(Fighter caster, Cell cell, int deep = Deepest)
    {
        foreach (SpellEffect effect in critical ? spell.CriticalEffects : spell.Effects)
            Run(effect, new Scene(caster, cell, null, spell.Level), deep);
    }

    /// <summary>What a passive spell does by being there. The client puts it on by itself, so it is not told of it, unless the spell is one of ours.</summary>
    public void Stand(Fighter fighter)
    {
        foreach (SpellEffect effect in spell.Effects)
            Run(effect, new Scene(fighter, fighter.Cell, fighter, spell.Level, IsOwn: !spell.IsOurs), Deepest);
    }

    /// <summary>Carries out what was waiting, on whom it says; false when a condition or the lot says no.</summary>
    /// <param name="target">Nobody, for what goes to the cell a spell is cast at.</param>
    public bool SetOff(Lasting waiting, Fighter caster, Fighter? target, Happening cause)
    {
        SpellEffect effect = waiting.Effect;
        var scene = new Scene(caster, target?.Cell ?? cause.Aimed!.Value.Cell, target, waiting.Level, null, waiting.Source, cause, waiting.From)
            { Container = waiting.Container, Had = waiting.Had };
        if ((!TestsEachCell(effect) && !Allows(effect, scene, target, putBy: waiting.Caster)) || !fight.Luck(effect.Chance.At(waiting.Level)))
            return false;
        if (EffectAction.IsOnCells(effect))
            return OnCell(effect, scene, Deepest).Done;
        return target is not null && OnTarget(effect, scene, target, Deepest).Done;
    }

    /// <summary>Whether what an area does goes by somebody not having one of its effects already.</summary>
    internal bool IsAskedAbout(Zone zone, int effect) =>
        zone.Row.Effects.Select(spell.EffectOf).Any(row => row is not null && row.Criterion.Contains($"{effect})", StringComparison.Ordinal));

    /// <summary>Something left on the ground acts on somebody.</summary>
    /// <param name="at">Where, when it is neither where it always acts nor where that one is.</param>
    public void Act(Zone zone, Fighter fighter, Cell? at = null)
    {
        foreach (SpellEffect effect in zone.Row.Effects.Select(spell.EffectOf).OfType<SpellEffect>())
            Run(effect, new Scene(zone.Caster, at ?? (zone.ActsWhereItIs ? zone.Cell : fighter.Cell), fighter, zone.Level, From: zone), Deepest);
    }

    /// <summary>
    /// The globes that a boss of an ultimate rift leaves around it: life for the one that is too big to leave it where it stands, armor and health. Their rows have a
    /// chance of 40, but players write that the three of them come each time (https://methodwakfu.com, on the rifts), and it goes by them.
    /// </summary>
    private static readonly HashSet<int> AlwaysLeft = [315772, 315774, 315776];

    private Outcome Run(SpellEffect effect, Scene scene, int deep, bool certain = false, bool screened = false, bool due = false)
    {
        if (fight.Over || deep == 0 || !effect.IsAt(scene.Level) || !due && !HasItsRoom(effect, scene))
            return default;
        if (!due && effect.Delay.Whole(scene.Level) is > 0 and var turns)
        {
            fight.Later(scene.Caster, turns, () => Run(effect, scene, deep, certain, screened, due: true));
            return new Outcome(true);
        }

        if (!certain && !effect.Waits && !AlwaysLeft.Contains(effect.Id) && !fight.Luck(effect.Chance.At(scene.Level))) // what waits tries its luck when it is set off
            return default;
        // What clears the ground with no mark for whom, and by the kind of area alone, is for all of that kind wherever they lie. Ours, from the lesson on sight of the
        // Celestial Island, the only one that has it so: "each time you hit it, the obstacles change position". They piled up instead, unseen by the client.
        if (effect is { Action: EffectAction.ClearGround, Targets: EffectTargets.Anybody } && scene.Target is not { Who.Kind: ActorKind.Ground } && OnlyAKindOfArea.IsMatch(effect.Criterion))
        {
            int kind = ValueOf(effect, 0, scene.Level) ?? -1;
            List<Zone> gone = [.. fight.Zones.Where(zone => (kind < 0 || zone.Row.Id == kind) && Allows(effect, scene, zone.Body))];
            return Cleared(effect, scene, gone);
        }

        if (EffectAction.IsOnCells(effect) && !effect.Waits)
        {
            var target = scene.Target ?? fight.StandingAt(scene.Cell);
            return TestsEachCell(effect) || screened && target == scene.Target || Allows(effect, scene, target)
                ? OnCell(effect, scene, deep) : default;
        }

        List<Fighter> targets = [.. InOrder(effect, scene, TargetsOf(effect, scene, screened))];
        if (effect.Action == EffectAction.GroupOnTargets && ValueOf(effect, 0, scene.Level) is > 0 and var most)
            targets = [.. Drawn(targets, other => fight.NearestOf(other, scene.Caster.Cell), scene.Caster, ValueOf(effect, 2, scene.Level) ?? 1, ValueOf(effect, 3, scene.Level) ?? 0).Take(most)];
        else if (effect.MostTargets > 0)
            targets = [.. targets.Take(effect.MostTargets)];
        if (effect.Waits)
            return Together(targets, target => Wait(effect, scene, target));
        // Moment 3 concerns a single target. Moment 4 sees the completed area.
        List<Happening>? batch = targets.Count > 1 ? [] : null;
        // It is worked out for all of them before it is done to the first one (Qj.d of the client).
        List<(Fighter Target, Happening What)> ready = [.. targets.Select(target => (target, WorkedOut(effect, scene with { Target = target }, target))).Where(each => each.Item2 is not null)!];
        var result = Together(ready, each => OnTarget(effect, scene with { Target = each.Target }, each.Target, deep, batch, each.What));
        if (batch is not null)
            foreach (var hit in batch)
                fight.Raise(hit, Moment.AfterAll);
        return result;
    }

    /// <summary>
    /// Whether the cells that an effect asks to be empty are so: they are all of the fight, with nobody and nothing on them, and nobody whom it is for lies there either, such
    /// as one that has been knocked out (eZT.a of the client). It is asked as the effect comes, and no more once it is set off by something. A state does not ask for it
    /// (fdz.c). The client looks for whom it is for everywhere when the effect has no mark for cells, which would stop for ever the only ones that are so, of the jump of
    /// a monster (Air Current) and of some traps: ours, only in those cells.
    /// </summary>
    private bool HasItsRoom(SpellEffect effect, Scene scene) => !effect.WantsEmpty || effect.ParentKind == "STATE"
        || EmptyOf(effect, scene) is var cells && cells.All(cell => fight.IsEmpty(cell.X, cell.Y)) && !IsSomebodyIn(effect, scene, cells);

    private bool IsSomebodyIn(SpellEffect effect, Scene scene, HashSet<(int, int)> cells) =>
        fight.Fighters.Any(each => !each.Gone && (each.Alive || fight.CanBeRaised(each)) && each.Body(each.Cell).Any(cells.Contains) && Fits(effect.Targets, each, scene));

    private HashSet<(int X, int Y)> EmptyOf(SpellEffect effect, Scene scene) => [.. EffectArea.Cells(effect.EmptyArea, effect.EmptySize, scene.Cell, FacingOf(scene))];

    /// <summary>Those who come first, for what does not take them all.</summary>
    private static IEnumerable<Fighter> InOrder(SpellEffect effect, Scene scene, IEnumerable<Fighter> all)
    {
        static float Health(Fighter fighter) => fighter.MostHealth > 0 ? (float)fighter.Health / fighter.MostHealth : 0;
        return effect.Has(EffectMark.LeastHealthFirst) ? all.OrderBy(Health)
            : effect.Has(EffectMark.MostHealthFirst) ? all.OrderByDescending(Health)
            : effect.Has(EffectMark.NearestFirst) ? all.OrderBy(other => other.DistanceTo(scene.Cell))
            : effect.Has(EffectMark.FarthestFirst) ? all.OrderByDescending(other => other.DistanceTo(scene.Cell))
            : all;
    }

    /// <summary>By lot, or from the nearest to the caster on, or from the farthest; the lot settles those that are as far.</summary>
    private IEnumerable<T> Drawn<T>(IEnumerable<T> all, Func<T, Cell> at, Fighter caster, int byLot, int order)
    {
        const int nearestFirst = 1, farthestFirst = 2;
        if (byLot == 1)
            all = [.. all.OrderBy(_ => fight.Next(int.MaxValue))];
        return order switch
        {
            nearestFirst => all.OrderBy(each => Arena.Distance(at(each), caster.Cell)),
            farthestFirst => all.OrderByDescending(each => Arena.Distance(at(each), caster.Cell)),
            _ => all,
        };
    }

    /// <summary>What is not whole is one more now and then: a half, every other time.</summary>
    private int ByLot(double number) => (int)Math.Floor(number) + (fight.Luck((float)(100 * (number - Math.Floor(number)))) ? 1 : 0);

    private static Outcome Together<T>(IEnumerable<T> all, Func<T, Outcome> each) =>
        all.ToList().Aggregate(default(Outcome), (sum, one) => sum + each(one));

    /// <summary>What waits stays on the target, or on the caster if it says so, until it is time.</summary>
    private Outcome Wait(SpellEffect effect, Scene scene, Fighter target)
    {
        int turns = effect.Turns.Whole(scene.Level);
        if (turns == 0 && !effect.EndsWithTurn)
            return default;
        fight.Stay(new Lasting(fight.NextNumber(), effect, scene.Caster, effect.StaysOnCaster ? scene.Caster : target, turns)
        {
            Target = target, Level = scene.Level, Container = scene.Container, Source = scene.State, From = scene.From, EndsWithTurn = effect.EndsWithTurn, Run = this,
            Times = effect.Times.Whole(scene.Level),
            Had = effect.Action == EffectAction.CopyOnce && ValueOf(effect, 0, scene.Level) is { } stat ? scene.Caster.Gauge((FighterStat)stat) : null,
            // Nobody is told of what only waits, but for what has something to draw from then on, such as the venom of an Arachnee. Ours: not for a row that has been
            // put out of use with a condition that never holds, as the one of the bombs of the Rogue; the client would draw it all the same.
            Shown = effect.DrawsFromTheStart && !Never.IsMatch(effect.Criterion) && !scene.IsOwn && (effect.StaysOnCaster ? scene.Caster : target).Who.Kind != ActorKind.Ground,
        });
        return new Outcome(true);
    }

    private IEnumerable<Fighter> TargetsOf(SpellEffect effect, Scene scene, bool screened = false, int? areaFacing = null)
    {
        // A draw already tested its original target. Other recipients in the area
        // still need their own checks. Waiting effects check when triggered.
        bool CanGo(Fighter target) => effect.Waits || screened && target == scene.Target || Allows(effect, scene, target);
        EffectTargets who = effect.Targets & ~EffectTargets.EvenHidden;
        // A state on an object (and its listeners) belongs to that object alone,
        // even if someone can stand on its cell. Ordinary area hits still reach occupants. And so does what comes to somebody that its spell
        // has just brought there and acts for: whoever Vampyrmortis takes to the platform.
        if (scene.Target is { Who.Kind: ActorKind.Ground } body && !(scene.IsHanded && scene.Caster is { Who.Kind: not ActorKind.Ground } brought && brought.Cell == body.Cell) && who == EffectTargets.InArea
            && effect.Area == AreaShape.Point && (effect.Action == EffectAction.PutState || effect.Waits && scene.State?.Holder == body
                // An aura is always where its bearer is: what is grouped for the aura is not done once more for the bearer.
                || EffectAction.Gathers(effect.Action) && fight.Zones.Any(zone => zone.Body == body && zone.Carrier is not null)))
            return !body.Gone && CanGo(body) ? [body] : [];
        // With nobody given it is for whoever meets its condition, wherever that is: the Transition looks so for the one it has marked.
        if (who == EffectTargets.Anybody && scene.ByCells && effect.Criterion.Contains("\"target\"", StringComparison.OrdinalIgnoreCase))
            return fight.Fighters.Where(each => each.Present && CanGo(each));
        // A group that has turned to who has called its caster, for its health or to act in its name, goes back to the one that the
        // spell came to by the mark it has left on it: the Voodoll's Totemic Ritual, for the armor around the tree.
        if (who == EffectTargets.Anybody && scene.IsTurnedTo && !effect.Waits && AsksForMark.IsMatch(effect.Criterion) && !CanGo(scene.Target!))
            return fight.Fighters.Where(each => each.Present && CanGo(each));
        // The vault glob's death is the trigger target, but the removal and kill
        // inside its reaction belong to the shell that released it (state 2982).
        if (effect.Id is 117417 or 117421 && scene.State?.Holder is { } shell
            && scene.Cause?.OutsideTarget is { Who.Breed: 3170 } glob)
            return glob.Summoner == shell && shell.Present && CanGo(shell) ? [shell] : [];
        // What says that it looks in some cells and has none to look in is for whoever it has come to: a state does all of its own to who is in it, and a group
        // to whom it has found, and neither looks for anybody (fdz.c, fcv.a and Qj.a of the client). The look of the Dragon Form of the Osamodas is so.
        if ((who == EffectTargets.Anybody || who == EffectTargets.InArea && effect.Area == AreaShape.Nothing) && scene.Target is { } given)
            return CanGo(given) ? [given] : [];
        // What has come beneath its caster shares the cell with it until it takes it up: each has only what is its own.
        if (scene.Target is { Who.Kind: not ActorKind.Ground, CarriedBy: null } sharing && who == EffectTargets.InArea && effect.Area == AreaShape.Point
            && sharing.Cell == scene.Cell && fight.Fighters.Any(other => other != sharing && other.Alive && !other.Gone && other.CarriedBy is null && other.Cell == sharing.Cell))
            return CanGo(sharing) ? [sharing] : [];
        // A state does all of its own to who is in it, whatever side a row of it names when it has no cells to look in (fdz.c of the client, that hands it on and looks at no
        // mark): the strength of a Moowolf in the full moon is its own, where with three of them each had it three times, and Satisfaction is the end of the Castuc that has it.
        // So it is when a row names the caster: that says nothing of who has put the state. Those that the Poisoned Wind of a Sadida reaches hurt less, and not the Sadida.
        if (scene.State is { State: { } itsState, Holder: { } bearer } && effect.ParentKind == "STATE" && effect.Parent == itsState.Id && effect.Action != EffectAction.GroupOnTargets
            && ((who & EffectTargets.Caster) != 0 || !effect.Targets.HasFlag(EffectTargets.InArea) && (who & (Sides | EffectTargets.NotCaster)) != 0))
            return CanGo(bearer) ? [bearer] : [];
        // Its group has already gone over the very same area: what it says again is only for the client to show, and it is for the one
        // that has been found. Shiny Orbs and Moonbeam have it so in the rows of a hit, or of a critical one, and a single cell in the others.
        if (scene.Target is { Who.Kind: not ActorKind.Ground } found && Repeats(effect, scene) && Fits(effect.Targets, found, scene))
            return CanGo(found) ? [found] : [];
        // The same for a group that has gone over everybody of a side: the client does each of its effects on the one it has come to
        // (fcv.a hands it on, Qj.a looks for nobody else). Maelstrom of Imagorila hit each of six players six times.
        if (scene is { Target: { Who.Kind: not ActorKind.Ground } one, FoundAnywhere: { } marks } && who == (marks & ~EffectTargets.EvenHidden) && Fits(effect.Targets, one, scene))
            return CanGo(one) ? [one] : [];
        // Without a mark for the area it goes for whoever fits, wherever it is: such as the caster, or everybody who meets its condition.
        HashSet<(int, int)>? area = !who.HasFlag(EffectTargets.InArea) && (who != EffectTargets.Anybody || effect.Area == AreaShape.Nothing)
            ? null
            : [.. AreaOf(effect, scene, areaFacing)];
        IEnumerable<Fighter> all = fight.Fighters.Concat(fight.Zones
            .Where(zone => zone.Row.IsTarget || (effect.Targets & (EffectTargets.AreasToo | EffectTargets.EffectArea)) != 0
                || (zone.Body == scene.Target && effect.Targets == EffectTargets.InArea)) // a group within another that went to it
            .Select(zone => zone.Body));
        bool asksForFallen = effect.Action is EffectAction.Raise or EffectAction.Capture || effect.Targets.HasFlag(EffectTargets.KnockedOut)
            || effect.Criterion.Contains("IsOffPlay", StringComparison.OrdinalIgnoreCase)
            || effect.Criterion.Contains("IsOutOfPlay", StringComparison.OrdinalIgnoreCase);
        // A passenger is absent from the area, but not from what goes to somebody by who it is, wherever that is: the claw of
        // the Black Bow Meow works through its Ecaflip, who may be up on its tree.
        // And what a group has for the one it has already come to finds it there too.
        bool byWho = area is null && who != EffectTargets.Anybody;
        // Whoever a death is told of is still there for the groups that ask who it was: "on killing an enemy" goes by its side.
        return all.Where(fighter => !fighter.Gone && (fighter.Alive || asksForFallen || fighter == scene.Target && EffectAction.Gathers(effect.Action) && fight.IsFalling(fighter))
            && (fighter.CarriedBy is null || byWho || fighter == scene.Target) && Fits(effect.Targets, fighter, scene)
            && (area is null || fighter.Body(fighter.Cell).Any(area.Contains)) && CanGo(fighter));
    }

    [System.Text.RegularExpressions.GeneratedRegex("""^\s*IsSpecificArea\(\d+\)\s*$""", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex OnlyAKindOfArea { get; }

    [System.Text.RegularExpressions.GeneratedRegex("""(^|\band)\s*False\s*$""", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Never { get; }

    [System.Text.RegularExpressions.GeneratedRegex("""^\s*HasEffectWithSpecificId\("target",""", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex AsksForMark { get; }

    /// <summary>Whether what an effect reaches is what its group did. Another group may well start again from there: a shot that rebounds.</summary>
    private static bool Repeats(SpellEffect effect, Scene scene) => scene.FoundBy is { } group && effect.Targets.HasFlag(EffectTargets.InArea)
        && !EffectAction.Gathers(effect.Action) && effect.Action != EffectAction.GroupOnTargets
        && effect.Area == group.Area && effect.AreaSize.SequenceEqual(group.AreaSize);

    /// <summary>What a group hands on besides whom it has come to: a group for a single cell goes on with the area of the one above.</summary>
    private static Scene Come(Scene scene, SpellEffect group, Fighter target) => scene with
    {
        Cell = target.Cell,
        FoundBy = group.Area is not (AreaShape.Point or AreaShape.Nothing) && group.Targets.HasFlag(EffectTargets.InArea) ? group
            : scene.Target is null || scene.Target == target ? scene.FoundBy : null,
        FoundAnywhere = !group.Targets.HasFlag(EffectTargets.InArea) && (group.Targets & Sides) != 0 ? group.Targets : null,
        IsTurnedTo = !group.Targets.HasFlag(EffectTargets.InArea)
            && (group.Targets & (EffectTargets.Summoner | EffectTargets.OriginalController | EffectTargets.AreaOwner)) != 0,
    };

    /// <summary>The marks that several may have at once.</summary>
    private const EffectTargets Sides = EffectTargets.Enemies | EffectTargets.Allies | EffectTargets.OtherAllies | EffectTargets.Players;

    /// <summary>The way in which the areas are turned: from who casts to where it is cast.</summary>
    private int FacingOf(Scene scene) =>
        scene.Cell == scene.Caster.Cell ? scene.Facing ?? scene.Caster.Direction : Fight.Towards(fight.CastFrom ?? scene.Caster.Cell, scene.Cell);

    private IEnumerable<(int X, int Y)> AreaOf(SpellEffect effect, Scene scene, int? areaFacing = null)
    {
        // Linked Soul in 1.94.3 repeats the left offset and omits the rear.
        // Its final pulse hits all four adjacent cells regardless of facing.
        if (effect.Id == 183970 && effect.Area == AreaShape.FreeCells && effect.AreaSize is [1, 0, 0, -1, 0, 1, 0, -1])
            return EffectArea.Cells(AreaShape.Ring, [1, 1], scene.Cell, 1);
        return EffectArea.Cells(effect.Area, effect.AreaSize, scene.Cell, areaFacing ?? FacingOf(scene));
    }

    private bool Fits(EffectTargets marks, Fighter fighter, Scene scene)
    {
        Fighter caster = scene.Caster;
        bool Has(EffectTargets mark) => (marks & mark) != 0;
        bool ally = fighter.Team == caster.Team, area = fighter.Who.Kind == ActorKind.Ground;
        return !(Has(EffectTargets.EffectArea) && !area)
            && !(Has(EffectTargets.NotArea | EffectTargets.Fighter) && area)
            && !(Has(EffectTargets.Caster) && fighter != (Has(EffectTargets.AreasToo) || scene.From?.Row.IsTarget == true ? scene.Doer : caster))
            && !(Has(EffectTargets.NotCaster) && (fighter == caster || fighter == scene.Doer))
            && !(Has(EffectTargets.Allies) && !ally)
            && !(Has(EffectTargets.OtherAllies) && (!ally || fighter == caster))
            && !(Has(EffectTargets.Enemies) && ally)
            && !(Has(EffectTargets.Players) && fighter.Id <= 0)
            && !(Has(EffectTargets.Monsters) && fighter.Id > 0)
            && !(Has(EffectTargets.NotSummoned) && fighter.Summoner is not null)
            && !(Has(EffectTargets.Summoned) && fighter.Summoner is null)
            && !(Has(EffectTargets.OwnSummon) && fighter.Summoner != caster)
            && !(Has(EffectTargets.NotOwnSummon) && fighter.Summoner == caster)
            && !(Has(EffectTargets.Summoner) && caster.Summoner != fighter)
            && !(Has(EffectTargets.OwnArea) && fight.Zones.FirstOrDefault(zone => zone.Body == fighter)?.Caster != caster)
            && !(Has(EffectTargets.AreaOwner) && scene.From?.Caster != fighter)
            && !(Has(EffectTargets.NotAreaOwner) && (scene.From is not { } from || from.Caster == fighter))
            && !(Has(EffectTargets.KnockedOut) && fighter.Alive)
            && !(Has(EffectTargets.OnTheGround) && area && fight.ZoneOf(fighter) is not ({ Blocks: true } or { Hides: true }))
            && !(Has(EffectTargets.InPlay) && (area || !fighter.Present))
            && !(Has(EffectTargets.OriginalController) && fighter != FightQuestions.Player(caster))
            && !Has(EffectTargets.OnlySomethingElse);
    }

    /// <param name="putBy">Who put on what had been waiting, when its row gives the part of the caster to somebody else.</param>
    private bool Allows(SpellEffect effect, Scene scene, Fighter? target, IReadOnlyDictionary<Cell, int>? steps = null, Fighter? putBy = null) =>
        effect.Criterion.Length == 0
        || Criterion.Holds(effect.Criterion, new FightQuestions(fight, scene.Caster, target, scene.Cell, spell, scene.Level, scene.Cause, steps: steps, doer: scene.Doer, asked: effect, putBy: putBy).Answer);

    // A group can start on an occupied fighter and then draw cells relative to that fighter.
    // Check geometry and the prospective target at each candidate, before the draw.
    private static bool TestsEachCell(SpellEffect effect) => effect.Action == EffectAction.GroupOnCells
        && (effect.Values.Count > 2 ? effect.Values[2].Rounded(1) == 1
            : effect.Targets.HasFlag(EffectTargets.EffectArea) || CellTests.Any(test => effect.Criterion.Contains(test, StringComparison.OrdinalIgnoreCase)));

    private static readonly string[] CellTests = ["IsTargetCellFree", "IsFreeCell", "CellContains", "HasLineOfSight", "HasValidPathToTarget", "IsObstacle",
        "IsOnBorderCell", "IsInAlignment", "IsInDiagonal", "GetDistanceBetweenCasterAndTarget", "GetDistanceToClosestSpecificArea",
        "GetDistanceBetweenTargetAndNearestAllyBeacon", "\"target\"", "'target'"];

    private static bool MovesCaster(SpellEffect effect) =>
        effect.Action is EffectAction.TeleportCaster or EffectAction.Approach or EffectAction.GoAway;

    /// <summary>What needs a place more than somebody on it.</summary>
    private Outcome OnCell(SpellEffect effect, Scene scene, int deep)
    {
        // The selected cell is a destination. The fighter affected by the move is the caster.
        if (MovesCaster(effect))
            return OnTarget(effect, scene, scene.Caster, deep);
        switch (effect.Action)
        {
            case EffectAction.GroupByDistance or EffectAction.GroupByLot or EffectAction.GroupTimes:
                return Gather(effect, scene, scene.Target, deep);
            case EffectAction.GroupOnCells:
                int most = ValueOf(effect, 0, scene.Level) ?? 0;
                bool needsSomebody = ValueOf(effect, 1, scene.Level) != 0;
                bool check = TestsEachCell(effect);
                var steps = effect.Criterion.Contains("HasValidPathToTarget", StringComparison.OrdinalIgnoreCase)
                    ? FightQuestions.StepsFrom(fight, scene.Caster.Cell) : null;
                bool zones = effect.Targets.HasFlag(EffectTargets.EffectArea);
                // With no shape of its own it goes for the whole arena, as in the client. In a bounded draw,
                // excluding a glyph must still leave cells with no glyph eligible.
                bool ground = zones || effect.Criterion.Contains("CellContainsSpecificEffectArea", StringComparison.OrdinalIgnoreCase);
                bool global = effect.Area == AreaShape.Nothing && (!ground || most > 0 && effect.Targets == EffectTargets.Anybody);
                IEnumerable<Cell> cells;
                if (global)
                {
                    cells = fight.Arena.Nearest(scene.Cell);
                    if (Within(effect, scene.Level).FirstOrDefault()?.Action is EffectAction.Summon or EffectAction.TeleportCaster)
                        cells = cells.Where(fight.IsFree);
                }
                else if (effect.Area == AreaShape.Nothing)
                    cells = fight.Zones.Select(zone => zone.Cell).Distinct();
                else
                    cells = AreaOf(effect, ValueOf(effect, 4, scene.Level) == 1 ? scene with { Cell = scene.Caster.Cell } : scene)
                        .Select(at => fight.Arena.At(at.X, at.Y)).OfType<Cell>();
                // Several zones can share a cell. Pick one that satisfies the condition, once per cell.
                IEnumerable<Scene> Eligible()
                {
                    HashSet<Fighter> big = [];           // a body of several cells is there once
                    foreach (Cell cell in cells)
                    {
                        IEnumerable<Fighter?> at = zones ? fight.Zones.Where(zone => zone.Cell == cell).Select(zone => (Fighter?)zone.Body)
                            : [fight.StandingAt(cell)];
                        foreach (var target in at)
                        {
                            if (target is null && needsSomebody || target is { Radius: > 0 } && big.Contains(target))
                                continue;
                            var candidate = scene with { Cell = cell, Target = target };
                            if (check && !Allows(effect, candidate, target, steps))
                                continue;
                            if (target is { Radius: > 0 })
                                big.Add(target);
                            yield return candidate;
                            break;
                        }
                    }
                }
                var eligible = Drawn(Eligible(), candidate => candidate.Cell, scene.Caster, ValueOf(effect, 6, scene.Level) ?? 1, ValueOf(effect, 7, scene.Level) ?? 0);
                return Together(most > 0 ? eligible.Take(most) : eligible,
                    candidate => Children(effect, candidate, deep));
            case EffectAction.Summon:
                return new Outcome(Summon(effect, scene));
            case EffectAction.DoubleOfSeed or EffectAction.DoubleOfIce or EffectAction.DoubleOfMask:
                return new Outcome(Double(effect, scene));
            case EffectAction.SummonCaptive:
                return new Outcome(fight.SummonCaptive(scene.Caster, effect, spell.SummonOf, scene.Cell,
                    ValueOf(effect, 0, scene.Level) ?? 100, ValueOf(effect, 1, scene.Level) ?? 100,
                    ValueOf(effect, 3, scene.Level) ?? 1, Arrival(effect, scene)));
            case EffectAction.Throw:
                return scene.Caster.Carries is { } load ? OnTarget(effect, scene, load, deep) : default;
            case EffectAction.LeaveOnGround or EffectAction.LeaveThing or EffectAction.LeaveTrap or EffectAction.LeaveForController when spell.AreaOf(ValueOf(effect, 0, scene.Level) ?? 0) is { } row:
                // With a third number of 1 it is not taken away when the effect that left it, or its state, is over (fdf of the client).
                bool remains = ValueOf(effect, 2, scene.Level) == 1;
                // Ours: what nobody can go through nor break is not put again where it stands already. Vampyro raises his platform at the start of every turn
                // of the fight, as his state says, and there were dozens of them one over another.
                if (effect.Action == EffectAction.LeaveThing && effect.Turns.Whole(scene.Level) == 0 && fight.Zones.FirstOrDefault(zone => zone.Row.Id == row.Id && zone.Cell == scene.Cell && zone is { Blocks: true, CanBeBroken: false }) is { } standing)
                    return new Outcome(true, Created: standing.Body);
                // The hours of a dial that is moved are of who called the dial (fdh of the client).
                Fighter leaves = effect.Action == EffectAction.LeaveForController && scene.Caster.Summoner is { } summoner ? summoner : scene.Caster;
                Zone placed = fight.Leave(this, effect, row, leaves, scene.Cell, ValueOf(effect, 1, scene.Level) ?? scene.Level,
                    remains ? 0 : effect.Turns.Whole(scene.Level), ValueOf(effect, 3, scene.Level) is >= 0 and var facing ? facing : null, scene.State);
                return new Outcome(true, Created: effect.Action == EffectAction.LeaveThing ? placed.Body : null);
            case EffectAction.ClearGround:
                int kind = ValueOf(effect, 0, scene.Level) ?? -1;
                Cleared(effect, scene, [.. fight.Zones.Where(zone => (kind < 0 || zone.Row.Id == kind) && zone.Cell == scene.Cell)]);
                break;
            case EffectAction.ClearBlock:
                int blocks = ValueOf(effect, 0, scene.Level) ?? -1;
                HashSet<(int, int)> within = [.. AreaOf(effect, scene)];
                Cleared(effect, scene, [.. fight.Zones.Where(zone => zone.Stands && (blocks < 0 || zone.Row.Id == blocks) && (effect.Area == AreaShape.Nothing || within.Contains((zone.Cell.X, zone.Cell.Y))))]);
                break;
            case EffectAction.ClearKindOnGround or EffectAction.ClearCell:
                int which = ValueOf(effect, 0, scene.Level) ?? -1;
                Cleared(effect, scene, [.. fight.Zones.Where(zone => (which < 0 || zone.Row.Id == which) && (effect.Action == EffectAction.ClearKindOnGround || zone.Covers(scene.Cell)))]);
                break;
            case EffectAction.GroupInSymmetry:
                return Faced(effect, scene) is { } faced ? Children(effect, scene with { Cell = faced, Target = fight.StandingAt(faced) }, deep) : default;
            case EffectAction.GroupSomeByLot:
                return Children(effect, scene, deep);
            case EffectAction.CastSpell:
                return new Outcome(CastOther(effect, scene, scene.Cell, deep));
            case EffectAction.AimElsewhere:
                if (scene.Cause is { Aimed: not null } cast && fight.Arena.At(scene.Cell.X, scene.Cell.Y) is { } aside)
                    cast.Elsewhere = aside;
                return new Outcome(true);
            case EffectAction.NothingOnCell:
                fight.Play(scene.Caster, null, effect, scene.Cell);
                return new Outcome(true);
            default:                                     // a group told to go by cells and not by targets
                if (EffectAction.Gathers(effect.Action))
                {
                    Cell[] around = [.. AreaOf(effect, scene).Select(at => fight.Arena.At(at.X, at.Y)).OfType<Cell>()];
                    Scene there = scene with { Target = null, FoundBy = effect.Area is AreaShape.Point or AreaShape.Nothing ? scene.FoundBy : effect };
                    Outcome done = LevelOf(effect, there, null) is { } own ? Children(effect, there with { Level = own }, deep, own: true, around) : Children(effect, there, deep, cells: around);
                    if (done.Done)
                        fight.Play(scene.Caster, null, effect, scene.Cell);
                    return done;
                }
                break;
        }

        return new Outcome(true);
    }

    /// <summary>Takes things away from the ground, with what is seen where each one was: the portals of the Exodus of the Eliotrope.</summary>
    private Outcome Cleared(SpellEffect effect, Scene scene, IReadOnlyList<Zone> gone)
    {
        foreach (Zone zone in gone)
        {
            Cell cell = zone.Cell;
            fight.Clear(zone);
            fight.Play(scene.Caster, null, effect, cell);
        }

        return new Outcome(gone.Count > 0);
    }

    internal Challenger? SummonedBy(Fighter caster, SpellEffect effect, int? at = null)
    {
        const int ofSpell = -1, ofCaster = -2;
        int current = at ?? spell.Level;
        int level = ValueOf(effect, 1, current) switch
        {
            null or ofSpell => current,
            ofCaster => caster.Who.Level,
            { } given => Math.Max(0, given),
        };
        return spell.SummonOf(ValueOf(effect, 0, current) ?? 0, level);
    }

    private bool Summon(SpellEffect effect, Scene scene)
    {
        if (SummonedBy(scene.Caster, effect, scene.Level) is not { } who)
            return false;
        // The client summons Minibulia before removing the egg in the same effect group.
        bool hatch = effect.Id == 238804 && scene.Caster.Who.Breed == 4400 && who.Breed == 4211;
        if (hatch)
        {
            scene = scene with { Cell = scene.Caster.Cell };
            if (fight.DungeonRun is { } run && fight.Being is { } being)
                who = who with { Passives = [being(Stasis.StateOf(run.Dungeon.StasisProfile), Stasis.Clamp(run.Level)), .. who.Passives] };
        }
        return (fight.IsFree(scene.Cell) || (scene.Beneath || hatch) && fight.StandingAt(scene.Cell) == scene.Caster)
            && fight.Summon(scene.Caster, effect, who, scene.Cell, ValueOf(effect, 4, scene.Level) is >= 0 and <= 1 and var team ? fight.NumberOf(team) : scene.Caster.Team,
                ValueOf(effect, 3, scene.Level) is >= 0 and var facing ? facing : null,
            ValueOf(effect, 6, scene.Level) ?? 1, (SummonedAfter)(ValueOf(effect, 5, scene.Level) ?? (int)SummonedAfter.Caster), arrival: Arrival(effect, scene)) is not null;
    }

    /// <summary>
    /// Somebody like the caster, or like the target, with the numbers it has at that moment (eLS of the client). What makes a double different from
    /// who it copies, such as less health, comes in the effects that follow.
    /// </summary>
    private bool Double(SpellEffect effect, Scene scene)
    {
        const int ofMask = 1, ofSeed = 2, ofIce = 3;
        (int kind, int breed, int most) = effect.Action switch
        {
            EffectAction.DoubleOfSeed => (ofSeed, 1549, 3), EffectAction.DoubleOfIce => (ofIce, 2349, 4), _ => (ofMask, 2382, 20),
        };
        Fighter? like = kind == ofMask ? scene.Caster : scene.Target ?? fight.StandingAt(scene.Cell);
        if (like is null || spell.SummonOf(breed, like.Who.Level) is not { } body)
            return false;
        Cell cell = kind == ofSeed ? scene.Caster.Cell : scene.Cell;
        if (kind == ofIce && !fight.IsFree(cell))        // the client does not say where when somebody is there: ours
            cell = fight.Arena.Nearest(cell).Where(fight.IsFree).DefaultIfEmpty(cell).First();

        static bool Calls(FightSpell of, SpellEffect inner) =>
            inner.Action == EffectAction.Summon || EffectAction.IsDouble(inner.Action) || of.Inside(inner).Any(child => Calls(of, child));
        const int whole = 100;
        int percent = ValueOf(effect, 0, scene.Level) is > 0 and var part ? part : whole;
        int Share(int value) => (int)Math.Ceiling(value * (percent / (double)whole));
        Dictionary<FighterStat, int> now = Enum.GetValues<FighterStat>().Distinct().ToDictionary(stat => stat, stat => Share(like.Stat(stat)));
        // The spirit has the spells of who wears the mask; the others have a few of those that hit, and nobody has those that call more.
        FightSpell[] spells = kind == ofMask ? [.. like.Who.Spells]
            : [.. like.Who.Spells.Where(each => each.Element is not (null or Element.Support or Element.Neutral)
                && !each.Effects.Any(inner => Calls(each, inner))).Take(most)];
        Challenger who = body with
        {
            Level = like.Who.Level, Name = like.Who.Name, Female = like.Who.Female, Health = Math.Max(1, Share(like.MostHealth)), Spells = spells,
            ActionPoints = like.MostActionPoints, MovementPoints = like.MostMovementPoints, WakfuPoints = like.WakfuPoints,
            Stat = stat => now.GetValueOrDefault(stat),
        };
        var copy = new DoubleSheet(kind, percent, like.Who.Appearance, [.. spells.Select(each => (each.Uid, each.Id, each.Level))], like.Sheet(fight.Id, fight.Arena.World).Gauges)
            { TellsLevels = kind != ofMask };
        return fight.Summon(scene.Caster, effect, who, cell, scene.Caster.Team, null, arrival: Arrival(effect, scene), copy: copy) is not null;
    }

    private Happening Arrival(SpellEffect effect, Scene scene) =>
        new(FightEvent.Of(effect, IsIndirect(effect, scene), false), scene.Caster, null)
        {
            Effect = effect, Spell = spell, Indirect = IsIndirect(effect, scene), OfGround = scene.From is not null, Critical = effect.Critical, State = scene.State?.State?.Id ?? 0,
        };

    /// <summary>The cell at the same distance on the other side of the caster, or of the cell itself; or a quarter of a turn away.</summary>
    private Cell? Faced(SpellEffect effect, Scene scene)
    {
        const int quarter = 0, threeQuarters = 2;
        (Cell middle, Cell from) = ValueOf(effect, 0, scene.Level) == 1 ? (scene.Cell, scene.Caster.Cell) : (scene.Caster.Cell, scene.Cell);
        (int x, int y) = (from.X - middle.X, from.Y - middle.Y);
        (x, y) = ValueOf(effect, 1, scene.Level) switch { quarter => (-y, x), threeQuarters => (y, -x), _ => (-x, -y) };
        return fight.Arena.At(middle.X + x, middle.Y + y);
    }

    /// <summary>Another spell of whoever casts, at the same level; it pays for it unless the effect says no.</summary>
    private bool CastOther(SpellEffect effect, Scene scene, Cell cell, int deep)
    {
        if (deep <= 1 || spell.SpellOf(ValueOf(effect, 0, scene.Level) ?? 0, scene.Level) is not { } other)
            return false;
        return fight.CastWithin(scene.Caster, other, cell, ValueOf(effect, 2, scene.Level) is null or 1);
    }

    /// <summary>A group may react to a death; any other effect needs somebody alive each time that others may have come in, whoever takes it then.</summary>
    private bool Eligible(SpellEffect effect, Fighter target) => !target.Gone
        && (target.Alive || EffectAction.Gathers(effect.Action) || effect.Action is EffectAction.Raise or EffectAction.Capture)
        && (target.Who.Kind != ActorKind.Ground || EffectAction.IsForAreas(effect.Action)
            || effect.DamageElement != null && (fight.ZoneOf(target) is { CanBeBroken: true } || fight.Arena.World == 948 && fight.ZoneOf(target)?.Row.Id is 903 or 905 or 907));

    /// <summary>The first of the steps of <see cref="OnTarget"/>: what comes before an effect is worked out, and how much it is. Nothing when it is not for that target.</summary>
    private Happening? WorkedOut(SpellEffect effect, Scene scene, Fighter target)
    {
        fight.Hears(effect);                             // what a challenge waits for may come to somebody who has just fallen
        if (!Eligible(effect, target))
            return null;
        bool indirect = IsIndirect(effect, scene), fromBehind = Blow.IsFromBehind(scene.Caster, target);
        var what = new Happening(HurtsInstead(effect, target) ? new HashSet<int>() : FightEvent.Of(effect, indirect, fromBehind), scene.Caster, target)
        {
            Effect = effect, Spell = spell, Indirect = indirect, OfGround = scene.From is not null, Critical = effect.Critical, State = scene.State?.State?.Id ?? 0,
            AppliedState = effect.Action == EffectAction.PutState ? ValueOf(effect, 0, scene.Level) ?? 0 : 0,
        };
        what.WorkOut = other => Amount(effect, scene, other, what.Bonus);
        fight.Raise(what, Moment.BeforeWorkingOut);
        target = what.Target ?? target;
        if (!Eligible(effect, target))
            return null;
        what.Value = Amount(effect, scene, target, what.Bonus);
        what.Blocked = effect.DamageElement is not null && fight.Blocks(scene.Caster, target, effect);
        return what;
    }

    /// <summary>
    /// An effect on somebody, in the three steps in which others may come in: before it is worked out, before it is done,
    /// and once it is done.
    /// </summary>
    /// <param name="ready">What <see cref="WorkedOut"/> already did for this target.</param>
    private Outcome OnTarget(SpellEffect effect, Scene scene, Fighter target, int deep, List<Happening>? batch = null, Happening? ready = null)
    {
        if ((ready ?? WorkedOut(effect, scene, target)) is not { } what)
            return default;
        Fighter caster = scene.Caster;
        target = what.Target ?? target;
        fight.Raise(what, Moment.BeforeDoing);
        fight.Reaches(what);
        target = what.Target ?? target;                  // somebody may have come in between
        if (!Eligible(effect, target))
            return default;
        if (MovesCaster(effect) && (target != caster || fight.Over))
            return default;
        bool? moved = effect.Action switch
        {
            EffectAction.TeleportCaster => (ValueOf(effect, 2, scene.Level) == 1 || effect.Has(EffectMark.MovesAnybody)
                || !caster.Has(FightProperty.Stabilized) && !caster.Has(FightProperty.CannotTeleport))
                && fight.Teleport(caster, caster, scene.Cell, effect, taken: ValueOf(effect, 3, scene.Level) == 0),
            EffectAction.Approach => fight.Approach(caster, scene.Cell, effect.Values.Count == 0 ? null : what.Value, effect),
            EffectAction.GoAway => fight.GoAway(caster, scene.Cell, what.Value, effect),
            EffectAction.Push or EffectAction.Pull => Shove(effect, scene, target, what.Value, deep),
            EffectAction.Swap => fight.Swap(caster, target, effect, through: ValueOf(effect, 0, scene.Level) == 1),
            EffectAction.TeleportTarget => fight.Teleport(caster, target, scene.Cell, effect,
                taken: ValueOf(effect, 3, scene.Level) == 0, through: ValueOf(effect, 2, scene.Level) == 1),
            EffectAction.Carry => fight.Carry(caster, target, effect),
            EffectAction.Throw => caster.Carries == target && !fight.Over && fight.Throw(caster, scene.Cell,
                AreaOf(effect, scene).Select(at => fight.Arena.At(at.X, at.Y)).OfType<Cell>(), effect, ValueOf(effect, 0, scene.Level) == 1),
            _ => null,
        };
        Outcome outcome;
        if (moved is { } didMove)
            outcome = new Outcome(didMove);
        else if (effect.Action == EffectAction.CastSpell)
            outcome = new Outcome(CastOther(effect, scene, target.Cell, deep));
        else if (EffectAction.Gathers(effect.Action) || effect.Action is EffectAction.GroupOnTargets or EffectAction.GroupByLot
                or EffectAction.GroupByDistance or EffectAction.GroupSomeByLot or EffectAction.GroupTimes or EffectAction.OneAfterAnother
                or EffectAction.GroupForEachAlly or EffectAction.GroupByPowers or EffectAction.GroupByDifficulty or EffectAction.GroupByDungeon)
        {
            outcome = Gather(effect, Come(scene, effect, target), target, deep);
            // A group may have something to show of its own, such as what is seen when a Drhellzerker of the Enutrof ends. Told that it has been
            // done, the client only shows it, and does nothing of what is inside (aVD.cYv and fcv.c).
            if (outcome.Done)
                fight.Play(caster, target, effect, target.Cell);
        }
        else
            outcome = new Outcome(true, Do(effect, scene, target, what, deep));
        // A vetoed state change or an empty transfer cannot spend a finite reaction.
        // Check the final amount because an interrupt can change the recipient or its gauge.
        if (effect.Action is EffectAction.PutState or EffectAction.TakeState or EffectAction.Raise && outcome.Value == 0)
        {
            // With no room for more the gauge of the breed still takes the level of its state: Cold Blood fills it up first with a row that says nothing of it. Ours.
            if (effect.Action == EffectAction.PutState && target.InState(ValueOf(effect, 0, scene.Level) ?? 0) is { State: { Cumulative: true } full } held && held.Level >= full.MaxLevel
                && what.Ids.Where(FightEvent.IsOfGauge).ToHashSet() is { Count: > 0 } gauge)
                fight.Raise(new Happening(gauge, caster, target) { Effect = effect, Spell = spell }, Moment.AfterDoing);
            return default;
        }

        if (moved == false || outcome.Value == 0 && RequiresGaugeChange(effect))
            what.SkipChange(effect);
        what.Value = outcome.Value;
        fight.CarriedOut?.Invoke(effect, target, outcome.Value);
        fight.Raise(what, Moment.AfterDoing);
        if (batch is null)
            fight.Raise(what, Moment.AfterAll);
        else
            batch.Add(what);
        return outcome;
    }

    // Some encounters react to the attempt to regain WP even at full capacity.
    private static bool RequiresGaugeChange(SpellEffect effect) => effect.Action switch
    {
        EffectAction.ArmorGift or EffectAction.ArmorGain or EffectAction.ArmorLoss
            or EffectAction.ActionPointsGain or EffectAction.ActionPointsLoss
            or EffectAction.MovementPointsGain or EffectAction.MovementPointsLoss
            or EffectAction.WakfuPointsLoss => true,
        EffectAction.AnyGain or EffectAction.AnyLoss =>
            StatChange.Of(effect) is { } store && Fighter.IsStore(store.Stat),
        _ => false,
    };

    /// <summary>What an effect comes to, before anything else changes it.</summary>
    private int Amount(SpellEffect effect, Scene scene, Fighter target, int bonus, bool preview = false)
    {
        Fighter caster = scene.Caster;
        int level = scene.Level, amount = scene.Forced ?? ValueOf(effect, 0, level) ?? (effect.Action == EffectAction.GoAway ? 1 : 0);
        if (EffectAction.HealElement(effect.Action) is { } heals)
            return scene.Forced is not null ? amount
                : amount == TheSame && scene.Cause is { } cause ? cause.Value
                : effect.Action == EffectAction.LifeStealHeal ? Blow.Stolen(caster, target, amount)
                : Blow.Heal(caster, target, effect, heals, level, Blow.Share(amount, ValueOf(effect, 2, level) ?? 0, caster, target), bonus);
        if (!preview && EffectAction.IsBetween(effect.Action) && scene.Forced is null)
            amount += fight.Next(Math.Max(0, (ValueOf(effect, 1, level) ?? amount) - amount) + 1);
        if (effect.DamageElement is { } element)
            return Blow.Damage(caster, target, effect, element, level, Blow.Share(amount, ValueOf(effect, 2, level) ?? 0, caster, target), bonus,
                IsIndirect(effect, scene));
        if (Percent(effect, level) && PartOf(effect, target) is { } has)
            amount = Blow.TruncatedPercent(has, amount);
        if (effect.Action is EffectAction.SetHealth or EffectAction.LeastHealth && ValueOf(effect, effect.Values.Count - 1, level) == 1 && effect.Values.Count == (effect.Action == EffectAction.SetHealth ? 3 : 2))
            amount = effect.Action == EffectAction.LeastHealth ? (int)Math.Ceiling((double)target.MostHealth * amount / 100) : Blow.Percent(target.MostHealth, amount);
        if (effect.Action == EffectAction.HealthBoostByCaster)
            return Blow.TruncatedPercent(caster.MostHealth, amount);
        if (effect.Action is EffectAction.HealthBoost or EffectAction.WakfuPointsBoost && amount < 0)
            amount = -amount * (scene.Cause?.Value ?? 0);    // as much as what set it off, or twice
        if (effect.Values.Count == 0 && What(effect.Action) is { } copied)
            amount = caster.Gauge(copied).Now;
        return effect.Action switch
        {
            EffectAction.ArmorGift => Blow.Armor(caster, target, effect, level, amount, bonus),
            EffectAction.ArmorGain => Math.Min(amount, target.RoomForArmor),
            EffectAction.ArmorLoss => Math.Min(amount, target.Armor),
            EffectAction.ActionPointsLoss => Math.Min(ByWill(caster, target, effect, amount, scene, preview), target.ActionPoints),
            EffectAction.MovementPointsLoss => Math.Min(ByWill(caster, target, effect, amount, scene, preview), target.MovementPoints),
            EffectAction.WakfuPointsLoss => Math.Min(amount, target.WakfuPoints),
            EffectAction.WakfuPointsGain => Math.Clamp(target.MostWakfuPoints - target.WakfuPoints, 0, Math.Max(0, amount)),
            // What all of the same kind take of a resistance stops there; those from 96 on have no end.
            90 or 92 or 93 or 94 or 95 => Math.Clamp(amount, 0, Math.Max(0, 200 - target.Lasting.Where(each => each.Effect.Action == effect.Action).Sum(each => each.Value))),
            _ => amount,
        };
    }

    /// <summary>What is set to be as the caster's when no number says how much.</summary>
    private static FighterStat? What(int action) => action switch
    {
        EffectAction.SetHealth => FighterStat.Health,
        EffectAction.SetActionPoints => FighterStat.ActionPoints,
        EffectAction.SetMovementPoints => FighterStat.MovementPoints,
        EffectAction.SetWakfuPoints => FighterStat.WakfuPoints,
        _ => EffectAction.Sets(action),
    };

    /// <summary>The second number of what changes a characteristic: whether the first one is a share of what there is of it.</summary>
    private static bool Percent(SpellEffect effect, int level) => effect.Values.Count is 2 or 3 or 5 && effect.Values[1].Rounded(level) == 1;

    private static int? PartOf(SpellEffect effect, Fighter target) => effect.Action switch
    {
        EffectAction.ArmorGain or EffectAction.ArmorLoss => target.Armor,
        EffectAction.WakfuPointsGain or EffectAction.WakfuPointsLoss => target.WakfuPoints,
        EffectAction.ActionPointsGain => target.ActionPoints,
        EffectAction.MovementPointsGain => target.MovementPoints,
        _ => StatChange.Of(effect) is { } change ? target.Gauge(change.Stat).Now : null,
    };

    /// <summary>
    /// Half of what would be taken, more or less by the difference between the wills of both. The two movement points of the edges, Mud and Quicksand, go by it
    /// as well: their rows in the client (3641 and 177622) have no mark to pass over the will, and players of the game tell that it is an attempt against it.
    /// </summary>
    private int ByWill(Fighter caster, Fighter target, SpellEffect effect, int amount, Scene scene, bool preview)
    {
        if (amount == TheSame)
            amount = scene.Cause?.Value ?? 0;
        int difference = caster == target || effect.Has(EffectMark.IgnoresWillpower)
            ? 0 : caster.Stat(FighterStat.Willpower) - target.Stat(FighterStat.Willpower);
        float loss = amount * 0.5f * (1 + difference / 100f);
        return Math.Clamp(preview ? (int)MathF.Ceiling(loss) : ByLot(loss), 0, Math.Max(0, amount));
    }

    /// <summary>Whether it is a heal for somebody that heals hurt.</summary>
    private static bool HurtsInstead(SpellEffect effect, Fighter target) =>
        EffectAction.HealElement(effect.Action) is not null && target.Has(FightProperty.Undead) && !effect.Has(EffectMark.HealsUndead);

    /// <summary>
    /// A blow of its element for as much as the heal had come to, with nothing more worked out of it. It sets off what a blow does, and the heal nothing (fbH.c and
    /// fbH.baN of the client).
    /// </summary>
    private int HurtWithHeal(Element element, Scene scene, Fighter target, int amount, int deep)
    {
        const int light = 1083;
        int action = element switch
        {
            Element.Fire => EffectKind.FireDamage, Element.Earth => EffectKind.EarthDamage, Element.Water => EffectKind.WaterDamage, Element.Air => EffectKind.AirDamage,
            Element.Light => light, _ => EffectKind.NeutralDamage,
        };
        var blow = new SpellEffect((int)EffectExecution.NoRow, action, 0) { Values = [new(amount, 0)] };
        bool indirect = IsIndirect(blow, scene);
        OnTarget(blow, scene, target, deep, ready: new Happening(FightEvent.Of(blow, indirect, fromBehind: false), scene.Caster, target)
        {
            Effect = blow, Spell = spell, Indirect = indirect, OfGround = scene.From is not null, State = scene.State?.State?.Id ?? 0, Value = amount,
        });
        return 0;
    }

    /// <summary>Does it, and says how much of it there really was.</summary>
    private int Do(SpellEffect effect, Scene scene, Fighter target, Happening what, int deep)
    {
        Fighter caster = scene.Caster;
        int amount = what.Value, turns = effect.Turns.Whole(scene.Level);
        if (EffectAction.HealElement(effect.Action) is { } element)
            return HurtsInstead(effect, target) ? HurtWithHeal(element, scene, target, amount, deep) : fight.Heal(caster, target, effect, amount);
        if (effect.DamageElement is not null)
            return fight.Hurt(caster, target, effect, amount, what);
        switch (effect.Action)
        {
            case EffectAction.Raise:
                int back = fight.Rise(caster, target, effect, effect.Values.Count > 0 ? Math.Max(1, Blow.Percent(target.MostHealth, amount)) : 1);
                if (back > 0 && ValueOf(effect, 3, scene.Level) == 1)
                    target.SetPoints();
                return back;
            case EffectAction.ChangeSide:
                fight.ChangeSide(caster, target, effect, amount is 0 or 1 ? fight.NumberOf(amount) : amount, turns, scene.State);
                return 0;
            case EffectAction.AuraAround or EffectAction.AuraOn when spell.AreaOf(amount) is { } aura:
                fight.Leave(this, effect, aura, caster, target.Cell, scene.Level, turns == 0 ? -1 : turns, null, scene.State, carrier: target,
                    owner: effect.Action == EffectAction.AuraAround || aura.IsOfItsCaster ? caster : target);
                return 0;
            case EffectAction.ClearAuras:
                foreach (Zone around in fight.Zones.Where(zone => zone.Carrier == target).ToList())
                    fight.Clear(around);
                return 0;
            case EffectAction.TakesControl:
                if (target != caster && caster.IsPlayedByServer)   // the other way round no spell asks for it: a player would play a monster
                    Keep(effect, scene, target, 1, turns, detail: [(17, ValueOf(effect, 0, scene.Level) == 1 ? 1 : 0)]);
                return 0;
            case EffectAction.TakesShare when scene.Cause is { } shared:
                int cap = ValueOf(effect, 1, scene.Level) ?? 0;
                return fight.TakeShare(target, shared, effect.Values.Count > 0 ? amount : 100, cap == -1 ? target.Health : cap);
            case EffectAction.ActionIsMovement when !target.Lasting.Exists(each => each.Effect.Action == EffectAction.ActionIsMovement):
                int points = target.ActionPoints;
                fight.Stay(new Lasting(fight.NextNumber(), effect, caster, target, turns == 0 ? -1 : turns)
                {
                    Value = target.MostActionPoints, Source = scene.State, From = scene.From, EndsWithTurn = effect.EndsWithTurn, Level = scene.Level,
                    Shown = !scene.IsOwn,
                });
                target.Give(FighterStat.MovementPoints, points);
                return 0;
            case EffectAction.OneMoreTurn:
                if (!fight.PlayMore(target, caster, effect, ValueOf(effect, 1, scene.Level) ?? 1, (SummonedAfter)amount))
                    foreach (Lasting quiet in target.Lasting.Where(each => each.Effect.Action == EffectAction.QuietTurn).ToList())
                        fight.TakeAway(quiet);           // it does not go on later: its turn ends as any other
                return 0;
            case EffectAction.Property when amount == FightProperty.SkipsTurn && scene.State is null && turns <= 1 && !effect.NotThisTurn && fight.CutShort(target):
                return 0;
            case EffectAction.QuietTurn:
                // The end comes before the turn more is there, and the start after it; each goes once it has been of use.
                if (!target.Lasting.Exists(each => each.Effect.Action == effect.Action && each.Value == amount) && (amount == Fight.QuietEnd || fight.PlaysAgain(target)))
                    Keep(effect, scene, target, amount, -1);
                return 0;
            case EffectAction.NoPassives:
                fight.WithoutPassives(target, scene.State);
                return 0;
            case EffectAction.AreaProperty when target.Who.Kind == ActorKind.Ground && (scene.State is null || scene.State.Holder == target):
                Keep(effect, scene, target, amount, turns);
                return 0;
            case EffectAction.ReplaceThing when fight.Zones.FirstOrDefault(zone => zone.Body == target) is { } old && (amount == -1 || old.Row.Id == amount):
                Fighter whoseOld = old.Caster;
                Cell where = old.Cell;
                fight.Clear(old);
                if (ValueOf(effect, 1, scene.Level) is > 0 and var newKind && spell.AreaOf(newKind) is { } newRow)
                    fight.Leave(this, new SpellEffect((int)EffectExecution.NoRow, EffectAction.LeaveOnGround, 0) { Values = [new(newKind, 0)] }, newRow, whoseOld, where, 1, 0, null, null);
                return 0;
            case EffectAction.FixHealth when amount > 0:
                target.SetHealth(amount, false);
                return fight.ShowSet(caster, target, effect, target.Health, false);
            case EffectAction.PlaysItself or EffectAction.Link or EffectAction.DeathScript:
                Keep(effect, scene, target, effect.Action == EffectAction.PlaysItself ? Math.Sign(Math.Max(0, amount)) : amount, turns);
                return 0;
            case EffectAction.OrderAboutCell or EffectAction.OrderAboutSomebody:
                // One that is not for so many turns is for the one being played.
                fight.Stay(new Lasting(fight.NextNumber(), effect, caster, target, turns == 0 ? 1 : turns)
                {
                    Value = amount, Source = scene.State, From = scene.From, EndsWithTurn = effect.EndsWithTurn || turns == 0, Level = scene.Level, Shown = false,
                    Goal = effect.Action == EffectAction.OrderAboutCell ? scene.Cell : null,
                });
                return 0;
            case EffectAction.LendSpell when spell.SpellOf(ValueOf(effect, 2, scene.Level) ?? 0, ValueOf(effect, 3, scene.Level) is > 0 and var given ? given : target.Who.Level) is { } lent:
                Keep(effect, scene, target, amount, turns, lent with { Uid = lent.Id },
                    [(10, lent.Id), (14, ValueOf(effect, 3, scene.Level) ?? -1), (19, amount), (20, ValueOf(effect, 1, scene.Level) ?? -1)]);
                return 0;
            case EffectAction.SpellsOfMonster when spell.SummonOf(amount, ValueOf(effect, 1, scene.Level) == 1 ? target.Who.Level : 0) is { } whose:
                fight.Stay(new Lasting(fight.NextNumber(), effect, scene.Caster, target, -1)
                {
                    Value = amount, Source = scene.State, From = scene.From, Level = scene.Level, Detail = [(14, ValueOf(effect, 1, scene.Level) ?? 0)],
                    Instead = [.. whose.Spells.Select(each => each with { Uid = each.Id })], Shown = !scene.IsOwn,
                });
                return 0;
            case EffectAction.CopyStat or EffectAction.CopyStatBySteps:
                bool steps = effect.Action == EffectAction.CopyStatBySteps;
                (int to, bool targets) = (ValueOf(effect, 1, scene.Level) ?? 0, ValueOf(effect, 2, scene.Level) == 1);
                (int part, int atMost, int atLeast) = (ValueOf(effect, 3, scene.Level) ?? (steps ? 1 : 100), ValueOf(effect, 4, scene.Level) ?? 0, ValueOf(effect, 5, scene.Level) ?? int.MinValue);
                Keep(effect, scene, targets ? target : caster, amount, turns, null, [(17, targets ? 1 : 0), (19, part), (12, to), (10, atMost), (20, atLeast)],
                    new StatCopy(targets ? caster : target, (FighterStat)amount, (FighterStat)to, part, atMost, atLeast, steps ? Math.Max(1, part) : 0));
                return 0;
            case EffectAction.Exchange:
                (FighterStat one, FighterStat other) = ((FighterStat)amount, (FighterStat)(ValueOf(effect, 1, scene.Level) ?? amount));
                (int has, int hasOther) = (target.Stat(one), target.Stat(other));
                if (one != other)
                    fight.Stay(new Lasting(fight.NextNumber(), effect, caster, target, turns == 0 && !effect.EndsWithTurn ? -1 : turns)
                    {
                        Source = scene.State, From = scene.From, EndsWithTurn = effect.EndsWithTurn, Level = scene.Level, Shown = !scene.IsOwn && target.Who.Kind != ActorKind.Ground,
                        Adds = new Dictionary<FighterStat, int> { [one] = hasOther - has, [other] = has - hasOther },
                        Detail = [(10, has), (12, (int)one), (19, (int)other), (20, hasOther)],
                    });
                return 0;
            case EffectAction.HealthShare:
                return fight.PutOn(caster, target, effect, amount, turns, scene.State, scene.From, shown: !scene.IsOwn);
            case EffectAction.MostGain or EffectAction.MostLoss when effect.Values.Count > 1:
                return fight.PutOn(caster, target, effect, ValueOf(effect, 1, scene.Level) ?? 0, turns, scene.State, scene.From, shown: !scene.IsOwn);
            case EffectAction.Turn:
                fight.Turn(caster, target, effect, amount, scene.Cell);
                return 0;
            case EffectAction.NoProperty:
                if (target.Lasting.Find(each => each.Shown && each.Effect.Action == EffectAction.Property && each.Value == amount) is { } told)
                    fight.TakeAway(told);
                else
                    target.Lose(amount);
                return 0;
            case EffectAction.Kill or EffectAction.KnockOut or EffectAction.SendAway or EffectAction.Overrun or EffectAction.Flee:
                fight.Kill(caster, target, effect, quiet: effect.Action == EffectAction.Flee || effect.Action == EffectAction.Kill && ValueOf(effect, 0, scene.Level) == 1);
                return 0;
            case EffectAction.PutState:
                return PutState(effect, scene, target, amount);
            case EffectAction.TakeState:
                if (target.InState(amount) is not null)
                    fight.Play(caster, target, effect, target.Cell);
                return TakeState(target, amount, ValueOf(effect, 1, scene.Level) ?? 0);
            case EffectAction.ClearGround when fight.Zones.FirstOrDefault(zone => zone.Body == target) is { } zone && (amount < 0 || zone.Row.Id == amount):
                Cleared(effect, scene, [zone]);
                return 0;
            case EffectAction.Dispel:
                bool byAction = effect.Values.Count > 1;
                foreach (Lasting each in target.Lasting.Where(each => (byAction ? each.Effect.Action : each.Effect.Id) == amount).ToList())
                    fight.TakeAway(each);
                return 0;
            case EffectAction.Redirect when scene.Cause is { } cause:
                Fighter instead = ValueOf(effect, 1, scene.Level) == 1 ? target : caster;
                if (!instead.Alive)
                    return 0;
                cause.Target = instead;
                cause.Blocked = cause is { Effect: { DamageElement: not null } blow, Caster: { } hits } && fight.Blocks(hits, instead, blow);
                if (ValueOf(effect, 0, scene.Level) == -2 && cause.WorkOut is { } again)
                    cause.Value = again(instead);        // as if it had been for them from the start
                if (ValueOf(effect, 0, scene.Level) is >= 0 and var share)
                    cause.Value = Blow.TruncatedPercent(cause.Value, share);
                return 0;
            case EffectAction.SetHealth when amount > 0:
                bool most = ValueOf(effect, 1, scene.Level) == 1;
                target.SetHealth(amount, most);
                return fight.ShowSet(caster, target, effect, most ? amount : target.Health, most);
            case EffectAction.SetActionPoints or EffectAction.SetMovementPoints:
                bool everyTurn = ValueOf(effect, 1, scene.Level) == 1;
                amount = Math.Max(0, amount);
                target.SetPoints(effect.Action == EffectAction.SetActionPoints, amount, everyTurn);
                return fight.ShowSet(caster, target, effect, amount, everyTurn);
            case EffectAction.SetWakfuPoints:
                bool room = ValueOf(effect, 1, scene.Level) == 1;
                target.SetWakfuPoints(Math.Max(0, amount), room);
                return fight.ShowSet(caster, target, effect, target.WakfuPoints, room);
            case EffectAction.CopyOnce:
                return fight.CopyOnce(caster, target, effect, (FighterStat)amount, ValueOf(effect, 1, scene.Level) ?? 100, scene.Had);
            case EffectAction.Capture:
                fight.Capture(caster, target, effect);
                return 0;
            case EffectAction.BackToGobgob:
                fight.GoBack(caster, target, effect);
                return 0;
            case var _ when turns == 0 && !effect.EndsWithTurn && EffectAction.Sets(effect.Action) is { } set:
                target.SetStat(set, amount);
                return fight.Show(caster, target, effect, amount);
            case EffectAction.ChangeBonus when scene.Cause is { } cause:
                cause.Bonus += amount;
                return 0;
            case EffectAction.ChangeValue when scene.Cause is { } cause:
                int by = ValueOf(effect, 1, scene.Level) ?? 0;
                bool replaces = ValueOf(effect, 2, scene.Level) is not (null or 0);
                long change = amount == 0 ? Blow.Percent(cause.Value, by) : by;
                cause.Value = (int)Math.Clamp((replaces ? 0 : cause.Value) + change, 0, int.MaxValue);
                return 0;
            case EffectAction.Nothing when turns == 0 && !effect.EndsWithTurn:
                fight.Play(caster, target, effect, scene.Cell);
                return 0;
            case EffectAction.Property or EffectAction.Nothing or EffectAction.LeastHealth or EffectAction.MoreRoundsDown or EffectAction.FewestRoundsDown when turns != 0 || effect.EndsWithTurn:
                fight.Stay(new Lasting(fight.NextNumber(), effect, caster, target, turns)
                {
                    Value = amount, Source = scene.State, From = scene.From, EndsWithTurn = effect.EndsWithTurn, Level = scene.Level,
                    // A mark of a state is told even without a picture, in a group too: the sheet of a fighter lists its states by what is active of them.
                    // What has a picture is told for it: it is the row that draws the ring under who is stabilized, and not its state.
                    // How little health can be left is told even of what somebody is from the start, or the client goes on counting down to nothing.
                    Shown = effect.Action == EffectAction.LeastHealth && target.Who.Kind != ActorKind.Ground || (effect.IsPictured || effect.Action == EffectAction.Nothing && (effect.Script > 0 || scene.State is not null)
                        || effect.Action == EffectAction.Property && (FightProperty.IsForWalking(amount) || FightProperty.IsForSeeing(amount))) && !scene.IsOwn && target.Who.Kind != ActorKind.Ground,
                });
                return 0;
        }

        // A BeforeDoing reaction may have spent the same resource or
        // redirected the effect to someone with a different allowance.
        amount = effect.Action switch
        {
            EffectAction.ArmorLoss => Math.Min(amount, target.Armor),
            EffectAction.ActionPointsLoss => Math.Min(amount, target.ActionPoints),
            EffectAction.MovementPointsLoss => Math.Min(amount, target.MovementPoints),
            EffectAction.WakfuPointsLoss => Math.Min(amount, target.WakfuPoints),
            // What is given back does not go above the most there is of it (fbf.d and fju.nx of the client); for more there are the boosts.
            EffectAction.ActionPointsGain => Math.Min(amount, Math.Max(0, target.MostActionPoints - target.ActionPoints)),
            EffectAction.MovementPointsGain => Math.Min(amount, Math.Max(0, target.MostMovementPoints - target.MovementPoints)),
            EffectAction.WakfuPointsGain => Math.Min(amount, Math.Max(0, target.MostWakfuPoints - target.WakfuPoints)),
            _ => amount,
        };
        if (amount == 0 || (amount < 0 && StatChange.Of(effect) is null
                && effect.Action is not (EffectAction.ActionPointsBoost or EffectAction.MovementPointsBoost)))
            return 0;                                    // a gain below zero is a loss, for what stays

        // Instant resource changes survive removal of the state that triggered them.
        if (turns == 0 && !effect.EndsWithTurn && StatChange.Of(effect) is { } resource
            && Fighter.IsStore(resource.Stat))
        {
            // A gain below zero is a loss, here too.
            int sign = resource.Sign * Math.Sign(amount), current = target.Stat(resource.Stat);
            amount = Math.Min(Math.Abs(amount), sign < 0 ? current : target.MostOf(resource.Stat) - current);
            if (amount <= 0)
                return 0;
            target.SetStat(resource.Stat, current + sign * amount);
            fight.Show(caster, target, effect, amount);
            if (Fighter.IsDrawnWithStates(resource.Stat))
                fight.DrawAgain(target);
            return amount;
        }
        switch (effect.Action)
        {
            case EffectAction.ArmorGift or EffectAction.ArmorGain:
                return fight.Arm(caster, target, effect, amount);
            case EffectAction.ArmorLoss:
                target.Armor -= amount;
                return fight.Show(caster, target, effect, amount);
            case EffectAction.ActionPointsLoss:
                target.ActionPoints -= amount;
                fight.Show(caster, target, effect, amount);
                return Hardens(effect, scene, target, amount);
            case EffectAction.MovementPointsLoss:
                target.MovementPoints -= amount;
                fight.Show(caster, target, effect, amount);
                return Hardens(effect, scene, target, amount);
            case EffectAction.WakfuPointsLoss:
                target.WakfuPoints -= amount;
                return fight.Show(caster, target, effect, amount);
            case EffectAction.ActionPointsGain:
                target.ActionPoints += amount;
                return fight.Show(caster, target, effect, amount);
            case EffectAction.MovementPointsGain:
                target.MovementPoints += amount;
                return fight.Show(caster, target, effect, amount);
            case EffectAction.WakfuPointsGain:
                target.WakfuPoints += amount;
                return fight.Show(caster, target, effect, amount);
        }

        return effect.Action is EffectAction.ActionPointsBoost or EffectAction.MovementPointsBoost or EffectAction.ActionPointsLower
                or EffectAction.MovementPointsLower or EffectAction.HealthBoost or EffectAction.HealthBoostByCaster or EffectAction.HealthLower or EffectAction.WakfuPointsBoost or EffectAction.WakfuPointsLower
                || EffectAction.Sets(effect.Action) is not null || StatChange.Of(effect) is not null
            ? fight.PutOn(caster, target, effect, amount, turns, scene.State, scene.From, shown: !scene.IsOwn) : 0;
    }

    /// <summary>Puts on somebody what is there only to be seen, or to be asked for.</summary>
    private void Keep(
        SpellEffect effect, Scene scene, Fighter holder, int value, int turns, FightSpell? lends = null, IReadOnlyList<(int, long)>? detail = null, StatCopy? copy = null) =>
        fight.Stay(new Lasting(fight.NextNumber(), effect, scene.Caster, holder, turns == 0 && !effect.EndsWithTurn ? -1 : turns)
        {
            Value = value, Source = scene.State, From = scene.From, EndsWithTurn = effect.EndsWithTurn, Level = scene.Level, Lends = lends, Copy = copy, Detail = detail ?? [],
            Shown = !scene.IsOwn && holder.Who.Kind != ActorKind.Ground,
        });

    /// <summary>
    /// Each point that somebody loses gives it will for a turn, so that the next is harder to take. By the client (fao.d) it gives it to itself, and so the turn is its own:
    /// it has it still as that one ends, which is when the state of a dungeon monster looks at it.
    /// </summary>
    private int Hardens(SpellEffect effect, Scene scene, Fighter target, int lost)
    {
        const int forceOfWill = 5227, forEach = 10;
        if (!effect.Has(EffectMark.GivesNoWill))
            PutState(new SpellEffect((int)EffectExecution.NoRow, EffectAction.PutState, 0) { Values = [new(forceOfWill, 0), new(forEach * lost, 0)] }, scene with { Caster = target }, target, forceOfWill);
        return lost;
    }

    /// <summary>What whoever is stopped on its way loses, and whoever stops it.</summary>
    private static readonly SpellEffect Stopped = new((int)EffectExecution.NoRow, EffectAction.ActionPointsLoss, 0)
    {
        Values = [new(1, 0)], Triggers = [[], [], [], [], [], [], [FightEvent.LossByCollision]],
    };

    /// <summary>Pushes or pulls: by where the caster stands, or one of the other ways the third number tells.</summary>
    private bool Shove(SpellEffect effect, Scene scene, Fighter target, int cells, int deep, bool preview = false)
    {
        const int byTheCaster = -1, asTargetLooks = 4, byTheCell = 5, atRandom = 6, asCasterLooks = 7;
        bool push = effect.Action == EffectAction.Push;
        bool through = effect.Has(EffectMark.MovesStabilized) || effect.Has(EffectMark.MovesAnybody);
        Fighter caster = scene.Doer;
        Cell? stop = null;
        int way;
        switch (ValueOf(effect, 2, scene.Level) ?? byTheCaster)
        {
            case >= 0 and <= 3 and var given:
                way = Ways[given];
                break;
            case asTargetLooks:
                way = push ? (target.Direction + 4) % 8 : target.Direction;
                break;
            case byTheCell:
                if (scene.Cell == target.Cell)
                    return false;
                (way, stop) = (push ? Fight.Towards(scene.Cell, target.Cell) : Fight.Towards(target.Cell, scene.Cell), push ? null : scene.Cell);
                break;
            case atRandom when push:
                // Look for a possible move without drawing the direction before the cast.
                if (preview)
                    return Ways.Any(direction => fight.CanShove(target, direction, through));
                way = Ways[fight.Next(Ways.Length)];
                break;
            case asCasterLooks when push:
                way = scene.Facing ?? caster.Direction;
                break;
            default:
                if (caster.Cell == target.Cell)
                    return false;
                way = push ? Fight.Towards(caster.Cell, target.Cell) : Fight.Towards(target.Cell, caster.Cell);
                (int x, int y) = EffectArea.Step(way);
                int touching = 1 + caster.Radius + target.Radius;
                stop = push ? null : fight.Arena.At(caster.Cell.X - touching * x, caster.Cell.Y - touching * y);
                break;
        }

        if (preview)
            return target.Cell != stop && fight.CanShove(target, way, through);
        Cell before = target.Cell;
        if (!fight.Shove(caster, target, way, cells, effect, stop, through, out Fighter? inTheWay))
            return target.Cell != before;
        bool moved = target.Cell != before;
        Fighter[] both = inTheWay is null ? [target] : [target, inTheWay];
        if (ValueOf(effect, 1, scene.Level) is null or > 0)
            foreach (Fighter each in both)
                OnTarget(Stopped, scene, each, deep);
        foreach (Fighter each in both)
            fight.Raise(new Happening(new HashSet<int> { FightEvent.Collision }, caster, each) { Effect = effect, Spell = spell }, Moment.AfterDoing);
        return moved;
    }

    /// <summary>The four ways, in the order of the client's numbers.</summary>
    private static readonly int[] Ways = [7, 1, 5, 3];

    /// <summary>What only gathers others: each kind gives them a level, or an amount, of its own.</summary>
    private Outcome Gather(SpellEffect effect, Scene scene, Fighter? target, int deep)
    {
        int Says(int index, int otherwise) => ValueOf(effect, index, scene.Level) ?? otherwise;
        if (LevelOf(effect, scene, target) is { } own)
            return Children(effect, scene with { Level = own }, deep, own: true);
        switch (effect.Action)
        {
            case EffectAction.GroupWithValue:
                return Children(effect, scene with { Forced = Blow.TruncatedPercent(scene.Cause?.Value ?? 0, Says(6, 100), Says(7, 0)) }, deep);
            case EffectAction.GroupByLot:
                int from = Says(0, 1), to = Math.Max(from, Says(1, from));
                return Children(effect, scene with { Level = from + fight.Next(to - from + 1) }, deep, own: true);
            case EffectAction.GroupForEachAlly:
                return Together(fight.Fighters.Where(other => other.Present && other.Team == scene.Caster.Team).Skip(1).Take(12), _ => Children(effect, scene, deep));
            case EffectAction.GroupTimes:
                Outcome all = default;
                for (int time = Math.Clamp(Says(0, 1), 0, 12); time > 0; time--)
                {
                    Outcome once = Children(effect, scene, deep);
                    all += once;
                    if (!once.Done && Says(1, 0) == 1)
                        break;
                }
                return all;
            case EffectAction.OneAfterAnother when target is not null:
                return OneAfterAnother(effect, scene, target, deep);
            default:
                return Children(effect, scene, deep);
        }
    }

    /// <summary>The level that a group works out for what it gathers; null when it has none of its own.</summary>
    /// <param name="target">Nobody, for one that goes by cells: most look at the caster or at what set it off.</param>
    /// <param name="granted">What the states there are to be come to, for who only thinks it over.</param>
    private int? LevelOf(SpellEffect effect, Scene scene, Fighter? target, Func<Fighter, int, int?>? granted = null)
    {
        int Says(int index, int otherwise) => ValueOf(effect, index, scene.Level) ?? otherwise;
        float Exact(int index, float otherwise) => index < effect.Values.Count ? effect.Values[index].At(scene.Level) : otherwise;
        Fighter? Who(int index) => Says(index, 0) == 1 ? scene.Caster : target;
        switch (effect.Action)
        {
            case EffectAction.GroupByLevel when Who(6) is { } leveled:   // the level of whoever it is, or a share of it
                (float first, float each) = effect.Values.Count >= 10 ? (Exact(8, 0), Exact(9, 1)) : (0, 1);
                return (int)MathF.Floor(first + each * (leveled.Who.Level * Says(7, 100) / 100));
            case EffectAction.GroupByState:              // without the state only what it begins with is left, when there is such a number
                // What acts by itself from the ground looks at its own: a vestige of Rushu gives whoever takes it a state of the level that it has got to.
                return (Says(7, 0) == 1 && scene.Doer.InState(Says(6, 0)) is not null ? scene.Doer : Who(7)) is { } holder && (granted?.Invoke(holder, Says(6, 0)) ?? holder.InState(Says(6, 0))?.Level) is > 0 and var level
                    ? (int)MathF.Floor(Says(9, 0) + Exact(8, 1) * level)
                    : effect.Values.Count >= 10 ? Says(9, 0) : null;
            case EffectAction.GroupByStat when Who(7) is { } able:
                (int now, int most) = able.Gauge((FighterStat)Says(6, 0));
                return LevelBy(effect, scene.Level, now, most, 8);
            case EffectAction.GroupByHealth when Who(7) is { } healthy:
                int more = healthy.Stat(FighterStat.VirtualHealth);   // it names a stat as the one above does, but always means health
                return LevelBy(effect, scene.Level, healthy.Health + more, healthy.MostHealth + more, 8);
            case EffectAction.GroupByCause:
                return (int)((scene.Cause?.Value ?? 0) * Exact(6, 1));
            case EffectAction.GroupByCost or EffectAction.GroupBySpellCost:
                FightSpell? paid = scene.Cause?.Spell ?? fight.Casting;
                (int action, int movement, int wakfu) = effect.Action == EffectAction.GroupByCost ? scene.Cause?.Cost ?? default : (paid?.Cost ?? 0, paid?.MovementCost ?? 0, paid?.WakfuCost ?? 0);
                return Blow.Round(action * Exact(6, 0) + movement * Exact(7, 0) + wakfu * Exact(8, 0));
            case EffectAction.GroupByPowers:
                double sum = 0;
                for (int power = 0; power < effect.Values.Count; power++)
                    sum += effect.Values[power].At(scene.Level) * Math.Pow(scene.Level, power);
                return (int)Math.Floor(sum + 0.5);
            case EffectAction.GroupByDifficulty or EffectAction.GroupByDungeon:
                int found = effect.Action == EffectAction.GroupByDifficulty ? fight.DungeonRun?.Level ?? 0 : fight.DungeonRun?.Dungeon.Level ?? 0;
                return Blow.Round(effect.Values.Count < 2 ? found : Exact(1, 0) + Exact(2, 0) * found);
            case EffectAction.GroupByDistance:
                return (int)MathF.Floor(Arena.Distance(scene.Caster.Cell, scene.Cell) * Exact(0, 1));
            default:
                return null;
        }
    }

    /// <summary>
    /// A level out of something somebody has: one more for each so many of it, or so much to begin with and so much for each;
    /// and of what there is now, of the most there can be, of what is missing, or of a share of these.
    /// </summary>
    private static int LevelBy(SpellEffect effect, int level, int now, int most, int at)
    {
        float Says(int index) => index < effect.Values.Count ? effect.Values[index].At(level) : 0;
        int has = (int)Says(at + 2) switch
        {
            1 => most,
            2 => most > 0 ? (int)(100L * now / most) : 0,
            3 => most > 0 ? (int)(100L * (most - (long)now) / most) : 0,
            4 => most - now,
            _ => now,
        };
        if (effect.Values.Count == at + 1)
            return Says(at) is > 0 and var each ? (int)(has / each) : has;
        float found = Says(at) + Says(at + 1) * has;
        return (int)Says(at + 3) switch { 2 => (int)MathF.Floor(found), 3 => (int)MathF.Ceiling(found), _ => Blow.Round(found) };
    }

    /// <summary>Takes a state away, or only some of its levels.</summary>
    internal int TakeState(Fighter target, int id, int levels)
    {
        if (target.InState(id) is not { State: { } state } before)
            return 0;
        if (levels > 0 && levels < before.Level)
            return Enter(state, before.Effect, before.Caster, target, before.Level - levels, before.From, before) ? levels : 0;
        fight.TakeAway(before);
        return before.Level;
    }

    /// <summary>A state is put on with its level; some add up, and some give way to one that is not lower.</summary>
    private int PutState(SpellEffect effect, Scene scene, Fighter target, int id)
    {
        int level = ValueOf(effect, 1, scene.Level) ?? 1, chance = ValueOf(effect, 2, scene.Level) ?? -1;
        if (level <= 0 || (chance >= 0 && !fight.Luck(chance)) || spell.StateOf(id) is not { } state
            || target.Lasting.Exists(each => each.State?.Immunities.Contains(id) == true))
            return 0;
        var before = target.InState(id);
        if (before is not null)
        {
            if (state.Cumulative && (before.Level < state.MaxLevel || state.RenewedAtMost))
                level += before.Level;
            else if (!state.Replaceable || level < before.Level)
                return 0;
        }

        level = Math.Min(level, Math.Max(1, state.MaxLevel));
        return Enter(state, effect, scene.Caster, target, level, scene.From, before, isNew: true) ? level : 0;
    }

    private bool Enter(SpellState state, SpellEffect effect, Fighter caster, Fighter target, int level, Zone? from, Lasting? before, bool isNew = false)
    {
        var key = (target, state.Id, level);
        if (fight.ApplyingStates.Count >= DeepestState || !fight.ApplyingStates.Add(key))
            return false;
        try
        {
            if (before is not null)
                fight.TakeAway(before);
            // The state is told by itself, without the row that puts it: some have something to show, such as the end of a combo of the
            // Iop. It goes first, for the client takes away what the new one replaces when it hears of it (faJ.aT).
            if (isNew)
                fight.Play(caster, target, effect, target.Cell, [(11, state.Id), (14, level)]);
            Lasting put = fight.PutOn(caster, target, effect, state, level, from);
            // Some have each effect twice, for when they are put on with a critical hit and for when they are not.
            List<SpellEffect> all = [.. state.Effects.Select(spell.EffectOf).OfType<SpellEffect>()];
            if (all.Exists(each => each.Critical))
                all.RemoveAll(each => each.Critical != effect.Critical);
            foreach (SpellEffect inner in all)
                if (target.Lasting.Contains(put))
                    Run(inner, new Scene(caster, target.Cell, target, level, State: put), Deepest);
            if (target.Lasting.Contains(put))
                fight.Reveal(put);
            if (state.IsInstant)
                target.Lasting.Remove(put);
            return true;
        }
        finally
        {
            fight.ApplyingStates.Remove(key);
        }
    }

    /// <summary>The second one does as much as the first one did, or a share of it: a blow that heals who gives it.</summary>
    private Outcome OneAfterAnother(SpellEffect effect, Scene scene, Fighter target, int deep)
    {
        List<SpellEffect> both = [.. Within(effect, scene.Level).Take(2)];
        Scene here = scene with { Cell = target.Cell };
        Outcome done = both.Count > 0 ? Run(both[0], here, deep - 1) : default;
        double part = done.Value * (double)(ValueOf(effect, 0, scene.Level) ?? 100) / 100;
        int share = Math.Max(ValueOf(effect, 3, scene.Level) switch { -1 => (int)Math.Floor(part), 1 => (int)Math.Ceiling(part), _ => ByLot(part) },
            ValueOf(effect, 1, scene.Level) ?? 0);
        if (both.Count < 2 || done.Value == 0 || share <= 0)
            return done;
        Fighter other = ValueOf(effect, 2, scene.Level) == 1 ? target : scene.Caster;
        Run(both[1], here with { Forced = share, Target = other, Cell = other.Cell }, deep - 1);
        return done;
    }

    /// <summary>
    /// A group that reads the level of a state of its caster to take that very state away and put it on again means its caster,
    /// whoever it has come to: when a dial is moved the Xelor takes up its hour again, which lights one of the cells just laid.
    /// </summary>
    private bool TakesUpAgain(SpellEffect group, SpellEffect child, Scene scene) =>
        group.Action == EffectAction.GroupByState && child.Action is EffectAction.PutState or EffectAction.TakeState
            && scene.Target != scene.Caster && child.Targets.HasFlag(EffectTargets.Caster) && ValueOf(group, 7, scene.Level) == 1
            && ValueOf(child, 0, scene.Level) == ValueOf(group, 6, scene.Level);

    /// <summary>What a group does: all of it, only so many, or some by lot; and now and then with its two people changed over.</summary>
    /// <param name="own">Whether it has worked out a level for them; if not, theirs is that of what all of it comes from.</param>
    /// <param name="cells">Where a group that goes by cells tries each of its effects; as many as it may do are for all of them together.</param>
    private Outcome Children(SpellEffect group, Scene scene, int deep, bool own = false, IReadOnlyList<Cell>? cells = null)
    {
        int outer = scene.Level;
        int Says(int index, int otherwise) => ValueOf(group, index, outer) ?? otherwise;
        bool gathers = EffectAction.Gathers(group.Action);
        scene = scene with { ByCells = group.Action == EffectAction.Group && Says(2, 1) == 0 };
        (int most, bool onlyDone) = gathers ? (Says(0, 0), Says(1, 0) == 1) : (0, false);
        if (gathers && Says(5, 0) is 1 or 2 && scene.Target is { } turned)
            scene = Says(5, 0) == 2 ? scene with { Caster = turned, Target = scene.Doer, Cell = scene.Doer.Cell, IsHanded = true, FoundBy = null, FoundAnywhere = null } : scene with { Caster = turned, IsHanded = true, FoundAnywhere = null };
        if (!own && !group.Has(EffectMark.HandsOnLevel))
            scene = scene with { Level = scene.Container };
        IEnumerable<SpellEffect> children = Within(group, scene.Level);
        bool byLot = gathers && Says(3, 0) == 1;
        bool Eligible(SpellEffect child) => child.Waits || TestsEachCell(child) || Allows(child, scene, scene.Target);
        if (byLot)
        {
            List<SpellEffect> able = [.. children.Where(Eligible)];
            if (most == 1)
                children = WeightedOrder(able, scene.Level);
            else
            {
                float all = able.Sum(child => child.Chance.At(scene.Level));
                children = [.. able.Where(child => fight.Luck(100 * child.Chance.At(scene.Level) / all))];
            }
        }

        if (group.Action == EffectAction.GroupSomeByLot)
        {
            byLot = true;                                // they have had their chance here
            List<SpellEffect> left = [.. children.Where(Eligible)], drawn = [];
            for (int more = Says(0, 1); more > 0 && left.Sum(child => child.Chance.At(scene.Level)) is > 0 and var weight; more--)
            {
                float at = weight * fight.Next(1_000_000) / 1_000_000;
                SpellEffect found = left.First(child => (at -= child.Chance.At(scene.Level)) < 0 || child == left[^1]);
                left.Remove(found);
                drawn.Add(found);
            }
            children = drawn;
        }

        int count = 0;
        Outcome sum = default;
        Fighter? created = null;
        // What takes its caster up at once comes to the very cell where the caster stands.
        bool Lifts(SpellEffect effect, int within) => effect.Action == EffectAction.Carry
            || within > 0 && EffectAction.Gathers(effect.Action) && Within(effect, scene.Level).Any(inner => Lifts(inner, within - 1));
        if (group.Action == EffectAction.Group && !byLot && children.Any(child => child.Action == EffectAction.Summon) && children.Any(child => child.Action != EffectAction.Summon && Lifts(child, 1)))
            scene = scene with { Beneath = true };
        foreach (var (child, at) in children.SelectMany(child => cells is null ? [(child, (Cell?)null)] : cells.Select(cell => (child, (Cell?)cell))))
        {
            if (at is { } spot)
                scene = scene with { Cell = spot };
            else if (!EffectAction.IsOnCells(group) && scene.Target is { } where) // it may have been moved by the one before
                scene = scene with { Cell = where.Cell };
            var here = created is not null && child.Action == EffectAction.PutState ? scene with { Target = created }
                : TakesUpAgain(group, child, scene) ? scene with { Target = scene.Caster, Cell = scene.Caster.Cell } : scene;
            bool screened = (byLot || group.Action == EffectAction.GroupSomeByLot) && here.Target == scene.Target
                && child.Criterion.Contains("GetRandomNumber", StringComparison.OrdinalIgnoreCase);
            Outcome done = Run(ShowsTheOther(group, child) ? child with { Targets = group.Targets } : child, here, deep - 1, byLot, screened);
            if (child.Action == EffectAction.LeaveThing)
                created = done.Created;
            // Somebody who comes where there is a mark on the ground: what is put on after that is for who has come, and not for the mark. So the batteries of Nox.
            else if (child.Action == EffectAction.Summon && done.Done && scene.Target is { Who.Kind: ActorKind.Ground } mark)
                created = fight.Fighters.LastOrDefault(each => each.Present && each.Who.Kind == ActorKind.Monster && each.Cell == mark.Cell);
            sum += done;
            if (!onlyDone || done.Done)
                count++;
            if (most > 0 && count >= most)
                break;
        }

        return sum;
    }

    /// <summary>
    /// The whole animation of four water spells of the Eniripsa (Healing Word, Regeneration, Infusion and Invigoration) is in a row that
    /// only shows it: one in the group for enemies and another, whose script says "Allié", in the group for allies. The second one bears
    /// the mark of the first, so that by its letter nobody ever sees it. No other row of the client asks for the side that its group leaves out.
    /// </summary>
    private static bool ShowsTheOther(SpellEffect group, SpellEffect child) => child is { Action: EffectAction.Nothing, Script: > 0 }
        && group.Targets.HasFlag(EffectTargets.Allies) && child.Targets == (EffectTargets.InArea | EffectTargets.Enemies);

    // A single draw has one winner. Only a failed attempt in a group that
    // counts successes asks for another draw, without the previous candidate.
    private IEnumerable<SpellEffect> WeightedOrder(List<SpellEffect> pool, int level)
    {
        pool.RemoveAll(child => child.Chance.At(level) <= 0);
        while (pool.Count > 0)
        {
            double remaining = pool.Sum(child => (double)child.Chance.At(level));
            int index = 0;
            while (index < pool.Count - 1)
            {
                float weight = pool[index].Chance.At(level);
                if (fight.Luck((float)(100d * weight / remaining)))
                    break;
                remaining -= weight;
                index++;
            }
            yield return pool[index];
            pool.RemoveAt(index);
        }
    }

    private IEnumerable<SpellEffect> Within(SpellEffect effect, int level) =>
        spell.Inside(effect).Where(inner => inner.IsAt(level));

    private static int? ValueOf(SpellEffect effect, int index, int level) =>
        index < effect.Values.Count ? effect.Values[index].Rounded(level) : null;
}
