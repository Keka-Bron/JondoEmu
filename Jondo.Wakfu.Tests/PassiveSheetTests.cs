using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What the client is told of a fighter before a fight is what it has when the fight begins.</summary>
public sealed class PassiveSheetTests
{
    [Fact]
    public void Every_breed_has_in_its_sheet_what_its_passives_do()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        var spells = new FightSpells(book, Monster.All(client));
        var place = new Place(1, 0, 0, 0);
        List<string> wrong = [];
        foreach (var (id, breed) in Breed.All(client))
        {
            DeckSheet deck = SpellDeck.Of(book, id, 200, new Jondo.Wakfu.Server.Builds.Build(0, "Default"));
            foreach (int passive in book.Of(id, 200).Where(spell => spell.IsPassive).Select(spell => spell.Id).Append(0))
            {
                Challenger Who(long who, int x, bool full) => new(who, ActorKind.Player, id, 200, place with { X = x })
                {
                    Health = breed.At(FighterStat.Health, 200), ActionPoints = breed.At(FighterStat.ActionPoints, 200), MovementPoints = breed.At(FighterStat.MovementPoints, 200),
                    WakfuPoints = breed.At(FighterStat.WakfuPoints, 200), Stat = stat => breed.At(stat, 200),
                    Passives = !full ? [] : [.. breed.States.Select(each => spells.Being(each.State, each.Level)), .. spells.Of(passive == 0 ? deck.Passive : [passive], 200)],
                };
                var fight = new Fight(1, new Arena(place, null), [Who(1, 0, true)], [Who(2, 7, false)], new HandClock(), _ => Task.CompletedTask);
                Fighter me = fight.Fighters[0];
                var told = fight.SheetOf(me).Gauges.ToDictionary(gauge => gauge.What, gauge => gauge.Most + (int)((long)gauge.Most * gauge.More / 100));
                foreach (FightSpell each in me.Who.Passives)
                    new SpellRun(fight, each).Stand(me);
                foreach (FighterStat stat in new[] { FighterStat.Health, FighterStat.ActionPoints, FighterStat.MovementPoints, FighterStat.WakfuPoints })
                    if (Math.Abs(told[(Characteristic)stat] - me.Gauge(stat).Most) > 1)
                        wrong.Add($"breed {id} passive {passive}: {stat} told {told[(Characteristic)stat]}, has {me.Gauge(stat).Most}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }
}
