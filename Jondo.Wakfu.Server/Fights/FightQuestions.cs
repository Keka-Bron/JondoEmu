using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Answers what the conditions of the effects ask about a fight.</summary>
/// <param name="cause">What set the effect off, when something did.</param>
internal sealed class FightQuestions(
    Fight fight, Fighter caster, Fighter? target, Cell cell, FightSpell spell, int level, Happening? cause = null)
{
    /// <summary>What a spell is among the things that hold effects.</summary>
    private const int SpellContainer = 11, StateContainer = 3;

    public double Answer(string name, IReadOnlyList<CriterionValue> given)
    {
        Fighter? who = Who(given);
        double first = Number(given, 0), second = Number(given, 1);
        return name switch
        {
            "getlevel" => given.Count > 0 ? who?.Who.Level ?? 0 : level,
            "getcontainerlevel" => level,
            "isenemy" or "isennemy" => Yes(target is not null && target.Team != caster.Team),
            "getteamid" => who?.Team ?? -1,
            "geteffectcaster" => caster.Id,
            "geteffecttarget" or "geteffecttargetoriginalcontroller" => target?.Id ?? 0,
            "getcurrentfighterid" => fight.Current?.Id ?? 0,
            "ischaracter" => Yes(who?.Who.Kind == ActorKind.Player),
            "getdistancebetweencasterandtarget" => Arena.Distance(caster.Cell, target?.Cell ?? cell),
            "istargetcellfree" => Yes(fight.StandingAt(cell) is null),
            "haslineofsight" => 1,
            "isinplay" => Yes((who ?? target)?.Alive == true),
            "isoffplay" => Yes(who?.Alive == false),
            "hasstate" or "hasstatefromuser" or "hasstatefromlevel" => Yes(who?.InState((int)first) is { } state
                && (name != "hasstatefromuser" || state.Caster == caster)
                && (name != "hasstatefromlevel" || state.Level >= second)),
            "getstatelevel" => who?.InState((int)first)?.Level ?? 0,
            "getstatecountinrange" or "getownteamstatecountinrange" => Near(who, first).Count(each =>
                each.InState((int)second) is not null && (name[3] != 'o' || each.Team == who!.Team)),
            "haseffectwithspecificid" => Yes(who?.Lasting.Exists(each => each.Effect.Id == (int)first) == true),
            "haseffectwithactionid" => Yes(who?.Lasting.Exists(each => each.Effect.Action == (int)first) == true),
            "hasfightproperty" => Yes(who?.Has((int)first) == true),
            "isspellindeck" => Yes(caster.Who.Spells.Concat(caster.Who.Passives).Any(each => each.Id == (int)first)),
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
            "getcharac" or "getcharacteristic" => Gauge(who, given)?.Now ?? 0,
            "getcharacmax" or "getcharacteristicmax" => Gauge(who, given)?.Most ?? 0,
            "getcharacinpct" or "getcharacpct" => Share(Gauge(who, given)),
            "getalliescountinrange" => Around(who, given).Count(each => each.Team == who!.Team),
            "getennemycountinrange" => Around(who, given).Count(each => each.Team != who!.Team),
            "getfighterswithbreedinrange" => Near(who, first).Count(each => each.Who.Breed == (int)second),
            "gettriggeringeffectvalue" => cause?.Value ?? 0,
            "gettriggeringeffectid" => cause?.Effect?.Id ?? 0,
            "gettriggeringeffectactionid" => cause?.Effect?.Action ?? 0,
            "gettriggeringeffectcaster" or "gettriggerereffectcaster" => cause?.Caster?.Id ?? 0,
            "gettriggeringeffecttarget" => cause?.Target?.Id ?? 0,
            "gettriggeringeffectcasterissameascaster" => Yes(cause?.Caster == caster),
            "gettriggeringcontainertype" => cause?.Effect is null ? 0 : cause.Indirect ? StateContainer : SpellContainer,
            "isactivatedbyelement" => Yes(cause?.Effect?.DamageElement is { } element && (int)element == (int)first),
            "isactivatedbyspell" => Yes(cause is not null && (cause.Spell ?? fight.Casting)?.Id == (int)first),
            "istriggeredbyindirecteffect" => Yes(cause?.Indirect == true),
            "istriggeredbymeleeeffect" => Yes(cause?.Effect?.Has(EffectMark.Close) == true),
            "istriggeredbyzoneeffect" => Yes(cause?.Effect?.Has(EffectMark.Area) == true),
            "istriggeredbyeffectwithrep" => Yes(cause?.Effect?.Marks.Contains((int)first) == true),
            "isspecificarea" or "isownspecificarea" => Yes(ZoneOf(target) is { } zone && zone.Row.Id == (int)first && (name[2] != 'o' || zone.Caster == caster)),
            "cellcontainsspecificeffectarea" => Yes(Ground(cell, 0, 0, (int)first, second != 0).Any()),
            "isonspecificeffectarea" => Yes(who is not null && fight.Zones.Any(each =>
                each.Row.Id == (int)first && each.Covers(who.Cell) && (second == 0 || each.Caster == caster))),
            "getspecificeffectareacountinrange" => who is null ? 0 : Ground(who.Cell, second, Number(given, 2), (int)first, Number(given, 3) != 0).Count(),
            "issummon" => Yes(who?.Summoner is not null),
            "isownsummon" => Yes(who?.Summoner == caster && (first == 0 || who.Who.Breed == (int)first)),
            "nbsummons" => fight.Fighters.Count(each => each.Alive && each.Summoner is { } by && by == who && (first == 0 || each.Who.Breed == (int)first)),
            "hassummonwithbreed" => Yes(fight.Fighters.Any(each => each.Alive && each.Summoner == caster && each.Who.Breed == (int)first)),
            "rangemax" => spell.MaxRange,
            "cost" => spell.Cost,
            _ => 0,
        };
    }

    /// <summary>Of whom something is asked; nobody said is the target.</summary>
    private Fighter? Who(IReadOnlyList<CriterionValue> given)
    {
        foreach (string text in given.Select(each => each.Text).OfType<string>())
            switch (text)
            {
                case "caster" or "castercontroller": return caster;
                case "target" or "targetcontroller": return target;
                case "triggeringcaster": return cause?.Caster;
                case "triggeringtarget": return cause?.Target;
            }

        return target;
    }

    private Zone? ZoneOf(Fighter? body) => body is null ? null : fight.Zones.FirstOrDefault(each => each.Body == body);

    /// <summary>What there is on the ground of one kind, by how far its middle is.</summary>
    private IEnumerable<Zone> Ground(Cell from, double least, double most, int kind, bool own) => fight.Zones.Where(each =>
        each.Row.Id == kind && (!own || each.Caster == caster) && Arena.Distance(each.Cell, from) is var far && far >= least && (most < 0 || far <= most));

    private static double Number(IReadOnlyList<CriterionValue> given, int which) =>
        given.Where(each => each.Text is null).ElementAtOrDefault(which).Number;

    private static double Yes(bool holds) => holds ? 1 : 0;

    private static double Share((int Now, int Most)? of) => of is { Most: > 0 } has ? 100.0 * has.Now / has.Most : 0;

    /// <summary>Those alive no farther than so many cells, itself included; below zero, all.</summary>
    private IEnumerable<Fighter> Near(Fighter? who, double far) => who is null ? []
        : fight.Fighters.Where(each => each.Alive && (far < 0 || Arena.Distance(each.Cell, who.Cell) <= far));

    /// <summary>The others alive from so many cells on and up to so many; with one number, up to it.</summary>
    private IEnumerable<Fighter> Around(Fighter? who, IReadOnlyList<CriterionValue> given)
    {
        bool both = given.Count(each => each.Text is null) > 1;
        double least = both ? Number(given, 0) : 0, most = Number(given, both ? 1 : 0);
        return Near(who, most).Where(each => each != who && Arena.Distance(each.Cell, who!.Cell) >= least);
    }

    private static (int Now, int Most)? Gauge(Fighter? who, IReadOnlyList<CriterionValue> given) =>
        who is not null && given.Select(each => each.Text).OfType<string>().Select(StatOf).FirstOrDefault(each => each is not null) is { } stat
            ? who.Gauge(stat) : null;

    /// <summary>The names the conditions give to what somebody has.</summary>
    private static FighterStat? StatOf(string name) => name switch
    {
        "hp" => FighterStat.Health,
        "ap" => FighterStat.ActionPoints,
        "mp" => FighterStat.MovementPoints,
        "wp" => FighterStat.WakfuPoints,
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
