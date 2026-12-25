using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

/// <summary>Puts a chosen character in its world, and fills the world once the client has loaded it.</summary>
public sealed class WorldEntry(IWakfuCharacters characters, Population population, Scenery scenery, Action<string> log)
{
    /// <summary>The spells of the breeds; none without a client's folder to take them from.</summary>
    public SpellBook? Spells { get; set; }

    /// <summary>Whoever has something to show to a player whose world has just loaded.</summary>
    public List<Func<WakfuConnection, Task>> Arrivals { get; } = [];

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["PlayerLanguage"] = LoadedAsync;
        handlers["InstanceLoaded"] = (_, _) => Task.CompletedTask;
        handlers["CharacterRewardsRequest"] = (_, _) => Task.CompletedTask;
    }

    public async Task EnterAsync(WakfuConnection client, WakfuCharacter character)
    {
        if (character.IsNew)
        {
            character = character with { IsNew = false };
            characters.Save(character);
        }

        client.Character = character;
        int level = Experience.LevelAt(character.Experience);
        CharacterSheet sheet = SheetOf(character);
        if (Spells is { } book)
            sheet = sheet with { Spells = SpellDeck.Of(book, character.Breed, level) };
        await client.SendAsync(new WorldClock(DateTimeOffset.UtcNow));
        await client.SendAsync(new AccountKamas(0));
        await SendEquipmentAsync(client, [character]);
        await client.SendAsync(new CharacterInformation(sheet.ForItsPlayer())
        {
            Builds = new BuildSheets(0, [new BuildSheet(0, character.Name)]),
            Aptitudes = new AptitudeSheet(0, level).Pack(),
        });
        await client.SendAsync(new EnterWorld(sheet.ForItsPosition()));
        log($"character {character.Id} goes into world {character.Place.World}");
    }

    /// <summary>Takes a character somewhere else at once: across its own world, or into another one.</summary>
    public async Task TravelAsync(WakfuConnection client, Place place)
    {
        if (client.Character is not { } character)
            return;
        bool sameWorld = character.Place.World == place.World;
        if (!sameWorld)
            await population.LeaveAsync(client);

        client.Walk = [];
        client.Character = character = character with { Place = place };
        characters.Save(character);
        if (sameWorld)
        {
            var jump = new ActorTeleport(character.Id, place.X, place.Y, place.Altitude);
            await client.SendAsync(jump);
            await population.MoveAsync(client, jump);
            await scenery.JumpAsync(client);
        }
        else
            await client.SendAsync(new EnterWorld(SheetOf(character).ForItsPosition()));
    }

    /// <summary>What the client needs to draw those characters, before it hears of them.</summary>
    public static async Task SendEquipmentAsync(WakfuConnection client, IReadOnlyList<WakfuCharacter> characters)
    {
        await client.SendAsync(new AccountEquipment(characters.ToDictionary(
            character => character.Id,
            IReadOnlyList<EquipmentSheet> (_) => [new EquipmentSheet(0)])));
        foreach (WakfuCharacter character in characters)
            await client.SendAsync(new CharacterEquipment(character.Id));
    }

    public static CharacterSheet SheetOf(WakfuCharacter character) =>
        new(character.Id, character.AccountId, character.Name, character.Breed, character.Appearance)
        {
            Experience = character.Experience,
            Nation = character.Nation,
            World = character.Place.World,
            X = character.Place.X,
            Y = character.Place.Y,
            Altitude = character.Place.Altitude,
            Direction = character.Direction,
            Health = CharacterSheet.HealthAt(Experience.LevelAt(character.Experience)),
            Index = character.Order,
            IsNew = character.IsNew,
        };

    /// <summary>
    /// The language is the last thing the client says of every world it loads, so it is also the word that it is
    /// ready. The message made for that comes only from a character that already existed, not from one just made.
    /// </summary>
    private async Task LoadedAsync(WakfuConnection client, WireReader body)
    {
        client.Language = PlayerLanguage.Read(body).Code;
        if (client.Character is not { } character)
            return;

        await client.SendAsync(new ActorSpawnPhase(true));
        await population.EnterAsync(client);
        foreach (Func<WakfuConnection, Task> arrive in Arrivals)
            await arrive(client);
        await client.SendAsync(new ActorSpawnPhase(false));
        log($"character {character.Id} has loaded world {character.Place.World}");
    }
}
