using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Makes ready for a fight those who come to it from the world, out of the client's tables.</summary>
public sealed class Challengers(SpellBook book, FightSpells spells, IReadOnlyDictionary<int, Breed> breeds, ItemEffects items, AbilityBook abilities)
{
    public static Challengers From(string clientFolder, ItemEffects? items = null, AbilityBook? abilities = null)
    {
        var book = new SpellBook(clientFolder);
        return new(book, new FightSpells(book, Monster.All(clientFolder)), Breed.All(clientFolder),
            items ?? new ItemEffects(new ItemBook(clientFolder), book), abilities ?? new AbilityBook(clientFolder));
    }

    /// <param name="run">The dungeon the fight is in, which makes them harder or easier.</param>
    public IReadOnlyList<Challenger> Of(MonsterGroup group, DungeonRun? run = null) =>
    [
        .. group.Monsters.Select(Of).Select(each => run is null ? each : each with
        {
            Health = Math.Max(1, (int)((long)each.Health * Stasis.Health(run.Dungeon.Rooms, run.Level) / 100)),
            Strength = Stasis.Damage(run.Dungeon.Rooms, run.Level),
        }),
    ];

    public Challenger Of(WorldMonster monster) => spells.Of(monster.Kind, monster.Level, monster.Id, monster.Place);

    /// <summary>All the health of a character, with what its build adds.</summary>
    public int HealthOf(WakfuCharacter character, CharacterBuilds? builds)
    {
        Bonuses more = builds?.Bonuses(items, abilities, book) ?? new Bonuses();
        int health = breeds[character.Breed].At(FighterStat.Health, Experience.LevelAt(character.Experience)) + more[FighterStat.Health];
        return Math.Max(1, Blow.Round(health * (100 + more.MoreHealth) / 100f));
    }

    /// <param name="builds">What it is played with; without them, only what every one of its breed has.</param>
    public Challenger Of(WakfuCharacter character, WakfuConnection client, CharacterBuilds? builds = null)
    {
        int level = Experience.LevelAt(character.Experience);
        Breed breed = breeds[character.Breed];
        Bonuses more = builds?.Bonuses(items, abilities, book) ?? new Bonuses();
        DeckSheet deck = SpellDeck.Of(book, character.Breed, level, builds?.Current ?? new Build(0, character.Name));
        int Has(FighterStat stat) => breed.At(stat, level) + more[stat];
        return new Challenger(character.Id, ActorKind.Player, character.Breed, level, character.Place)
        {
            Name = character.Name,
            Health = HealthOf(character, builds),
            ActionPoints = Has(FighterStat.ActionPoints),
            MovementPoints = Has(FighterStat.MovementPoints),
            WakfuPoints = Has(FighterStat.WakfuPoints),
            Initiative = Has(FighterStat.Initiative),
            Stat = Has,
            Spells = spells.Of(deck.Active, level),
            Passives = [.. breed.States.Select(each => spells.Being(each.State, each.Level)), .. spells.Of(deck.Passive, level), .. more.Passives.Select(spells.With)],
            Weapons = [.. builds?.Worn.Select(each => (each.Item.Uid, Kind: items.KindOf(each.Item))).Where(each => each.Kind is { ActionPoints: > 0 } or { WakfuPoints: > 0 })
                .Select(each => spells.Of(each.Uid, each.Kind!, items.UsesOf(each.Kind!))) ?? []],
            Strength = client?.Strength ?? 100,
            Client = client,
        };
    }
}
