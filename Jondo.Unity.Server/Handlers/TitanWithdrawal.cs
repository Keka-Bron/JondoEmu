using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers;

public static partial class FightHandler
{
    // 3.6 spell 31451, HS=6398, effect 3404 (choice 23). The 60s timeout
    // and both positions come from ChoicesDataRoot. Require consent from
    // every connected player so nobody can withdraw another player alone.
    internal const int WithdrawSpell = 31451;
    private static readonly TravelData.Choice WithdrawalChoice = new(23, 1138678,
        [new(226, 1138679, 34, 5, "83009"), new(227, 1138698, 35, 5, "83010")], 60);

    internal sealed class WithdrawalVote(IEnumerable<long> players, long start)
    {
        private readonly HashSet<long> waiting = players.ToHashSet();
        private bool closed;
        internal bool Open => !closed;
        internal long Elapsed => Math.Max(0, Environment.TickCount64 - start);
        internal void Expire() => closed = true;
        internal bool Accepted { get; private set; }

        internal bool Answer(long id, int position, long now)
        {
            if (closed || now - start >= 60000 || position is not (0 or 1) || !waiting.Remove(id)) return false;
            if (position == 1) closed = true;
            if (!closed && waiting.Count == 0) closed = Accepted = true;
            return Accepted;
        }
    }

    private static readonly ConditionalWeakTable<FightInstance, WithdrawalVote> WithdrawalVotes = new();

    internal static bool TempleFight(FightInstance fight) =>
        fight != null && fight.RoleplayMapId == Gargandias.GraogarmRoom
        && Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal)
        && fight.Todos.Any(m => m.MonsterId == Gargandias.Titan && m.IsAlive);

    internal static bool Withdrew(FightInstance fight) =>
        WithdrawalVotes.TryGetValue(fight, out var vote) && vote.Accepted;

    private static bool MayWithdraw(FightInstance fight, Fighter caster) =>
        TempleFight(fight) && !WithdrawalVotes.TryGetValue(fight, out _)
        && caster.TeamId == FightInstance.Azules && !caster.IsMonster && !caster.EsInvocado
        && caster.Buffs.TieneEstado(6398);

    private static async Task OfferWithdrawalAsync(GameSession controller, FightInstance fight)
    {
        var voters = Publico(fight).Where(s => fight.EquipoDe(s.CharacterId) == FightInstance.Azules
            && !fight.Gone.Contains(s.CharacterId)).DistinctBy(s => s.CharacterId).ToArray();
        if (voters.Length == 0) return;
        var vote = new WithdrawalVote(voters.Select(s => s.CharacterId), Environment.TickCount64);
        WithdrawalVotes.Add(fight, vote);
        PararElReloj(fight);
        int turn = fight.TurnNumber;
        _ = AfterDelayAsync(controller, fight, WithdrawalChoice.Duration * 1000, driver =>
        {
            if (vote.Open && WithdrawalVotes.TryGetValue(fight, out var current) && current == vote)
            {
                vote.Expire();
                if (fight.TurnNumber == turn) ResumeAfterChoice(driver, fight, vote);
            }
            return Task.CompletedTask;
        });
        await ToEachAsync(voters.Select(s => s.CharacterId), ChoiceMessages.Offer(WithdrawalChoice) with { IsCancellable = false });
    }

    internal static bool WaitingForWithdrawal(FightInstance fight) =>
        WithdrawalVotes.TryGetValue(fight, out var vote) && vote.Open;

    private static void ResumeAfterChoice(GameSession session, FightInstance fight, WithdrawalVote vote)
    {
        var turn = fight.LastAnnouncedTurn;
        var current = fight.CurrentFighter;
        if (fight.State != FightState.Ongoing || fight.FinPendiente != 0 || current == null ||
            !turn.Announced || turn.FighterId != current.Id || turn.Round != fight.RoundNumber) return;
        var owner = ClockOwner(session, fight, current);
        var now = DateTime.UtcNow;
        var shifted = turn.StartedUtc.AddMilliseconds(vote.Elapsed);
        var resumed = turn with { StartedUtc = shifted > now ? now : shifted };
        fight.LastAnnouncedTurn = resumed;
        _ = RunTurnClockAsync(owner, fight, current, Math.Max(1, resumed.RemainingDeciseconds(DateTime.UtcNow)));
    }

    private static async Task AnswerWithdrawalAsync(GameSession session, FightInstance fight,
        WithdrawalVote vote, Game.ChoiceAnswerRequest answer)
    {
        if (ChoiceMessages.Position(WithdrawalChoice, answer) is not int position) return;
        long voter = session.CharacterId;
        await InTurnAsync(fight, async () =>
        {
            if (!StillParticipating(session, voter, fight) || fight.State != FightState.Ongoing ||
                fight.FinPendiente != 0 || !TempleFight(fight) || !fight.SigueVivo(FightInstance.Azules)) return;
            if (!vote.Open || !WithdrawalVotes.TryGetValue(fight, out var current) || vote != current) return;
            if (vote.Answer(voter, position, Environment.TickCount64))
            {
                using var context = SessionContext.Push(session);
                await CheckFightOverAsync(session.Stream, fight, skipWaves: true);
            }
            else if (!vote.Open) ResumeAfterChoice(session, fight, vote);
        });
    }
}
