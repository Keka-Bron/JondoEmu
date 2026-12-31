using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.World;

/// <summary>What becomes of who has lost a fight: it lies there until somebody revives it or it goes back to its phoenix.</summary>
public sealed class DeathHandler(
    IWakfuCharacters characters, IWakfuTraits traits, ItemHandler items, WorldEntry worlds, Population population, Scenery scenery, WalkHandler walks, WorldStates states, Action<string> log)
{
    /// <summary>The drink that wakes the dead.</summary>
    private const int Reviver = 9247;

    /// <summary>What is left of a death for a few minutes: less health.</summary>
    public const int Weakness = 981;

    /// <summary>Ours: how weak who comes back at its phoenix is; each level takes a tenth of its health.</summary>
    private const int WeaknessLevel = 1;

    /// <summary>
    /// The potion of the client that gives all its characters their health at the start and at the end of their fights. It has no effects of its own
    /// in the client's tables: having it is enough. That it does away with this weakness too is by those who play.
    /// </summary>
    public const int EndlessPotion = 32702;

    /// <summary>Ours: how near the dead one has to be.</summary>
    private const int Reach = 6;

    /// <summary>The city of each nation, and where those of none go: the client's own worlds.</summary>
    private static readonly IReadOnlyDictionary<int, long> Cities = new Dictionary<int, long> { [30] = 1134, [31] = 1136, [32] = 1137, [33] = 1135 };
    private const long Astrub = 527;

    /// <summary>Where the characters begin. Ours: whoever dies in that world, which has no phoenix, comes back there.</summary>
    public Place? Start { get; init; }

    /// <summary>Who a character has to go back to while it is on the quest of its arrival; null once it is over, or if it was never given it.</summary>
    public Func<long, Place?> ArrivalOf { get; set; } = _ => null;

    /// <summary>
    /// Ours: how far from who it goes back to. The client has no statue there: of the six that can be used one is in Astrub, by the zaap,
    /// one in each capital and one in an old world. These cells are open ground in front of Goultard, where the story walks too.
    /// </summary>
    private const int AsideX = -2, AsideY = 2;

    /// <summary>The prison of who has been arrested as it fell; null for everybody else.</summary>
    public Func<WakfuCharacter, Place?> CellOf { get; set; } = _ => null;

    private readonly ConcurrentDictionary<WakfuConnection, byte> _beaten = new(), _dead = new();

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["RespawnRequest"] = (client, _) => GoBackAsync(client);
        handlers["ReviveRequest"] = (client, body) => ReviveAsync(client, body.Long());
    }

    public bool IsDead(WakfuConnection client) => _dead.ContainsKey(client);

    /// <summary>Told of whoever is on its feet again in the world where it had fallen.</summary>
    public Func<WakfuConnection, Task> Stands { get; set; } = _ => Task.CompletedTask;

    /// <summary>
    /// Somebody has lost its fight: it will be dead as soon as its client has left the fight. Who has gone from the game meanwhile has no
    /// client to lie dead in: it is where it comes back the next time it is played.
    /// </summary>
    public Task BeatenAsync(WakfuConnection client)
    {
        if (!client.Lost)
            _beaten[client] = 0;
        else if (client.Character is { } character)
            characters.Save((characters.Find(character.Id) ?? character) with { Place = PlaceOf(character) });
        return Task.CompletedTask;
    }

    /// <summary>Somebody is in the world again after a fight.</summary>
    public async Task RestAsync(WakfuConnection client)
    {
        if (!_beaten.TryRemove(client, out _) || client.Character is not { } character || !_dead.TryAdd(client, 0))
            return;
        log($"character {character.Id} is dead");
        await TellAsync(client, new Dead(character.Id, CanBeRevived: CellOf(character) is null));
    }

    /// <summary>Its soul is linked to the statue: it will come back there.</summary>
    public Task LinkAsync(WakfuConnection client, WorldElement phoenix)
    {
        if (client.Character is { } character)
            traits.Set(character.Id, Trait.Phoenix, phoenix.Id);
        return Task.CompletedTask;
    }

    /// <summary>The statue a character is linked to, or -1.</summary>
    public int PhoenixOf(long character) => (int)(traits.Of(character, Trait.Phoenix) ?? -1);

    private async Task GoBackAsync(WakfuConnection client)
    {
        if (!_dead.TryRemove(client, out _) || client.Character is not { } character)
            return;
        await TellAsync(client, new Dead(character.Id, false, Occupation.Cancelled));
        if (client.Belongings?.Count(EndlessPotion) > 0)
            await states.TakeAsync(client, Weakness);
        else if (CellOf(character) is null)
            await states.PutAsync(client, Weakness, WorldStates.AnyRow, WeaknessLevel);
        long fell = character.Place.World;
        await worlds.TravelAsync(client, PlaceOf(character));
        if (client.Character?.Place.World == fell)       // with another world to load it is told once there
            await Stands(client);
    }

    /// <summary>A player gives the drink to a dead one, or takes it itself.</summary>
    private async Task ReviveAsync(WakfuConnection client, long id)
    {
        if (client is not { Character: { } character, Belongings: { } belongings }
            || population.Around(client).FirstOrDefault(each => each.Character?.Id == id) is not { Character: { } fallen } target || !IsDead(target) || CellOf(fallen) is not null
            || target != client && (IsDead(client) || Math.Max(Math.Abs(character.Place.X - fallen.Place.X), Math.Abs(character.Place.Y - fallen.Place.Y)) > Reach)
            || belongings.Count(Reviver) == 0 || !_dead.TryRemove(target, out _))
        {
            log($"character {client.Character?.Id} cannot revive {id}");
            return;
        }

        await items.TakeAsync(client, Reviver, 1);
        await TellAsync(target, new Dead(id, true, Occupation.Cancelled));
        await Stands(target);
    }

    /// <summary>Somebody leaves the game: if it is dead, or was about to be, it is at its phoenix when it comes again.</summary>
    public void Leave(WakfuConnection client)
    {
        if ((_beaten.TryRemove(client, out _) | _dead.TryRemove(client, out _)) && client.Character is { } character)
            characters.Save(character with { Place = PlaceOf(character) });
    }

    /// <summary>
    /// Where a character comes back: beside Goultard while it is on its first quest, and then at the statue it is linked to, at that of the
    /// world it is in, or at that of its nation. For those with heroes it is the one they lead that counts: they all go with it.
    /// </summary>
    public Place PlaceOf(WakfuCharacter character)
    {
        if (CellOf(character) is { } cell)
            return cell;
        if (ArrivalOf(character.Id) is { } whom)         // whatever statue it is linked to
            return walks.Maps?.Nearest(whom.World, whom.X + AsideX, whom.Y + AsideY) ?? whom;
        if (character.Place.World == Start?.World)
            return Start.Value;
        if (scenery.Elements is not { } elements)
            return character.Place;
        long city = Cities.GetValueOrDefault(character.Nation, Astrub);
        int linked = PhoenixOf(character.Id);
        var all = Cities.Values.Append(Astrub).Append(character.Place.World).Distinct()
            .SelectMany(world => elements.Of(world).Values.Where(each => each is { Kind: ElementKind.Phoenix, Usable: true }).Select(each => (World: world, Statue: each))).ToList();
        if (all.OrderByDescending(each => each.Statue.Id == linked).ThenByDescending(each => each.World == character.Place.World).ThenByDescending(each => each.World == city).FirstOrDefault()
            is not { Statue: { } statue, World: var where })
            return character.Place;
        return walks.Maps?.Nearest(where, statue.X + 2, statue.Y) ?? new Place(where, statue.X, statue.Y, statue.Altitude);
    }

    private async Task TellAsync(WakfuConnection client, Dead what)
    {
        await client.SendAsync(what);
        await population.TellAroundAsync(client, what);
    }
}
