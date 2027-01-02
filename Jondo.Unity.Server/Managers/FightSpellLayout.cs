using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The single source of truth for the player's combat spell list and shortcuts. Both the
    /// placement message (jvn) and the live combat bar (jyy) must carry the same variant choices.
    /// </summary>
    public static class FightSpellLayout
    {
        public const int SlotCount = 40;

        public sealed class Layout
        {
            public List<(int Spell, int Grade)> Spells { get; } = new();
            public List<(int Slot, int Spell)> Bar { get; } = new();

            /// <summary>Whether the bar carries the weapon's entry: not for a monster one fights as.</summary>
            public bool WithWeapon { get; init; } = true;

            /// <summary>
            /// Whether these are a monster's he fights as, not his: they go as a summon's do (type 6, in every
            /// recorded fight of the kind). Sent as his own, the client has no place left for his when it ends.
            /// </summary>
            public bool AsMonster { get; init; }
        }

        /// <summary>
        /// The in-fight bar, with the administration spells if the account is one.
        /// </summary>
        /// <remarks>
        /// It goes apart from the list outside the fight: they are two different messages -- the hms of entering
        /// the world and the jyy of the fight's start -- and adding the spell only to the first leaves it visible
        /// on the walking panel and missing exactly where it is needed.
        /// </remarks>
        public static Layout Current(GameSession session) => CurrentForBreed(session, session.State.Breed);

        private static Layout CurrentForBreed(GameSession session, int breed)
        {
            var state = session.State;
            int level = state.CharacterLevel;
            // A bar never written is filled whole; one the player emptied stays empty. Asked before
            // PlaceNewlyUnlocked, which writes the bar's level.
            bool neverWritten = state.SpellBar.Count == 0 && state.SpellBarLevel == 0;

            // What a level-up unlocked goes on the saved bar before it is drawn.
            SpellChoices.PlaceNewlyUnlocked(session, breed, level);

            var knownSpells = new List<SpellTable.KnownSpell>(
                SpellTable.KnownFor(breed, level, state.ChosenSpells,
                                    LearnedSpells.For(session.CharacterId, session.AccountId)));

            // And the spell the lineage a Beliade follows gives at its level.
            foreach (var (spell, grade) in Lineages.CastableBy(session.CharacterId, breed))
                knownSpells.Add(new SpellTable.KnownSpell(-spell, spell, grade));

            if (AdminSpells.Para(session.AccountId))
            {
                foreach (var (spell, grade) in AdminSpells.Granted)
                    knownSpells.Add(new SpellTable.KnownSpell(spell, spell, grade));
            }

            return Build(knownSpells, state.SpellBar, neverWritten);
        }

        /// <summary>
        /// The bar of the fight: <see cref="Current"/>, and the spell the net of the combat
        /// consumables' slot gives for it (RideCapture), on the first free slot.
        /// </summary>
        public static Layout ForFight(GameSession session) => ForFight(session, session.State.Breed);

        internal static Layout ForFight(GameSession session, int breed)
        {
            long me = session.CharacterId;
            int level = session.State.CharacterLevel;
            // A piece of Belladona's chess plays its move and the blessing, nothing else (GuildRaidEfedra).
            if (GuildRaidEfedra.SpellsFor(me) is { } chess)
                return Build(chess.Select(s => new SpellTable.KnownSpell(s.Spell, s.Spell, s.Grade)).ToList(), new Dictionary<int, int>());

            // A character fighting as a monster casts its spells and what the fight gave him, one
            // per slot, with no class spell and no weapon (FightIncarnation).
            var fight = Handlers.FightHandler.FightOf(me);
            var fighter = fight?.Buscar(me);
            if (fighter != null && fighter.IncarnatedMonster != 0)
            {
                var asMonster = new Layout { WithWeapon = false, AsMonster = true };
                foreach (var (spell, grade) in Handlers.FightHandler.IncarnationCasts(fighter))
                {
                    if (asMonster.Spells.Any(s => s.Spell == spell)) continue;
                    asMonster.Bar.Add((asMonster.Spells.Count, spell));
                    asMonster.Spells.Add((spell, grade));
                }
                return asMonster;
            }

            if (OsatopiaDeck.Active && OsatopiaDeck.Team(session) is { Length: > 0 } team)
            {
                var altered = OsatopiaDeck.Layout(team, level);
                foreach (var skill in OsatopiaTrainers.Bar(breed,level))
                    AddOnFreeSlot(altered,skill.Spell,skill.Grade);
                if (OsatopiaSeason.WornTreat(session) is { } treat)
                    AddOnFreeSlot(altered,treat.Spell,1);
                return altered;
            }

            var layout = CurrentForBreed(session, breed);
            if (Handlers.FightHandler.TempleFight(fight))
                AddOnFreeSlot(layout, Handlers.FightHandler.WithdrawSpell, 1);
            if (OsatopiaDeck.Active && OsatopiaSeason.WornTreat(session) is { } food)
                AddOnFreeSlot(layout,food.Spell,1);
            int net = RideCapture.SpellOfEquippedNet(session);
            if (net != 0 && !layout.Spells.Any(s => s.Spell == net)) AddOnFreeSlot(layout, net, 1);

            // And what a worn item lends (ItemLentSpells): the Atrapapesadillas' own spell.
            foreach (var (lent, lentGrade) in ItemLentSpells.OfWornItems(session))
                if (!layout.Spells.Any(s => s.Spell == lent)) AddOnFreeSlot(layout, lent, lentGrade);

            // And the worn legendary pet's power (LegendaryPets).
            var (power, powerGrade) = LegendaryPets.PowerOfWornPet(session);
            if (power != 0 && !layout.Spells.Any(s => s.Spell == power)) AddOnFreeSlot(layout, power, powerGrade);

            // And what the fight gave him (3405): the Princesa's Encantamiento Floral.
            foreach (var (spell, grade) in fighter?.GrantedSpells ?? new List<(int, int)>())
                if (!layout.Spells.Any(s => s.Spell == spell)) AddOnFreeSlot(layout, spell, grade);
            return layout;
        }

        // The native client shows twelve shortcuts per page. A full saved bar ends
        // four slots into page four. Fight-only loans can use the rest of that page
        // without replacing a saved shortcut or increasing the saved bar limit.
        internal static void AddOnFreeSlot(Layout layout, int spell, int grade)
        {
            const int fightSlots = 4 * 12;
            layout.Spells.Add((spell, grade));
            var taken = layout.Bar.Select(b => b.Slot).ToHashSet();
            int slot = Enumerable.Range(1, fightSlots - 1).FirstOrDefault(s => !taken.Contains(s));
            if (slot > 0) layout.Bar.Add((slot, spell));
        }

        /// <summary>
        /// Keeps valid saved shortcuts, drops spells lost after a level or variant change, and
        /// reserves one slot for close combat (spell 0).
        /// </summary>
        /// <remarks>
        /// Auto-filling every known spell into free slots only runs when the player has no saved
        /// bar yet. Once they have touched it (including removing a spell), putting those spells
        /// back would undo the remove on the next <c>itg</c> / fight bar rebuild.
        /// </remarks>
        /// <param name="seed">
        /// Whether to fill the free slots with the known spells. By default, when nothing is saved;
        /// <see cref="Current"/> says it only for a bar never written, so that one the player
        /// emptied -- the bar's «vaciar» (iuz), or slot by slot -- is not filled again.
        /// </param>
        public static Layout Build(IEnumerable<SpellTable.KnownSpell> known,
                                   IReadOnlyDictionary<int, int> savedBar, bool? seed = null)
        {
            var layout = new Layout();
            var available = new HashSet<int> { Network.FightProtocol.Weapon };
            foreach (var spell in known)
            {
                layout.Spells.Add((spell.SpellId, spell.Grade));
                available.Add(spell.SpellId);
            }

            var occupiedSlots = new HashSet<int>();
            var placedSpells = new HashSet<int>();
            foreach (var saved in savedBar)
            {
                if (saved.Key < 0 || saved.Key >= SlotCount || !available.Contains(saved.Value))
                    continue;

                layout.Bar.Add((saved.Key, saved.Value));
                occupiedSlots.Add(saved.Key);
                placedSpells.Add(saved.Value);
            }

            // First session only: seed free slots with known spells and place weapon attack.
            if (seed ?? (savedBar == null || savedBar.Count == 0))
            {
                if (!placedSpells.Contains(Network.FightProtocol.Weapon))
                {
                    int weaponSlot = 0;
                    while (occupiedSlots.Contains(weaponSlot)) weaponSlot++;
                    layout.Bar.Add((weaponSlot, Network.FightProtocol.Weapon));
                    occupiedSlots.Add(weaponSlot);
                    placedSpells.Add(Network.FightProtocol.Weapon);
                }

                int next = 1;
                foreach (var spell in layout.Spells)
                {
                    if (placedSpells.Contains(spell.Spell)) continue;
                    while (next < SlotCount && occupiedSlots.Contains(next)) next++;
                    if (next >= SlotCount) break;

                    layout.Bar.Add((next, spell.Spell));
                    occupiedSlots.Add(next);
                    placedSpells.Add(spell.Spell);
                    next++;
                }
            }

            layout.Bar.Sort((left, right) => left.Slot.CompareTo(right.Slot));
            return layout;
        }
    }
}
