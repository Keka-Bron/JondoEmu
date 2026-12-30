using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>What becomes of the outlaws of a nation: who may arrest them, and the prison where they make up what they owe.</summary>
public sealed class PrisonHandler(
    IWakfuNations store, NationHandler nations, IWakfuTraits traits, ItemHandler items, WorldEntry worlds, Travels travels, WorldStates states, TimeProvider clock, Action<string> log)
{
    /// <summary>What the time in prison is worth, by the client's own clock (fwo): so long for each point.</summary>
    private static readonly TimeSpan _point = TimeSpan.FromHours(1) / 600;

    /// <summary>What the client says when its clock is over, and how many points it may be ahead of ours.</summary>
    private const int ClockIsOver = 10006703, Ahead = 2;

    /// <summary>The state of the prisoners, which dresses them as such.</summary>
    private const int Prisoner = 367;

    /// <summary>The scene of the prisons, and its moments.</summary>
    private const int Scene = 613, Falls = 3784, HasServed = 20015, WalksOut = 19998, StaysIn = 20001, Deposits = 20016, FilesThrough = 20017, FileBreaks = 20018;

    /// <summary>What a container takes: the pebbles of the rocks, and two more things by its condition. What to say when one has none.</summary>
    private static readonly int[] _work = [8202, 8153, 8152];
    private const int NothingToLeave = 3165;

    /// <summary>What files through the grating.</summary>
    private const int AFile = 8159;

    /// <summary>Who gives itself up serves so much less, in hundredths, as a text of the client promises.</summary>
    private const int LessForGivingUp = 20;

    /// <summary>How many levels above its own somebody may attack, as the client has it.</summary>
    private const int LevelsAbove = 50;

    /// <summary>Ours: what each thing left in the container is worth, one rock in how many has a file in it, and one file in how many does its work.</summary>
    private const int Worth = 10, RocksForAFile = 20, FilesToGetOut = 4;

    private IReadOnlyList<Prison> _prisons = [];

    /// <summary>From when the time of those who serve still counts, by character.</summary>
    private readonly ConcurrentDictionary<long, DateTimeOffset> _since = new();

    /// <summary>Those who have been beaten and are not in the prison yet.</summary>
    private readonly ConcurrentDictionary<long, byte> _caught = new();

    /// <summary>The nation that holds a cell.</summary>
    public Func<Place, int> NationAt { get; set; } = _ => 0;

    public void UseClient(IReadOnlyList<Prison> prisons) => _prisons = prisons;

    public Place? CellOf(int nation) => _prisons.FirstOrDefault(each => each.Nation == nation)?.Cell;

    private Prison? PrisonOf(long character) => traits.Of(character, Trait.Prison) is { } nation ? _prisons.FirstOrDefault(each => each.Nation == nation) : null;

    /// <summary>Where somebody comes back to life, or into the game, that has been arrested; null for everybody else.</summary>
    public Place? PlaceOf(WakfuCharacter character) => PrisonOf(character.Id) is not { } prison ? null : character.Place.World == prison.World ? character.Place : prison.Cell;

    public bool IsPrisoner(WakfuConnection client) => client.Character is { } character && PrisonOf(character.Id) is not null;

    /// <summary>Whether somebody has to stay where it is instead of going to a place.</summary>
    public bool Keeps(WakfuConnection client, Place place) => client.Character is { } character && PrisonOf(character.Id) is { } prison && place.World != prison.World;

    /// <summary>Whether a citizen may attack an outlaw: in the land of the nation of the one, where the other is wanted.</summary>
    public bool MayArrest(WakfuConnection one, WakfuConnection other) =>
        one.Character is { Nation: not 0 } citizen && other.Character is { } outlaw && !IsPrisoner(other) && NationAt(outlaw.Place) == citizen.Nation && nations.IsOutlaw(outlaw.Id, citizen.Nation)
        && Experience.LevelAt(citizen.Experience) >= Experience.LevelAt(outlaw.Experience) - LevelsAbove;

    /// <summary>Some players have beaten others: the outlaws beaten by citizens of the nation that holds the land are arrested.</summary>
    /// <returns>Those who are.</returns>
    public async Task<IReadOnlyList<WakfuConnection>> ArrestAsync(IReadOnlyList<WakfuConnection> winners, IReadOnlyList<WakfuConnection> losers)
    {
        List<WakfuConnection> arrested = [];
        foreach (WakfuConnection client in losers)
        {
            if (client.Character is not { } outlaw || IsPrisoner(client) || NationAt(outlaw.Place) is not (not 0 and var nation) || !nations.IsOutlaw(outlaw.Id, nation) || CellOf(nation) is null
                || winners.Where(each => each.Character?.Nation == nation).ToList() is not { Count: > 0 } captors)
                continue;
            traits.Set(outlaw.Id, Trait.Prison, nation);
            _caught[outlaw.Id] = 0;
            arrested.Add(client);
            log($"character {outlaw.Id} is arrested by nation {nation}");
            foreach (WakfuConnection captor in captors)
                await nations.BreakAsync(captor, nation, LawKind.CatchOutlaw);
        }

        return arrested;
    }

    /// <summary>Somebody has come into a world: a prisoner goes on with its time.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is { } character && PrisonOf(character.Id) is { } prison && character.Place.World == prison.World)
            await ShutAsync(client, prison);
    }

    private async Task ShutAsync(WakfuConnection client, Prison prison)
    {
        long id = client.Character!.Id;
        await states.PutAsync(client, Prisoner, WorldStates.AnyRow);
        if (_caught.TryRemove(id, out _))
            await client.SendAsync(new SceneMoment(Scene, Falls));
        await GoOnAsync(client, prison);
    }

    /// <summary>The clock of a prisoner starts, here and in its client.</summary>
    private async Task GoOnAsync(WakfuConnection client, Prison prison)
    {
        long id = client.Character!.Id;
        IReadOnlyDictionary<int, int> scores = store.ScoresOf(id);
        if (scores.GetValueOrDefault(prison.Nation) >= 0)
            return;
        _since[id] = clock.GetUtcNow();
        await client.SendAsync(new CitizenScore(id, scores));
        await client.SendAsync(new SentenceBegins(prison.Nation));
        log($"character {id} owes {-scores[prison.Nation]} points to nation {prison.Nation}");
    }

    /// <summary>Writes down the time somebody has served.</summary>
    /// <returns>How many points it still owes.</returns>
    private int Settle(long character, int nation)
    {
        int owes = Math.Max(0, -store.ScoresOf(character).GetValueOrDefault(nation));
        if (!_since.TryGetValue(character, out DateTimeOffset since))
            return owes;
        int served = Math.Min(owes, (int)((clock.GetUtcNow() - since) / _point));
        if (served <= 0)
            return owes;
        store.AddScore(character, nation, served);
        _since[character] = since + _point * served;
        return owes - served;
    }

    /// <summary>Somebody leaves the game: its time only counts while it is there. Ours.</summary>
    public void Quit(WakfuConnection client)
    {
        if (client.Character is not { } character || PrisonOf(character.Id) is not { } prison)
            return;
        Settle(character.Id, prison.Nation);
        _since.TryRemove(character.Id, out _);
    }

    /// <summary>The client has played a moment of a scene, or its clock is over.</summary>
    public async Task PlayedAsync(WakfuConnection client, int moment)
    {
        if (moment != ClockIsOver || client.Character is not { } character || PrisonOf(character.Id) is not { } prison || !_since.ContainsKey(character.Id))
            return;
        if (Settle(character.Id, prison.Nation) is > Ahead and var owes)
        {
            log($"character {character.Id} still owes {owes} points to nation {prison.Nation}");
            await GoOnAsync(client, prison);
            return;
        }

        await ServedAsync(client, prison);
    }

    /// <summary>Somebody owes nothing any more: it may go through the door.</summary>
    private async Task ServedAsync(WakfuConnection client, Prison prison)
    {
        long id = client.Character!.Id;
        _since.TryRemove(id, out _);
        await nations.ScoreAsync(client, prison.Nation, -Math.Min(0, store.ScoresOf(id).GetValueOrDefault(prison.Nation)));
        await client.SendAsync(new SceneMoment(Scene, HasServed));
        log($"character {id} has served its time in the prison of nation {prison.Nation}");
    }

    /// <summary>Somebody does something with a thing of a prison.</summary>
    /// <returns>False for all the others.</returns>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element)
    {
        if (client.Character is not { } character || _prisons.FirstOrDefault(each => each.World == character.Place.World) is not { } prison)
            return false;
        bool serves = PrisonOf(character.Id) == prison;
        if (element.Id == prison.Door.Id)
            await TryDoorAsync(client, prison, serves);
        else if (element.Id == prison.Container.Id)
            await (serves ? WorkAsync(client, prison) : client.SendAsync(new ElementScript(element.Id, NothingToLeave)));
        else if (element.Id == prison.Grating.Id)
            await (serves ? FileAsync(client, prison) : Task.CompletedTask);
        else
            return false;
        return true;
    }

    /// <summary>
    /// An outlaw gives itself up to a guard of the prison it is visiting. The doors do not let it in: the maps let them be used from the
    /// cells alone.
    /// </summary>
    public async Task GiveUpAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || PrisonOf(character.Id) is not null || _prisons.FirstOrDefault(each => each.World == character.Place.World) is not { } prison)
            return;
        int owes = -store.ScoresOf(character.Id).GetValueOrDefault(prison.Nation);
        if (owes <= 0)
            return;
        traits.Set(character.Id, Trait.Prison, prison.Nation);
        _caught[character.Id] = 0;
        log($"character {character.Id} gives itself up to nation {prison.Nation}");
        await nations.ScoreAsync(client, prison.Nation, owes * LessForGivingUp / 100);
        await worlds.TravelAsync(client, prison.Cell);
        await ShutAsync(client, prison);
    }

    // Only the simulated client needs a server-side clock. Reuse the normal
    // sentence calculation and make the actor use the same exit as a player.
    internal async Task<WorldElement?> ReleaseDoorAsync(WakfuConnection client)
    {
        if (!client.IsSimulated || client.Character is not { } character || PrisonOf(character.Id) is not { } prison ||
            character.Place.World != prison.World || Settle(character.Id, prison.Nation) != 0)
            return null;
        await PlayedAsync(client, ClockIsOver);
        return prison.Door;
    }

    /// <summary>The door lets out who has served its time, and whoever is there without owing any.</summary>
    private async Task TryDoorAsync(WakfuConnection client, Prison prison, bool serves)
    {
        if (!serves || Settle(client.Character!.Id, prison.Nation) == 0)
        {
            await FreeAsync(client);
            await worlds.TravelAsync(client, prison.Outside);
            await client.SendAsync(new SceneMoment(Scene, WalksOut));
        }
        else
            await client.SendAsync(new SceneMoment(Scene, StaysIn));
    }

    private Task FreeAsync(WakfuConnection client)
    {
        long id = client.Character!.Id;
        traits.Forget(id, Trait.Prison);
        _since.TryRemove(id, out _);
        return states.TakeAsync(client, Prisoner);
    }

    /// <summary>A prisoner leaves what it has broken in the container, and owes less for it.</summary>
    private async Task WorkAsync(WakfuConnection client, Prison prison)
    {
        int owed = Settle(client.Character!.Id, prison.Nation), owes = owed;
        foreach (int kind in _work)
            if (Math.Min(client.Belongings?.Count(kind) ?? 0, (owes + Worth - 1) / Worth) is > 0 and var many && await items.TakeAsync(client, kind, many))
                owes = Math.Max(0, owes - many * Worth);
        if (owes == owed)
        {
            await client.SendAsync(new ElementScript(prison.Container.Id, NothingToLeave));
            return;
        }

        await client.SendAsync(new SceneMoment(Scene, Deposits, prison.Container.Id));
        if (owes == 0)
            await ServedAsync(client, prison);
        else
            await nations.ScoreAsync(client, prison.Nation, owed - owes);
    }

    /// <summary>A prisoner has broken a rock: there may be a file in it.</summary>
    public Task BrokeAsync(WakfuConnection client) => IsPrisoner(client) && Random.Shared.Next(RocksForAFile) == 0 ? items.GiveAsync(client, AFile, 1) : Task.CompletedTask;

    /// <summary>Whether a file does its work.</summary>
    internal Func<bool> FilesWell { get; set; } = () => Random.Shared.Next(FilesToGetOut) == 0;

    /// <summary>A prisoner files the grating: with luck it is out, as much of an outlaw as it was.</summary>
    private async Task FileAsync(WakfuConnection client, Prison prison)
    {
        long id = client.Character!.Id;
        if (!await items.TakeAsync(client, AFile, 1))
            return;
        bool works = FilesWell();
        await client.SendAsync(new SceneMoment(Scene, works ? FilesThrough : FileBreaks));
        if (!works)
            return;
        Settle(id, prison.Nation);
        if (_since.ContainsKey(id))
            await client.SendAsync(new SentenceEnds(prison.Nation));
        await FreeAsync(client);
        log($"character {id} escapes from the prison of nation {prison.Nation}");
        await travels.ThroughAsync(client, prison.WayOut);
    }
}
