using System.Runtime.CompilerServices;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers;

/// <summary>
/// A fight whose people are all away. It goes by the one rule, whether they went during the placement or in
/// the middle of it: it goes on as if they were there, their turns running out, and whoever does not come back
/// in <see cref="TurnsAway"/> of his turns has given it up.
/// </summary>
public static partial class FightHandler
{
    /// <summary>
    /// The client's own texts for whoever loses the connection in a fight: «will leave the match within {1}
    /// turn(s) if he does not connect again before» (269309) and «only {1} turn(s) left until {0} is disconnected» (88115).
    /// </summary>
    /// <remarks>
    /// INFERRED: no capture carries either message; twenty is the number the Flash server here tells, and the second
    /// at each turn he misses, as it does.
    /// </remarks>
    internal const int TurnsAway = 20;

    /// <summary>
    /// The placement of a fight that has no clock, a challenge, once nobody is there to press ready: the 45
    /// seconds of an ordinary fight's.
    /// </summary>
    /// <remarks>INFERRED: the real server sends a challenge no clock, and no capture leaves one with both away.</remarks>
    private static int UnattendedPlacementMs => FightRules.ContraMonstruos.RelojDeColocacion * 100;

    /// <summary>How many times faster a fight's clocks run, for a test to see one through to its end: only what it starts.</summary>
    internal static readonly AsyncLocal<int> Hurry = new();

    private static int Paced(int milliseconds) => Hurry.Value > 1 ? milliseconds / Hurry.Value : milliseconds;

    private sealed class Attendance
    {
        /// <summary>Who is away, and since when.</summary>
        public readonly Dictionary<long, Missing> Away = new();
        public int Round;
        public int Unattended;
        /// <summary>Who drives the fight when no session of its people can.</summary>
        public GameSession? StandIn;
    }

    /// <summary>The turn of the fight he was first missed at, those he has left, and the last of his that counted.</summary>
    private sealed class Missing(int since)
    {
        public readonly int Since = since;
        public int Left = TurnsAway;
        public int Counted = -1;
    }

    private static readonly ConditionalWeakTable<FightInstance, Attendance> _attendance = new();

    /// <summary>The people of the fight who have not given it up, with a client or without. A hero is his player's.</summary>
    private static IEnumerable<Fighter> PeopleOf(FightInstance fight)
        => TodosLosCombatientes(fight).Where(f => f.Id > 0 && !f.IsMonster && !f.EsInvocado && !f.IsPlayedAlly && !f.IsBot
                                                 && (f.DrivenBy == 0 || f.DrivenBy == f.Id)
                                                 && !fight.Gone.Contains(f.Id));

    private static bool IsThere(FightInstance fight, long characterId)
        => SessionRegistry.FindByCharacter(characterId)?.State.FightId == fight.FightId;

    private static bool IsUnattended(FightInstance fight) => !PeopleOf(fight).Any(f => IsThere(fight, f.Id));

    /// <summary>
    /// Whose session the fight's clocks and turns run in: the one given while the fight is still his, somebody
    /// connected, and with neither -- he gave it up, or took another character, and the rest are away -- one of
    /// those who are away, in a session with no client. Null when there is nobody at all.
    /// </summary>
    private static GameSession? DriverOf(FightInstance fight, GameSession? given)
    {
        var attendance = _attendance.GetOrCreateValue(fight);
        if (given != null && given != attendance.StandIn && StillHis(given, given.CharacterId, fight)) return given;
        if (Publico(fight).FirstOrDefault(s => StillHis(s, s.CharacterId, fight)) is { } present) return present;

        lock (attendance)
        {
            if (attendance.StandIn is { } standing && StillHis(standing, standing.CharacterId, fight)) return standing;
            attendance.StandIn = null;
            if (!ReferenceEquals(FightById(fight.FightId), fight)) return null;
            foreach (var person in PeopleOf(fight))
            {
                try
                {
                    if (DatabaseManager.GetCharacterById(person.Id) is not { AccountId: > 0 } character) continue;
                    var session = GameSession.SinSocket();
                    session.BindAccount(character.AccountId, character.ServerId);
                    using (SessionContext.Push(session))
                        if (!CharacterLoads.Alone(person.Id, () => CharacterSelectionHandler.LoadWithoutClient(person.Id))) continue;
                    session.State.IsInFight = true;
                    session.State.FightId = fight.FightId;
                    return attendance.StandIn = session;
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Fight] {person.Id} is away and cannot stand in fight #{fight.FightId}: {ex.Message}");
                }
            }
            // One of them was coming back while this waited for his character.
            return Publico(fight).FirstOrDefault(s => StillHis(s, s.CharacterId, fight));
        }
    }

    /// <summary>
    /// Whether whoever is away too long is taken out of this fight while it goes on. Not in a dream, which ends for
    /// everybody when its owner loses, nor in a guild raid, where a defeat takes the treasures he carries: more than
    /// the fight would be taken from him, and nothing recorded says the real game does.
    /// </summary>
    private static bool TakesOutTheAway(FightInstance fight)
        => !Dreams.IsDreamMap(fight.RoleplayMapId) && !GuildRaidManager.IsRaidMap(fight.RoleplayMapId);

    /// <summary>He is missed from now on, and whoever is there is told.</summary>
    private static async Task MissAsync(FightInstance fight, Attendance attendance, Fighter person)
    {
        if (!attendance.Away.TryAdd(person.Id, new Missing(fight.TurnNumber))) return;
        if (person.IsAlive && TakesOutTheAway(fight))
            await TellAwayAsync(fight, person, Game.TextInformationType.TextInformationError, InfoMessages.LostTheConnection, TurnsAway);
    }

    private static Task TellAwayAsync(FightInstance fight, Fighter person, Game.TextInformationType type, int message, int turns)
        => DatabaseManager.GetCharacterById(person.Id)?.Name is not { Length: > 0 } name ? Task.CompletedTask
            : ATodosAsync(fight, new Game.TextInformationEvent(type, message, [name, turns.ToString()]));

    /// <summary>His connection is lost with the fight under way.</summary>
    private static Task TellHeIsAwayAsync(GameSession session, FightInstance fight)
        => InTurnAsync(fight, async () =>
        {
            if (fight.State == FightState.Ongoing && fight.FinPendiente == 0 && StillHis(session, session.CharacterId, fight)
                && PeopleOf(fight).FirstOrDefault(f => f.Id == session.CharacterId) is { } person)
                await MissAsync(fight, _attendance.GetOrCreateValue(fight), person);
        });

    /// <summary>
    /// Asked before each turn: whether its player has been away for so long that he leaves the fight here, or nobody
    /// has been there for as many rounds and it ends: the side of whoever has been away the longest loses it.
    /// Against monsters, that is the only one there is.
    /// </summary>
    private static async Task<bool> AwayTooLongAsync(FightInstance fight, Fighter next)
    {
        var people = PeopleOf(fight).ToList();
        if (people.Count == 0 || fight.State != FightState.Ongoing || fight.FinPendiente != 0) return false;

        var attendance = _attendance.GetOrCreateValue(fight);
        foreach (var person in people)
            if (IsThere(fight, person.Id)) attendance.Away.Remove(person.Id);
            else await MissAsync(fight, attendance, person);

        if (attendance.Away.TryGetValue(next.Id, out var his) && TakesOutTheAway(fight) && his.Counted != fight.TurnNumber)
        {
            his.Counted = fight.TurnNumber;
            if (--his.Left > 0)
                await TellAwayAsync(fight, next, Game.TextInformationType.TextInformationMessage, InfoMessages.TurnsUntilHeLeaves, his.Left);
            else if (await LeavesForBeingAwayAsync(fight, next)) return true;
        }

        if (people.Any(f => !attendance.Away.ContainsKey(f.Id))) attendance.Unattended = 0;
        else if (attendance.Round != fight.RoundNumber) attendance.Unattended++;
        attendance.Round = fight.RoundNumber;
        if (attendance.Unattended <= TurnsAway) return false;

        Program.LogDebug($"[Fight] Nobody has come back to fight #{fight.FightId} in {TurnsAway} rounds; it ends.");
        await FallAwayAsync(fight, people.MinBy(f => attendance.Away[f.Id].Since)!);
        return true;
    }

    /// <summary>His turns are spent: out of it as somebody who gives the fight up, settled and saved for when he comes back.</summary>
    private static async Task<bool> LeavesForBeingAwayAsync(FightInstance fight, Fighter quitter)
    {
        var taken = await TakeAsync(fight, quitter);
        try
        {
            // He came back while this waited for his character.
            if (SessionRegistry.FindByCharacter(quitter.Id) != null && IsThere(fight, quitter.Id)) return false;
            Program.LogDebug($"[Fight] {quitter.Id} has been away from #{fight.FightId} for {TurnsAway} of his turns: he leaves it.");
            var session = taken is { Hero: false } ? taken.Session : null;
            await GivesUpAsync(session, SessionContext.Current.Stream, fight, quitter, away: true);
            return true;
        }
        finally { taken?.Hold?.Dispose(); }
    }

    /// <summary>A fight under way with nobody to drive it: everybody gave it up, or what is left of them cannot be loaded.</summary>
    private static async Task NobodyIsLeftAsync(FightInstance fight)
    {
        if (!ReferenceEquals(FightById(fight.FightId), fight) || fight.State != FightState.Ongoing || fight.FinPendiente != 0) return;
        Program.LogDebug($"[Fight] Nobody is left to go on with fight #{fight.FightId}; it ends.");
        if (TodosLosCombatientes(fight).FirstOrDefault(f => !f.IsMonster && !f.EsInvocado) is { } first) await FallAwayAsync(fight, first);
        else await EndFightAsync(fight);
    }

    private static Task FallAwayAsync(FightInstance fight, Fighter of)
        => FallTogetherAsync(SessionContext.Current.Stream, fight, fight.Aliados(of.Id), "absent");

    /// <summary>
    /// Somebody is gone from a fight still in its placement. One with a clock opens when it runs out; one without
    /// waits for a ready nobody may be left to press, and it opens by itself if nobody is there in a while.
    /// </summary>
    internal static async Task LeftThePlacementAsync(GameSession session, FightInstance fight)
    {
        if (fight.State != FightState.Placement || fight.Reglas.RelojDeColocacion > 0) return;
        await InTurnAsync(fight, () =>
        {
            // Whether others are still there is asked when the time is up: of two who go at once, each sees the other.
            if (fight.State == FightState.Placement && ReferenceEquals(FightById(fight.FightId), fight))
                StartPlacementCountdown(session, fight, UnattendedPlacementMs, onlyUnattended: true);
            return Task.CompletedTask;
        });
    }
}
