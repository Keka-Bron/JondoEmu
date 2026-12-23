using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// A Beliade's lineages (client 3.8): which he follows, picking another, and what a won fight
    /// gives the one he follows. What they are is <see cref="Lineages"/>'.
    /// </summary>
    /// <remarks>
    /// "Il est possible de changer de lignée hors combat ou en phase de placement" (Dofus pour les
    /// noobs): the client's Linajes tab asks, and in a fight already started it is refused.
    /// </remarks>
    internal static class LineageHandler
    {
        internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request, int uid)
        {
            if (request is not LineageSelectRequest select) return false;
            if (!GameEntryDispatch.IsAllowed(session, request)) return true;
            using var actor = SessionContext.Push(session);
            var state = session.State;
            var fight = FightHandler.FightOf(state.CharacterId);
            var before = Lineages.For(state.CharacterId, state.Breed);
            if (before == null || !SpellHandler.MayChangeVariants(state.IsInFight, fight?.State)
                || !Lineages.Follow(state.CharacterId, state.Breed, select.LineageId))
            {
                await session.SendAsync(new LineageSelectResponse(LineageSelectResult.Unknown1), uid);
                return true;
            }
            var now = Lineages.For(state.CharacterId, state.Breed);
            await session.SendAsync(new LineageSelectResponse(LineageSelectResult.Success), uid);
            await ChangedAsync(session, before, now);
            await Quests.OnLineageChosenAsync(session);
            System.Console.WriteLine($"[Lineages] {state.CharacterName} follows {now.Current.Name} (level {now.Level}).");
            return true;
        }

        /// <summary>The lineages, for the entry into the world and after any change.</summary>
        internal static CharacterLineagesEvent Snapshot(long characterId, int breed)
        {
            var his = Lineages.For(characterId, breed);
            if (his == null) return null;
            return new CharacterLineagesEvent(Lineages.OfBreed(breed).ToDictionary(lineage => lineage.Id, lineage =>
                new CharacterLineage(his.ExperienceOf(lineage.Id), null, lineage.LevelAt(his.ExperienceOf(lineage.Id)))),
                his.Current.Id);
        }

        /// <summary>
        /// What following another lineage, or another level of it, changes: its spell on the bar where the
        /// one before sat, the dragon beside him, and in a fight still placing the belaura he starts with.
        /// </summary>
        private static async Task ChangedAsync(GameSession session, Lineages.Progress before, Lineages.Progress now)
        {
            var state = session.State;
            if (Snapshot(state.CharacterId, state.Breed) is { } lineages) await session.SendAsync(lineages);
            if (before.Current.Id != now.Current.Id || before.Level != now.Level)
            {
                PutOnTheBar(Lineages.CastableAt(before.Current, before.Level), Lineages.CastableAt(now.Current, now.Level));
                if (FightHandler.FightOf(state.CharacterId)?.Buscar(state.CharacterId) is { } fighter)
                {
                    foreach (var (spell, _) in Lineages.StartingAt(before.Current, before.Level)) fighter.Buffs.QuitarActitud(spell);
                    foreach (var (spell, grade) in Lineages.StartingAt(now.Current, now.Level)) fighter.Buffs.PonerActitud(spell, grade);
                }
                await SpellHandler.SendSpellsAndBarAsync(session);
                await FightHandler.RefreshPlayerSpellBarAsync(session);
            }
            if (before.Current.Id != now.Current.Id && !state.IsInFight) await MutationHandler.LookChangedAsync(session);
        }

        /// <summary>The new lineage's spell where the old one's was, or on the first free slot of a saved bar.</summary>
        private static void PutOnTheBar(IReadOnlyList<(int Spell, int Grade)> leaving, IReadOnlyList<(int Spell, int Grade)> coming)
        {
            var slots = leaving.SelectMany(one => SpellChoices.SlotsHolding(one.Spell)).OrderBy(slot => slot).ToList();
            foreach (var slot in slots) SpellChoices.RemoveFromBar(slot);
            foreach (var (spell, _) in coming)
            {
                if (SpellChoices.SlotsHolding(spell).Count > 0) continue;
                if (slots.Count > 0)
                {
                    SpellChoices.PutInBar(slots[0], spell);
                    slots.RemoveAt(0);
                }
                else SpellChoices.PlaceOnAFreeSlot(spell);
            }
        }

        /// <summary>
        /// The experience of a won fight for the lineage he follows, as his own: told, and its level
        /// shown when it goes up.
        /// </summary>
        /// <returns>What goes on his row of the fight's result, or null.</returns>
        internal static async Task<FightLineageExperienceData> EarnAsync(GameSession session, long experience)
        {
            var state = session.State;
            var before = Lineages.For(state.CharacterId, state.Breed);
            if (before == null || Lineages.Earn(state.CharacterId, state.Breed, experience) is not { } earned) return null;
            var now = Lineages.For(state.CharacterId, state.Breed);
            if (earned.After != earned.Before)
                await session.SendAsync(new CharacterLineageExperienceEvent(earned.After, new Dictionary<int, int>(), now.Level));
            if (now.Level != before.Level) await ChangedAsync(session, before, now);
            return new FightLineageExperienceData(earned.Lineage.Id, now.Level, earned.Before, earned.After);
        }
    }
}
