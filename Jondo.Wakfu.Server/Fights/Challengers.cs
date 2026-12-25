using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Makes ready for a fight those who come to it from the world, out of the client's tables.</summary>
public sealed class Challengers(FightSpells spells, IReadOnlyDictionary<int, Breed> breeds)
{
    public static Challengers From(string clientFolder) =>
        new(new FightSpells(new SpellBook(clientFolder)), Breed.All(clientFolder));

    public IReadOnlyList<Challenger> Of(MonsterGroup group) => [.. group.Monsters.Select(Of)];

    public Challenger Of(WorldMonster monster)
    {
        int Has(FighterStat stat) => monster.Kind.At(stat, monster.Level);
        return new Challenger(monster.Id, ActorKind.Monster, monster.Kind.Id, monster.Level, monster.Place)
        {
            Health = Math.Max(1, Has(FighterStat.Health)),
            ActionPoints = Has(FighterStat.ActionPoints),
            MovementPoints = Has(FighterStat.MovementPoints),
            WakfuPoints = Has(FighterStat.WakfuPoints),
            Initiative = Has(FighterStat.Initiative),
            Stat = Has,
            Spells = spells.OfMonster(monster.Kind, monster.Level),
        };
    }

    public Challenger Of(WakfuCharacter character, WakfuConnection client)
    {
        int level = Experience.LevelAt(character.Experience);
        Breed breed = breeds[character.Breed];
        return new Challenger(character.Id, ActorKind.Player, character.Breed, level, character.Place)
        {
            Name = character.Name,
            Health = breed.At(FighterStat.Health, level),
            ActionPoints = breed.At(FighterStat.ActionPoints, level),
            MovementPoints = breed.At(FighterStat.MovementPoints, level),
            WakfuPoints = breed.At(FighterStat.WakfuPoints, level),
            Initiative = breed.At(FighterStat.Initiative, level),
            Stat = stat => breed.At(stat, level),
            Spells = spells.OfBreed(character.Breed, level),
            Client = client,
        };
    }
}
