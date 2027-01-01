using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>A game of the Trool Fair in which one digs for tickets until the time is up, by the client's own scene of it.</summary>
/// <param name="Scene">Its script in the client, which has the moments below.</param>
/// <param name="Door">What shuts the hut one begins in.</param>
/// <param name="Ticket">What is dug up, and pays for the prize.</param>
/// <param name="Booth">The way in at the fair; one comes out beside it.</param>
/// <param name="Win">The goal of the quest of the fair that it is for.</param>
/// <param name="Finds">What the client does when something is found, by the item.</param>
internal sealed record FairGame(long World, int Scene, long Door, int Ticket, (int X, int Y) Booth, int Win, int Enters, int Opens, int Over, int Leaves, IReadOnlyDictionary<int, int> Finds)
{
    public const long Fair = 337;

    public static IReadOnlyList<FairGame> All { get; } =
    [
        new(343, 1377, 15330, 32041, (-42, -287), 1074, 10417, 10506, 10420, 10419, new Dictionary<int, int> { [32041] = 10428, [14819] = 11461, [12878] = 10430, [13580] = 10431 }),
        new(348, 1378, 15331, 32042, (-64, -127), 1071, 10434, 10507, 10437, 10436, new Dictionary<int, int> { [32042] = 10438, [14819] = 11462, [13659] = 10439, [13660] = 10440, [13581] = 10441 }),
    ];

    public const int Bronze = 32038, Silver = 32039, Gold = 32040;
    private const int ForSilver = 3, ForGold = 6;

    /// <summary>The token that so many tickets win: "Collect 1 to win a Bronze token, 3 for a Silver token, and 6 for a Gold token!"; null for none.</summary>
    public static int? TokenFor(int tickets) => tickets switch { >= ForGold => Gold, >= ForSilver => Silver, > 0 => Bronze, _ => null };
}

/// <summary>
/// The two digging games of the Trool Fair. Each player has the ground for itself; the door opens, the client counts a minute down, and then
/// one is back at the fair with the token that its tickets are worth. The minute and the moments are of the client's scenes; that one plays
/// alone, how long the door stays shut and that the prize is given at the fair are ours.
/// </summary>
internal sealed class FairGames(ItemHandler items, QuestHandler quests, WorldEntry worlds, Scenery scenery, WorldMaps maps, ResourceFields fields, TimeProvider clock, Action<string> log)
{
    private static readonly TimeSpan Shut = TimeSpan.FromSeconds(5), Game = TimeSpan.FromSeconds(60), Coming = TimeSpan.FromMinutes(1);

    /// <summary>How near the booth one comes out.</summary>
    private const int Beside = 4;
    private const short DoorOpen = 1;

    /// <summary>A ground that somebody has for itself.</summary>
    private sealed class Round(DateTimeOffset since)
    {
        public DateTimeOffset Since => since;
        public WakfuConnection? Player { get; set; }
        public bool Open { get; set; }
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<(long World, long Copy), Round> _rounds = [];

    private static FairGame? Of(long world) => FairGame.All.FirstOrDefault(game => game.World == world);

    public static bool Has(long world) => Of(world) is not null;

    /// <summary>A ground of a game that nobody is in or comes to, as if nobody had dug in it; 0 for any other world.</summary>
    public long RoomIn(long world)
    {
        if (!Has(world))
            return 0;
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
        {
            long copy = 1;
            while (_rounds.TryGetValue((world, copy), out Round? round)
                && (round.Player is { InWorld: true, Character.Place: var place } && place.World == world && place.Copy == copy || round.Player is null && now - round.Since < Coming))
                copy++;
            _rounds[(world, copy)] = new Round(now);
            fields.Forget(world, copy);                             // all the earth is there again for the next one
            return copy;
        }
    }

    /// <summary>The door of a game, for who is in it; null for all the rest.</summary>
    public ElementState? StateOf(Place place, WorldElement element)
    {
        if (Of(place.World)?.Door != element.Id)
            return null;
        lock (_gate)
            return StateIn(_rounds.GetValueOrDefault((place.World, place.Copy))?.Open == true, element);
    }

    private static ElementState StateIn(bool open, WorldElement door) => Scenery.AsMade(door) with { State = open ? DoorOpen : door.State, Visible = true, Usable = false, Blocks = !open };

    /// <summary>Where whoever left the game in the middle of one comes in, and where everybody comes out: beside the booth.</summary>
    public Place? OutOf(long world) => Of(world) is { } game ? maps.Nearest(FairGame.Fair, game.Booth.X + 1, game.Booth.Y + 1, Beside, maps.IsReached) : null;

    /// <summary>Somebody has loaded a world: a game begins, or the tickets of one that is over are paid.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client is not { Character.Place: var place, Belongings: { } belongings })
            return;
        if (Of(place.World) is not { } game)
        {
            foreach (FairGame played in FairGame.All)
                if (belongings.Count(played.Ticket) is > 0 and var won && FairGame.TokenFor(won) is { } token && await items.TakeAsync(client, played.Ticket, won))
                {
                    log($"character {client.Character?.Id} changes {won} tickets of the game of world {played.World} for {token}");
                    await items.GiveAsync(client, token, 1);
                    await quests.DoneAsync(client, [played.Win]);
                }

            return;
        }

        if (belongings.Count(game.Ticket) is > 0 and var left)
            await items.TakeAsync(client, game.Ticket, left);       // those of another time are worth nothing in this one
        Round round;
        lock (_gate)
            (round = _rounds[(place.World, place.Copy)] = new Round(clock.GetUtcNow())).Player = client;
        await client.SendAsync(new SceneMoment(game.Scene, game.Enters));
        _ = PlayAsync(client, game, place, round);
    }

    private async Task PlayAsync(WakfuConnection client, FairGame game, Place place, Round round)
    {
        bool Plays() => client is { InWorld: true, Character.Place: var now } && now.World == place.World && now.Copy == place.Copy && round.Player == client;
        try
        {
            await Task.Delay(Shut, clock);
            if (!Plays())
                return;
            lock (_gate)
                round.Open = true;
            if (scenery.Elements?.Of(place.World).GetValueOrDefault(game.Door) is { } door)
                await client.SendAsync(new ElementChanges(StateIn(true, door)));
            await client.SendAsync(new SceneMoment(game.Scene, game.Opens));
            await Task.Delay(Game, clock);
            if (!Plays())
                return;
            await client.SendAsync(new SceneMoment(game.Scene, game.Over));
            await client.SendAsync(new SceneMoment(game.Scene, game.Leaves));
            if (OutOf(game.World) is { } booth)
                await worlds.TravelAsync(client, booth);
        }
        catch (Exception problem)
        {
            log($"the game of world {game.World} ends by itself: {problem.Message}");
        }
    }

    /// <summary>Something has come out of the ground.</summary>
    public Task FoundAsync(WakfuConnection client, int item) =>
        client.Character is { } character && Of(character.Place.World) is { } game && game.Finds.TryGetValue(item, out int moment)
            ? client.SendAsync(new SceneMoment(game.Scene, moment)) : Task.CompletedTask;
}
