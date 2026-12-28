using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Moving an item between the bag and a slot.
    ///
    ///   C  iuk { f1: how many, f2: item uid, f3: where it goes }
    ///   S  ivq { f1: item uid, f2: where it went }
    ///   S  lym { f1: 206 }        the same 206 in every capture
    ///   S  hie { f1: 2 }          likewise
    ///   S  hii { f1: 2 }          likewise
    ///   S  iun                    pods, because what is worn still weighs
    ///
    /// Positions come from the captures and from a session of the real client: 0 the amulet,
    /// 2 to 5 the rings and the belt, 6 the hat, 7 the cloak, 8 the pet or the mount, 9 to 14 the
    /// dofus, and 63 the bag, which is where an item goes when it is taken off.
    ///
    /// The dofus slots said "12 to 14" here and that was wrong: in
    /// «Equipables/equipar 6 dofus.pcapng» the six ivq answers carry f2 = 09 0a 0b 0c 0d 0e, so
    /// they are 9 to 14 -- six slots, not three. Measured in the same session: the weapon is 1
    /// (and 0x3f, the bag, when taken off), the hat 6, the two rings 2 and 4, and the dragoturkey 8.
    ///
    /// Each slot holds one thing: whatever was already worn returns to the bag before the new
    /// one goes in, joining a compatible stack when possible.
    ///
    /// Moving something updates the inventory and the older worn-item view. Combat and the owner
    /// characteristic sheet both read EquipmentItems through Equipment.BonusesOf, including sets.
    /// </summary>
    public static class EquipmentHandler
    {
        /// <summary>Where an item goes when it is taken off.</summary>
        public const int Bag = 63;

        private static Task MovedAsync(GameSession session, long uid, int position)
            => session.SendAsync(new Game.ObjectMovementEvent(checked((int)uid), position));

        private static async Task ReturnToBagAsync(GameSession session, Managers.Equipment.Item item, long exceptUid = 0)
        {
            var onto = Managers.Equipment.MergeIntoBag(session, item, exceptUid);
            if (onto != null)
            {
                await session.SendAsync(new Game.ObjectDeletedEvent(checked((int)item.Uid)));
                await session.SendAsync(InventoryMessages.StackRemaining(onto.Uid, onto.Quantity));
                return;
            }

            DatabaseManager.SaveItemPosition(item.Uid, Bag, session.CharacterId);
            Managers.Equipment.Move(session, item.Uid, Bag);
            Managers.Equipment.RememberWorn(session, item.Uid, Bag, item.Effects);
            await MovedAsync(session, item.Uid, Bag);
        }

        /// <summary>
        /// A legendary pet's food dropped on the worn pet: the pet rewritten (iuj, the item changed)
        /// and one of the food spent. False when the item is no such food, so it is moved as any
        /// other; true when it was, fed or not.
        /// </summary>
        private static async Task<bool> FeedLegendaryPetAsync(GameSession session, long uid)
        {
            var food = Managers.Equipment.ByUid(session, uid);
            var what = food == null ? null : Managers.LegendaryPets.FoodOf(food.Template);
            if (food == null || what == null) return false;

            var pet = Managers.Equipment.InSlot(session, Managers.LegendaryPets.PetSlot);
            string? why = Managers.LegendaryPets.WhyNotFeed(pet, what);
            if (why != null)
            {
                Console.WriteLine($"[Legendary pets] Item {uid} is not fed: {why}.");
                await MovedAsync(session, uid, food.Position);
                return true;
            }

            var fed = Managers.LegendaryPets.Fed(pet!.Effects, what);
            if (!DatabaseManager.UpdateCharacterItem(session.CharacterId, pet.Uid, pet.Quantity,
                                                     Managers.Forgemagic.Serialize(fed)))
                return true;
            pet.Effects.Clear();
            pet.Effects.AddRange(fed);
            Managers.Equipment.RememberWorn(session, pet.Uid, pet.Position, pet.Effects);

            await session.SendAsync(new Game.ObjectModifiedEvent(InventoryMessages.FromCatalogue.InventoryItem(pet)));
            await ItemUseHandler.SpendOneAsync(session, uid);
            Console.WriteLine($"[Legendary pets] {session.State.CharacterName}'s pet {pet.Uid} " +
                              (what.GivesStatus ? "is legendary now." : $"has the power of spell {what.Spell} now."));
            return true;
        }

        public static async Task MoveAsync(GameSession session, Game.ObjectSetPositionRequest request)
        {
            using var context = SessionContext.Push(session);

            // Position zero, not the bag. The amulet's slot IS zero, so proto3 leaves the field
            // out and the message arrives with nothing but the uid — which is exactly what the
            // client sends when you try to put an amulet on. Defaulting to the bag answered
            // "it went back in the bag" every time, and the amulet was the one piece of equipment
            // that could never be put on.
            var (_, uid, position) = request;
            if (uid == 0) return;

            // Nothing is put on or taken off once a fight has begun: only its placement lets the
            // gear change. The iuk was served at any moment, and the worn cache it rewrites is the
            // one the combat sheet reads.
            var state = session.State;
            if (state.IsInFight && FightHandler.FightOf(state.CharacterId) is { } fight
                && fight.State != Jondo.Unity.World.Fights.FightState.Placement)
            {
                Console.WriteLine($"[Equipment] {state.CharacterName} cannot move item {uid} in a fight under way.");
                if (Managers.Equipment.ByUid(session, uid) is { } stays)
                    await MovedAsync(session, uid, stays.Position);
                return;
            }

            // Food dropped on the worn pet: a legendary pet's status or its power (LegendaryPets).
            if (position == Managers.LegendaryPets.PetSlot && await FeedLegendaryPetAsync(session, uid)) return;

            await MoveItemAsync(session, uid, position);
        }

        /// <summary>
        /// One item to a slot or to the bag, with every frame that tells the client. Without
        /// <paramref name="sheet"/> the kub is left for the caller, which moves several and sends
        /// one at the end (a build put on, PresetHandler). False when the item could not go there.
        /// </summary>
        public static async Task<bool> MoveItemAsync(GameSession session, long uid, int position, bool sheet = true)
        {
            using var context = SessionContext.Push(session); // Item criteria and appearance still use the current character.
            var stream = session.Stream!;
            int experienceBonus = Managers.CombatExperience.BonusPercent(session.State);

            // A bound item (items/bound.json) neither comes off nor leaves its slot to another.
            if (Managers.BoundItems.Refuses(session, uid, position))
            {
                Console.WriteLine($"[Equipment] Item {uid} is not moved to {position}: a bound item is worn.");
                if (Managers.Equipment.ByUid(session, uid) is { } held) await MovedAsync(session, uid, held.Position);
                return false;
            }

            // WHAT CANNOT BE WORN IS NOT PUT ON. The server did not look at the item's level, so a
            // level 1 character equipped a level 110 weapon and kept its bonuses: the client draws it
            // grey and does not let it be dragged, but a tampered client sends the iuk anyway and here
            // it was accepted without asking.
            //
            // The level comes from the template's level field, which ALL 21,748 carry -- it does not
            // have to be guessed for any --. It is only checked when PUTTING ON: taking something to
            // the bag is always allowed, otherwise a character who lost levels could not undress.
            if (position != Bag)
            {
                var loSuyo = Managers.Equipment.ByUid(session, uid);
                // An item the character does not hold goes nowhere, and what that slot holds stays on:
                // the slot was emptied into the bag before the item was ever looked for.
                if (loSuyo == null)
                {
                    Console.WriteLine($"[Equipment] Item {uid} is not the character's. Nothing is moved.");
                    return false;
                }

                // A tax collector's piece is not the character's, though its slots share their
                // numbers: it goes back where it was.
                if (loSuyo != null && Managers.Equipment.IsTaxCollectorPiece(loSuyo.Template))
                {
                    Console.WriteLine($"[Equipment] Item {uid} is a tax collector's piece. It is not put on.");
                    await MovedAsync(session, uid, loSuyo.Position);
                    return false;
                }

                // A slot takes its own kind: the position is the client's number, and a ring on the
                // head or a resource on a finger counted on the sheet (Equipment.MayGoIn).
                if (loSuyo != null && !Managers.Equipment.MayGoIn(loSuyo.Template, position))
                {
                    Console.WriteLine($"[Equipment] Item {uid} (template {loSuyo.Template}) does not go in slot {position}. It is not put on.");
                    await MovedAsync(session, uid, loSuyo.Position);
                    return false;
                }

                // A set's piece is worn once: a second Gelano does not go on the other finger while
                // the first is on one. A ring of no set can be worn twice (732). The slot it goes to
                // does not count -- what is there comes off --, nor the item itself, moved between rings.
                // A dofus or a trophy is worn once too, set or not.
                if (loSuyo != null && (Managers.ItemSets.SetsOf(loSuyo.Template).Count > 0 || Managers.Equipment.IsDofus(loSuyo.Template))
                    && Managers.Equipment.All(session).Any(i => i.Uid != uid && i.Template == loSuyo.Template
                                                       && i.Position != position && Managers.Equipment.IsWorn(i.Position)))
                {
                    Console.WriteLine($"[Equipment] Item {uid} is a set's piece or a dofus already worn. It is not put on twice.");
                    await MovedAsync(session, uid, loSuyo.Position);
                    return false;
                }

                int pide = loSuyo != null ? DatabaseManager.ItemLevelRequirement(loSuyo.Template) : 0;

                if (pide > session.State.CharacterLevel)
                {
                    Console.WriteLine($"[Equipment] Item {uid} needs level {pide} and the character " +
                                      $"has {session.State.CharacterLevel}. It is not put on.");

                    await session.SendAsync(Managers.InfoMessages.Error(Managers.InfoMessages.LevelTooLow));

                    // And it is put back where it was, otherwise the client leaves it drawn in the new slot
                    // until something refreshes its inventory.
                    await MovedAsync(session, uid, loSuyo!.Position);
                    return false;
                }

                // Nor what its criterion does not allow: the game masters' pieces («PX=3|PX=5»),
                // an alignment's («Ps=1&Pa>20»), a class's («PG=3»), one sex's («PS=0»). Only the
                // level was asked, so a level 5 player wore the Anillote del Maestro Jambo, +300 to
                // every characteristic, as soon as the random loot dropped it. He is told why, as
                // when he uses an item he may not (ItemCriteria.RefusalOf), and it goes back.
                if (loSuyo != null && !await ItemUseHandler.CriterionHoldsAsync(session, loSuyo))
                {
                    await MovedAsync(session, uid, loSuyo.Position);
                    return false;
                }
            }

            // One of a stack: a slot holds one, and the iuk asks for one (its f1). Moving the stack
            // put both rings of a pair of Gelano on the same finger. One is taken off the stack as an
            // item of its own -- the stack's new count, the new item in the bag -- and that one goes on.
            if (position != Bag && Managers.Equipment.ByUid(session, uid) is { Quantity: > 1 } stack)
            {
                var one = Managers.Equipment.SplitOne(session, stack);
                if (one == null) return false;
                await session.SendAsync(InventoryMessages.StackRemaining(stack.Uid, stack.Quantity));
                await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                    InventoryMessages.FromCatalogue.InventoryItem(one)));
                Console.WriteLine($"[Equipment] One of stack {stack.Uid} ({stack.Quantity} left) becomes {one.Uid}.");
                uid = one.Uid;
            }

            // The replacement must not receive the old item's units: it is about to leave the bag.
            var evictedUids = new System.Collections.Generic.List<long>();
            foreach (var evicted in Managers.Equipment.Occupants(session, position, uid))
            {
                evictedUids.Add(evicted.Uid);
                await ReturnToBagAsync(session, evicted, uid);

                Console.WriteLine($"[Equipment] Slot {position} was held by {evicted.Uid}; " +
                                  "to the bag.");
            }

            // The item may well not be ours: the inventory the client is showing is still the one
            // replayed from the capture, and those uids are not in our database. The move is
            // answered either way, which is what the real server does, and it is written down when
            // it is an item we actually hold.
            var moved = Managers.Equipment.ByUid(session, uid);
            bool known;
            if (position == Bag && moved != null)
            {
                await ReturnToBagAsync(session, moved);
                known = true;
            }
            else
            {
                string? wornEffects = null;
                if (Managers.Equipment.IsWorn(position) && moved != null &&
                    moved.Effects.Any(e => e.Effect == Managers.Forgemagic.PoolEffect))
                    wornEffects = Managers.Forgemagic.Serialize(moved.Effects.Where(e => e.Effect != Managers.Forgemagic.PoolEffect));
                bool stored = DatabaseManager.SaveItemPosition(uid, position, session.CharacterId, wornEffects);
                if (wornEffects != null && stored)
                    moved!.Effects.RemoveAll(e => e.Effect == Managers.Forgemagic.PoolEffect);
                known = Managers.Equipment.Move(session, uid, position);

                // Without making it depend on `known`, and that matters. Managers.Equipment.LoadFrom
                // swallows its own exception, so if that read fails Items stays empty while the cache DID
                // fill when the character was chosen, which reads by another road. From then on `known`
                // would be false on every iuk and the player could take off all his clothes and keep
                // fighting with the stats on until logging out.
                Managers.Equipment.RememberWorn(session, uid, position, moved?.Effects);

                await MovedAsync(session, uid, position);
            }

            await WardrobeStateService.RefreshSelectionsAsync(session);

            await InventoryMessages.WeighAsync(session);

            // And the look, which is what makes the character get on the mount without having to
            // reload the map. It is two messages and both are needed: the jsn redraws the figure on
            // the map and the lxc updates the one on the sheet. In the capture they come in this
            // order, between the three above and the weight.
            var character = DatabaseManager.GetCharacterById(session.CharacterId);
            if (character != null)
            {
                // And whoever shares his map sees it too: they went on seeing him with the hat he
                // had just taken off until they changed map themselves.
                await MapPresenceService.Live.RefreshAsync(session, character, includeMap: !session.State.IsInFight);

                await session.SendAsync(WardrobeMessages.LookChanged(session, character));
            }

            // And the sets the item belongs to (iwd): the pieces now worn and the bonus for that
            // many. The real server sends it on every equip and unequip -- set 150 «Set del
            // intrépido» growing piece by piece in the tutorial capture, its effects as {11 effect,
            // 4 value} --, and the guided tutorial's «Equipa a tu personaje» is only validated by the
            // client (idw) once it has seen the whole set worn.
            // A Dofus or a tool worn gives its attitude (effect 10): the client lists it once the server owns it.
            if (moved != null && position != Bag)
            {
                var dofusEffects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(moved.Template));
                foreach (var attitude in dofusEffects.Where(e => e.EffectId == AttitudeItemHandler.ScrollEffect))
                {
                    bool learnt = await Managers.Emotes.LearnAsync(session, attitude.DiceNum);
                    Console.WriteLine($"[Attitudes] Worn item {moved.Template} gives attitude {attitude.DiceNum} (new: {learnt}).");
                }
            }
            if (moved != null)
            {
                var worn = Managers.Equipment.WornTemplates(session);
                foreach (int setId in Managers.ItemSets.SetsOf(moved.Template))
                {
                    var (pieces, bonus) = Managers.ItemSets.Standing(setId, worn);
                    // A spell a set gives (1175) goes as a dofus's own does, on the die (ItemSets.AsItemEffect).
                    await session.SendAsync(new Game.SetUpdateEvent(bonus.Select(b =>
                        b.Effect == Managers.SpellEffects.EfectoQueRegalaHechizo
                            ? Network.ItemEffectMessages.FromCatalogue.Effect(Managers.ItemSets.AsItemEffect(b.Effect, b.Value))
                            : new Game.ObjectEffect(b.Effect, new Game.ObjectEffectCaseValueInt(checked((int)b.Value))))
                        .OfType<Game.ObjectEffect>().ToArray(), setId, pieces.ToArray()));
                }
            }

            // And the sheet, because what the item gives goes with it. Without this the numbers
            // only caught up on the next entry into the world.
            if (known && sheet)
            {
                await CharacteristicsMessages.Live.SendAsync(session);
                // Put on or taken off while placing for a fight, the fight starts with it.
                await FightHandler.RefreshPlacementSheetAsync(stream);
            }
            // An experience multiplier (2967) put on or taken off changes the hox's bonus.
            await ExperienceLimitHandler.BonusChangedAsync(session, experienceBonus);

            Console.WriteLine($"[Equipment] Item {uid} -> position {position}"
                              + (position == Bag ? " (taken off)." : ".")
                              + (known ? "" : " Not one of ours; the sheet is left alone."));
            ActivityJournal.Current.Write("equipment.moved",
                session.AccountId, session.CharacterId,
                new { uid, position, known, evicted = evictedUids });
            return known;
        }
    }
}
