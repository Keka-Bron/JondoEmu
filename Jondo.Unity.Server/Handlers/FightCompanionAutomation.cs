using System.Diagnostics;
using System.Runtime.CompilerServices;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers;

public static partial class FightHandler
{
    internal const int CompanionAiMaxActions = 12;
    internal const int CompanionAiPlanBudgetMs = 250;
    private const int CompanionAiPlanningBudgetMs = 1500;
    private const int CompanionAiTurnBudgetMs = 15000;

    private readonly record struct CompanionAiTurn(long Actor, int Round, int Slot, DateTime Started);

    private sealed class CompanionAiRunner
    {
        internal readonly object Gate = new();
        internal bool Running;
        internal readonly Queue<GameSession> Pending = new();
        internal Task Worker = Task.CompletedTask;
        // These are only touched by the single worker, under the fight turn.
        internal CompanionAiTurn? BudgetTurn;
        internal int Attempts;
        internal long PlanningMilliseconds;
        internal readonly HashSet<int> Refused = new();
    }

    private static readonly ConditionalWeakTable<FightInstance, CompanionAiRunner> _companionAi = new();

    /// <summary>
    /// An attached, opted-in hero or a controlled descendant of that hero. The real master,
    /// another account, detached characters and the master's own summons are never eligible.
    /// </summary>
    internal static bool CanAutomateCompanion(FightInstance fight, Fighter? actor,
        ICharacterSession controller, IFightParticipantPolicy? policy)
    {
        if (policy == null || actor == null || !actor.IsAlive || actor.PlaysOnItsOwn
            || controller.CharacterId <= 0 || !controller.HasClient || !controller.IsInWorld || !controller.IsInFight
            || actor.Id == controller.CharacterId || !actor.ControlledBy(controller.CharacterId))
            return false;

        var master = fight.Buscar(controller.CharacterId);
        if (master == null || master.IsPlayedAlly || actor.TeamId != master.TeamId) return false;
        var hero = actor;
        var visited = new HashSet<long>();
        while (hero.EsInvocado || hero.IsCompanion)
        {
            if (!visited.Add(hero.Id) || visited.Count > 16) return false;
            hero = fight.Buscar(hero.IsCompanion ? hero.CompanionOwner : hero.Invocador);
            if (hero == null || !hero.IsAlive || hero.TeamId != actor.TeamId) return false;
        }
        if (hero.Id == controller.CharacterId || hero.IsMonster || !hero.IsPlayedAlly
            || hero.DrivenBy != controller.CharacterId || policy.ShouldPassTurn(hero.Id)
            || !policy.ShouldPlayAutomatically(hero.Id))
            return false;

        var participant = policy.FindParticipant(hero.Id);
        return participant is { } member && member.ControllerId == controller.CharacterId
            && member.Session.CharacterId == hero.Id && member.Session.AccountId == controller.AccountId
            // A socketless follower is loaded without the real client's IsInWorld entry flag.
            // Live policy membership and its fight identity are authoritative for that session.
            && !member.Session.HasClient && member.Session.IsInFight
            && (member.Session is not GameSession game || game.State.FightId == fight.FightId);
    }

    /// <summary>
    /// May be called from a control route or while a native turn is starting. It never waits
    /// on the caller's session/fight locks. Repeated wakes share one worker for this fight.
    /// </summary>
    internal static Task RefreshCompanionAutomationAsync(GameSession controller)
    {
        var fight = FightOf(controller.CharacterId);
        if (fight == null) return Task.CompletedTask;
        var runner = _companionAi.GetValue(fight, _ => new CompanionAiRunner());
        lock (runner.Gate)
        {
            if (!runner.Pending.Contains(controller)) runner.Pending.Enqueue(controller);
            if (runner.Running) return runner.Worker;
            runner.Running = true;
            runner.Worker = Task.Run(() => RunPendingCompanionAiAsync(fight, runner));
            return runner.Worker;
        }
    }

    private static async Task RunPendingCompanionAiAsync(FightInstance fight, CompanionAiRunner runner)
    {
        while (true)
        {
            GameSession controller;
            lock (runner.Gate)
            {
                if (runner.Pending.Count == 0)
                {
                    runner.Running = false;
                    return;
                }
                controller = runner.Pending.Dequeue();
            }
            try { await PlayCompanionAiTurnAsync(fight, controller, runner); }
            catch (Exception ex)
            {
                // Leave the native clock and manual controls in place if a tactic fails.
                Program.LogDebug($"[Heroes AI] Fight {fight.FightId}: automation stopped ({ex.GetType().Name}).");
            }
        }
    }

    private static bool CompanionAiOwnerIsCurrent(FightInstance fight, GameSession controller)
        => controller.IsInWorld && controller.State.IsInFight && controller.State.FightId == fight.FightId
           && ReferenceEquals(SessionRegistry.FindByCharacter(controller.CharacterId), controller)
           && ReferenceEquals(FightOf(controller.CharacterId), fight);

    private static CompanionAiTurn? CaptureCompanionAiTurn(FightInstance fight)
    {
        var announced = fight.LastAnnouncedTurn;
        if (fight.State != FightState.Ongoing || fight.FinPendiente != 0 || fight.TurnAwaitingConfirmation
            || fight.CurrentFighter is not { IsAlive: true } actor
            || announced.FighterId != actor.Id || announced.Round != fight.RoundNumber)
            return null;
        return new(actor.Id, fight.RoundNumber, fight.TurnSlot, announced.StartedUtc);
    }

    private static bool SameCompanionAiTurn(FightInstance fight, CompanionAiTurn turn, bool checkSlot = true)
        => fight.State == FightState.Ongoing && fight.FinPendiente == 0
           && fight.CurrentFighter is { IsAlive: true } actor && actor.Id == turn.Actor
           && fight.RoundNumber == turn.Round && (!checkSlot || fight.TurnSlot == turn.Slot)
           && fight.LastAnnouncedTurn.FighterId == turn.Actor
           && fight.LastAnnouncedTurn.Round == turn.Round && fight.LastAnnouncedTurn.StartedUtc == turn.Started;

    private static bool CompanionAiMayAct(FightInstance fight, GameSession controller, CompanionAiTurn turn)
        => CompanionAiOwnerIsCurrent(fight, controller) && SameCompanionAiTurn(fight, turn)
           && CanAutomateCompanion(fight, fight.CurrentFighter, controller, FightParticipants.Policy);

    private static bool SameCompanionAiBudget(CompanionAiTurn one, CompanionAiTurn two)
        => one.Actor == two.Actor && one.Round == two.Round && one.Started == two.Started;

    private static async Task WithCompanionAiTurnAsync(FightInstance fight, GameSession controller, Func<Task> action)
    {
        // Keep the host's established order: the real controller's session, then the fight.
        using var sessionTurn = await controller.EnterTurnAsync();
        using var context = SessionContext.Push(controller);
        await InTurnAsync(fight, action);
    }

    /// <summary>
    /// The native grimoire remains the authority for class variants and grades. Automation never
    /// uses staff/debug powers, or common spells that exist here only because an administrator
    /// was given every learnable spell. Neither the fighter nor its manual bar is changed.
    /// </summary>
    internal static IReadOnlyList<(int Spell, int Grade)> CompanionAiSpellChoices(Fighter actor)
    {
        var available = actor.HechizosDeInvocado
            .Where(spell => !AdminSpells.IsAdministrative(spell.Spell)).ToArray();
        // These actors play their own creature/transformation spells, not the character's lessons.
        if (actor.EsInvocado || !actor.IsCharacter || actor.IncarnatedMonster != 0) return available;

        var learned = LearnedSpells.Of(actor.Id);
        var allLearnable = LearnedSpells.Everything;
        var unlearned = available
            .Where(spell => LearnedSpells.Holds(allLearnable, spell.Spell)
                            && !LearnedSpells.Holds(learned, spell.Spell))
            .Select(spell => spell.Spell).ToHashSet();
        if (unlearned.Count == 0) return available;

        // A genuine loan remains playable even without a permanent scroll lesson. Read the
        // companion's equipment, never the main character's ambient session. These are the
        // normal extra sources used by FightSpellLayout.ForFight; native availability is still
        // required by the final intersection below.
        var borrowed = actor.GrantedSpells.Select(spell => spell.Spell).ToHashSet();
        if (_controlledCharacters.TryGetValue(actor, out var participant))
        {
            using var context = SessionContext.Push(participant.Session);
            int net = RideCapture.SpellOfEquippedNet();
            if (net != 0) borrowed.Add(net);
            borrowed.UnionWith(ItemLentSpells.OfWornItems().Select(spell => spell.Spell));
            var (power, _) = LegendaryPets.PowerOfWornPet();
            if (power != 0) borrowed.Add(power);
            if (GuildRaidEfedra.SpellsFor(actor.Id) is { } chess)
                borrowed.UnionWith(chess.Select(spell => spell.Spell));
        }
        return available.Where(spell => !unlearned.Contains(spell.Spell)
                                       || borrowed.Contains(spell.Spell)).ToArray();
    }

    private static List<MonsterTactics.Spell> CompanionAiSpells(Fighter actor)
        => TacticsFor(actor, CompanionAiSpellChoices(actor));

    private static async Task PlayCompanionAiTurnAsync(FightInstance fight, GameSession controller,
        CompanionAiRunner runner)
    {
        CompanionAiTurn? captured = null;
        await WithCompanionAiTurnAsync(fight, controller, () =>
        {
            if (!CompanionAiOwnerIsCurrent(fight, controller)
                || !CanAutomateCompanion(fight, fight.CurrentFighter, controller, FightParticipants.Policy))
                return Task.CompletedTask;
            captured = CaptureCompanionAiTurn(fight);
            if (captured is { } turn && (runner.BudgetTurn is not { } old || !SameCompanionAiBudget(old, turn)))
            {
                runner.BudgetTurn = turn;
                runner.Attempts = 0;
                runner.PlanningMilliseconds = 0;
                runner.Refused.Clear();
            }
            return Task.CompletedTask;
        });
        if (captured is not { } stamp) return;

        var elapsed = Stopwatch.StartNew();
        List<MonsterTactics.Action>? plan = null;
        int next = 0;
        while (elapsed.ElapsedMilliseconds < CompanionAiTurnBudgetMs)
        {
            bool stopped = false, finish = false;
            await WithCompanionAiTurnAsync(fight, controller, async () =>
            {
                if (!CompanionAiMayAct(fight, controller, stamp)) { stopped = true; return; }
                if (runner.Attempts >= CompanionAiMaxActions) { finish = true; return; }

                var actor = fight.CurrentFighter;
                var board = BoardOf(fight).WithBossMechanics(fight.Glifos);
                var spells = CompanionAiSpells(actor);
                var permitted = spells.Select(spell => (spell.Id, spell.Grade)).ToHashSet();
                bool Allowed(MonsterTactics.Spell spell)
                    => permitted.Contains((spell.Id, spell.Grade))
                       && !runner.Refused.Contains(spell.Id)
                       && SpellCriteria.Allows(actor, spell.Id, spell.Grade);
                MonsterTactics.Action? action = plan != null && next < plan.Count
                    ? MonsterTactics.Revalidate(board, actor, plan[next]) : null;
                if (action == null || !Allowed(action.Spell))
                {
                    int left = CompanionAiPlanningBudgetMs - (int)runner.PlanningMilliseconds;
                    if (left <= 0) { finish = true; return; }
                    var planning = Stopwatch.StartNew();
                    try
                    {
                        // The planner temporarily changes the live Fighters and restores them.
                        // It MUST stay under Turno; Task.Run without this lock is unsafe.
                        plan = MonsterTactics.PlanTurn(board, actor, spells, Allowed,
                            width: 4, depth: 6, branch: 4, budgetMs: Math.Min(CompanionAiPlanBudgetMs, left));
                    }
                    finally { runner.PlanningMilliseconds += planning.ElapsedMilliseconds; }
                    next = 0;
                    action = plan.Count > 0 ? plan[0] : null;
                }
                // OFF can arrive while a plan is being computed, without taking this lock.
                if (!CompanionAiMayAct(fight, controller, stamp)) { stopped = true; return; }
                if (action == null) { finish = true; return; }
                next++;
                runner.Attempts++;

                if (action.Path.Count > 1)
                {
                    if (!CompanionAiMayAct(fight, controller, stamp)) { stopped = true; return; }
                    await WalkAsync(controller.Stream, fight, CompanionAiMovement(fight, action.Path));
                    if (!SameCompanionAiTurn(fight, stamp, checkSlot: false)) { stopped = true; return; }
                    // Summons/deaths may rebuild the timeline during our own native action.
                    // Keep the same announced turn, recording its new place before any next action.
                    stamp = stamp with { Slot = fight.TurnSlot };
                    if (!CompanionAiMayAct(fight, controller, stamp)) { stopped = true; return; }
                    if (actor.CellId != action.From) { plan = null; return; }
                }

                // Recheck the cast on the actual board after tackles, portals and ground effects.
                action = MonsterTactics.Revalidate(BoardOf(fight).WithBossMechanics(fight.Glifos), actor, action);
                if (action == null || action.Path.Count > 1 || !Allowed(action.Spell))
                {
                    plan = null;
                    return;
                }
                if (!CompanionAiMayAct(fight, controller, stamp)) { stopped = true; return; }
                int before = actor.LanzadosEsteTurno.GetValueOrDefault(action.Spell.Id);
                await CastAsync(controller.Stream, fight, action.TargetCell, action.Spell.Id);
                if (!SameCompanionAiTurn(fight, stamp, checkSlot: false)) { stopped = true; return; }
                stamp = stamp with { Slot = fight.TurnSlot };
                if (!CompanionAiMayAct(fight, controller, stamp)) { stopped = true; return; }
                if (actor.LanzadosEsteTurno.GetValueOrDefault(action.Spell.Id) <= before)
                {
                    // A normal rule refused it: never retry the same spell in this turn.
                    runner.Refused.Add(action.Spell.Id);
                    plan = null;
                }
            });
            if (stopped) return;
            if (finish) break;
            // Release both locks between actions; client acknowledgements and manual input run normally.
            await Task.Delay(120);
        }

        await WithCompanionAiTurnAsync(fight, controller, async () =>
        {
            if (!CompanionAiMayAct(fight, controller, stamp)) return;
            var actor = fight.CurrentFighter;
            var path = MonsterTactics.Reposition(BoardOf(fight).WithBossMechanics(fight.Glifos), actor, CompanionAiSpells(actor));
            if (!CompanionAiMayAct(fight, controller, stamp)) return;
            if (path.Count > 1)
            {
                await WalkAsync(controller.Stream, fight, CompanionAiMovement(fight, path));
                if (!SameCompanionAiTurn(fight, stamp, checkSlot: false)) return;
                stamp = stamp with { Slot = fight.TurnSlot };
            }
            // Disabling never ends the user's turn, even if OFF arrived during the final move.
            if (CompanionAiMayAct(fight, controller, stamp))
                await PassTurnOfAsync(controller.Stream, fight);
        });
    }

    private static Game.MapMovementRequest CompanionAiMovement(FightInstance fight, IReadOnlyList<int> path)
        => new(fight.ArenaMapId != 0 ? fight.ArenaMapId : fight.MapId,
            Bots.SimulatedPlayer.Corners(path).Select(cell => checked((int)cell)).ToArray(), false);
}
