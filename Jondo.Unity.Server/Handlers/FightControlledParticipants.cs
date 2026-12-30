using System.Runtime.CompilerServices;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers;

public static partial class FightHandler
{
    private sealed record ControlledCharacter(GameSession Session, FightSpellLayout.Layout Layout,
        IReadOnlyList<(int Slot, int Spell)> Slots);

    private static readonly ConditionalWeakTable<Fighter, ControlledCharacter> _controlledCharacters = new();

    private static Fighter? AddHeroCompanion(FightInstance fight, Fighter hero, long id)
    {
        if (!fight.Reglas.EnfrenteHayMonstruos || !_controlledCharacters.TryGetValue(hero, out var character))
            return null;
        using var context = SessionContext.Push(character.Session);
        return AddCompanion(fight, hero, id);
    }

    private static void AdmitOpeningParticipants(FightInstance fight, GameSession opener,
        IFightParticipantPolicy policy, IReadOnlyList<ControlledFightParticipant> participants)
    {
        int places = CapOf(fight) - fight.PeopleIn(FightInstance.Azules);
        foreach (var participant in participants.Take(places))
            AdmitControlledParticipant(fight, opener, policy, participant, fighter =>
            {
                fight.AddPlayer(fighter);
                return true;
            });
    }

    /// <summary>
    /// The characters a player who joins an open fight plays through his own client -- the
    /// heroes of the Heroes mod --, put on his side behind him as his opening would have put them:
    /// as many as the side still has places for, each one his own, each on a free placement cell
    /// of that side and in the turn order by his initiative (<see cref="FightInstance.JoinTeam"/>).
    /// </summary>
    /// <remarks>
    /// Only the player who opened a fight brought his heroes: a party member who came in by the
    /// swords or by following his leader came in alone, his heroes left standing on the map.
    /// Like the opening, it is a fight against monsters only.
    /// </remarks>
    /// <returns>The fighters admitted, in the order they were put in.</returns>
    internal static List<Fighter> AdmitJoiningParticipants(FightInstance fight, GameSession joiner, int team)
    {
        var admitted = new List<Fighter>();
        var policy = FightParticipants.Policy;
        if (policy == null || !fight.Reglas.EnfrenteHayMonstruos || joiner.CharacterId <= 0) return admitted;

        int places;
        lock (fight) places = CapOf(fight) - fight.CombatSlotsIn(team);
        if (places <= 0) return admitted;

        foreach (var participant in policy.SelectOpeningParticipants(joiner.CharacterId, places).Take(places))
        {
            var fighter = AdmitControlledParticipant(fight, joiner, policy, participant, candidate =>
            {
                lock (fight) return fight.JoinTeam(candidate, team, CapOf(fight));
            });
            if (fighter != null) admitted.Add(fighter);
        }
        foreach (var hero in admitted.ToArray())
            lock (fight)
                if (AddHeroCompanion(fight, hero, fight.SiguienteIdDeInvocado()) is { } companion)
                    admitted.Add(companion);
        return admitted;
    }

    /// <summary>
    /// One character played by <paramref name="controller"/>'s client, built from his own session
    /// and handed to <paramref name="place"/>; null when he may not come in or there was no room.
    /// </summary>
    private static Fighter? AdmitControlledParticipant(FightInstance fight, GameSession controller,
        IFightParticipantPolicy policy, ControlledFightParticipant participant, Func<Fighter, bool> place)
    {
        if (participant.Session is not GameSession session || session.State.IsInFight
            || session.HasTransport || session.AccountId != controller.AccountId
            || participant.ControllerId != controller.CharacterId || session.CharacterId <= 0
            || fight.Buscar(session.CharacterId) != null || EpicMode.IsDead(session.CharacterId))
            return null;

        Fighter fighter;
        FightSpellLayout.Layout layout;
        IReadOnlyList<(int Slot, int Spell)> bar;
        using (SessionContext.Push(session))
        {
            var state = session.State;
            layout = FightSpellLayout.ForFight(state.Breed, state.CharacterLevel, session.AccountId);
            SpellChoices.RememberBar(layout.Bar.Where(slot => slot.Spell != FightProtocol.HechizoCuerpoACuerpo));
            bar = policy.ArrangeControlledBar(FightProtocol.HechizoCuerpoACuerpo,
                layout.WithWeapon, layout.Bar, layout.Spells);
            fighter = BuildPlayerFighter(fight);
        }

        fighter.IsReady = true;
        AssignAllyController(fighter, participant.ControllerId);
        fighter.HechizosDeInvocado = layout.Spells.ToList();
        if (!place(fighter)) return null;

        session.State.IsInFight = true;
        session.State.FightId = fight.FightId;
        try
        {
            if (session.MapId > 0)
                MapPresenceService.Live.RemoveAsync(SessionRegistry.OnMap(session.MapId), fighter.Id).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Program.LogDebug($"[Fight] Could not remove participant {fighter.Id} from the map: {ex.Message}");
        }

        // The controller can disconnect before settlement. The fighter still owns this session.
        _controlledCharacters.AddOrUpdate(fighter, new(session, layout, bar));
        return fighter;
    }

    /// <summary>Whether the spell is one a character played by another's client has from the fight itself, not from his sheet.</summary>
    /// <remarks>
    /// His list is made as he comes in, before the fight gives anything: a spell given to him (3405, or lent
    /// against a monster) was refused, and so was the dream's, which is of all its people.
    /// </remarks>
    private static bool GivenToThePlayed(Fighter played, int spell)
        => played.IsPlayedAlly && played.IsCharacter
           && (played.GrantedSpells.Any(given => given.Spell == spell) || DreamSpells.IsDreamSpell(spell));

    /// <summary>His spells and his bar, with what the fight gave him on the free slots, as his own client would have them.</summary>
    private static (IReadOnlyList<(int Spell, int Grade)> Spells, IReadOnlyList<(int Slot, int Spell)> Bar, bool WithWeapon)
        WithWhatTheFightGave(Fighter played, ControlledCharacter character)
    {
        var given = played.GrantedSpells.Where(g => character.Layout.Spells.All(own => own.Spell != g.Spell)).ToList();
        if (given.Count == 0) return (character.Layout.Spells, character.Slots, character.Layout.WithWeapon);
        var layout = new FightSpellLayout.Layout { WithWeapon = character.Layout.WithWeapon };
        layout.Spells.AddRange(character.Layout.Spells);
        layout.Bar.AddRange(character.Slots);
        foreach (var (spell, grade) in given) FightSpellLayout.AddOnFreeSlot(layout, spell, grade);
        return (layout.Spells, layout.Bar, layout.WithWeapon);
    }

    /// <summary>The session a fighter's bag is read from: a hero's own, else that of whoever is asking.</summary>
    private static GameSession BagSessionOf(Fighter fighter)
        => _controlledCharacters.TryGetValue(fighter, out var character) ? character.Session : SessionContext.Current;

    /// <summary>The domestication spell of the net he wears (<see cref="RideCapture.SpellOfEquippedNet"/>).</summary>
    private static int NetSpellOf(Fighter fighter)
    {
        using var context = SessionContext.Push(BagSessionOf(fighter));
        return RideCapture.SpellOfEquippedNet();
    }

    private static async Task CastNetAsync(FightInstance fight, Fighter caster, int spell, int cell)
    {
        var session = BagSessionOf(caster);
        using var context = SessionContext.Push(session);
        await RideCapture.CastAsync(session, fight, caster, spell, cell);
    }

    internal static Fighter SheetOf(GameSession session)
    {
        using (SessionContext.Push(session)) return SheetFromState();
    }

    private static GameSession? SessionToPay(Fighter fighter)
        => SessionRegistry.FindByCharacter(fighter.Id)
           ?? (_controlledCharacters.TryGetValue(fighter, out var participant) ? participant.Session : null);

    /// <summary>
    /// A hero's followed lineage earns his own winning share too. Settle it before the end screens,
    /// so the controller sees that hero's lineage on his row, not just the controller's progress.
    /// The rest of the hero's rewards and return position are still settled after the controllers.
    /// EndFightAsync's settlement claim guards both paths against a repeated confirmation.
    /// </summary>
    private static async Task SettleControlledLineagesAsync(FightInstance fight)
    {
        foreach (var fighter in fight.Azul.Concat(fight.Rojo))
        {
            if (!_controlledCharacters.TryGetValue(fighter, out var participant)
                || participant.Session.State.FightId != fight.FightId
                || SessionRegistry.FindByCharacter(fighter.Id) != null
                || !fight.HaGanado(fighter.Id)
                || RewardOf(fight, fighter.Id) is not { Xp: > 0 } reward)
                continue;

            using var context = SessionContext.Push(participant.Session);
            reward.Lineage = await LineageHandler.EarnAsync(participant.Session, reward.Xp);
        }
    }

    private static void SettleControlledParticipants(FightInstance fight)
    {
        foreach (var fighter in fight.Azul.Concat(fight.Rojo).ToList())
        {
            if (!_controlledCharacters.TryGetValue(fighter, out var participant)
                || participant.Session.State.FightId != fight.FightId
                || SessionRegistry.FindByCharacter(fighter.Id) != null)
                continue;

            var session = participant.Session;
            try
            {
                using var context = SessionContext.Push(session);
                var reward = RewardOf(fight, fighter.Id);
                if (reward != null)
                {
                    if (reward.Xp > 0) GiveControlledParticipantExperience(reward.Xp);
                    if (reward.Kamas > 0)
                    {
                        GameState.Kamas += reward.Kamas;
                        CharacterStatistics.Add(fighter.Id, CharacterStatistics.FightKamas, reward.Kamas);
                    }
                    if (reward.Loot.Count > 0)
                        EntregarBotin(GuildRaidManager.ForTheBag(fighter.Id, reward.Loot), out _, reward.Perfect);
                }
                AchievementWatcher.FightEnded(fight, fight.HaGanado(fighter.Id));
                ChallengeWatcher.RecordDoneFor(fight, fighter.Id);
                session.State.IsInFight = false;
                session.State.FightId = 0;
                bool won = fight.SigueVivo(fighter.TeamId);
                if (fight.Reglas.AvanzaDeSala && (won || DefeatCostsIn(fight)))
                    DungeonHandler.RecordFightProgress(fighter.Id, fight.RoleplayMapId, won);
                if (SessionRegistry.FindByCharacter(fighter.DrivenBy) is { } controller)
                {
                    session.State.MapId = fight.RoleplayMapId;
                    session.State.CellId = controller.State.CellId;
                }
                DatabaseManager.SaveCurrentCharacter();
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Fight] Participant {fighter.Id}'s settlement for #{fight.FightId} failed: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// The heroes who leave with their player before the fight ends: their sessions have no fight any
    /// more and stand where he stands, or they could not enter his next one.
    /// </summary>
    private static void ReleaseControlledParticipants(FightInstance fight, IEnumerable<Fighter> leaving)
    {
        foreach (var fighter in leaving)
        {
            if (!_controlledCharacters.TryGetValue(fighter, out var participant)
                || participant.Session.State.FightId != fight.FightId
                || SessionRegistry.FindByCharacter(fighter.Id) != null)
                continue;

            var session = participant.Session;
            using var context = SessionContext.Push(session);
            session.State.IsInFight = false;
            session.State.FightId = 0;
            if (SessionRegistry.FindByCharacter(fighter.DrivenBy) is { } controller)
            {
                session.State.MapId = fight.RoleplayMapId;
                session.State.CellId = controller.State.CellId;
            }
            DatabaseManager.SaveCurrentCharacter();
        }
    }

    private static void GiveControlledParticipantExperience(long xp)
    {
        GameState.Experience += xp;
        int newLevel = ExperienceTable.LevelForXp(GameState.Experience);
        if (newLevel <= GameState.CharacterLevel) return;
        int levelsWithPoints = Math.Max(0, Math.Min(newLevel, MaxLevelWithPoints) - Math.Min(GameState.CharacterLevel, MaxLevelWithPoints));
        GameState.CharacterRemainingPoints += levelsWithPoints * 5;
        GameState.CharacterLevel = newLevel;
    }
}
