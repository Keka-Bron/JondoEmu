using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Answers what the conditions of the effects ask about a fight.</summary>
/// <param name="cause">What set the effect off, when something did.</param>
/// <param name="doer">Who does it for the client, when it is not the one it is for: a trap or a glyph.</param>
/// <param name="asked">The effect that asks, for what goes by its own area.</param>
/// <param name="putBy">Who put on the effect that asks, when it is not the one it is carried out by.</param>
internal sealed class FightQuestions(
    Fight fight, Fighter caster, Fighter? target, Cell cell, FightSpell spell, int level, Happening? cause = null, bool viaGate = false,
    IReadOnlyDictionary<Cell, int>? steps = null, Fighter? doer = null, SpellEffect? asked = null, Fighter? putBy = null)
{
    /// <summary>What a spell is among the things that hold effects.</summary>
    private const int StateContainer = 1, GroundContainer = 3, SpellContainer = 11, ItemContainer = 12, PassiveContainer = 25;

    /// <summary>What the client answers of nobody, where a number is asked for (its classes of <c>eNk</c>).</summary>
    private const double OfNobody = -1;

    /// <summary>The client's PLAYER_LEVEL_CAP.</summary>
    private const int HighestLevel = 245;

    /// <summary>
    /// The usual fight against monsters. Ours are of the one in which nothing is lost, for the client not to say otherwise, but what
    /// the effects ask for is this one.
    /// </summary>
    private const int AgainstMonsters = 2;

    internal static int ModelOf(FightKind kind) => kind == FightKind.Monsters ? AgainstMonsters : (int)kind;

    /// <summary>Those that cannot be the target of an effect are not counted.</summary>
    private const int NotCounted = 42;

    /// <summary>A barrel that somebody carries is not counted among the others.</summary>
    private const int Barrel = 3794;

    /// <summary>The cell of whoever it falls on, or where it goes when there is nobody.</summary>
    private Cell Aimed => target?.Cell ?? cell;

    private Cell From => (doer ?? caster).Cell;

    public double Answer(string name, IReadOnlyList<CriterionValue> given)
    {
        bool named = given.Any(each => each.Text is not null);
        // Each question of the client says by itself of whom it speaks when nobody is named. Most speak of the caster, and
        // some know no other name than that of the target: with any other they go on speaking of the caster.
        Fighter? holder = named ? Who(given) : caster, either = given.Any(each => each.Text == "target") ? target : caster, aimed = named ? holder : target;
        double first = Number(given, 0), second = Number(given, 1);
        if (holder == caster && doer?.InState((int)first) is not null && name.StartsWith("hasstate", StringComparison.Ordinal))
            holder = doer;                                                    // what a trap has on it
        return name switch
        {
            "getlevel" => either?.Who.Level ?? OfNobody,
            "getcontainerlevel" => level,
            "isenemy" or "isennemy" => Yes(target is not null && target.Team != caster.Team),
            "getteamid" => holder is null ? OfNobody : fight.NumberOf(holder.Team),
            "geteffectcaster" => caster.Id,
            "geteffecttarget" => target?.Id ?? 0,
            "geteffecttargetoriginalcontroller" => target is null ? 0 : Whose(target).Id,
            "getcurrentfighterid" => fight.Current?.Id ?? 0,
            "isnextfighterwithbreedintimeline" => Yes(fight.NextInTimeline()?.Who.Breed == (int)first),
            "ischaracter" => Yes(either is { Who.Kind: not ActorKind.Ground }),    // monsters too: only what lies on the ground is none (eRO and eLr of the client)
            "getdistancebetweencasterandtarget" => target is null ? (doer ?? caster).DistanceTo(cell) : (doer ?? caster).DistanceTo(target),
            "istargetcellfree" => Yes(IsFree(first != 0)),
            "hasvalidpathtotarget" => Yes(HasPath(given)),
            "usegateeffect" => Yes(viaGate || fight.CastFrom is not null),
            "usegatetriggeringeffect" => Yes(fight.CastFrom is not null),
            "iscarrying" => Yes(either?.Carries is not null),
            "iscarried" => Yes(either?.CarriedBy is not null),
            "haslineofsight" => Yes(Whole(target).Any(each => fight.Sees(fight.CastFrom ?? caster.Cell, each))),
            "haslineofsighttoenemy" => Yes(fight.Fighters.Any(each => each.Present && each.Team != caster.Team
                && Whole(each).Any(at => (first == 0 || TowardsOf(caster.Cell, at) == TowardsOf(caster.Cell, Aimed)) && fight.Sees(caster.Cell, at)))),
            "haslineofsightfromenemy" => Yes(holder is not null && fight.Fighters.Any(each =>
                each.Present && each.Team != holder.Team && each.CarriedBy is null && fight.Sees(each.Cell, target is null ? cell : fight.NearestOf(target, each.Cell)))),
            "isinplay" => Yes(either is { Alive: true, Gone: false }),
            "isoffplay" => Yes(either is { Alive: false } && !fight.IsOutOfPlay(either)),    // knocked out, and it can come back
            "hasbeenraisedbyeffect" => Yes(either?.Raised == true),
            "hasstate" or "hasstatefromuser" or "hasstatefromlevel" => Yes(holder?.InState((int)first) is { } state
                && (name != "hasstatefromuser" || state.Caster == caster)
                && (name == "hasstatefromlevel" ? state.Level >= second : given.Count(each => each.Text is null) < 2 || state.Level == (int)second)),
            "getstatelevel" => holder?.InState((int)first)?.Level ?? OfNobody,    // without the state too, and there are sums that count on it
            "getstatecountinrange" or "getownteamstatecountinrange" => Counted(InStates, given, holder).Count(each => Has(each, (int)second, given,
                name == "getownteamstatecountinrange", given.Count(one => one.Text is null) > 2 ? (int)Number(given, 2) : null)),
            "haseffectwithspecificid" => Yes(either?.Lasting.Exists(each => each.Effect.Id == (int)first) == true),
            "haseffectwithactionid" => Yes(either?.Lasting.Exists(each => each.Effect.Action == (int)first) == true),
            "hasworldproperty" when either?.Who.Kind != ActorKind.Player => Yes(either?.Who.WorldProperties.Contains((int)first) == true),
            "hasworldproperty" => AskPlayer(either),
            "getfighterswithworldpropertyinrange" => Counted(InPlay, given, holder).Count(each => each.Who.WorldProperties.Contains((int)second)),
            "getworldpropertycountinrange" => InRange(InPlay, Middle(given, holder), second, first).Count(each => each.Who.WorldProperties.Contains((int)Number(given, 2))),
            "iscellbehindtargetfree" => Yes(target is not null && EffectArea.Step(target.Direction) is var (ahead, aside)
                && fight.Arena.At(target.Cell.X + ahead, target.Cell.Y + aside) is { } next && fight.IsFree(next)),    // the one it looks at, whatever the name says
            "iscasterfacingfighter" => Yes(EffectArea.Step(caster.Direction) is var (x, y) && fight.Arena.At(caster.Cell.X + x, caster.Cell.Y + y) is { } faced && fight.StandingAt(faced) is not null),
            "hasfightproperty" => Yes(either?.Has((int)first) == true),
            "isspellindeck" => Yes(holder?.Who is { Kind: ActorKind.Player } owner && owner.Spells.Concat(owner.Passives).Any(each => each.Id == (int)first)),
            "hasweapontype" => Yes(given.Any(each => each.Text is null && caster.Who.WeaponTypes.Contains((int)each.Number))),
            "getspaceinsymbiot" => caster.Who.Gobgob?.Room ?? -1,
            "hasbreedinsymbiot" => Yes(caster.Who.Gobgob?.Has((int)first) == true),
            "isselectedcreatureavailable" => Yes(caster.Who.Gobgob is { } gobgob && fight.IsReady(caster, gobgob.At(gobgob.Chosen))),
            "hasavailablecreatureinsymbiot" => Yes(caster.Who.Gobgob?.Creatures.Any(each => fight.IsReady(caster, each)) == true),
            "issummonedfromsymbiot" => Yes(either?.Captive is not null),
            "getactivespellid" => fight.Casting?.Id ?? OfNobody,
            "isbreedid" => Yes(holder is not null && given.Any(each => each.Text is null && (int)each.Number == holder.Who.Breed)),
            "getfightcurrenttableturn" => fight.Round,
            "getrandomnumber" => fight.Next(Math.Max(1, (int)first)),
            "getx" => MiddleOfEither().X,
            "gety" => MiddleOfEither().Y,
            "getcharacterdirection" => either?.Direction ?? OfNobody,
            "isinalignment" => Yes(From.X == Aimed.X || From.Y == Aimed.Y),
            "isindiagonal" => Yes(Math.Abs(From.X - Aimed.X) == Math.Abs(From.Y - Aimed.Y)),
            "isbackstabbed" => Yes(Seen(Blow.IsFromBehind, either == target)),
            "gettotalhpinpercent" => either is null ? OfNobody : either.Stat(FighterStat.VirtualHealth) is var more ? Share((either.Health + more, either.MostHealth + more)) : 0,
            "getcharac" or "getcharacteristic" => Gauge(Whose(given), given)?.Now ?? OfNobody,
            "getcharacmax" or "getcharacteristicmax" => Gauge(either, given)?.Most ?? OfNobody,
            "getcharacinpct" or "getcharacpct" or "getcharacteristicpct" => Gauge(either, given) is { } full ? Math.Truncate((float)Share(full)) : OfNobody,
            // Those of the side of the caster, or against it, whoever it is that they are around; itself too.
            "getalliescountinrange" => Counted(Others, given, holder, more: true).Count(each => each.Team == caster.Team && !each.Has(FightProperty.HasNoTurns)),
            "getennemycountinrange" or "getenemycountinrange" => Counted(Others, given, holder, more: true).Count(each => each.Team != caster.Team),
            "getfighterswithbreedinrange" => Counted(InPlay, given, holder).Count(each => each.Who.Breed == (int)second),
            "gettriggeringeffectvalue" => cause?.Value ?? 0,
            "gettriggeringeffectid" => cause?.Effect?.Id ?? OfNobody,
            "gettriggeringeffectactionid" => cause?.Effect?.Action ?? OfNobody,
            // What a summon puts down, or what it has left on somebody, is beaten by who called it: only the capture asks (326382).
            "gettriggeringeffectcaster" when cause?.Caster is { } killer && cause.Ids.Contains(FightEvent.KnockedOut) => Whose(killer).Id,
            "gettriggeringeffectcaster" => cause?.Caster?.Id ?? OfNobody,
            "gettriggerereffectcaster" => caster.Id,                               // its name says something else, but this is what it gives (ePO)
            "gettriggeringeffecttarget" => cause?.OutsideTarget?.Id ?? OfNobody,
            // The only one that goes by who put the effect on and not by who carries it out (ePW of the client): the bombs of a rogue grow in the turn of the rogue,
            // and with the other it was true of everybody, whose own creatures became bombs.
            "gettriggeringeffectcasterissameascaster" => Yes(cause?.Caster == (putBy ?? caster)),
            "gettriggeringcontainertype" => cause?.Effect is null ? 0 : cause.State != 0 ? StateContainer : cause.OfGround ? GroundContainer
                : cause.Spell is { IsPassive: true } ? PassiveContainer : cause.Spell is { IsItem: true } ? ItemContainer : SpellContainer,
            // Of the spell that is being cast, whatever each of its effects is; when none is, of what has happened.
            "isactivatedbyelement" => Yes((fight.Casting is { IsItem: false, Element: { } its } ? its : cause?.TriggeringElement) is { } element && (int)element == (int)first),
            "isactivatedbyspell" => Yes((fight.Casting ?? cause?.Spell)?.Id == (int)first),
            "istriggeredbyindirecteffect" => Yes(cause?.Indirect == true),
            "istriggeredbymeleeeffect" => Yes(cause is { Effect: { } blow, Caster: { } from, OutsideTarget: { } to } && Blow.IsMelee(blow, from, to)),
            "istriggeredbyzoneeffect" => Yes(cause?.Effect is { } wide && (wide.Has(EffectMark.Area) || wide.Area != AreaShape.Point)),
            "istriggeredbyeffectwithrep" => Yes(cause?.Effect?.Marks.Contains((int)first) == true),
            "isspecific" or "isspecificarea" => Yes(ThereIs(each => each.Row.Id == (int)first)),
            "isownspecificarea" => Yes(ThereIs(each => each.Row.Id == (int)first && IsOf(each, caster))),
            "isbomb" => Yes(ThereIs(each => each.Type == Bomb)),
            "isownbomb" => Yes(ThereIs(each => each.Type == Bomb && IsOf(each, caster))),
            "nbglyphs" => fight.Zones.Count(each => each.Row.Kind == "GLYPH" && (!named || each.Caster == holder)),
            "nbbombs" => fight.Zones.Count(each => each.Type == Bomb && (!named || each.Caster == holder)),
            "nbwalls" => fight.Zones.Count(each => each.Row.Kind == "WALL" && (!named || each.Caster == holder)),
            "nbgates" => fight.Zones.Count(each => each.IsGate && holder is not null && (given.Any(one => one.Text == "forteam") ? each.Caster.Team == holder.Team : each.Caster == holder)),
            "getdistancebetweentargetandnearestallybeacon" => fight.Zones
                .Where(each => each.Row.Kind == "BEACON" && each.Caster.Team == caster.Team)
                .Select(each => Arena.Distance(each.Cell, target?.Cell ?? cell)).DefaultIfEmpty(-1).Min(),
            "cellcontainsspecificeffectarea" => Yes(fight.Zones.Any(each => each.Row.Id == (int)first && each.Covers(Aimed) && (second == 0 || IsOf(each, caster)))),
            // Its own are those of whoever is asked about, and not those of the caster.
            "isonspecificeffectarea" => Yes(holder is not null && fight.Zones.Any(each => each.Row.Id == (int)first && each.Touches(holder)
                && (given.Any(one => one.Text == "teamareas") ? each.Caster.Team == holder.Team : second == 0 && !given.Any(one => one.Text == "ownareas") || IsOf(each, holder)))),
            "getspecificeffectareacountinrange" => Middle(given, either) is { } middle
                ? Ground(middle, second, Number(given, 2), (int)first, Number(given, 3) != 0).Count() : 0,
            "geteffectareacountinrunningeffectaoe" when asked is not null => Within(asked).Count(each => each.Row.Id == (int)first && given[0].Text switch
                { "mine" => each.Caster == caster, "allies" => each.Caster.Team == caster.Team, "ennemies" => each.Caster.Team != caster.Team, _ => true }),
            "getteameffectareacountinrange" => Middle(given, either) is { } centre
                ? OfType(centre, second, Number(given, 2), first).Count(each => each.Caster.Team == caster.Team) : 0,
            "geteffectareacountinrange" => Middle(given, either) is { } origin
                ? OfType(origin, second, Number(given, 2), first).Count(each => Number(given, 3) == 0 || each.Caster == caster) : 0,
            "cellcontainseffectareatype" => Yes(fight.Zones.Any(each => each.Type == (int)first && each.Covers(Aimed) && (second == 0 || IsOf(each, caster)))),
            "isoneffectareatype" => Yes(either is not null && fight.Zones.Any(each => each.Type == (int)first && each.Touches(either) && (second == 0 || IsOf(each, either)))),
            "isonowndial" => Yes(fight.Zones.Any(each => each.Type == Hour && each.Touches(caster) && IsOf(each, caster))),
            "isareatype" => Yes(ThereIs(each => each.Type == (int)first)),
            "haseffectareaproperty" => Yes(ZoneOf(target)?.Row.Properties.Contains((int)first) == true),
            "isowndeposit" => Yes(ThereIs(each => each.Type == Deposit && IsOf(each, caster))),
            "isownarea" => Yes(ThereIs(each => IsOf(each, caster) && (first == 0 || target is not null || each.Cell == cell))),
            // One it stands on does not count, nor is there any for a cell with nobody on it. Its last number says to walk there, and nobody asks for it.
            "getdistancetoclosestspecificarea" => holder is null ? OfNobody
                : fight.Zones.Where(each => each.Row.Id == (int)first && (given.Count(one => one.Text is not null) < 2 || each.Caster == Who([given.Last(one => one.Text is not null)])))
                    .Select(each => Arena.Distance(each.Cell, holder.Cell)).Where(far => far > 0).DefaultIfEmpty(-1).Min(),
            "hasvalidgatefortp" => Yes(aimed is not null && !aimed.Has(FightProperty.CannotUseGates) && fight.Zones.Any(each => each.IsGate && each.Caster.Team == aimed.Team && fight.IsFree(each.Cell)
                && Arena.Distance(each.Cell, aimed.Cell) is var far && far >= first && far <= second)),
            "getphysicalradius" => holder?.Radius ?? OfNobody,
            "getinstanceid" => fight.Arena.World,
            "isplayer" => Yes(aimed?.Who.Kind == ActorKind.Player),
            "isbreed" => Yes(either is { Who.Kind: ActorKind.Player } && given.Any(each => each.Text is { } breed && Breeds.GetValueOrDefault(breed) == either.Who.Breed)),
            "isfacestabbed" => Yes(Seen((one, other) => !Blow.IsFromBehind(one, other) && !Blow.IsFromTheSide(one, other), either == target)),
            "issidestabbed" => Yes(Seen(Blow.IsFromTheSide, either == target)),
            "istriggeringeffectcritical" => Yes(cause?.Critical == true),
            "istriggeringeffectblocked" => Yes(cause?.Blocked == true),
            "gettriggeringcontainerstateid" => cause?.State ?? 0,
            "casterandtargethavesameoriginalcontroller" => Yes(target is not null && Player(caster) == Whose(target)),
            "isoriginalcontroller" => Yes(target is not null && Player(caster) == target),
            "geteffectcasteroriginalcontroller" => Player(caster).Id,
            "gethumanalliescountinrange" => Counted(Others, given, holder, more: true).Count(each => each.Team == caster.Team && IsHuman(each) && !each.Has(FightProperty.HasNoTurns)),
            "hassurroundingcellwithownsummon" => Yes(fight.Fighters.Any(each => each.Present && each != caster && each.Summoner == caster && (!given.Any(one => one.Text is null) || each.Who.Breed == (int)first)
                && (either?.Cell ?? cell) is var beside && (given.Any(one => one.Text == "moore")
                    ? Math.Max(Math.Abs(each.Cell.X - beside.X), Math.Abs(each.Cell.Y - beside.Y)) == 1 : Arena.Distance(each.Cell, beside) == 1))),
            "isobstacle" => Yes(holder is not null && (holder.Who.Kind == ActorKind.Ground ? ZoneOf(holder) is { } stands && (stands.Blocks || stands.Hides) || fight.StandingAt(holder.Cell) is not null
                : holder.Present && fight.StandingAt(holder.Cell) is not null)),
            "issummon" => Yes(holder?.Summoner is not null),
            // Of the same one in the end: what a summon calls is its player's, and a summon has as its own the others of its player.
            "isownsummon" => Yes(aimed?.Summoner is not null && Player(aimed) == Player(caster) && (first == 0 || aimed.Who.Breed == (int)first)),
            "nbsummons" => either is null ? OfNobody : fight.Fighters.Count(each => each.Alive && !each.Gone && each.Summoner == either && !each.Has(NotASummon) && (first == 0 || each.Who.Breed == (int)first)),
            "hassummonwithbreed" => Yes(fight.Fighters.Any(each => each.Alive && !each.Gone && each.Summoner == caster && each.Who.Breed == (int)first)),
            "rangemax" => spell.MaxRange,
            "cost" => spell.Cost,
            "getfightmodel" => ModelOf(fight.Kind),
            "getdungeondifficulty" => fight.DungeonRun?.Level ?? 0,
            "dungeonminlevel" => fight.DungeonRun?.Dungeon.Level ?? 0,
            "isinfight" => 1,
            "ispvp" => Yes(fight.Kind != FightKind.Monsters),
            "getmonstersinfight" => fight.Fighters.Count(each => each.Alive && !each.Gone && each.Who.Kind == ActorKind.Monster && (given.Count == 0
                || (first < 0 || fight.NumberOf(each.Team) == (int)first) && (given.Count == 1 || each.Who.Breed == (int)second))), // of one side, or of any below zero, and of one kind
            "getalliescount" => either is null ? 0 : fight.Fighters.Count(each => each.Present && each.Team == either.Team && !each.Has(FightProperty.HasNoTurns)), // itself too
            "getenemieshumancountinrange" => Counted(Others, given, holder, more: true).Count(each => each.Team != caster.Team && IsHuman(each)),
            "issex" => Yes(either is not null && either.Who.Female != given.Any(each => each.Text == "male")),    // only players say it: the others are all male
            "isdead" => Yes(either is { Alive: false } && fight.IsOutOfPlay(either)),
            // Its last number says whether it is the target that is asked about; with none it is.
            "hasfreesurroundingcell" => Yes((given.Count > 1 && second == 0 ? caster : target) is { } around && fight.Arena.Around(around.Cell).Any(fight.IsFree)),
            "isfreecell" => Yes(Beside(given.Any(each => each.Text == "target"), (int)first, (int)second) is { } near && fight.IsFree(near)),
            "isonbordercell" => Yes((given.Any(each => each.Text == "target") ? Aimed : caster.Cell) is var at && fight.Arena.IsEdge(at)),
            "getspelllevel" => holder is { } source
                ? source.Castable.Concat(source.Who.Passives).FirstOrDefault(each => each.Id == (int)first)?.Level ?? 0 : 0,
            "nbareaswithbaseid" => fight.Zones.Count(each => each.Row.Id == (int)first && (!named || each.Caster == holder)),
            "nballareas" => fight.Zones.Count(each => !named || each.Caster == holder),
            "iscontrolledbyai" => Yes(either?.IsPlayedByServer == true),
            "getstatemaxlevelcountinrange" => InRange(InStates, Middle(given, holder), second, first).Where(each => Has(each, (int)Number(given, 2), given, ofSide: false, null))
                .Select(each => (double)each.InState((int)Number(given, 2))!.Level).DefaultIfEmpty(OfNobody).Max(),
            "getplayermaxlevel" => HighestLevel,                                   // it can be reached, not the one of anybody here
            "getfightersmaxlevel" => Levels(given).DefaultIfEmpty(0).Max(),
            "getfightersminlevel" => Levels(given).DefaultIfEmpty(short.MaxValue).Min(),
            "getfighterslevelsum" => Levels(given).Sum(),
            "getfightersleveldiff" => Levels(given).DefaultIfEmpty(0).Max() - Levels(given).DefaultIfEmpty(short.MaxValue).Min(),
            "gettriggeringeffecttargetbreedid" => cause?.OutsideTarget?.Who.Breed ?? OfNobody,
            "gettriggeringapplystatestateid" => cause?.AppliedState ?? OfNobody,
            "getfighterid" or "getcharacterid" => holder?.Id ?? OfNobody,
            "getz" => MiddleOfEither().Altitude,
            "iscompanion" => Yes(aimed?.Who.Kind == ActorKind.Companion),
            "hassummon" => Yes(either?.Who.Gobgob?.Creatures.Any() == true),       // in its Gobgob, not in the fight (eMP)
            "isoutofplay" => Yes(either is not null && fight.IsOutOfPlay(either)),
            "ishero" => Yes(caster.Who.Hero is not null),
            "ischallenger" => Yes(aimed is not null && IsHuman(aimed)),
            "isabandonning" or "isfleeing" => 0,
            // A monster asks it too, and no player is behind it.
            "isdungeon" => Yes(fight.Against?.Area.Dungeon > 0),
            _ => AskPlayer(holder),
        };

        Cell MiddleOfEither() => given.Any(each => each.Text == "target") ? Aimed : caster.Cell;

        double AskPlayer(Fighter? actor)
        {
            if (actor is null)
                return 0;
            var owner = Player(actor).Who;
            if (owner.Hero is { } hero)
            {
                if (name == "getitemquantity")
                    return owner.HeroItems?.Invoke((int)first) ?? 0;
                if (name == "getreallevel")
                    return Experience.LevelAt(hero.Experience);
            }
            return owner.Client is { } client ? fight.Elsewhere(client, name, given) : 0;
        }
    }

    /// <summary>The client's numbers for a kind of thing on the ground, and its mark of who does not count as a summon.</summary>
    private const int Hour = 1, Bomb = 9, Deposit = 12, NotASummon = 103;

    private static bool IsHuman(Fighter who) => who.Who.Kind is ActorKind.Player or ActorKind.Companion;

    /// <summary>Whether something on the ground is of somebody, or of who is behind both: what a summon leaves is its player's too.</summary>
    private static bool IsOf(Zone zone, Fighter who) => Player(zone.Caster) == Player(who);

    /// <summary>What it falls on, when that is something on the ground; and for a cell with nobody on it, any of those that reach it.</summary>
    private bool ThereIs(Func<Zone, bool> such) => target is null ? fight.Zones.Any(each => each.Covers(cell) && such(each)) : ZoneOf(target) is { } its && such(its);

    /// <summary>Whether something could be put where it goes. What lies there only hinders when it stands, or when none at all is wanted.</summary>
    private bool IsFree(bool clean) => target is { Who.Kind: ActorKind.Ground } && ZoneOf(target) is { } zone
        ? !clean && !zone.Blocks && fight.IsFree(cell)
        : fight.IsFree(cell) && !(clean && fight.Zones.Any(each => each.Cell == cell));

    /// <summary>The cells of the body of somebody, or the cell it goes to when there is nobody.</summary>
    private IEnumerable<Cell> Whole(Fighter? who) => who is null ? [cell]
        : who.Radius == 0 ? [who.Cell] : who.Body(who.Cell).Select(each => fight.Arena.At(each.X, each.Y)).OfType<Cell>();

    /// <summary>How one of them stands to the other: the target with regard to the caster when it is named, and the caster with regard to the target when it is not.</summary>
    private bool Seen(Func<Fighter, Fighter, bool> from, bool ofTarget) => target is not null && (ofTarget ? from(caster, target) : from(target, caster));

    /// <summary>The way from a cell to another one, by the longer of its two sides and, when they are as long, by the second (<c>aBC.y</c>).</summary>
    private static (int X, int Y) TowardsOf(Cell from, Cell to)
    {
        (int x, int y) = (to.X - from.X, to.Y - from.Y);
        return Math.Abs(x) > Math.Abs(y) ? (Math.Sign(x), 0) : (0, Math.Sign(y));
    }

    /// <summary>A cell by where another one is: ahead is towards the caster, for one beside the target, and the other way round.</summary>
    private Cell? Beside(bool ofTarget, int ahead, int aside)
    {
        (Cell middle, Cell other) = ofTarget ? (Aimed, From) : (From, Aimed);
        (int x, int y) = TowardsOf(middle, other);
        return (x, y) == (0, 0) ? null : fight.Arena.At(middle.X + x * ahead - y * aside, middle.Y + y * ahead + x * aside);
    }

    /// <summary>What there is on the ground within the area of the effect that asks.</summary>
    private IEnumerable<Zone> Within(SpellEffect effect)
    {
        HashSet<(int, int)> area = [.. EffectArea.Cells(effect.Area, effect.AreaSize, Aimed, Aimed == From ? caster.Direction : Fight.Towards(From, Aimed))];
        return fight.Zones.Where(each => area.Contains((each.Cell.X, each.Cell.Y)));
    }

    private bool HasPath(IReadOnlyList<CriterionValue> given)
    {
        // A numeric limit counts steps, excluding the starting cell.
        string mode = given.Select(each => each.Text).FirstOrDefault(each => each is not null) ?? "";
        double limit = given.Any(each => each.Text is null) ? Number(given, 0) : int.MaxValue;
        if (mode.Contains("inpercentmpcaster", StringComparison.Ordinal))
            limit = Math.Round(caster.MovementPoints * (given.Any(each => each.Text is null) ? Number(given, 0) : 100) / 100, MidpointRounding.AwayFromZero);
        else if (mode.Length > 0)
            return false;                                // in line only, for one row that nobody reaches
        if (steps is not null)
            return steps.TryGetValue(cell, out int distance) && distance <= limit;
        return Arena.Distance(caster.Cell, cell) <= limit && (cell == caster.Cell || fight.IsFree(cell))
            && fight.Arena.Way(caster.Cell, cell, next => !fight.IsFree(next)) is { } path && path.Count - 1 <= limit;
    }

    // A draw evaluates every candidate before its first effect changes the board.
    internal static Dictionary<Cell, int> StepsFrom(Fight fight, Cell start)
    {
        Dictionary<Cell, int> distance = new() { [start] = 0 };
        Queue<Cell> pending = new([start]);
        while (pending.TryDequeue(out Cell here))
            foreach (Cell next in fight.Arena.Around(here))
                if (!distance.ContainsKey(next) && fight.IsFree(next))
                {
                    distance.Add(next, distance[here] + 1);
                    pending.Enqueue(next);
                }
        return distance;
    }

    /// <summary>The levels of the players and companions that play, or of the monsters when it is those that are named.</summary>
    private IEnumerable<int> Levels(IReadOnlyList<CriterionValue> given)
    {
        bool monsters = given.Any(each => each.Text == "monster");
        return fight.Fighters.Where(each => each.Present && !each.Has(FightProperty.HasNoTurns) && (monsters ? each.Who.Kind == ActorKind.Monster : IsHuman(each))).Select(each => each.Who.Level);
    }

    // A spell aimed at empty ground still has a target cell. Other missing actors
    // (for instance the source of a trigger) do not have a position.
    private Cell? Middle(IReadOnlyList<CriterionValue> given, Fighter? who) =>
        who?.Cell ?? (given.Select(each => each.Text).FirstOrDefault(each => each is not null) == "target" ? cell : null);

    /// <summary>Of whom something is asked; nobody said is the target.</summary>
    private Fighter? Who(IReadOnlyList<CriterionValue> given)
    {
        foreach (string text in given.Select(each => each.Text).OfType<string>())
            switch (text)
            {
                case "caster": return caster;
                case "castercontroller": return Player(caster);
                case "target": return target;
                case "targetcontroller": return target is null ? null : Whose(target);
                case "triggeringcaster": return cause?.Caster;
                case "triggeringtarget": return cause?.OutsideTarget;
            }

        return target;
    }

    /// <summary>The names the conditions give to the breeds.</summary>
    private static readonly IReadOnlyDictionary<string, int> Breeds = new Dictionary<string, int>
    {
        ["feca"] = 1, ["osamodas"] = 2, ["enutrof"] = 3, ["sram"] = 4, ["xelor"] = 5, ["ecaflip"] = 6, ["eniripsa"] = 7, ["iop"] = 8, ["cra"] = 9, ["sadida"] = 10,
        ["sacrier"] = 11, ["pandawa"] = 12, ["roublard"] = 13, ["zobal"] = 14, ["ouginak"] = 15, ["steamer"] = 16, ["eliotrope"] = 18, ["huppermage"] = 19, ["bellaphone"] = 20,
    };

    /// <summary>Whoever is behind somebody called to the fight, or behind who called it.</summary>
    /// <summary>The same for what lies on the ground too, which is of whoever has put it there.</summary>
    private Fighter Whose(Fighter who) => Player(ZoneOf(who)?.Caster ?? who);

    internal static Fighter Player(Fighter who) => who.Summoner is { } by ? Player(by) : who;

    /// <summary>What there is on the ground of one type, by how far its middle is; below zero, however far.</summary>
    private IEnumerable<Zone> OfType(Cell from, double least, double most, double type) => fight.Zones.Where(each =>
        each.Type == (int)type && Arena.Distance(each.Cell, from) is var far && far >= least && (most < 0 || far <= most));

    private Zone? ZoneOf(Fighter? body) => body is null ? null : fight.ZoneOf(body);

    /// <summary>What there is on the ground of one kind, by how far its middle is.</summary>
    private IEnumerable<Zone> Ground(Cell from, double least, double most, int kind, bool own) => fight.Zones.Where(each =>
        each.Row.Id == kind && (!own || each.Caster == caster) && Arena.Distance(each.Cell, from) is var far && far >= least && (most < 0 || far <= most));

    private static double Number(IReadOnlyList<CriterionValue> given, int which) =>
        given.Where(each => each.Text is null).ElementAtOrDefault(which).Number;

    private static double Yes(bool holds) => holds ? 1 : 0;

    private static double Share((int Now, int Most)? of) => of is { Most: > 0 } has ? 100.0 * has.Now / has.Most : 0;

    private IEnumerable<Fighter> InPlay => fight.Fighters.Where(each => each.Present);

    /// <summary>Those that can be in a state: what lies on the ground too.</summary>
    private IEnumerable<Fighter> InStates => InPlay.Concat(fight.Zones.Select(each => each.Body));

    private IEnumerable<Fighter> Others => InPlay.Where(each => each.Who.Breed != Barrel || each.CarriedBy is null);

    /// <summary>
    /// Those within so many cells of somebody, itself too; from zero down, all of them. The numbers go before the name:
    /// how far, or from where on and how far (<c>eOy</c> of the client).
    /// </summary>
    /// <param name="more">Whether what goes after the name is to be in line, and to be seen from there.</param>
    private IEnumerable<Fighter> Counted(IEnumerable<Fighter> all, IReadOnlyList<CriterionValue> given, Fighter? who, bool more = false)
    {
        if (Middle(given, who) is not { } middle)
            return [];
        List<double> numbers = [.. given.TakeWhile(each => each.Text is null).Select(each => each.Number)], after = [.. given.SkipWhile(each => each.Text is null).Skip(1).Select(each => each.Number)];
        (double least, double most) = numbers.Count > 1 ? (numbers[0], numbers[1]) : (0, numbers.FirstOrDefault());
        all = all.Where(each => !each.Has(NotCounted));
        return most <= 0 ? all : all.Where(each => each.DistanceTo(middle) is var far && far >= least && far <= most
            && !(more && after.ElementAtOrDefault(0) != 0 && each.Cell.X != middle.X && each.Cell.Y != middle.Y)
            && !(more && after.ElementAtOrDefault(1) != 0 && !fight.Sees(middle, each.Cell)));
    }

    /// <summary>The same with both numbers given; only below zero are they all.</summary>
    private static IEnumerable<Fighter> InRange(IEnumerable<Fighter> all, Cell? middle, double most, double least) => middle is not { } centre ? []
        : all.Where(each => !each.Has(NotCounted) && each.DistanceTo(centre) is var far && (most < 0 || far >= least && far <= most));

    /// <summary>Whether somebody is in a state, put by whoever is named second, or by anybody of the side of the caster.</summary>
    private bool Has(Fighter who, int state, IReadOnlyList<CriterionValue> given, bool ofSide, int? level) =>
        who.Lasting.Exists(each => each.State?.Id == state && (level is null or < 0 || each.Level == level) && (!ofSide || each.Caster.Team == caster.Team)
            && (given.Where(one => one.Text is not null).Skip(1).FirstOrDefault().Text is not { } by || each.Caster == Who([new CriterionValue(0, by)])));

    /// <summary>Of whom a characteristic is asked: the one that is named, and the caster when nobody is.</summary>
    private Fighter? Whose(IReadOnlyList<CriterionValue> given) =>
        given.Any(each => each.Text is "caster" or "castercontroller" or "target" or "targetcontroller" or "triggeringcaster" or "triggeringtarget") ? Who(given) : caster;

    private static (int Now, int Most)? Gauge(Fighter? who, IReadOnlyList<CriterionValue> given) =>
        who is not null && given.Select(each => each.Text).OfType<string>().Select(StatOf).FirstOrDefault(each => each is not null) is { } stat
            ? who.Gauge(stat) : null;

    /// <summary>The names the conditions give to what somebody has.</summary>
    private static FighterStat? StatOf(string name) => name switch
    {
        "hp" => FighterStat.Health,
        "ap" => FighterStat.ActionPoints,
        "mp" => FighterStat.MovementPoints,
        "wp" or "pw" => FighterStat.WakfuPoints,
        "pa" => FighterStat.ActionPoints,
        "pm" => FighterStat.MovementPoints,
        "init" => FighterStat.Initiative,
        "dmg_in_percent" => FighterStat.ElementalMastery,
        "dmg_fire_percent" => FighterStat.FireMastery,
        "dmg_water_percent" => FighterStat.WaterMastery,
        "dmg_earth_percent" => FighterStat.EarthMastery,
        "dmg_air_percent" => FighterStat.AirMastery,
        "res_in_percent" => FighterStat.ElementalResistance,
        "res_fire_percent" => FighterStat.FireResistance,
        "res_water_percent" => FighterStat.WaterResistance,
        "res_earth_percent" => FighterStat.EarthResistance,
        "res_air_percent" => FighterStat.AirResistance,
        "heal_in_percent" => FighterStat.HealingMastery,
        "backstab_bonus" => FighterStat.RearMastery,
        "critical_bonus" => FighterStat.CriticalMastery,
        "melee_dmg" => FighterStat.MeleeMastery,
        "ranged_dmg" => FighterStat.DistanceMastery,
        "berserk_dmg" => FighterStat.BerserkMastery,
        "final_dmg_in_percent" => FighterStat.DamageInflicted,
        "final_heal_in_percent" => FighterStat.HealsPerformed,
        "ko_time_before_death" => FighterStat.KnockOutTurns,
        "range" => FighterStat.Range,
        "armor" => FighterStat.Armor,
        "block" => FighterStat.Block,
        "ferocity" => FighterStat.CriticalHit,
        "willpower" => FighterStat.Willpower,
        "leadership" => FighterStat.Control,
        "tackle" => FighterStat.Lock,
        "dodge" => FighterStat.Dodge,
        "sp" => FighterStat.StasisPoints,
        "feca_resource" => FighterStat.FecaResource,
        "xelor_resource" => FighterStat.FecaResource + 1,
        "cra_resource" => FighterStat.FecaResource + 2,
        "rogue_resource" => FighterStat.FecaResource + 3,
        "eliotrope_resource" => FighterStat.FecaResource + 4,
        "osamodas_resource" => FighterStat.FecaResource + 5,
        "ecaflip_resource" => FighterStat.FecaResource + 6,
        "sadida_resource" => FighterStat.FecaResource + 7,
        "zobal_resource" => FighterStat.FecaResource + 8,
        "huppermage_rune" => FighterStat.FecaResource + 9,
        "enutrof_resource" => FighterStat.FecaResource + 10,
        "eniripsa_resource" => FighterStat.FecaResource + 11,
        "sram_resource" => FighterStat.FecaResource + 12,
        "iop_resource" => FighterStat.FecaResource + 13,
        "pandawa_resource" => FighterStat.FecaResource + 14,
        "bellaphone_resource" => FighterStat.FoggernautResource,
        "steamer_microbot_max_distance" => FighterStat.RailLength,
        "ouginak_resource" => FighterStat.OuginakResource,
        "huppermage_resource" => FighterStat.QuadramentalBreeze,
        _ => null,
    };
}
