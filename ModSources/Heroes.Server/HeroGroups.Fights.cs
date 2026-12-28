using Jondo.Unity.ServerMods;

namespace Heroes.Server;

internal sealed partial class HeroGroups : IFightParticipantPolicy
{
    public IReadOnlyList<ControlledFightParticipant> SelectOpeningParticipants(long openerId, int places)
        => MembersOf(openerId).Where(hero => !hero.Session.IsInFight && JoinsFights(hero.CharacterId)
                && (_settings.FollowMaps || hero.Session.Position.MapId == hero.Owner.Position.MapId)).Take(places)
            .Select(hero => new ControlledFightParticipant(hero.Session, hero.ControllerId)).ToArray();

    public ControlledFightParticipant? FindParticipant(long characterId)
        => Find(characterId) is { } hero ? new(hero.Session, hero.ControllerId) : null;

    public bool ShouldPassTurn(long characterId) => Find(characterId)?.AutoPass == true;

    public IReadOnlyList<(int Slot, int Spell)> ArrangeControlledBar(int weaponSpell, bool withWeapon,
        IReadOnlyList<(int Slot, int Spell)> bar, IReadOnlyList<(int Spell, int Grade)> spells)
        => KeepSavedSlots(weaponSpell, withWeapon, bar, spells);

    /// <summary>
    /// A hero's bar as he saved it: each shortcut on its own slot, as his own client draws it out
    /// of a fight. Only what he can cast and has on no slot -- the weapon, a spell he took off
    /// the bar -- goes after his last shortcut, since his controller cannot open his spell book
    /// to drag it back.
    /// </summary>
    /// <remarks>
    /// The client places the shortcuts of any fighter's jyy by their slot number (fhw::bfha hands
    /// the f7 list to ky::nxm, which fills its list up to each shortcut's slot), so a saved slot
    /// travels as it is. They used to be packed from slot 0 with the weapon first: a hero whose
    /// spells sat on slots 3, 4 and 7 fought with them on 1, 2 and 3.
    /// </remarks>
    internal static List<(int Slot, int Spell)> KeepSavedSlots(int weaponSpell, bool withWeapon,
        IReadOnlyList<(int Slot, int Spell)> bar, IReadOnlyList<(int Spell, int Grade)> spells)
    {
        var castable = spells.Select(spell => spell.Spell).ToHashSet();
        if (withWeapon) castable.Add(weaponSpell);

        var arranged = new List<(int Slot, int Spell)>();
        var taken = new HashSet<int>();
        foreach (var (slot, spell) in bar.OrderBy(entry => entry.Slot))
            if (slot >= 0 && castable.Contains(spell) && taken.Add(slot)) arranged.Add((slot, spell));

        int next = arranged.Count == 0 ? 0 : arranged[^1].Slot + 1;
        var missing = new List<int>();
        if (withWeapon) missing.Add(weaponSpell);
        missing.AddRange(spells.Select(spell => spell.Spell));
        foreach (int spell in missing)
            if (!arranged.Any(entry => entry.Spell == spell)) arranged.Add((next++, spell));
        return arranged;
    }

    public IReadOnlyList<(long Giver, long Recipient)> SelectLootRecipients(IReadOnlyList<long> winners)
    {
        NotePurses(winners);
        NoteParticipatingKamas(winners);
        var groups = winners.GroupBy(id => Find(id)?.ControllerId ?? id);
        var recipients = new List<(long Giver, long Recipient)>();
        foreach (var group in groups)
        {
            long recipient = _settings.LootMode switch
            {
                "Leader" => group.Key,
                "Individual" => 0,
                _ => LootTo(group.Key)
            };
            if (recipient == 0 || !winners.Contains(recipient)) continue;
            foreach (long winner in group)
                if (winner != recipient) recipients.Add((winner, recipient));
        }
        return recipients;
    }

    public async Task RestoreFollowerPresenceAsync(ICharacterSession controller)
    {
        await ShareWinningsAsync(controller);
        await TransferKamasAsync(controller);
        Regroup(controller);
        if (_settings.HealAfterFight)
            foreach (var hero in Of(controller.CharacterId))
                if (!hero.Session.IsInFight) Jondo.Unity.Server.Managers.RestingLife.Clear(hero.CharacterId);
        await MasterMovedAsync(controller, 0);
    }
}
