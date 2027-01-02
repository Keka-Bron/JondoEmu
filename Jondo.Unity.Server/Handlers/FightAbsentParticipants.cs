using System.Runtime.CompilerServices;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers;

public static partial class FightHandler
{
    /// <summary>Somebody whose connection was lost before his fight ended, as his end finds him.</summary>
    /// <param name="Hero">He goes with another of his account by now: paid in that session, which is moved nowhere.</param>
    private sealed record Absent(Fighter Fighter, GameSession Session, bool Hero, IDisposable? Hold);

    private static readonly ConditionalWeakTable<Fighter, Absent> _absentParticipants = new();

    /// <summary>
    /// Whoever lost the connection and did not give the fight up, each in a session of his own with no
    /// client: his part of the end is planned and settled as everybody else's, and he finds it when he
    /// comes back. His character cannot be loaded anywhere else until that is done.
    /// </summary>
    /// <param name="absent">
    /// The caller's, who settles whoever is in it whatever happens here: each one in it holds his character,
    /// and one that is never let go keeps its player out until the server starts again.
    /// </param>
    private static async Task TakeAbsentAsync(FightInstance fight, List<Absent> absent)
    {
        foreach (var fighter in fight.Azul.Concat(fight.Rojo).ToList())
        {
            if (fighter.Id <= 0 || fighter.IsMonster || fighter.EsInvocado || fighter.EsIlusion || fighter.IsCompanion
                || fight.Gone.Contains(fighter.Id) || SessionToPay(fight, fighter) != null)
                continue;
            if (await TakeAsync(fight, fighter) is not { } one) continue;
            absent.Add(one);
            _absentParticipants.AddOrUpdate(one.Fighter, one);
        }
    }

    /// <summary>One of them. Null for one who cannot be taken: the others are paid, and nobody stays held.</summary>
    private static async Task<Absent?> TakeAsync(FightInstance fight, Fighter fighter)
    {
        IDisposable? hold = null;
        try
        {
            if (DatabaseManager.GetCharacterById(fighter.Id) is not { AccountId: > 0 } character) return null;
            var hero = CompanionSessions.SessionOf(fighter.Id);
            if (hero == null)
            {
                hold = await CharacterLoads.HoldAsync(fighter.Id);
                if (hold == null)
                {
                    Program.LogDebug($"[Fight] {fighter.Id} is away and his character is still held elsewhere: " +
                                     $"the end of #{fight.FightId} is not his.");
                    return null;
                }
                // He came back while this waited: his own session lives the end. Or another of his account took him along.
                if (SessionRegistry.FindByCharacter(fighter.Id) != null) return null;
                hero = CompanionSessions.SessionOf(fighter.Id);
            }
            if (hero != null) return new(fighter, hero, Hero: true, null);

            var session = GameSession.SinSocket();
            session.BindAccount(character.AccountId, character.ServerId);
            using (SessionContext.Push(session))
            {
                if (!CharacterSelectionHandler.LoadWithoutClient(fighter.Id)) return null;
            }
            session.State.IsInFight = true;
            session.State.FightId = fight.FightId;
            session.State.RoleplayMapId = fight.RoleplayMapId;
            session.State.RoleplayCellId = session.State.CellId;
            var taken = new Absent(fighter, session, Hero: false, hold);
            hold = null;   // his until he is settled
            return taken;
        }
        catch (Exception ex)
        {
            Program.LogDebug($"[Fight] {fighter.Id} is away and could not be loaded for the end of #{fight.FightId}: {ex.Message}");
            return null;
        }
        finally { hold?.Dispose(); }
    }

    /// <summary>The end of the fight for those who are away, saved before anybody else is shown his.</summary>
    private static async Task SettleAbsentAsync(FightInstance fight, IEnumerable<Absent> absent, bool attackersWon)
    {
        foreach (var (fighter, session, hero, hold) in absent)
        {
            try
            {
                using var context = SessionContext.Push(session);
                if (hero)
                {
                    SettleShare(session, fight, fighter);
                    DatabaseManager.SaveCharacter(session.State);
                    continue;
                }
                await SettleAwayAsync(session, fight, fight.HaGanado(fighter.Id), attackersWon);
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Fight] The end of #{fight.FightId} for {fighter.Id}, who is away, failed: {ex.Message}");
            }
            finally
            {
                _absentParticipants.Remove(fighter);
                hold?.Dispose();
            }
        }
    }

    private static async Task SettleAwayAsync(GameSession session, FightInstance fight, bool won, bool attackersWon)
    {
        await TerminarParaUnoAsync(session, fight, won, attackersWon);
        session.State.IsInFight = false;
        session.State.FightId = 0;
        DatabaseManager.SaveCharacter(session.State);
        Program.LogDebug($"[Fight] {session.CharacterId} had lost the connection: his end of #{fight.FightId} is saved.");
    }
}
