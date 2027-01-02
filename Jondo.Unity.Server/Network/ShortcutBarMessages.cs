using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal interface IShortcutBarBackend
{
    IReadOnlyList<int>? MutationSpells(GameSession session);
    IReadOnlyList<(int Slot, int Spell)> SpellLayout(GameSession session);
    void RememberBar(GameSession session, IReadOnlyList<(int Slot, int Spell)> slots);
    IReadOnlyList<Shortcut> GeneralBar(long characterId);
}

/// <summary>Full semantic shortcut snapshots, shared by entry, level-ups and preset application.</summary>
internal sealed class ShortcutBarMessages(IShortcutBarBackend backend)
{
    internal static ShortcutBarMessages Live { get; } = new(new LiveBackend());

    internal ShortcutBarContentEvent SpellBar(GameSession session)
    {
        using var context = SessionContext.Push(session);
        if (backend.MutationSpells(session) is { } mutation)
            return new(mutation.Select((spell, slot) => Spell(slot, spell)).ToArray(), ShortcutBar.Spell);

        var layout = backend.SpellLayout(session).ToArray();
        backend.RememberBar(session, layout);
        return new(layout.Select(entry => Spell(entry.Slot, entry.Spell)).ToArray(), ShortcutBar.Spell);
    }

    internal ShortcutBarContentEvent GeneralBar(GameSession session)
        => new(backend.GeneralBar(session.CharacterId).ToArray(), ShortcutBar.General);

    internal (ShortcutBarContentEvent Spell, ShortcutBarContentEvent General) Snapshot(GameSession session)
        => (SpellBar(session), GeneralBar(session));

    internal Task SendSpellAsync(GameSession session) => session.SendAsync(SpellBar(session));

    internal static Shortcut Spell(int slot, int spell)
        => new(slot, new ShortcutCaseShortcutSpell(new(spell)));

    private sealed class LiveBackend : IShortcutBarBackend
    {
        public IReadOnlyList<int>? MutationSpells(GameSession session)
            => Handlers.FightHandler.SpellsAsMonster(session)?.Select(cast => cast.Spell).ToArray()
               ?? (Mutations.Current(session) is { } mutation ? Mutations.SpellsOf(mutation).Select(entry => entry.Spell).ToArray() : null);

        public IReadOnlyList<(int Slot, int Spell)> SpellLayout(GameSession session)
            => FightSpellLayout.Current(session).Bar;

        public void RememberBar(GameSession session, IReadOnlyList<(int Slot, int Spell)> slots)
            => SpellChoices.RememberBar(session.State, slots);

        public IReadOnlyList<Shortcut> GeneralBar(long characterId)
        {
            ItemShortcuts.Reconcile(characterId);
            return ItemShortcuts.Of(characterId).Values.ToArray();
        }
    }
}
