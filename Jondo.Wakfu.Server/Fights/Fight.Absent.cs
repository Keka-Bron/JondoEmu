using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Players whose link is gone: the fight goes on without them and they can come back to it.</summary>
public sealed partial class Fight
{
    /// <summary>Ours: how long the others wait in the turn of somebody who is not there.</summary>
    internal static readonly TimeSpan AbsentTurn = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<WakfuConnection, byte> _absent = new();

    /// <summary>Whether somebody has seen it begun already, and was shown those who were called to it.</summary>
    private bool _seenLate;

    public bool IsAbsent(WakfuConnection? client) => client is not null && _absent.ContainsKey(client);

    private bool Unattended(Fighter fighter) => _skippingTurn || PlayerOf(fighter) is { } player && IsAbsent(player);

    /// <summary>A turn that nobody plays is cut short for those who wait for it; when there are none it lasts its time, and so does whoever is cut off.</summary>
    private TimeSpan UnplayedTurn => PlayersOf(0).Concat(PlayersOf(1)).Any(player => !IsAbsent(player)) ? AbsentTurn : _wholeTurn;

    /// <summary>What the current turn was given, whoever has come or gone since.</summary>
    private TimeSpan _turnTime;

    // Slack allows for animation and network delay. It is not extra time shown to the player.
    private TimeSpan TurnLeft()
    {
        if (_between || Current is not { Present: true })
            return TimeSpan.Zero;
        TimeSpan left = _turnTime - _clock.GetElapsedTime(_turnBegan);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>A player is not there any more, and keeps its place.</summary>
    public Task DropAsync(WakfuConnection client) => DoAsync(() =>
    {
        if (_phase == FightPhase.Over || FighterOf(client) is null || !_absent.TryAdd(client, 0))
            return;
        if (_phase == FightPhase.Going)
        {
            _toShow.Remove(client);
            if (OwnsTurn(client))
            {
                (_turnBegan, _turnTime) = (_clock.GetTimestamp(), UnplayedTurn);
                AfterAsync(_turnTime, EndTurn);
            }
            return;
        }

        foreach (Fighter each in _fighters.Where(each => each.Who.Client == client && !each.Ready))
        {
            each.Ready = true;
            Tell(new FighterReady(Id, each.Id, true));
        }

        if (_fighters.All(each => each.Ready))
            Begin();
    });

    /// <summary>Somebody who was cut off has lost its place too: nobody sees it any more.</summary>
    public Task PartAsync(WakfuConnection client) => DoAsync(() => Tell(new ActorDespawn([(ActorKind.Player, client.Character!.Id)])));

    public bool IsPlacing => _phase == FightPhase.Placement;

    internal bool CanPlace(WakfuConnection client) => IsPlacing && !IsAbsent(client);

    /// <summary>A player comes with other spells than those it had.</summary>
    public Task RearmAsync(WakfuConnection client, Challenger who) => DoAsync(() =>
    {
        if (!IsPlacing || _fighters.FindIndex(each => each.Id == who.Id && each.Who.Client == client) is not (>= 0 and var at))
            return;
        bool same = _fighters[at].Who.Level == who.Level;
        _fighters[at] = new Fighter(who, _fighters[at].Team, _fighters[at].Cell) { Direction = _fighters[at].Direction, Ready = _fighters[at].Ready };
        if (!same)
            Tell(new FighterLevelNow(Id, who.Id, who.Level));
    });

    /// <summary>A state somebody has brought from the world is taken away before the fight begins.</summary>
    public Task CureAsync(WakfuConnection client, int state) => DoAsync(() =>
    {
        if (_phase == FightPhase.Placement)
            foreach (Fighter each in _fighters.Where(each => each.Who.Client == client))
                each.Who = each.Who with { Passives = [.. each.Who.Passives.Where(passive => passive.Id != -state)] };
    });

    /// <summary>The same player has come in by another link; it is still not there until its world has loaded.</summary>
    public Task HandAsync(WakfuConnection before, WakfuConnection now) => DoAsync(() =>
    {
        _absent.TryAdd(now, 0);
        foreach (Fighter each in _fighters.Where(each => each.Who.Client == before))
            each.Who = each.Who with { Client = now };
        _absent.TryRemove(before, out _);
    });

    /// <summary>Shows it to a player who is back in its world, and gives it a whole turn if it is its own.</summary>
    public Task ReturnAsync(WakfuConnection client) => DoAsync(() =>
    {
        if (!_absent.TryRemove(client, out _) || _phase == FightPhase.Over)
            return;
        _seenLate = true;
        Bring(only: client);
        if (_phase == FightPhase.Placement)
        {
            ShowPlacement(client);
            return;
        }

        bool own = Mine(client) is not null;
        if (own)
        {
            (_turnBegan, _turnTime) = (_clock.GetTimestamp(), _wholeTurn);
            AfterAsync(_wholeTurn + Slack, EndTurn);
        }

        DateTimeOffset at = _clock.GetUtcNow();
        TimeSpan left = TurnLeft();
        FightTimeline timeline = Now(at + left);
        Tell(Creation() with { Timeline = timeline }, only: client);
        Tell(new FightCreationEnd(Id), only: client);
        // The client has sorted everybody anew on creating the fight, one of each side in turn (aVZ.a, fiF.a), whatever order it was given: with somebody
        // called after its caster that is another order, and it would refuse the next turn. The return itself opens the bar of whose turn it is.
        Tell(new FightTimelineNow(Id, timeline), only: client);
        Tell(new FightReturn(Id, FightStage.Going, (int)left.TotalSeconds, at, Speed())
        {
            Played = [.. _fighters.Where(each => each is { Summoner: not null, Alive: true, Gone: false }).Select(each => (each.Id, NumberOf(each.Team), each.Summoner!.Id))],
            Carried = [.. _fighters.Where(each => each is { Alive: true, Carries: not null }).Select(each => (each.Id, each.Carries!.Id, each.CarriesBy))],
        }, only: client);
        TellChallenges(only: client);
        if (_painted is { } colours)
        {
            Tell(colours with { Number = NextNumber() }, only: client);
            Tell(new FightActionsEnd(Id), only: client);     // the client keeps what it is told of until then
        }

        foreach (Fighter mine in _fighters.Where(each => each.Who.Client == client && !each.Gone))
        {
            var (last, now) = mine.CastsBy(Round);
            if (last.Count > 0)
                Tell(new SpellHistory(Id, mine.Id, last, now), only: client);
        }

        if (own)
            OfferBonus(Current!);
    });
}
