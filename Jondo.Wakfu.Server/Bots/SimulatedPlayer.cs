using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Bots;

/// <summary>
/// One player that the server plays: it comes in, walks about, fights, shows what it feels and goes. What it hears is
/// answered as it comes; what it does by itself waits for its time, or for a turn, with nothing running meanwhile.
/// </summary>
internal sealed partial class SimulatedPlayer(SimulatedPlayers all, long account, Expedition? expedition = null)
{
    /// <summary>How long it takes for each cell when it runs, and the word that says so.</summary>
    private const int Running = 1;
    private static readonly TimeSpan PerCell = new WalkRequest(Running, new WalkPath(0, 0, 0, [])).PerCell;

    /// <summary>In a fight it is woken when there is something to do; this is only in case it was not.</summary>
    private static readonly TimeSpan InFight = TimeSpan.FromSeconds(10), AskAgain = TimeSpan.FromSeconds(1);

    /// <summary>How long the server is waited for when it says goodbye, or to put it in a world.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4), Loading = TimeSpan.FromSeconds(30);

    /// <summary>In a hundred, out of fights: a stroll, an emote, sitting down; else it stands there.</summary>
    private const int Strolls = 55, Emotes = 8, Sits = 4;

    private readonly Random _dice = new();
    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>Ends whatever pause it is in when it has to go.</summary>
    private readonly CancellationTokenSource _going = new();
    private readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously), _parted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private BotLink _link = null!;
    private WakfuConnection _me = null!;
    private Place _home;
    private Place? _destination;
    private int _legs;
    public bool Reserved => expedition is not null;
    public bool Adventurer => SimulatedPlayers.IsAdventurer(account);
    private long _leaveAt, _fightAt, _readyAt;
    private volatile bool _leaving, _hungUp, _seesReport;
    private bool _mourned;
    private Fight? _fight;
    private MonsterGroup? _prey;

    /// <summary>Who has asked it for a duel and whether it is a friendly one.</summary>
    private (long From, bool Friendly)? _asked;
    private readonly Lock _gate = new();

    /// <summary>It goes as soon as it is not fighting.</summary>
    public void LeaveSoon() => Volatile.Write(ref _leaveAt, 1);

    /// <summary>It goes now, unless a person is fighting with it: whoever leaves a fight keeps its place in it, and would stand there doing nothing.</summary>
    public void LeaveUnlessNeeded()
    {
        if (_me is { } me && all.Fights.Of(me) is { Over: false } fight && fight.Fighters.Any(each => each.Who.Client is { IsSimulated: false }))
            LeaveSoon();
        else
            LeaveNow();
    }

    /// <summary>It goes now, whatever it is doing.</summary>
    public void LeaveNow()
    {
        _leaving = true;
        _going.Cancel();
    }

    private static long In(TimeSpan time) => Environment.TickCount64 + (long)time.TotalMilliseconds;

    private static bool IsTime(long at) => Environment.TickCount64 >= at;

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // It has been woken already.
        }
    }

    public async Task RunAsync(CancellationToken stop)
    {
        using CancellationTokenRegistration going = stop.Register(LeaveNow);
        using var deaf = new CancellationTokenSource();
        Task hearing = Task.CompletedTask;
        try
        {
            if (all.Maker is not { } maker || all.Ground is not { } ground || Whoever(maker, ground) is not { } character)
                return;
            // What it comes in with is only good for a moment: when the clock of the machine leaps meanwhile, it asks for another.
            const int most = 3;
            for (int tries = 1; _link is null; tries++)
            {
                string word = all.Accounts.Expect(account, character.Name);
                try
                {
                    _link = await BotLink.EnterAsync(all.Server, all.Profile, word, _going.Token);
                }
                catch (NotLetInException) when (tries < most)
                {
                }
                finally
                {
                    all.Accounts.Forget(word);
                }
            }

            hearing = HearAsync(deaf.Token);
            await _link.SayAsync("CharacterSelectionRequest", BotLink.Choice, new WireWriter().Long(character.Id).LongText(character.Name));
            await _loaded.Task.WaitAsync(Loading, _going.Token);
            // A battle or a prison may take it to another world as it arrives, and on the way it is in none.
            long patience = In(Loading);
            WakfuConnection? me;
            while ((me = all.Population.Everybody().FirstOrDefault(each => each.Character?.Id == character.Id)) is null)
                await Task.Delay(!IsTime(patience) ? 50 : throw new TimeoutException("it arrived and is nowhere"), _going.Token);
            _me = me;
            all.Minding(_me);
            _home = _me.Character!.Place;
            var stay = Reserved || Duty != null ? TimeSpan.FromHours(2) : account - SimulatedAccounts.First >= WorldCrowd.First
                ? TimeSpan.FromMinutes(_dice.Next(2, 6)) : SimulatedPlayers.Some(all.Pace.Staying);
            Volatile.Write(ref _leaveAt, In(stay));
            _fightAt = In(SimulatedPlayers.Some(all.Pace.BetweenFights) / 2);
            if (expedition is { } trip)
            {
                if (!trip.Waiting(all.Parties))
                    return;
                await all.Parties.InviteAsync(trip.Leader, new PartyInviteRequest(null, character.Id));
                for (int attempt = 0; attempt < 50 && !all.Parties.With(_me).Contains(trip.Leader); attempt++)
                    await Task.Delay(100, _going.Token);
                if (!all.Parties.With(_me).Contains(trip.Leader))
                    return;
                // Keep seats for all requested recruits before inviting sidekicks.
                long escort = all.Escort(_me, _dice);
                int pending = Math.Max(0, trip.Wanted - all.Parties.With(trip.Leader).Count(p => p.IsSimulated));
                if (escort != 0 && all.Parties.Seats(trip.Leader) > pending)
                    await SayAsync("CompanionFollowRequest", new WireWriter().Long(escort));
            }
            await LiveAsync(ground);
        }
        catch (Exception e) when (e is OperationCanceledException || _leaving || _hungUp)
        {
            // It is going, or its link is gone: there is nothing to tell.
        }
        catch (Exception e)
        {
            all.Break(e);
        }
        finally
        {
            await PartAsync(hearing, deaf);
        }
    }

    /// <summary>Its character, at some other place each time it comes.</summary>
    private WakfuCharacter? Whoever(BotMaker maker, BotGround ground)
    {
        if (expedition is { } trip)
        {
            if (maker.Of(account, trip.Start, _dice, trip.Level) is not { } recruit)
                return null;
            recruit = recruit with { Place = trip.Start };
            all.Storage.Characters.Save(recruit);
            return recruit;
        }
        if (Duty is { } duty)
        {
            if (maker.Of(account, duty.Start, _dice, duty.Level) is not { } volunteer) return null;
            volunteer = volunteer with { Nation = duty.Nation, Place = duty.Start };
            all.Storage.Characters.Save(volunteer);
            return volunteer;
        }
        if (account - SimulatedAccounts.First >= 10000)
            return all.Storage.Characters.Of(account).FirstOrDefault();
        if (Adventurer && (account - SimulatedAccounts.First) % 5 == 0)
            return maker.Of(account, all.StartPlace, _dice, 6);
        if (ground.InTown(_dice) is not { } town || maker.Of(account, town, _dice) is not { } character)
            return null;
        if (all.Prisons?.PlaceOf(character) is { } cell)
            return character with { Place = cell };
        var district = CitizenProfile.FieldWorker(account) ? ground.District(CitizenProfile.For(account), all.Crafts?.Fields, _dice) : null;
        var stall = CitizenProfile.Merchant(account) ? ground.TradingPost(CitizenProfile.For(account).Capital, _dice)
            ?? ground.TradingPost(527, _dice) : null;
        character = character with { Nation = character.Nation == 0 && all.Rules.SimulatedCitizens && Experience.LevelAt(character.Experience) >= 15 ? CitizenProfile.For(account).Nation : character.Nation,
            Place = district ?? stall ?? ground.Somewhere(Experience.LevelAt(character.Experience), maker.HealthOf(character), all.Pace.Towns, _dice) ?? town, Direction = 2 * _dice.Next(4) + 1 };
        all.Storage.Characters.Save(character);
        return character;
    }

    /// <summary>Says goodbye and waits until the server has heard it: a link closed at once may take the last words with it.</summary>
    private async Task PartAsync(Task hearing, CancellationTokenSource deaf)
    {
        if (_link is null)
            return;
        try
        {
            if (!_hungUp)
            {
                await _link.SayAsync("LeaveWorldRequest", BotLink.World, new WireWriter());
                await _parted.Task.WaitAsync(Patience);
            }
        }
        catch (Exception e) when (e is IOException or TimeoutException or ObjectDisposedException or InvalidOperationException)
        {
            // The server takes whoever it loses out of the world as well.
        }

        await deaf.CancelAsync();
        _link.Dispose();
        await hearing;
    }

    // ---- what it hears

    private async Task HearAsync(CancellationToken stop)
    {
        IReadOnlyDictionary<string, int> named = all.Profile.ToClient;
        int turnEnd = named["FighterTurnEnd"], turnStart = named["FighterTurnStart"], placement = named["FightPlacementStart"], report = named["FightReport"], world = named["EnterWorld"],
            loading = named["ActorSpawnPhase"], characters = named["CharacterList"], dead = named["Dead"], duel = named["DuelInvitation"], join = named["FightJoinQuestion"],
            party = named["PartyInvitation"], exchange = named["ExchangeInvitation"], guild = named["GuildInvitation"];
        try
        {
            while (await _link.HearAsync(stop) is { } heard)
            {
                var body = new WireReader(heard.Body);
                if (heard.Opcode == turnEnd)             // nobody waits for it to see the end of a turn
                    await SayAsync("FightActionGroupEnd", new WireWriter().Int(0));
                else if (heard.Opcode == turnStart || heard.Opcode == placement || heard.Opcode == dead)
                    Wake();
                else if (heard.Opcode == report)
                {
                    _seesReport = true;
                    Wake();
                }
                else if (heard.Opcode == world)
                    await SayAsync("PlayerLanguage", new WireWriter().Raw("en"u8));
                else if (heard.Opcode == loading)
                {
                    if (!body.Bool())
                        _loaded.TrySetResult();
                }
                else if (heard.Opcode == characters)
                    _parted.TrySetResult();
                else if (heard.Opcode == duel)
                {
                    lock (_gate)
                        _asked = (body.Long(), body.Byte() == DuelRequest.Friendly);
                    Wake();
                }
                else if (heard.Opcode == join)
                    await SayAsync("FightJoinAnswer", new WireWriter().Long(body.Long()).Bool(false));
                else if (heard.Opcode == exchange)
                    await SayAsync("ExchangeAnswerRequest", new WireWriter().Long(body.Long()).Byte(1));
                else if (heard.Opcode == guild)
                    await SayAsync("GuildAnswerRequest", new WireWriter().Bool(false));
                else if (Adventurer && heard.Opcode == named["SceneMoment"])
                {
                    body.Bool();
                    await SayAsync("SceneMomentRequest", new WireWriter().Int(body.Int()));
                }
                else if (Adventurer && (heard.Opcode == named["DialogOpen"] || heard.Opcode == named["DialogStep"]))
                {
                    _dialogs.Enqueue((body.Int(), heard.Opcode == named["DialogOpen"]));
                    Wake();
                }
                else if (heard.Opcode == party)
                {
                    byte kind = body.Byte();
                    string from = body.ShortText();
                    long id = body.Long();
                    bool accept = expedition is { } trip && trip.Leader.Character?.Id == id && trip.Waiting(all.Parties);
                    await SayAsync("PartyAnswerRequest", new WireWriter().Byte(kind).Bool(accept).ShortText(from).ShortText("").Long(id));
                }
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
        }
        catch (Exception e)
        {
            all.Break(e);
        }

        _hungUp = true;
        _loaded.TrySetCanceled(CancellationToken.None);
        LeaveNow();
    }

    private Task SayAsync(string name, WireWriter body) => _link.SayAsync(name, BotLink.World, body);

    // ---- what it does

    private async Task LiveAsync(BotGround ground)
    {
        TimeSpan pause = SimulatedPlayers.Some(all.Pace.Idling) / 2;
        while (true)
        {
            await _wake.WaitAsync(pause, _going.Token);
            if (IsTime(Volatile.Read(ref _leaveAt)) && !all.Fights.IsFighting(_me))
                return;
            if (all.Fights.Of(_me) is { } fight)
                pause = await FightAsync(fight);
            else if (await RestAsync() is { } rest)
                pause = rest;
            else if (_me.Character is { Place: var cell } && Prison.IsOne(cell.World) && all.Prisons is { } prisons)
            {
                pause = TimeSpan.FromSeconds(8);
                if (prisons.IsPrisoner(_me))
                {
                    if (await prisons.ReleaseDoorAsync(_me) is { } door)
                    {
                        var at = cell with { X = door.X, Y = door.Y };
                        if (BotGround.Far(cell, at) > 1 && ground.Towards(cell, at, 1) is { } path)
                            pause = await WalkAsync(path) + TimeSpan.FromSeconds(1);
                        else
                            await SayAsync("ElementActionRequest", new WireWriter().Long(door.Id).Short(0));
                    }
                }
                else if (await ThroughAsync(ground, cell, CitizenProfile.For(account).Capital) is { } exit)
                    pause = exit;
            }
            else if (Duty is { } duty)
                pause = await CampaignAsync(ground, duty);
            else if (expedition is { } trip)
            {
                if (await FollowAsync(ground, trip) is not { } delay)
                    return;
                pause = delay;
            }
            else
                pause = Adventurer && _prey is null && await AdventureAsync(ground) is { } action ? action : await WanderAsync(ground);
        }
    }

    private Task PauseAsync((TimeSpan, TimeSpan) time) => Task.Delay(SimulatedPlayers.Some(time), _going.Token);

    private async Task<TimeSpan> FightAsync(Fight fight)
    {
        if (fight.IsPlacing)
        {
            if (_fight != fight)
                (_fight, _readyAt) = (fight, In(SimulatedPlayers.Some(all.Pace.Placing)));
            if (!IsTime(_readyAt))
                return TimeSpan.FromMilliseconds(Math.Max(1, _readyAt - Environment.TickCount64));
            if (fight.FighterOf(_me) is { Ready: false })
                await SayAsync("FightReadyRequest", new WireWriter().Bool(true));
            return AskAgain;                             // it is asked until it is so: nobody waits for it because a word was lost
        }

        // PlayerOf includes controlled summons. Wait for turn transitions to finish.
        if (!fight.OwnsTurn(_me))
            return InFight;
        await PauseAsync(all.Pace.Thinking);
        try
        {
            await fight.PlayAsync(_me);
        }
        catch (Exception e)
        {
            // Whatever has gone wrong with its turn, the others do not wait for it.
            all.Break(e);
            if (fight.OwnsTurn(_me) && fight.Current is { } current)
                await SayAsync("FighterTurnEndRequest", new WireWriter().Long(current.Id).Short(fight.Round));
        }

        return InFight;
    }

    /// <summary>What there is to do after a fight, or because somebody has asked; null when there is nothing.</summary>
    private async Task<TimeSpan?> RestAsync()
    {
        if (_seesReport)
        {
            _seesReport = false;
            if (_fight is { Against: not null } fought)
                all.Fought(won: fought.Fighters.Any(each => each is { Team: 0, Present: true }));
            _fight = null;
            await PauseAsync(all.Pace.Resting);
            await SayAsync("FightLeft", new WireWriter());
            return SimulatedPlayers.Some(all.Pace.Resting);
        }

        if (all.Fights.IsDead(_me))
        {
            if (_mourned)
                await SayAsync("RespawnRequest", new WireWriter());
            _mourned = !_mourned;
            return SimulatedPlayers.Some(all.Pace.Resting);
        }

        (long From, bool Friendly)? asked;
        lock (_gate)
            (asked, _asked) = (_asked, null);
        if (asked is not { } duel)
            return null;
        await PauseAsync(all.Pace.Thinking);
        await SayAsync("FightRequestAnswer", new WireWriter().Long(duel.From).Bool(duel.Friendly));
        return SimulatedPlayers.Some(all.Pace.Resting);
    }

    private long _marketAt, _councilAt, _patrolAt;

    // Never initiate combat against a human or one of their party members.
    // The usual FightAttackRequest rechecks the law, sight and terrain.
    private async Task<TimeSpan?> PatrolAsync(BotGround ground, Place here)
    {
        if (!IsTime(_patrolAt) || here.Copy != 0 || all.Prisons is not { } prisons || all.Council is not { } council ||
            _me.Character is not { Nation: > 0 } guard || CitizenProfile.For(account).Job != Vocation.Ranger)
            return null;
        _patrolAt = In(TimeSpan.FromSeconds(_dice.Next(15, 41)));
        if (prisons.NationAt(here) != guard.Nation || council.IsOutlaw(guard.Id, guard.Nation) || all.Parties.With(_me).Count > 1)
            return null;
        foreach (var other in all.Population.Around(_me).Where(c => c != _me && c.IsSimulated && c.Character is not null)
            .OrderBy(c => c.Character is { } actor ? BotGround.Far(here, actor.Place) : int.MaxValue).Take(16))
        {
            if (other.Character is not { } suspect || BotGround.Far(here, suspect.Place) > 24 ||
                other.Changes || all.Fights.IsFighting(other) || all.Fights.IsDead(other) ||
                !council.IsOutlaw(suspect.Id, guard.Nation) || !prisons.MayArrest(_me, other) ||
                all.Parties.With(other).Count > 1 || Experience.LevelAt(suspect.Experience) > Level + 25) continue;
            if (BotGround.Far(here, suspect.Place) > 3)
            {
                if (ground.Towards(here, suspect.Place, 2) is not { } approach) continue;
                var delay = await WalkAsync(approach) + SimulatedPlayers.Some(all.Pace.Thinking);
                _patrolAt = In(delay);
                return delay;
            }
            _patrolAt = In(TimeSpan.FromMinutes(3));
            await SayAsync("FightAttackRequest", new WireWriter().Long(suspect.Id).Int(suspect.Place.X).Int(suspect.Place.Y).Short(suspect.Place.Altitude));
            return SimulatedPlayers.Some(all.Pace.Thinking);
        }
        return null;
    }

    private async Task<TimeSpan> WanderAsync(BotGround ground)
    {
        Place here = _me.Character!.Place;
        if (!here.IsWith(_home))
            _home = here;                                // it has died, and is back somewhere else
        if (_prey is { } prey)
        {
            _prey = null;
            WorldMonster first = prey.Monsters[0];
            if (ground.CanHunt(prey, Level, Health))
            {
                await SayAsync("FightAttackRequest", new WireWriter().Long(first.Id).Int(first.Place.X).Int(first.Place.Y).Short(first.Place.Altitude));
                return SimulatedPlayers.Some(all.Pace.Resting);
            }
        }

        if (CitizenProfile.FieldWorker(account) && all.Rules.SimulatedPatrols)
        {
            if (await PatrolAsync(ground, here) is { } duty) return duty;
            if (await TendAsync(ground, here) is { } work) return work;
            if (BotGround.Far(here, _home) > 10 && ground.Towards(here, _home, 3) is { } road)
                return await WalkAsync(road) + SimulatedPlayers.Some(all.Pace.Thinking);
            if (_dice.Next(3) != 0 && ground.Stroll(here, _home, _dice) is { } walkHome)
                return await WalkAsync(walkHome) + SimulatedPlayers.Some(all.Pace.Thinking);
            return SimulatedPlayers.Some(all.Pace.Idling);
        }

        if (CitizenProfile.Delegate(account) && all.Rules.SimulatedPolitics && IsTime(_councilAt) && all.Council is { } council)
        {
            _councilAt = In(TimeSpan.FromMinutes(_dice.Next(2, 6)));
            await council.ParticipateAsync(_me);
        }

        if (!Adventurer && all.Rules.SimulatedTrade && IsTime(_marketAt) && all.Market is { } market)
        {
            _marketAt = In(TimeSpan.FromSeconds(_dice.Next(50, 130)));
            if (CitizenProfile.Merchant(account) && BotGround.Far(here, _home) > 5 && ground.Towards(here, _home, 2) is { } back)
            {
                var delay = await WalkAsync(back) + TimeSpan.FromSeconds(1);
                _marketAt = In(delay);
                return delay;
            }
            if (ground.ToMarket(here) is { } walk)
            {
                if (walk.Steps.Count != 0)
                {
                    var duration = await WalkAsync(walk) + TimeSpan.FromSeconds(1);
                    _marketAt = In(duration);
                    return duration;
                }
                if (await market.TradeAsync(_me, _dice))
                    return TimeSpan.FromSeconds(_dice.Next(8, 24));
            }
        }

        if (!CitizenProfile.Merchant(account) && IsTime(_fightAt))
        {
            _fightAt = In(SimulatedPlayers.Some(all.Pace.BetweenFights));
            if (ground.Prey(here, Level, Health) is { } found && ground.WayTo(found, here) is { } way)
            {
                _prey = found;
                return await WalkAsync(way) + SimulatedPlayers.Some(all.Pace.Thinking);
            }
        }

        TimeSpan idle = SimulatedPlayers.Some(all.Pace.Idling);
        if (!CitizenProfile.Merchant(account) && _legs <= 0 && _dice.Next(4) == 0)
        {
            _destination = ground.Landmark(here, _dice);
            _legs = _destination.HasValue ? 16 : 0;
        }
        if (_legs > 0 && _destination is { } sight)
        {
            _legs--;
            _home = here;
            if (ground.Towards(here, sight, 4) is { } path)
                return await WalkAsync(path) + SimulatedPlayers.Some(all.Pace.Thinking);
            _legs = 0;
        }
        int chance = _dice.Next(100);
        if (chance < Strolls)
            return idle + (ground.Stroll(here, _home, _dice) is { } stroll ? await WalkAsync(stroll) : TimeSpan.Zero);
        if (chance < Strolls + Emotes)
        {
            int[] known = [.. Emote.FromTheStart.Where(each => each != Emote.Sit)];
            await SayAsync("EmoteRequest", new WireWriter().Int(known[_dice.Next(known.Length)]).Long(0));
        }
        else if (chance < Strolls + Emotes + Sits)
            await SayAsync("SitRequest", new WireWriter());
        return idle;
    }

    private int Health => all.Fights.HealthOf(_me);

    private int Level => Experience.LevelAt(_me.Character!.Experience);

    /// <returns>How long it is on its way.</returns>
    private async Task<TimeSpan> WalkAsync(WalkPath path)
    {
        if (path.Steps.Count == 0)
            return TimeSpan.Zero;
        var body = new WireWriter().Int(Running);
        path.Write(body);
        await SayAsync("WalkRequest", body);
        return path.Steps.Count * (all.Pace.PerCell ?? PerCell);
    }
}
