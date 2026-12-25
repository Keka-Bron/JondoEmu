using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Answers what the conditions of the effects ask about a fight. What is not kept yet, such as states, is not there.</summary>
internal sealed class FightQuestions(Fight fight, Fighter caster, Fighter? target, Cell cell, FightSpell spell, int level)
{
    public double Answer(string name, IReadOnlyList<CriterionValue> given)
    {
        Fighter? who = given.Any(each => each.Text == "caster") ? caster : target;
        double first = given.FirstOrDefault(each => each.Text is null).Number;
        return name switch
        {
            "getlevel" => level,
            "isenemy" or "isennemy" => Yes(target is not null && target.Team != caster.Team),
            "getteamid" => who?.Team ?? -1,
            "geteffectcaster" => caster.Id,
            "geteffecttarget" => target?.Id ?? 0,
            "getdistancebetweencasterandtarget" => Arena.Distance(caster.Cell, target?.Cell ?? cell),
            "istargetcellfree" => Yes(fight.StandingAt(cell) is null),
            "haslineofsight" => 1,
            "hasstate" or "hasstatefromuser" or "hasstatefromlevel" => Yes(who?.InState((int)first) is { } state
                && (name != "hasstatefromuser" || state.Caster == caster)
                && (name != "hasstatefromlevel" || state.Level >= Second(given))),
            "getstatelevel" => who?.InState((int)first)?.Level ?? 0,
            "isspellindeck" => Yes(caster.Who.Spells.Any(each => each.Id == (int)first)),
            "isbreedid" => Yes(who?.Who.Breed == (int)first),
            "getfightcurrenttableturn" => fight.Round,
            "getrandomnumber" => fight.Next(Math.Max(1, (int)first)),
            "getx" => who?.Cell.X ?? cell.X,
            "gety" => who?.Cell.Y ?? cell.Y,
            "getcharacterdirection" => who?.Direction ?? 0,
            "gettotalhpinpercent" => Percent(who, FighterStat.Health),
            "getcharac" => Of(who, given).Now,
            "getcharacmax" => Of(who, given).Most,
            "getcharacinpct" or "getcharacpct" => Of(who, given) is { Most: > 0 } has ? 100.0 * has.Now / has.Most : 0,
            "isindiagonal" => Yes(Math.Abs(caster.Cell.X - cell.X) == Math.Abs(caster.Cell.Y - cell.Y)),
            "isbackstabbed" => Yes(target is not null && Fight.Towards(target.Cell, caster.Cell) == (target.Direction + 4) % 8),
            "getalliescountinrange" => fight.Fighters.Count(each => each.Alive && who is not null && each != who
                && each.Team == who.Team && Arena.Distance(each.Cell, who.Cell) <= first),
            "rangemax" => spell.MaxRange,
            "cost" => spell.Cost,
            _ => 0,
        };
    }

    private static double Second(IReadOnlyList<CriterionValue> given) => given.Where(each => each.Text is null).ElementAtOrDefault(1).Number;

    private static double Yes(bool holds) => holds ? 1 : 0;

    private static double Percent(Fighter? who, FighterStat stat) => who is null ? 0 : Has(who, stat) is var has && has.Most > 0 ? 100.0 * has.Now / has.Most : 0;

    private static (int Now, int Most) Of(Fighter? who, IReadOnlyList<CriterionValue> given) =>
        who is null ? default : given.FirstOrDefault(each => each.Text is not (null or "caster" or "target")).Text switch
        {
            "hp" => Has(who, FighterStat.Health),
            "ap" => Has(who, FighterStat.ActionPoints),
            "mp" => Has(who, FighterStat.MovementPoints),
            "wp" => Has(who, FighterStat.WakfuPoints),
            _ => default,
        };

    private static (int Now, int Most) Has(Fighter who, FighterStat stat) => stat switch
    {
        FighterStat.Health => (who.Health, who.Who.Health),
        FighterStat.ActionPoints => (who.ActionPoints, who.MostActionPoints),
        FighterStat.MovementPoints => (who.MovementPoints, who.MostMovementPoints),
        FighterStat.WakfuPoints => (who.WakfuPoints, who.Who.WakfuPoints),
        _ => default,
    };
}
