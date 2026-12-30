using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Bots
{
    /// <summary>
    /// A simulated player's fights: against monsters, in the Koliseo or in a duel, played by the
    /// client's own messages.
    /// </summary>
    /// <remarks>
    /// The shared protocol acknowledges turns and sequences even while the bot is thinking.
    /// Play is decided by the server's own tactics (<see cref="MonsterTactics.PlanTurn"/>), the ones the
    /// Koliseo's JondoBots play with, over its class's spells at its level; every step and cast then
    /// goes through the socket and is checked by the fight as any player's.
    /// </remarks>
    internal sealed partial class SimulatedPlayer
    {
        /// <summary>Prevent duplicate turn announcements from starting another worker.</summary>
        private int _playing;

        /// <summary>Acknowledge arena statistics once the fight is over.</summary>
        private volatile bool _koliseoFight;

        /// <summary>Its pick of each pair of its class's spells, made once.</summary>
        private Dictionary<int, int>? _choices;

        private const int MostStepsPerTurn = 12;

        private FightInstance? Fight => _characterId == 0 ? null : FightHandler.FightOf(_characterId);

        private async Task ReadyAsync()
        {
            bool quickReady = Fight is { } current && IsPartyFighter(current) && IsDungeonFight(current);
            await Task.Delay(quickReady ? _dice.Next(400, 800) : _dice.Next(1500, 4000));
            var fight = Fight;
            if (fight == null || fight.State != FightState.Placement) return;
            if (fight.KoliseoMode >= 0) _koliseoFight = true;
            await SendAsync(new Game.FightReadyRequest(true));
        }

        /// <summary>A turn has started: if it is its own, or a summon's it plays, it plays it.</summary>
        private async Task TurnAsync(long whose)
        {
            bool claimed = false;
            try
            {
                var fight = Fight;
                if (fight == null) return;
                claimed = await TryClaimFightTurnAsync(fight, whose);
                if (!claimed) return;
                if (fight.KoliseoMode >= 0) _koliseoFight = true;
                await PlayAsync(fight, whose);
            }
            catch (OperationCanceledException) when (_closed || _playerbotLifetime.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (IsPlayerbotManaged)
                {
                    SimulatedPlayers.ManagedActivityFailed();
                    SimulatedPlayers.JournalFailure("fight turn", _name, ex);
                }
                else Program.LogDebug($"[Bots] {_name}'s turn failed: {ex.Message}");
            }
            finally { if (claimed) Interlocked.Exchange(ref _playing, 0); }
        }

        /// <summary>
        /// Ownership depends on summon-control buffs. Read it after pending fight mutations,
        /// under the same turn as those mutations, and claim only the current live actor.
        /// A notification for another fighter must not consume this bot's duplicate-turn guard.
        /// </summary>
        internal async Task<bool> TryClaimFightTurnAsync(FightInstance fight, long whose)
        {
            bool claimed = false;
            await FightHandler.InTurnAsync(fight, () =>
            {
                if (_closed || fight.State != FightState.Ongoing || fight.CurrentFighter?.Id != whose)
                    return Task.CompletedTask;
                var fighter = fight.Buscar(whose);
                if (fighter is { IsAlive: true } && fighter.ControlledBy(_characterId))
                    claimed = Interlocked.CompareExchange(ref _playing, 1, 0) == 0;
                return Task.CompletedTask;
            });
            return claimed;
        }

        private bool StillPlaying(FightInstance fight, long who)
            => !_closed && fight.State == FightState.Ongoing && fight.CurrentFighter?.Id == who;

        private bool IsPartyFighter(FightInstance fight) => IsPlayerbotManaged && !_koliseoFight
            && fight.KoliseoMode < 0 && (IsLobbyBot || HasPartyCommitment);

        private static bool IsDungeonFight(FightInstance fight) =>
            fight.Reglas.EnfrenteHayMonstruos && DungeonManager.IsRoom(fight.RoleplayMapId);

        /// <summary>
        /// Its turn: the plan for the whole turn, each step checked again before it is taken -- the
        /// way the server plays a JondoBot's -- walked and cast through the socket, a placing step
        /// at the end, and the turn passed.
        /// </summary>
        private async Task PlayAsync(FightInstance fight, long who)
        {
            bool party = IsPartyFighter(fight);
            bool dungeon = party && IsDungeonFight(fight);
            await Task.Delay(dungeon ? _dice.Next(120, 240) : party ? _dice.Next(350, 700) : _dice.Next(800, 1800));
            List<MonsterTactics.Action>? plan = null;
            int next = 0;
            // What the fight turned down this turn -- a summon over the limit -- is not tried again in it.
            var refused = new HashSet<int>();

            for (int step = 0; step < MostStepsPerTurn && StillPlaying(fight, who); step++)
            {
                MonsterTactics.Action? action = null;
                int castsBefore = 0;
                using (IsPlayerbotManaged ? await EnterPlayerbotPlannerAsync() : null)
                await FightHandler.InTurnAsync(fight, () =>
                {
                    var me = fight.Buscar(who);
                    if (_closed || me == null || !me.IsAlive || fight.CurrentFighter?.Id != who
                        || !me.ControlledBy(_characterId)) return Task.CompletedTask;
                    var spells = SpellsOf(me);
                    var board = FightHandler.BoardOf(fight);
                    if (party) board = board.WithBossMechanics(fight.Glifos);
                    if (party) board = board with { PartyBot = true, DungeonBot = dungeon };
                    bool Allowed(MonsterTactics.Spell s) => !refused.Contains(s.Id) && SpellCriteria.Allows(me, s.Id, s.Grade);
                    if (plan != null && next < plan.Count)
                    {
                        action = MonsterTactics.Revalidate(board, me, plan[next]);
                        if (action != null && !Allowed(action.Spell)) action = null;
                    }
                    if (CastsWaves(spells)) action = PassTheWave(board, me, fight.TurnOrder, spells, Allowed);
                    else if (action == null)
                    {
                        plan = party
                            ? MonsterTactics.PlanTurn(board, me, spells, Allowed, width: 6, depth: 5, branch: 6, budgetMs: 120)
                            : IsPlayerbotManaged
                                ? MonsterTactics.PlanTurn(board, me, spells, Allowed, width: 4, depth: 4, branch: 4, budgetMs: HasPartyCommitment ? 120 : 50)
                                : MonsterTactics.PlanTurn(board, me, spells, Allowed);
                        next = 0;
                        action = plan.Count > 0 ? plan[0] : null;
                        // Called to fight, it strikes even when the plan would rather keep its distance.
                        if (action == null && Orders.Leader > 0) action = StrikeAnyway(board, me, spells, Allowed);
                    }
                    if (action != null) castsBefore = me.LanzadosEsteTurno.GetValueOrDefault(action.Spell.Id);
                    next++;
                    return Task.CompletedTask;
                });
                if (action == null) break;

                var fighter = fight.Buscar(who);
                if (fighter == null) return;
                // Where it did not get to, or what it could not cast, is thought over from where it stands.
                if (action.Path.Count > 1 && !await WalkInFightAsync(fight, fighter, action.Path)) { plan = null; continue; }
                if (fighter.CellId != action.From) { plan = null; continue; }
                if (!StillPlaying(fight, who)) return;
                if (!await CastInFightAsync(fight, fighter, action.Spell.Id, action.TargetCell, party, dungeon, castsBefore))
                {
                    refused.Add(action.Spell.Id);
                    plan = null;
                }
            }

            if (!StillPlaying(fight, who)) return;
            List<int>? place = null;
            using (IsPlayerbotManaged ? await EnterPlayerbotPlannerAsync() : null)
            await FightHandler.InTurnAsync(fight, () =>
            {
                var me = fight.Buscar(who);
                if (!_closed && me != null && me.IsAlive && fight.CurrentFighter?.Id == who
                    && me.ControlledBy(_characterId))
                {
                    var board = FightHandler.BoardOf(fight);
                    if (party) board = board.WithBossMechanics(fight.Glifos);
                    var spells = SpellsOf(me);
                    // A link of the chain of waves stays where the others count on it.
                    if (!CastsWaves(spells) || board.EndRisk?.Invoke(me.CellId) > 0)
                        place = MonsterTactics.Reposition(party ? board with { PartyBot = true, DungeonBot = dungeon } : board, me, spells);
                }
                return Task.CompletedTask;
            });
            var self = fight.Buscar(who);
            if (place != null && place.Count > 1 && self != null) await WalkInFightAsync(fight, self, place);

            if (StillPlaying(fight, who)) await SendAsync(new Game.FightTurnFinishRequest(false));
        }

        /// <summary>
        /// What it casts as the tactics weigh it: its class's spells at its level, with its picks; a
        /// summon of its, the summon's own.
        /// </summary>
        private List<MonsterTactics.Spell> SpellsOf(Fighter me)
        {
            if (me.Id != _characterId) return FightHandler.TacticsOf(me);
            // Changed into a monster by a map, it casts that monster's spells and not its class's.
            if (Post != null && Session is { } changed && Mutations.Current(changed) is { } mutation)
                return FightHandler.TacticsFor(me, Mutations.SpellsOf(mutation));
            // The game session owns the unlocked variants. A second random selection
            // can make the planner spend the turn retrying spells the server refuses.
            if (IsPlayerbotManaged && Session is { } player)
            {
                var knownBot = SpellTable.KnownFor(me.Breed, me.Level, player.State.ChosenSpells,
                    LearnedSpells.Of(me.Id)).Select(k => (k.SpellId, k.Grade));
                return FightHandler.TacticsFor(me, knownBot);
            }
            if (_choices == null)
            {
                var pick = new Random(_number * 7919);
                _choices = SpellTable.PairsOf(me.Breed).ToDictionary(p => p.Id, p => pick.Next(2) == 0 ? p.Base : p.Variant);
            }
            var known = SpellTable.KnownFor(me.Breed, me.Level, _choices).Select(k => (k.SpellId, k.Grade));
            return FightHandler.TacticsFor(me, known);
        }

        /// <summary>Send the path's corners and allow time to walk it.</summary>
        private async Task<bool> WalkInFightAsync(FightInstance fight, Fighter fighter, IReadOnlyList<int> path)
        {
            long arena = fight.ArenaMapId != 0 ? fight.ArenaMapId : fight.MapId;
            int target = path[^1];
            await MoveAsync(arena, path);
            for (int waited = 0; waited < 40 && fighter.CellId != target && StillPlaying(fight, fighter.Id); waited++)
                await Task.Delay(100);
            await Task.Delay(path.Count * 250);
            return fighter.CellId == target;
        }

        /// <summary>Cast at a cell and allow time for the spell to land.</summary>
        private async Task<bool> CastInFightAsync(FightInstance fight, Fighter fighter, int spell, int cell, bool party, bool dungeon, int castsBefore)
        {
            int ap = fighter.CurrentAP;
            await SendAsync(new Game.GameActionFightCastRequest(cell, spell));
            // Free and refunded casts do not necessarily change AP. Read the spell
            // counter under the fight lock, never concurrently with the cast handler.
            bool recorded = false;
            for (int waited = 0; waited < 30 && fighter.CurrentAP == ap && StillPlaying(fight, fighter.Id); waited++)
            {
                await Task.Delay(100);
                if (fighter.CurrentAP != ap || waited % 3 != 0) continue;
                await FightHandler.InTurnAsync(fight, () =>
                {
                    recorded = fighter.LanzadosEsteTurno.GetValueOrDefault(spell) > castsBefore;
                    return Task.CompletedTask;
                });
                if (recorded) break;
            }
            await Task.Delay(dungeon ? _dice.Next(110, 210) : party ? _dice.Next(350, 650) : _dice.Next(600, 1200));
            return recorded || fighter.CurrentAP != ap;
        }

        /// <summary>
        /// The fight is over: back in the world it says so to the Koliseo if it was there, and
        /// spends whatever levels it won.
        /// </summary>
        private async Task AfterTheFightAsync()
        {
            bool koliseo = _koliseoFight;
            _koliseoFight = false;
            for (int waited = 0; waited < 150 && Session?.State.IsInFight == true; waited++) await Task.Delay(100);
            await Task.Delay(_dice.Next(1000, 3000));
            if (koliseo) await SendAsync(new Game.ArenaFightStatisticsAcknowledgementRequest());
            await SpendCapitalAsync();
            if (IsPlayerbotManaged)
            {
                _playerbotFightPendingUntil = default;
                SimulatedPlayers.ReleaseAutonomousFight(_number);
                WakePlayerbot();
            }
        }
    }
}
