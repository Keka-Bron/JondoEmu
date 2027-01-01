using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

internal sealed partial class Dofus2Fighter
{
    /// <summary>A player whose game closed: its place is kept for some turns, which pass.</summary>
    public bool Away { get; set; }
    public int AwayTurns { get; set; }

    /// <summary>What it may not cast yet, as the client counts it: turns left before each spell is back.</summary>
    public IEnumerable<(int Spell, int Turns)> Cooldowns(Func<int, Dofus2SpellLevel?> levelOf) =>
        _lastCast.Select(l => (l.Key, Left: (levelOf(l.Key)?.CastInterval ?? 0) - (Turns - l.Value))).Where(l => l.Left > 0);
}

/// <summary>Those who come to a fight already begun: spectators, and players back after losing their connection.</summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>Turns a fight waits for a player whose game closed, and how long each lasts with and without company.</summary>
    private const int TurnsAway = 20;
    private static readonly TimeSpan AwayTurnTime = TimeSpan.FromSeconds(1), AloneTurnTime = TimeSpan.FromSeconds(10);

    /// <summary>The fights that keep the place of a character that is not in the game.</summary>
    private static readonly ConcurrentDictionary<long, Dofus2Fight> Awaited = new();

    /// <summary>Who watches, and whether its client is already in the fight.</summary>
    private readonly ConcurrentDictionary<Dofus2Player, bool> _spectators = new();
    private DateTime _begun = DateTime.UtcNow;
    private DateTime _turnEnds;

    private bool WatchLocked => _options[0, Secret] || _options[1, Secret];
    private IEnumerable<Dofus2Player> Watching => _spectators.Where(s => s.Value).Select(s => s.Key);

    internal bool IsSpectator(Dofus2Player player) => _spectators.ContainsKey(player);

    // ----- spectators -----------------------------------------------------------------------------------------

    private async Task WatchAsync(Dofus2Player player)
    {
        await _lock.WaitAsync();
        try
        {
            if (WatchLocked || Dofus2Souls.IsDead(player) || _phase is not (Phase.Turn or Phase.WaitingReady))
            {
                await player.Connection.SendAsync(new TextInformationMessage { MsgType = 1, MsgId = 57, Parameters = [] });
                return;
            }
            _spectators[player] = false;
            player.Fight = this;
            Dofus2World.LeaveMapForArena(player);
        }
        finally { _lock.Release(); }
        await BringInAsync(player);
    }

    /// <summary>All a spectator can do: come in, show a cell to the others who watch, and go.</summary>
    private async Task HandleSpectatorAsync(Dofus2Player player, NetworkMessage message)
    {
        await _lock.WaitAsync();
        try
        {
            switch (message)
            {
                case GameContextReadyMessage when _spectators.TryGetValue(player, out bool watching) && !watching:
                    await player.Connection.SendAsync([.. StateFor(null)]);
                    _spectators[player] = true;
                    await SendAsync(Info(36, player.Character.Name));
                    break;
                case GameContextQuitMessage:
                    await StopWatchingAsync(player);
                    break;
                case GameActionAcknowledgementMessage played:
                    await PlayedAsync(player, played);
                    break;
                case ShowCellRequestMessage show:
                    var shown = new ShowCellSpectatorMessage { SourceId = player.ActorId, CellId = show.CellId, PlayerName = player.Character.Name };
                    await Task.WhenAll(Watching.ToList().Select(w => w.Connection.SendAsync(shown)));
                    break;
            }
        }
        finally { _lock.Release(); }
    }

    private async Task StopWatchingAsync(Dofus2Player player)
    {
        if (!_spectators.TryRemove(player, out _)) return;
        _playing.Remove(player);
        player.Fight = null;
        await player.Connection.SendAsync([new GameFightLeaveMessage { CharId = player.ActorId }, .. BackToMap(player)]);
    }

    /// <summary>The fight is over: those who watched see its results and are back on the map.</summary>
    private async Task EndWatchingAsync(GameFightEndMessage end)
    {
        foreach (var player in _spectators.Keys.Where(p => !_playing.ContainsKey(p)).ToList())
        {
            bool watching = _spectators.TryRemove(player, out bool there) && there;
            player.Fight = null;
            await player.Connection.SendAsync(watching ? [end, .. BackToMap(player)] : BackToMap(player));
        }
    }

    // ----- the state of a fight already begun -----------------------------------------------------------------

    /// <summary>All a client needs to come into the fight as it stands: a spectator (null), or one of its players.</summary>
    private List<NetworkMessage> StateFor(Dofus2Fighter? me)
    {
        var messages = new List<NetworkMessage>
        {
            new GameFightJoinMessage
            {
                CanBeCancelled = false, CanSayReady = false, IsSpectator = me is null, IsFightStarted = true,
                TimeMaxBeforeFightStart = 0, FightType = (uint)_fightType,
            },
        };
        messages.AddRange(InformationsFor(me?.Team).Select(i => new GameFightShowFighterMessage { Informations = i }));
        var marks = _marks.SelectMany(Shown).Where(m => m.Mark.MarkType != 2 || me is not null && TeamOfMark(m) == me.Team).Select(m => m.Mark).ToList();
        // A client that comes to watch shows one turn less than it is told (FightContextFrame), while a new round
        // shows the number it carries: one more here, so that it reads what the players read.
        if (me is null)
            messages.Add(new GameFightSpectateMessage { Effects = LastingEffects(), Marks = marks, GameTurn = (uint)Math.Max(1, _round) + 1 });
        else
            messages.Add(new GameFightResumeMessage
            {
                Effects = LastingEffects(), Marks = marks, GameTurn = (uint)Math.Max(1, _round),
                SpellCooldowns = [.. me.Cooldowns(me.Player!.SpellOf)
                    .Select(c => new GameFightSpellCooldown { SpellId = c.Spell, Cooldown = (uint)c.Turns })],
                SummonCount = (uint)SummonsOf(me).Count(s => s.TakesSlot), BombCount = (uint)BombsOf(me).Count(),
            });
        messages.Add(TurnList());
        messages.Add(new GameFightSynchronizeMessage { Fighters = InformationsFor(me?.Team).ToList() });
        if (_phase == Phase.Turn && _turn >= 0)
            messages.Add(new GameFightTurnResumeMessage
            {
                Id = _fighters[_turn].Id, WaitTime = (uint)Math.Max(0, (_turnEnds - DateTime.UtcNow).TotalMilliseconds / 100),
            });
        messages.AddRange(ChallengesShown());
        return messages;
    }

    private int TeamOfMark(GameActionFightMarkCellsMessage shown) => _fighters.FirstOrDefault(f => f.Id == shown.Mark.MarkAuthorId)?.Team ?? -1;

    private List<FightDispellableEffectExtendedInformations> LastingEffects()
    {
        var effects = new List<FightDispellableEffectExtendedInformations>();
        foreach (var fighter in _fighters.Where(f => f.Alive))
            foreach (var buff in fighter.Buffs.Where(b => b.Effect is not null))
            {
                buff.Effect!.TurnDuration = buff.Endless ? -1 : buff.Turns;
                if (buff.Effect is FightTriggeredEffect late) late.Delay = buff.Delay;
                effects.Add(new FightDispellableEffectExtendedInformations { ActionId = buff.Shown, SourceId = buff.Source.Id, Effect = buff.Effect });
            }
        return effects;
    }

    // ----- losing the connection and coming back --------------------------------------------------------------

    /// <summary>
    /// A player's game closed. Once the fight has begun its place is kept: its turns pass, and it comes back to it
    /// when the account does. False, there is no place to keep and it leaves as anybody would.
    /// </summary>
    internal async Task<bool> KeepPlaceAsync(Dofus2Player player)
    {
        await _lock.WaitAsync();
        try
        {
            if (IsSpectator(player))
            {
                _spectators.TryRemove(player, out _);
                _playing.Remove(player);
                player.Fight = null;
                return true;
            }
            if (_phase is not (Phase.Turn or Phase.WaitingReady) || Decided) return false;
            var me = FighterOf(player);
            me.Away = true;
            me.AwayTurns = TurnsAway;
            _joined.Remove(me.Id);
            player.Fight = null;
            Awaited[player.Character.Id] = this;
            Dofus2Log.Info(Tag, $"character {player.Character.Id} leaves the game in a fight on {_mapId}: its place is kept");
            await SendAsync(new TextInformationMessage { MsgType = 1, MsgId = 182, Parameters = [player.Character.Name, TurnsAway.ToString()] });
            if (_phase == Phase.Turn && _fighters[_turn] == me) PassAwayTurn(me);
            else if (_phase == Phase.WaitingReady && _waitingReady.Remove(me.Id) && _waitingReady.Count == 0) await NextTurnAsync();
            return true;
        }
        finally { _lock.Release(); }
    }

    /// <summary>The fight that waits for a character, if one does.</summary>
    internal static bool Awaits(long characterId) => Awaited.ContainsKey(characterId);

    /// <summary>The character is back in the game: it takes its place in the fight again. False, no fight waits for it.</summary>
    internal static async Task<bool> TakeBackAsync(Dofus2Player player)
    {
        if (!Awaited.TryGetValue(player.Character.Id, out var fight)) return false;
        await fight._lock.WaitAsync();
        try
        {
            if (!Awaited.TryRemove(player.Character.Id, out _) || fight._phase == Phase.Ended) return false;
            var me = fight.Humans.First(f => f.Player!.Character.Id == player.Character.Id);
            me.Player = player;
            me.Away = false;
            player.Fight = fight;
            Dofus2Log.Info(Tag, $"character {player.Character.Id} is back in its fight on {fight._mapId}");
            // Its own turn goes on from here with a full clock.
            if (fight._phase == Phase.Turn && fight._fighters[fight._turn] == me) fight.EndTurnAfter(TurnTime);
            return true;
        }
        finally { fight._lock.Release(); }
    }

    internal Task BringBackAsync(Dofus2Player player) => player.Connection.SendAsync(
        new GameFightStartingMessage { FightType = (uint)_fightType },
        new CurrentMapMessage { MapId = (uint)_mapId, MapKey = Dofus2World.MapKey });

    /// <summary>The map a fight is on, for a client that comes straight into it: nobody walks there and nothing is used.</summary>
    internal static MapComplementaryInformationsDataMessage MapUnder(long mapId) => new()
    {
        SubAreaId = (uint)Dofus2Maps.SubAreaOf(mapId), MapId = (uint)mapId,
    };

    private async Task ResumeAsync(Dofus2Fighter me)
    {
        // The client takes its loading screen down when the map is described to it, and in a fight it never asks for that.
        await me.Player!.Connection.SendAsync([MapUnder(_mapId), .. StateFor(me), SheetOf(me)]);
        _joined.Add(me.Id);
    }

    /// <summary>The turn of somebody who is not there: it passes, and after too many of them the fight goes on without it.</summary>
    private async Task AwayTurnAsync(Dofus2Fighter fighter)
    {
        if (--fighter.AwayTurns <= 0)
        {
            Awaited.TryRemove(fighter.Player!.Character.Id, out _);
            fighter.Gone = true;
            fighter.Away = false;
            fighter.Life = 0;
            var messages = new List<NetworkMessage>();
            Died(fighter, fighter, messages);
            await SequenceAsync(fighter, messages);
            await SpringAsync();
            if (Decided) await EndAsync();
            else await EndTurnAsync();
            return;
        }
        await SendAsync(Info(162, fighter.Player!.Character.Name, fighter.AwayTurns.ToString()));
        PassAwayTurn(fighter);
    }

    private void PassAwayTurn(Dofus2Fighter fighter) =>
        EndTurnAfter(Present.Any() ? AwayTurnTime : AloneTurnTime, () => fighter.Away);

    private int _clock;

    /// <summary>The turn under way ends by itself after a time, if it still lasts by then.</summary>
    private void EndTurnAfter(TimeSpan time, Func<bool>? onlyIf = null)
    {
        // A new clock for the same turn (its player went or came back) takes the place of the one before.
        int turnNumber = _turnNumber, clock = ++_clock;
        _turnEnds = DateTime.UtcNow + time;
        Later(time, () => _clock == clock && _turnNumber == turnNumber && _phase == Phase.Turn && onlyIf?.Invoke() != false
            ? EndTurnAsync() : Task.CompletedTask);
    }
}
