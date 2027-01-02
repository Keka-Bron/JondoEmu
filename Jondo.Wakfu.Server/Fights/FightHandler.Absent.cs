using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What becomes of the fight of a player whose link is gone.</summary>
public sealed partial class FightHandler
{
    /// <summary>Ours: how long its place is kept.</summary>
    public static readonly TimeSpan Keeping = TimeSpan.FromMinutes(5);

    /// <summary>Those who have come in again and whose world is still loading.</summary>
    private readonly ConcurrentDictionary<WakfuConnection, byte> _comingBack = new();

    /// <summary>A link is gone: whoever was fighting keeps its place for a while, and after that it is beaten.</summary>
    public async Task DropAsync(WakfuConnection client)
    {
        _comingBack.TryRemove(client, out _);
        if (!_fights.TryGetValue(client, out Fight? fight) || fight.IsGame)
        {
            await LeaveAsync(client);
            return;
        }

        Unask(client);
        await fight.DropAsync(client);
        log($"character {client.Character?.Id} is gone from fight {fight.Id}, which keeps its place");
        _ = GiveUpLaterAsync(client);
    }

    /// <summary>
    /// A player goes back to choose a character: the one it had keeps its place as if the link had been cut. Its client goes on
    /// drawing the room of the fight, and no other, until it sees the end of one (aIW.j): out of it, nobody would find the door again.
    /// </summary>
    public async Task StepOutAsync(WakfuConnection client)
    {
        _shutIn[client] = 0;
        if (!_fights.TryGetValue(client, out Fight? fight) || fight.IsGame || client.Character is null)
        {
            await DropAsync(client);
            return;
        }

        _comingBack.TryRemove(client, out _);
        Unask(client);
        await fight.DropAsync(client);
        WakfuConnection left = client.LeftBehind();
        await fight.HandAsync(client, left);
        _fights.TryRemove(client, out _);
        if (!fight.Over)
            _fights[left] = fight;
        log($"character {left.Character?.Id} goes out of fight {fight.Id}, which keeps its place");
        _ = GiveUpLaterAsync(left);
    }

    /// <summary>The links whose client went to choose a character out of a fight, and still draws nothing but the room of it.</summary>
    private readonly ConcurrentDictionary<WakfuConnection, byte> _shutIn = new();

    /// <summary>
    /// Whoever comes in out of its fight, with another character or because it is over, is shown the end of one with nobody in it:
    /// that is all that makes its client draw the other rooms again.
    /// </summary>
    private async Task OpenRoomsAsync(WakfuConnection client, Place place)
    {
        int id = Interlocked.Increment(ref _lastId);
        FightGround ground = new Arena(place, walks.Maps).Describe([]);
        await client.SendAsync(new OutsideFight(id, FightKind.Monsters, FightStage.Going, ground, [], 0, 0) { Since = clock.GetUtcNow() });
        await client.SendAsync(new FightCreationEnd(id));
        await client.SendAsync(new FightWatched(new FightCreation(id, FightKind.Monsters, ground, new FightTimeline(1, 0, [], -1), [], 0, 0), FightStage.Going, new SpeedGauge()));
        await client.SendAsync(new FightEnd(id, 1, [], []));
    }

    /// <summary>What somebody eats while everybody takes place counts for the fight.</summary>
    public Task CureAsync(WakfuConnection client, int state) => In(client, fight => fight.CureAsync(client, state));

    public bool IsFightingWithout(WakfuConnection client, long who) => _fights.TryGetValue(client, out Fight? fight) && fight.Fighters.All(each => each.Id != who);

    public bool AreTogether(WakfuConnection one, WakfuConnection other) => _fights.TryGetValue(one, out Fight? fight) && _fights.TryGetValue(other, out Fight? same) && fight == same;

    /// <summary>Whether the fight of somebody has not begun: until then it can change what it comes with.</summary>
    public bool IsTakingPlace(WakfuConnection client) => _fights.TryGetValue(client, out Fight? fight) && fight.CanPlace(client);

    /// <summary>A player, or one of its heroes, is played with something else than when it came to the fight.</summary>
    public Task RearmAsync(WakfuConnection client, long who) => client.Character is not { } character || Challengers is not { } challengers
        || FollowersOf(client).Prepend(challengers.Of(character, client, client.Builds)).FirstOrDefault(each => each.Id == who) is not { } now ? Task.CompletedTask
        : In(client, fight => fight.RearmAsync(client, now.Kind == ActorKind.Player ? challengers.Sent(now, fight.Against?.Ordeal ?? default) : now));

    private async Task GiveUpLaterAsync(WakfuConnection client)
    {
        try
        {
            await Task.Delay(Keeping, clock);
            if (!_fights.TryGetValue(client, out Fight? fight))
                return;
            await LeaveAsync(client);
            await fight.PartAsync(client);
        }
        catch (Exception e)
        {
            log($"a place in a fight could not be given up: {e}");
        }
    }

    /// <summary>A character comes into the game: if a fight keeps its place, it is of this link from now on.</summary>
    /// <returns>Where the character is; null when it is in no fight.</returns>
    public async Task<Place?> TakeBackAsync(WakfuConnection client, WakfuCharacter character)
    {
        if (!_byFighter.TryGetValue(character.Id, out Fight? fight)
            || fight.Fighters.FirstOrDefault(each => each.Id == character.Id) is not { Gone: false, Who: { IsPlayer: true, Client: { Character: { } known } before } }
            || !_fights.TryRemove(before, out _))
            return null;
        await fight.HandAsync(before, client);
        client.Run = before.Run;
        if (!before.Lost)
        {
            before.Lost = true;
            before.HangUp();
        }

        if (!fight.Over)
            _fights[client] = fight;
        _comingBack[client] = 0;
        return known.Place;
    }

    /// <summary>What brings a hero again to a player whose client has forgotten it.</summary>
    public Func<WakfuConnection, long, Task> HeroBack { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>The world of a player has loaded: it is shown the fight it had left, if it still goes on.</summary>
    public async Task ReturnAsync(WakfuConnection client)
    {
        bool shut = _shutIn.TryRemove(client, out _), back = _comingBack.TryRemove(client, out _);
        if (client.Character is not { Place: var place } character)
            return;
        if (shut && !IsFighting(client))
            await OpenRoomsAsync(client, place);
        if (!back)
            return;
        if (_fights.TryGetValue(client, out Fight? fight))
        {
            log($"character {character.Id} is back in fight {fight.Id}");
            foreach (long hero in fight.Fighters.Where(each => each.Who.Hero is not null && each.Who.Client == client && !each.Gone).Select(each => each.Id).ToList())
                await HeroBack(client, hero);
            await fight.ReturnAsync(client);
        }
        else
            await client.SendAsync(new ActorTeleport(character.Id, place.X, place.Y, place.Altitude)); // it has ended meanwhile
    }
}
