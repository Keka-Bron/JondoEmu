using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Answers what the conditions of the effects ask about a fight.</summary>
/// <param name="cause">What set the effect off, when something did.</param>
internal sealed class FightQuestions(
    Fight fight, Fighter caster, Fighter? target, Cell cell, FightSpell spell, int level, Happening? cause = null, bool viaGate = false,
    IReadOnlyDictionary<Cell, int>? steps = null, Fighter? doer = null)
{
    /// <summary>What a spell is among the things that hold effects.</summary>
    private const int SpellContainer = 11, StateContainer = 3;

    public double Answer(string name, IReadOnlyList<CriterionValue> given)
    {
        bool named = given.Any(each => each.Text is not null);
        Fighter? who = Who(given), holder = named ? who : caster; // states, decks and items default to the caster
        double first = Number(given, 0), second = Number(given, 1);
        if (holder == caster && doer?.InState((int)first) is not null && name.StartsWith("hasstate", StringComparison.Ordinal))
            holder = doer;                                                    // what a trap has on it
        return name switch
        {
            "getlevel" => given.Count > 0 ? who?.Who.Level ?? 0 : level,
            "getcontainerlevel" => level,
            "isenemy" or "isennemy" => Yes(target is not null && target.Team != caster.Team),
            "getteamid" => who is null ? -1 : fight.NumberOf(who.Team),
            "geteffectcaster" => caster.Id,
            "geteffecttarget" => target?.Id ?? 0,
            "geteffecttargetoriginalcontroller" => target is null ? 0 : Player(target).Id,
            "getcurrentfighterid" => fight.Current?.Id ?? 0,
            "isnextfighterwithbreedintimeline" => Yes(fight.NextInTimeline()?.Who.Breed == (int)first),
            "ischaracter" => Yes(holder is { Who.Kind: not ActorKind.Ground }),    // monsters too: only what lies on the ground is none (eRO and eLr of the client)
            "getdistancebetweencasterandtarget" => target is null ? (doer ?? caster).DistanceTo(cell) : (doer ?? caster).DistanceTo(target),
            "istargetcellfree" => Yes(fight.IsFree(cell)),
            "hasvalidpathtotarget" => Yes(HasPath(given)),
            "usegateeffect" => Yes(viaGate || fight.CastFrom is not null),
            "usegatetriggeringeffect" => Yes(fight.CastFrom is not null),
            "iscarrying" => Yes((given.Count > 0 ? who : caster)?.Carries is not null),
            "iscarried" => Yes(who?.CarriedBy is not null),
            "haslineofsight" => Yes(fight.Sees(fight.CastFrom ?? caster.Cell, target is null ? cell : fight.NearestOf(target, caster.Cell))),
            "haslineofsightfromenemy" => Yes(holder is not null && fight.Fighters.Any(each =>
                each.Present && each.Team != holder.Team && each.CarriedBy is null && fight.Sees(each.Cell, target is null ? cell : fight.NearestOf(target, each.Cell)))),
            "isinplay" => Yes((who ?? target) is { Alive: true, Gone: false }),
            "isoffplay" => Yes(who?.Alive == false),
            "hasstate" or "hasstatefromuser" or "hasstatefromlevel" => Yes(holder?.InState((int)first) is { } state
                && (name != "hasstatefromuser" || state.Caster == caster)
                && (name == "hasstatefromlevel" ? state.Level >= second : given.Count(each => each.Text is null) < 2 || state.Level == (int)second)),
            "getstatelevel" => holder?.InState((int)first)?.Level ?? 0,
            "getstatecountinrange" or "getownteamstatecountinrange" => Near(Origin(who, given), first).Count(each =>
                each.InState((int)second) is { } state && (given.Count(one => one.Text is not null) < 2 || state.Caster == caster)
                && (name != "getownteamstatecountinrange" || each.Team == (who ?? caster).Team)),
            "haseffectwithspecificid" => Yes(who?.Lasting.Exists(each => each.Effect.Id == (int)first) == true),
            "haseffectwithactionid" => Yes(who?.Lasting.Exists(each => each.Effect.Action == (int)first) == true),
            "hasworldproperty" when who?.Who.Kind == ActorKind.Monster => Yes(who.Who.WorldProperties.Contains((int)first)),
            "getfighterswithworldpropertyinrange" => Near(Origin(who, given), first).Count(each => each.Who.WorldProperties.Contains((int)second)),
            "iscellbehindtargetfree" => Yes(target is not null && fight.Arena.At(target.Cell.X + (target.Radius + 1) * Math.Sign(target.Cell.X - caster.Cell.X), target.Cell.Y + (target.Radius + 1) * Math.Sign(target.Cell.Y - caster.Cell.Y)) is { } behind && fight.IsFree(behind)),
            "hasfightproperty" => Yes(who?.Has((int)first) == true),
            "isspellindeck" => Yes(holder?.Who is { } owner && owner.Spells.Concat(owner.Passives).Any(each => each.Id == (int)first)),
            "getspaceinsymbiot" => caster.Who.Gobgob?.Room ?? -1,
            "hasbreedinsymbiot" => Yes(caster.Who.Gobgob?.Has((int)first) == true),
            "isselectedcreatureavailable" => Yes(caster.Who.Gobgob is { } gobgob && fight.IsReady(caster, gobgob.At(gobgob.Chosen))),
            "hasavailablecreatureinsymbiot" => Yes(caster.Who.Gobgob?.Creatures.Any(each => fight.IsReady(caster, each)) == true),
            "issummonedfromsymbiot" => Yes(who?.Captive is not null),
            "getactivespellid" => fight.Casting?.Id ?? 0,
            "isbreedid" => Yes(who?.Who.Breed == (int)first),
            "getfightcurrenttableturn" => fight.Round,
            "getrandomnumber" => fight.Next(Math.Max(1, (int)first)),
            "getx" => who?.Cell.X ?? cell.X,
            "gety" => who?.Cell.Y ?? cell.Y,
            "getcharacterdirection" => who?.Direction ?? 0,
            "isinalignment" => Yes(caster.Cell.X == cell.X || caster.Cell.Y == cell.Y),
            "isindiagonal" => Yes(Math.Abs(caster.Cell.X - cell.X) == Math.Abs(caster.Cell.Y - cell.Y)),
            "isbackstabbed" => Yes(target is not null && Blow.IsFromBehind(caster, target)),
            "gettotalhpinpercent" => Share(who?.Gauge(FighterStat.Health)),
            "getcharac" or "getcharacteristic" => Gauge(Whose(given), given)?.Now ?? 0,
            "getcharacmax" or "getcharacteristicmax" => Gauge(Whose(given), given)?.Most ?? 0,
            "getcharacinpct" or "getcharacpct" or "getcharacteristicpct" => Share(Gauge(Whose(given), given)),
            "getalliescountinrange" => Around(who, given).Count(each => each.Team == (who ?? caster).Team),
            "getennemycountinrange" or "getenemycountinrange" => Around(who, given).Count(each => each.Team != (who ?? caster).Team),
            "getfighterswithbreedinrange" => Near(Origin(who, given), first).Count(each => each.Who.Breed == (int)second),
            "gettriggeringeffectvalue" => cause?.Value ?? 0,
            "gettriggeringeffectid" => cause?.Effect?.Id ?? 0,
            "gettriggeringeffectactionid" => cause?.Effect?.Action ?? 0,
            "gettriggeringeffectcaster" or "gettriggerereffectcaster" => cause?.Caster?.Id ?? 0,
            "gettriggeringeffecttarget" => cause?.OutsideTarget?.Id ?? 0,
            "gettriggeringeffectcasterissameascaster" => Yes(cause?.Caster == caster),
            "gettriggeringcontainertype" => cause?.Effect is null ? 0 : cause.Indirect ? StateContainer : SpellContainer,
            "isactivatedbyelement" => Yes(cause?.TriggeringElement is { } element && (int)element == (int)first),
            "isactivatedbyspell" => Yes(cause is not null && (cause.Spell ?? fight.Casting)?.Id == (int)first),
            "istriggeredbyindirecteffect" => Yes(cause?.Indirect == true),
            "istriggeredbymeleeeffect" => Yes(cause is { Effect: { } blow, Caster: { } from, OutsideTarget: { } to } && Blow.IsMelee(blow, from, to)),
            "istriggeredbyzoneeffect" => Yes(cause?.Effect?.Has(EffectMark.Area) == true),
            "istriggeredbyeffectwithrep" => Yes(cause?.Effect?.Marks.Contains((int)first) == true),
            "isspecific" or "isspecificarea" or "isownspecificarea" => Yes(ZoneOf(target) is { } zone
                && zone.Row.Id == (int)first && (name != "isownspecificarea" || zone.Caster == caster)),
            "nbglyphs" => fight.Zones.Count(each => each.Row.Kind == "GLYPH" && each.Caster == holder),
            "nbwalls" => fight.Zones.Count(each => each.Row.Kind == "WALL" && each.Caster == holder),
            "getdistancebetweentargetandnearestallybeacon" => fight.Zones
                .Where(each => each.Row.Kind == "BEACON" && each.Caster.Team == caster.Team)
                .Select(each => Arena.Distance(each.Cell, target?.Cell ?? cell)).DefaultIfEmpty(-1).Min(),
            "cellcontainsspecificeffectarea" => Yes(fight.Zones.Any(each => each.Row.Id == (int)first && each.Covers(target?.Cell ?? cell) && (second == 0 || each.Caster == caster))),
            "isonspecificeffectarea" => Yes(who is not null && fight.Zones.Any(each =>
                each.Row.Id == (int)first && each.Touches(who) && (second == 0 || each.Caster == caster))),
            "getspecificeffectareacountinrange" => Origin(who, given) is { } middle
                ? Ground(middle, second, Number(given, 2), (int)first, Number(given, 3) != 0).Count() : 0,
            "getteameffectareacountinrange" => Origin(who, given) is { } centre
                ? OfType(centre, second, Number(given, 2), first).Count(each => each.Caster.Team == (who ?? caster).Team) : 0,
            "geteffectareacountinrange" => Origin(who, given) is { } origin
                ? OfType(origin, second, Number(given, 2), first).Count(each => Number(given, 3) == 0 || each.Caster == caster) : 0,
            "cellcontainseffectareatype" => Yes(fight.Zones.Any(each => each.Type == (int)first && each.Covers(target?.Cell ?? cell) && (second == 0 || each.Caster == caster))),
            "isoneffectareatype" => Yes(who is not null && fight.Zones.Any(each => each.Type == (int)first && each.Touches(who) && (second == 0 || each.Caster == caster))),
            "isareatype" => Yes(ZoneOf(target)?.Type == (int)first),
            "haseffectareaproperty" => Yes(ZoneOf(target)?.Row.Properties.Contains((int)first) == true),
            "isowndeposit" or "isownarea" => Yes(ZoneOf(target)?.Caster == caster),
            "getdistancetoclosestspecificarea" => Origin(who, given) is { } from
                ? Ground(from, 0, -1, (int)first, second != 0).Select(each => Arena.Distance(each.Cell, from)).DefaultIfEmpty(-1).Min() : -1,
            "hasvalidgatefortp" => Yes(who is not null && !who.Has(FightProperty.CannotUseGates) && fight.Zones.Any(each => each.IsGate && each.Caster.Team == who.Team && fight.IsFree(each.Cell)
                && Arena.Distance(each.Cell, who.Cell) is var far && far >= first && far <= second)),
            "getphysicalradius" => who?.Radius ?? 0,
            "getinstanceid" => fight.Arena.World,
            "isplayer" => Yes((who ?? caster).Who.Kind == ActorKind.Player),
            "isbreed" => Yes(who is { Who.Kind: ActorKind.Player } && Breeds.GetValueOrDefault(given.Select(each => each.Text).OfType<string>().LastOrDefault() ?? "") == who.Who.Breed),
            "isfacestabbed" => Yes(target is not null && !Blow.IsFromBehind(caster, target) && !Blow.IsFromTheSide(caster, target)),
            "issidestabbed" => Yes(target is not null && Blow.IsFromTheSide(caster, target)),
            "istriggeringeffectcritical" => Yes(cause?.Critical == true),
            "istriggeringeffectblocked" => Yes(cause?.Blocked == true),
            "gettriggeringcontainerstateid" => cause?.State ?? 0,
            "casterandtargethavesameoriginalcontroller" => Yes(target is not null && Player(caster) == Player(target)),
            "isoriginalcontroller" => Yes(caster.Summoner is not null && Player(caster) == target),
            "geteffectcasteroriginalcontroller" => Player(caster).Id,
            "gethumanalliescountinrange" => Around(who, given, includeSelf: true)
                .Count(each => each.Team == (who ?? caster).Team && each.Who.Kind == ActorKind.Player),
            "hassurroundingcellwithownsummon" => Yes(who is not null && fight.Fighters.Any(each =>
                each.Alive && !each.Gone && each.Summoner == caster && each.Who.Breed == (int)first && each.DistanceTo(who) == 1)),
            "isobstacle" => Yes(!fight.IsFree(cell)),
            "issummon" => Yes(who?.Summoner is not null),
            "isownsummon" => Yes(who?.Summoner == caster && (first == 0 || who.Who.Breed == (int)first)),
            "nbsummons" => fight.Fighters.Count(each => each.Alive && !each.Gone && each.Summoner is { } by && by == who && (first == 0 || each.Who.Breed == (int)first)),
            "hassummonwithbreed" => Yes(fight.Fighters.Any(each => each.Alive && !each.Gone && each.Summoner == caster && each.Who.Breed == (int)first)),
            "rangemax" => spell.MaxRange,
            "cost" => spell.Cost,
            "getfightmodel" => (int)fight.Kind,
            "getdungeondifficulty" => fight.DungeonRun?.Level ?? 0,
            "dungeonminlevel" => fight.DungeonRun?.Dungeon.Level ?? 0,
            "isinfight" => 1,
            "ispvp" => Yes(fight.Kind != FightKind.Monsters),
            "getmonstersinfight" => fight.Fighters.Count(each => each.Alive && !each.Gone && each.Who.Kind == ActorKind.Monster && (given.Count == 0 ? each.Summoner is null
                : (first < 0 || fight.NumberOf(each.Team) == (int)first) && (given.Count == 1 || each.Who.Breed == (int)second))), // of one side, or of any below zero, and of one kind
            "getalliescount" => who is null ? 0 : fight.Fighters.Count(each => each.Alive && !each.Gone && each.Team == who.Team), // itself too
            "getenemieshumancountinrange" => Around(who, given).Count(each => each.Team != (who ?? caster).Team && each.Who.Kind == ActorKind.Player),
            "issex" => Yes((who ?? caster).Who is { Kind: ActorKind.Player } person && person.Female == given.Any(each => each.Text == "female")),
            "isdead" => Yes(who?.Alive == false),
            "hasfreesurroundingcell" => Yes(who is not null && fight.Arena.Around(who.Cell).Any(fight.IsFree)),
            "isfreecell" => Yes(Origin(who, given) is { } origin
                && fight.Arena.At(origin.X + (int)first, origin.Y + (int)second) is { } near && fight.IsFree(near)),
            "isonbordercell" => Yes(Origin(who, given) is { } at && fight.Arena.At(at.X, at.Y) == at
                && fight.Arena.Around(at).Count() < 4),
            "getspelllevel" => (named ? who : target ?? caster) is { } source
                ? source.Castable.Concat(source.Who.Passives).FirstOrDefault(each => each.Id == (int)first)?.Level ?? 0 : 0,
            "nbareaswithbaseid" => fight.Zones.Count(each => each.Row.Id == (int)first),
            "nballareas" => fight.Zones.Count,
            "iscontrolledbyai" => Yes(who is null || (who.ActsAlone ?? who.Who.Client is null)),
            "getstatemaxlevelcountinrange" => Near(Origin(who, given), second, first).Select(each => each.InState((int)Number(given, 2))?.Level ?? 0).DefaultIfEmpty(0).Max(),
            "getfightersmaxlevel" or "getplayermaxlevel" => Players().DefaultIfEmpty(0).Max(),
            "getfightersminlevel" => Players().DefaultIfEmpty(0).Min(),
            "gettriggeringeffecttargetbreedid" => cause?.OutsideTarget?.Who.Breed ?? 0,
            "gettriggeringapplystatestateid" => cause?.AppliedState ?? 0,
            "getfighterid" or "getcharacterid" => who?.Id ?? 0,
            "getz" => who?.Cell.Altitude ?? cell.Altitude,
            "iscompanion" => Yes((who ?? caster).Who.Kind == ActorKind.Companion),
            "hassummon" => Yes(fight.Fighters.Any(each => each.Alive && !each.Gone && each.Summoner == (who ?? caster))),
            "isoutofplay" => Yes(who is not null && fight.IsOutOfPlay(who)),
            "ishero" => Yes(who?.Who.Hero is not null),
            "ischallenger" => Yes((who ?? target)?.Who.Kind is ActorKind.Player or ActorKind.Companion),
            "isabandonning" or "isfleeing" => 0,
            "getitemquantity" or "getreallevel" => AskPlayer(holder),
            "getdate" => AskPlayer(caster),
            _ => AskPlayer(who ?? caster),
        };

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

    private bool HasPath(IReadOnlyList<CriterionValue> given)
    {
        // A numeric limit counts steps, excluding the starting cell. Leave named modes unresolved.
        if (given.Count > 1 || given.Count == 1 && given[0].Text is not null)
            return false;
        double limit = given.Count == 0 ? int.MaxValue : given[0].Number;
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

    private IEnumerable<int> Players() => fight.Fighters
        .Where(each => each.Who.Kind == ActorKind.Player && each.Summoner is null && !each.Gone)
        .Select(each => each.Who.Level);

    // A spell aimed at empty ground still has a target cell. Other missing actors
    // (for instance the source of a trigger) do not have a position.
    private Cell? Origin(Fighter? who, IReadOnlyList<CriterionValue> given) =>
        who?.Cell ?? (given.Any(value => value.Text == "target") ? cell : null);

    /// <summary>Of whom something is asked; nobody said is the target.</summary>
    private Fighter? Who(IReadOnlyList<CriterionValue> given)
    {
        foreach (string text in given.Select(each => each.Text).OfType<string>())
            switch (text)
            {
                case "caster": return caster;
                case "castercontroller": return Player(caster);
                case "target": return target;
                case "targetcontroller": return target is null ? null : Player(target);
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
    private static Fighter Player(Fighter who) => who.Summoner is { } by ? Player(by) : who;

    /// <summary>What there is on the ground of one type, by how far its middle is; below zero, however far.</summary>
    private IEnumerable<Zone> OfType(Cell from, double least, double most, double type) => fight.Zones.Where(each =>
        each.Type == (int)type && Arena.Distance(each.Cell, from) is var far && far >= least && (most < 0 || far <= most));

    private Zone? ZoneOf(Fighter? body) => body is null ? null : fight.Zones.FirstOrDefault(each => each.Body == body);

    /// <summary>What there is on the ground of one kind, by how far its middle is.</summary>
    private IEnumerable<Zone> Ground(Cell from, double least, double most, int kind, bool own) => fight.Zones.Where(each =>
        each.Row.Id == kind && (!own || each.Caster == caster) && Arena.Distance(each.Cell, from) is var far && far >= least && (most < 0 || far <= most));

    private static double Number(IReadOnlyList<CriterionValue> given, int which) =>
        given.Where(each => each.Text is null).ElementAtOrDefault(which).Number;

    private static double Yes(bool holds) => holds ? 1 : 0;

    private static double Share((int Now, int Most)? of) => of is { Most: > 0 } has ? 100.0 * has.Now / has.Most : 0;

    /// <summary>Those alive no farther than so many cells, itself included; below zero, all.</summary>
    private IEnumerable<Fighter> Near(Cell? origin, double far, double least = 0) => origin is not { } centre ? []
        : fight.Fighters.Where(each => each.Present && each.DistanceTo(centre) is var distance
            && distance >= least && (far < 0 || distance <= far));

    /// <summary>The others alive from so many cells on and up to so many; with one number, up to it.</summary>
    private IEnumerable<Fighter> Around(Fighter? who, IReadOnlyList<CriterionValue> given, bool includeSelf = false)
    {
        if (Origin(who, given) is not { } centre)
            return [];
        bool both = given.Count(each => each.Text is null) > 1;
        double least = both ? Number(given, 0) : 0, most = Number(given, both ? 1 : 0);
        return Near(centre, most, least).Where(each => includeSelf || each != who);
    }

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
        "ouginak_resource" => FighterStat.OuginakResource,
        "huppermage_resource" => FighterStat.QuadramentalBreeze,
        _ => null,
    };
}
