using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The items that leave something on the character for a while: the candies, the dragobones and
    /// pills, the elixirs, the Trool fair's potion.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two families. The ones that set an alteration carry 2892 with it as its first number, and 2893
    /// to take one away: the Trool potion sets 624 and 625, and the real server answers its use with an
    /// lzs for each, the ium, the kub and the iun (<see cref="AlterationHandler"/>). The others give an
    /// item, 193 or 209 «Gana x#2 #3»: a candy gives its boost food, which goes to the boost food's
    /// slot (<see cref="BonusSlots"/>), a bag of candies gives candies, which go to the bag.
    /// </para>
    /// <para>
    /// The candy rule, the server owner's: their effects are free of any bound, but two never add up.
    /// A candy's effect takes the place of whatever another candy left, a boost food or a «Golosina»
    /// alteration. Eating the same one again is not allowed by its own criterion -- «PO!1723», not
    /// holding the boost food it gives; «HA!586», not having the alteration --, which is what makes
    /// sense of the replacing: without it, those criteria would ask for nothing a full slot did not.
    /// </para>
    /// <para>
    /// A mutation given goes through <see cref="MutationHandler"/>; a curse, a roleplay buff or a
    /// follower that changes the look draws the character again (<see cref="SlotLookHandler"/>). A
    /// boost food that lasts minutes instead of fights -- the perlequines' «Sabor de perlequín», 60 --
    /// is placed with the moment it ends and goes on the clock (AlterationHandler.TickAsync). Not
    /// handled, and logged: anything mixed with other effects.
    /// </para>
    /// </remarks>
    public static class BonusItemHandler
    {
        public const int GainAlteration = 2892;
        public const int LoseAlteration = 2893;

        /// <summary>«Gana x#2 #3» with the item in its first number.</summary>
        public const int GainItem = 193;

        /// <summary>«Gana x#2 #3» with the count in the second and the item in the third.</summary>
        public const int GainItems = 209;

        /// <summary>Effects that say something of the item and do nothing on use.</summary>
        private static readonly HashSet<int> Markers = new() { 981, 983, 2818 };

        /// <summary>
        /// Effects with no text that only go with a quest item's use, beside what it gives: 350 names
        /// NPCs (the precious ore shard of «La luz al final de las alcantarillas» names Temerius and
        /// the «Haz de luz», 6626), 630 a line said as it is used (<see cref="SayAsync"/>), 3003 nothing
        /// at all (the reducer 31493 of quest 2520 carries it beside the look it gives). Nothing for
        /// the server to keep.
        /// </summary>
        private static readonly HashSet<int> Shown = new() { 350, SaysLine, 3003 };

        /// <summary>
        /// The line an item says when it is used: an information message (type 0) with its id in the
        /// value, the same ones the interactives say (InteractiveMessages). The Third Eye of «The End...
        /// or the Beginning» answers «La visión de una tumba encantada…» (20408, 1021), the precious ore
        /// shard that its beam draws the kitten (1437).
        /// </summary>
        internal const int SaysLine = 630;

        /// <summary>What the item says in the chat as it is used, if it says anything.</summary>
        internal static async Task SayAsync(GameSession session, IReadOnlyList<DatabaseManager.ItemEffectData> effects)
        {
            foreach (var said in effects.Where(e => e.EffectId == SaysLine && e.Value > 0))
                await session.SendAsync(InfoMessages.Message(said.Value));
        }

        /// <summary>
        /// The item used up (192), with the item in its first number. Naming the item itself, it is
        /// what spending it already does: the shard gone as the next one comes.
        /// </summary>
        internal const int UsedUp = 192;

        /// <summary>
        /// «Subir/Bajar de una montura»: the potions that change the look, the Trool fair's «Pócima
        /// astromágica de bworky» (13351) among them, carry it beside what they give. A rider gets off first.
        /// </summary>
        private const int Dismounts = 949;

        /// <summary>
        /// Whether an item sets or takes alterations, and nothing else. <paramref name="own"/> is the
        /// item's own template: an idol of the Turquoise Dofus's blessings -- «Ídolo de Viti chamuscado»,
        /// 28444 -- sets its alteration (238) and also carries a «Gana x1» of itself, which is the item
        /// kept (<see cref="KeepsItself"/>), and its 1175, the idol's spell, whose only line is a marker
        /// (effect 666) and whose description is what the fight under it is like. Neither is anything
        /// else to do.
        /// </summary>
        internal static bool GivesAlterations(IReadOnlyList<DatabaseManager.ItemEffectData> effects, int own = 0)
            => DragonTransformations.IsPotion(own, effects)
               || effects.Any(e => e.EffectId is GainAlteration or LoseAlteration)
               && effects.All(e => e.EffectId is GainAlteration or LoseAlteration || Markers.Contains(e.EffectId)
                                   || (e.EffectId == Alterations.FightSpell && effects.Any(g => g.EffectId == GainAlteration))
                                   // An explicit 192 naming the stone itself is spent by SetAlterationsAsync.
                                   || (own != 0 && e.EffectId == UsedUp && e.DiceNum == own && e.DiceSide <= 1)
                                   || GivesBack(e, own) || AlongsideAlteration(e));

        /// <summary>
        /// What a quest item that sets an alteration may carry beside it: the objective it validates
        /// (effect 30), a number of the client's own (<see cref="Shown"/>) and a map staging (2192). The
        /// flux switch of Dofzzbz's laboratory (31559) sets its alteration, validates the objective
        /// after the one its criterion asks for, gives itself back and shakes the map.
        /// </summary>
        private static bool AlongsideAlteration(DatabaseManager.ItemEffectData effect)
            => effect.EffectId is ItemUseHandler.QuestObjectiveEffect or Staging || Shown.Contains(effect.EffectId);

        /// <summary>A map staging (2192): only something for the eye, which the client plays in fights.</summary>
        private const int Staging = 2192;

        /// <summary>
        /// Whether using the item leaves it where it was: one «Gana x1» of the item itself. The idols are
        /// not lost on use -- «vous ne perdez pas l'idole tant que la quête n'est pas finie», and a fight
        /// lost is fought again with the same idol --; spending one and giving one back is keeping it.
        /// </summary>
        internal static bool KeepsItself(IReadOnlyList<DatabaseManager.ItemEffectData> effects, int own)
            => own != 0 && effects.Any(e => GivesBack(e, own));

        private static bool GivesBack(DatabaseManager.ItemEffectData effect, int own)
            => own != 0 && Math.Max(1, effect.DiceSide) == 1
               && ((effect.EffectId == GainItems && effect.Value == own) || (effect.EffectId == GainItem && effect.DiceNum == own));

        /// <summary>
        /// RECONSTRUCTED_SERVER_BEHAVIOR: native quest 2477 dialogue 51819 assumes
        /// the previously forged amulet is still held. Its exact native signature gives
        /// alteration 82 and pickaxe 27619; neither effect returns 27618. Keep its original
        /// stack only for that signature, without changing its criterion or pickaxe grant.
        /// This retention is inferred from narrative continuity, not an extracted item flag.
        /// </summary>
        internal static bool KeepsNascheriteAmulet(int own, IReadOnlyList<DatabaseManager.ItemEffectData> effects)
            => own == 27618 && effects.Count == 2
               && effects.Any(e => e.EffectId == GainAlteration && e.DiceNum == 82 && e.DiceSide == 0 && e.Value == 0)
               && effects.Any(e => e.EffectId == GainItem && e.DiceNum == 27619 && e.DiceSide == 0 && e.Value == 0);

        /// <summary>
        /// The items an item gives and how many of each, or null when it does anything else besides.
        /// <paramref name="own"/> is the item's own template, for a 192 that uses it up. An alteration set
        /// or taken beside the items (2892, 2893) is done on use too (<see cref="GiveItemsAsync"/>): a
        /// sidekick's relic -- «Relique de Ténèbre», 9544, «This relic contains the signal and ceremonial
        /// weapon of the sidekick of the same name» -- gives its signal (27579) and its ceremonial weapon
        /// (28217) and sets its marker alteration (152, «[!] Ténèbre (Marqueur)»).
        /// </summary>
        internal static List<(int Template, int Quantity)>? GivenItems(IReadOnlyList<DatabaseManager.ItemEffectData> effects,
                                                                     int own = 0)
        {
            if (!effects.Any(e => e.EffectId is GainItem or GainItems)) return null;
            var given = new List<(int, int)>();
            foreach (var effect in effects)
            {
                if (Markers.Contains(effect.EffectId) || Shown.Contains(effect.EffectId)) continue;
                // Storm-hunter fairy: the visual effect accompanies the actual quest item grant.
                if (own == 29010 && effect.EffectId == 237 && effect.DiceSide == 28523) continue;
                if (effect.EffectId == UsedUp && own != 0 && effect.DiceNum == own) continue;
                if (effect.EffectId is Dismounts or GainAlteration or LoseAlteration) continue;
                if (effect.EffectId is not (GainItem or GainItems)) return null;
                int template = effect.EffectId == GainItem ? effect.DiceNum : effect.Value;
                if (template > 0) given.Add((template, Math.Max(1, effect.DiceSide)));
            }
            return given;
        }

        /// <summary>
        /// What using an item spends besides itself, and how many of each: the items its 192 effects
        /// name. The alchemical compost of «Le creuset de Mériana» (20371) names there the very tree it
        /// makes (20167, up to 20173: seven numbers, one per branch, that the client's data no longer
        /// uses); what it plants is what its criterion asks to be carried, «PO>20166,6», the seven
        /// evergreen branches.
        /// </summary>
        internal static List<(int Template, int Quantity)> Spent(IReadOnlyList<DatabaseManager.ItemEffectData> effects,
                                                                 int own, string? criterion)
        {
            var spent = new List<(int, int)>();
            foreach (var effect in effects)
            {
                if (effect.EffectId != UsedUp || effect.DiceNum <= 0 || effect.DiceNum == own) continue;
                bool made = effects.Any(e => (e.EffectId == GainItems && e.Value == effect.DiceNum)
                                             || (e.EffectId == GainItem && e.DiceNum == effect.DiceNum));
                if (!made)
                {
                    spent.Add((effect.DiceNum, 1));
                    continue;
                }
                foreach (Match asked in CarriedMoreThan.Matches(criterion ?? ""))
                    spent.Add((int.Parse(asked.Groups[1].Value, CultureInfo.InvariantCulture),
                               int.Parse(asked.Groups[2].Value, CultureInfo.InvariantCulture) + 1));
            }
            return spent;
        }

        /// <summary>«PO>item,n»: more than n of an item carried.</summary>
        private static readonly Regex CarriedMoreThan = new(@"PO>(\d+),(\d+)", RegexOptions.CultureInvariant);

        /// <summary>
        /// What a box draws when it draws into the bonus slots, or null for any other item: the
        /// eidolonic veils of Dofzzbz (31584) open into one of the three Bzzulky eidolons, roleplay
        /// buffs that change the look, and get the rider off as the look-changing potions do. Such a
        /// draw goes where a given eidolon goes, with the item's criterion checked first.
        /// </summary>
        internal static List<(int Template, int Quantity)>? DrawnToSlots(IReadOnlyList<DatabaseManager.ItemEffectData> effects,
                                                                       int own, Random? dice = null)
        {
            if (!effects.Any(e => e.EffectId == LootBoxes.OpensIntoEffect)) return null;
            if (!effects.All(e => e.EffectId is LootBoxes.OpensIntoEffect or Dismounts || Markers.Contains(e.EffectId)
                                  || Shown.Contains(e.EffectId)))
                return null;
            if (LootBoxes.BoxOf(own) is not { } box) return null;
            if (!box.Group.Items.Any(i => BonusSlots.IsSlotType(DatabaseManager.GetItemTemplateType(i.ItemId)))) return null;
            return LootBoxes.Open(box.Group, box.Draws, dice ?? Random.Shared);
        }

        /// <summary>Such an item used: false when the item is no such thing, or one this server does not place.</summary>
        public static async Task<bool> TryUseAsync(GameSession session, Equipment.Item item)
        {
            using var context = SessionContext.Push(session);
            var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item.Template));
            if (GivesAlterations(effects, item.Template))
                return await SetAlterationsAsync(session, item, effects, KeepsItself(effects, item.Template));

            var spent = Spent(effects, item.Template, DatabaseManager.GetItemTemplateCriterion(item.Template));
            var given = GivenItems(spent.Count == 0 ? effects : effects.Where(e => e.EffectId != UsedUp).ToList(), item.Template)
                        ?? DrawnToSlots(effects, item.Template);
            // One whose gift the client's catalogue leaves out: the Perle d'Âme (ItemGains).
            if (effects.Count == 0 && ItemGains.Of(item.Template) is { } gain) given = new() { gain };
            if (given == null || given.Count == 0) return false;
            // One that only gives itself back is looked at and kept: the Third Eye's visions.
            if (spent.Count == 0 && KeepsItself(effects, item.Template) && given.All(g => g.Template == item.Template))
            {
                if (session.State.IsInFight || session.State.FightId != 0) return true;
                if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;
                await SayAsync(session, effects);
                await Quests.OnItemUsedAsync(session, item.Template);
                return true;
            }
            foreach (var (template, quantity) in spent)
            {
                if (Equipment.HowMany(session, template) >= quantity) continue;
                Console.WriteLine($"[Items] Using item {item.Template} needs {quantity} x {template}.");
                return true;
            }
            foreach (var (template, _) in given)
            {
                string? why = WhyNotPlaced(template);
                if (why == null) continue;
                Console.WriteLine($"[Items] Using item {item.Template} is not handled: item {template} {why}.");
                return false;
            }
            return await GiveItemsAsync(session, item, given, spent);
        }

        /// <summary>
        /// Why an item given cannot go where it belongs, or null when it can: a bonus slot this server
        /// does not place.
        /// </summary>
        private static string? WhyNotPlaced(int template)
        {
            int type = DatabaseManager.GetItemTemplateType(template);
            if (!BonusSlots.IsSlotType(type)) return null;
            if (BonusSlots.SlotsFor(type).Count == 0) return $"goes to a bonus slot that changes the look (type {type})";
            if (!DatabaseManager.TryGetItemTemplateEffects(template, out _)) return "is not in the data";
            return null;
        }

        /// <summary>
        /// The alterations set and taken: lzs for each, then the item spent -- not when it
        /// <paramref name="kept"/> itself --, the kub and the weight.
        /// </summary>
        private static async Task<bool> SetAlterationsAsync(GameSession session, Equipment.Item item,
                                                            IReadOnlyList<DatabaseManager.ItemEffectData> effects,
                                                            bool kept = false)
        {
            var me = session.State;
            if (me.IsInFight || me.FightId != 0) return true;
            if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;

            var gains = effects.Where(e => e.EffectId == GainAlteration).Select(e => e.DiceNum)
                               .Where(id => AlterationCatalogue.Of(id) != null).ToList();
            var losses = effects.Where(e => e.EffectId == LoseAlteration).Select(e => e.DiceNum).ToList();
            if (await BlessingRefusedAsync(session, item, Array.Empty<int>(), gains)) return true;

            bool dragon = DragonTransformations.IsPotion(item.Template, effects);
            if (dragon)
            {
                if (gains.Count != 1 || DragonTransformations.Look(gains[0]) == null) return true;
                int current = DragonTransformations.Current(session.CharacterId);
                if (current == gains[0]) return true;
                await GetOffAsync(session);
                if (current != 0) await AlterationHandler.LoseAsync(session, current);
            }
            if (gains.Any(AlterationCatalogue.IsCandy)) await AlterationHandler.DropCandyEffectsAsync(session);
            foreach (int alteration in losses) await AlterationHandler.LoseAsync(session, alteration);
            foreach (int alteration in gains) await AlterationHandler.GainAsync(session, alteration);

            if (!kept && !await ItemUseHandler.SpendOneAsync(session, item.Uid, weigh: false)) return true;
            if (dragon) await SlotLookHandler.RedrawAsync(session);
            await CharacteristicsMessages.Live.SendAsync(session);
            await InventoryMessages.WeighAsync(session);

            // And the objective it validates, with the alteration already in place for it.
            var objectives = effects.Where(e => e.EffectId == ItemUseHandler.QuestObjectiveEffect && e.Value > 0)
                                    .Select(e => (int)e.Value).ToList();
            if (objectives.Count > 0) await ItemUseHandler.TickQuestObjectivesAsync(session, objectives);
            // Or the one a binding ties to using it: the Élixir des Trépasseurs has no effect 30.
            await SayAsync(session, effects);
            await Quests.OnItemUsedAsync(session, item.Template);
            await CriterionActors.RefreshAlterationsAsync(session, gains.Concat(losses).Distinct().ToArray());

            Console.WriteLine($"[Items] {me.CharacterName} uses {item.Template}: alteration(s) " +
                              string.Join(", ", gains) + (losses.Count > 0 ? $", lost {string.Join(", ", losses)}" : "") + ".");
            return true;
        }

        /// <summary>
        /// The items given: a boost food or a blessing to its slot, anything else to the bag with its
        /// «Has conseguido» line; the item spent first, then the alterations it sets or takes beside them
        /// (a sidekick relic's marker), the kub when a slot was filled, the weight.
        /// </summary>
        internal static async Task<bool> GiveItemsAsync(GameSession session, Equipment.Item item,
                                                       IReadOnlyList<(int Template, int Quantity)> given,
                                                       IReadOnlyList<(int Template, int Quantity)> spent)
        {
            var me = session.State;
            var stream = session.Stream!;
            if (me.IsInFight || me.FightId != 0) return true;
            if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;

            var own = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item.Template));
            var gains = own.Where(e => e.EffectId == GainAlteration).Select(e => e.DiceNum)
                           .Where(id => AlterationCatalogue.Of(id) != null).ToList();
            var losses = own.Where(e => e.EffectId == LoseAlteration).Select(e => e.DiceNum).ToList();

            var typed = given.Select(g => (g.Template, g.Quantity, Type: DatabaseManager.GetItemTemplateType(g.Template)))
                             .ToList();
            if (await BlessingRefusedAsync(session, item, typed.Select(g => g.Type), gains)) return true;
            if (KeepsNascheriteAmulet(item.Template, own))
            {
                // Spending used to verify ownership too. A stale or missing UID must
                // not grant an alteration or another quest tool when the item is kept.
                var held = Equipment.ByUid(session, item.Uid);
                if (held == null || held.Template != item.Template || held.Quantity <= 0) return true;
            }
            else if (!await ItemUseHandler.SpendOneAsync(session, item.Uid, weigh: false)) return true;
            foreach (var (template, quantity) in spent)
                if (await Equipment.TakeAsync(session, template, quantity))
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, quantity, template));
            if (typed.Any(g => g.Type == BonusSlots.BoostFoodType) || gains.Any(AlterationCatalogue.IsCandy))
                await AlterationHandler.DropCandyEffectsAsync(session);
            if (own.Any(e => e.EffectId == Dismounts))
                await GetOffAsync(session);
            foreach (int alteration in losses) await AlterationHandler.LoseAsync(session, alteration);
            foreach (int alteration in gains) await AlterationHandler.GainAsync(session, alteration);

            bool placed = false, redraw = false;
            foreach (var (template, quantity, type) in typed)
            {
                if (type == BonusSlots.MutationType)
                {
                    await MutationHandler.GiveAsync(stream, template);
                    continue;
                }
                var slots = BonusSlots.SlotsFor(type);
                if (slots.Count > 0)
                {
                    var put = await PlaceAsync(session, template, slots);
                    if (put != null) placed = true;
                    if (put != null && SlotLooks.ChangesTheLook(put.Effects)) redraw = true;
                    continue;
                }
                if (!await WorkshopHandler.GiveAsync(stream, template, quantity)) continue;
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, quantity, template));
            }

            if (placed || gains.Count > 0 || losses.Count > 0)
                await CharacteristicsMessages.Live.SendAsync(session);
            await InventoryMessages.WeighAsync(session);
            if (redraw) await SlotLookHandler.RedrawAsync(session);
            await SayAsync(session, own);

            Console.WriteLine($"[Items] {me.CharacterName} uses {item.Template}: " +
                              string.Join(", ", typed.Select(g => $"{g.Quantity} x {g.Template}"))
                              + (gains.Count > 0 ? $", alteration(s) {string.Join(", ", gains)}" : "")
                              + (losses.Count > 0 ? $", lost {string.Join(", ", losses)}" : "") + ".");
            return true;
        }

        /// <summary>
        /// The bonus slots' items a fight dropped, once the character is back on a map: a mutation
        /// through <see cref="MutationHandler"/> -- "right after the map change", as the orbalantir's
        /// arrives --, a curse or a blessing to its slot with its «Has conseguido» line, and one of a
        /// type this server does not place to the bag. Nothing while he is still fighting.
        /// </summary>
        public static async Task PlacePendingAsync(NetworkStream stream)
        {
            var me = SessionContext.State;
            if (me.PendingSlotItems.Count == 0 || me.IsInFight || me.FightId != 0) return;
            var pending = me.PendingSlotItems.ToList();
            me.PendingSlotItems.Clear();

            bool placed = false, redraw = false;
            foreach (int template in pending)
            {
                int type = DatabaseManager.GetItemTemplateType(template);
                if (type == BonusSlots.MutationType)
                {
                    await MutationHandler.GiveAsync(stream, template);
                    continue;
                }
                var slots = BonusSlots.SlotsFor(type);
                var put = slots.Count > 0 ? await PlaceAsync(SessionContext.Current, template, slots) : null;
                if (put == null)
                {
                    if (!await WorkshopHandler.GiveAsync(stream, template, 1)) continue;
                }
                else
                {
                    placed = true;
                    if (SlotLooks.ChangesTheLook(put.Effects)) redraw = true;
                }
                await SessionContext.Current.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, template));
            }

            if (placed) await CharacteristicsMessages.Live.SendAsync(SessionContext.Current);
            await ItemUseHandler.WeighAsync(stream);
            if (redraw) await SlotLookHandler.RedrawAsync(SessionContext.Current);
            // The map was drawn before the item arrived: Razarbok stood there to be caught again
            // beside the one the fight had just caught («Un remedio draconiano», 1786).
            await CriterionActors.RefreshAsync(SessionContext.Current, pending.ToHashSet());
            Console.WriteLine($"[Items] {me.CharacterName}: the fight's {string.Join(", ", pending)} to their slots.");
        }

        /// <summary>
        /// An item put in its bonus slot, with its fights as left, total, total: the first free one of
        /// its slots, or the one whose item has the fewest fights left. Told with an iua into the slot,
        /// as the orbalantir's mutation arrives.
        /// </summary>
        internal static async Task<Equipment.Item?> PlaceAsync(GameSession session, int template, IReadOnlyList<int> slots)
        {
            if (!DatabaseManager.TryGetItemTemplateEffects(template, out string json)) return null;

            int slot = slots.FirstOrDefault(s => Equipment.InSlot(session, s) == null, -1);
            if (slot < 0)
            {
                var weakest = Equipment.All(session).Where(i => slots.Contains(i.Position))
                                           .OrderBy(i => FightsLeftOf(i)).First();
                slot = weakest.Position;
                await AlterationHandler.RemoveSlotItemAsync(session, weakest);
            }

            var created = Equipment.Create(session, template, 1, BonusSlots.Fresh(Equipment.ParseEffects(json)));
            if (created == null) return null;
            DatabaseManager.SaveItemPosition(created.Uid, slot, session.CharacterId);
            Equipment.Move(session, created.Uid, slot);
            Equipment.RememberWorn(session, created.Uid, slot, created.Effects);
            SlotLooks.Current(session);

            await session.SendAsync(new Jondo.Unity.Protocol.Game.ObjectAddedEvent(Jondo.Unity.Protocol.Game.ObjectOrigin.OriginUndefined,
                InventoryMessages.FromCatalogue.InventoryItem(created, session.State.Language)));
            return created;
        }

        /// <summary>
        /// One blessing at a time (<see cref="BlessingRule"/>): «Vous possédez un objet incompatible.»
        /// and the item kept, when what it gives is a blessing and another is held.
        /// </summary>
        private static async Task<bool> BlessingRefusedAsync(GameSession session, Equipment.Item item,
                                                             IEnumerable<int> givenTypes, IEnumerable<int> gains)
        {
            if (!BlessingRule.Refuses(item.Template, givenTypes, gains)) return false;
            await session.SendAsync(InfoMessages.Error(InfoMessages.IncompatibleItemHeld));
            Console.WriteLine($"[Items] {SessionContext.State.CharacterName} cannot use item {item.Template}: " +
                              "another blessing is held.");
            return true;
        }

        private static long FightsLeftOf(Equipment.Item item)
            => item.Effects.Where(e => e.Effect == AlterationCatalogue.FightsLeft).Select(e => e.Value).DefaultIfEmpty(0).Max();

        /// <summary>The mount ridden, back to the bag: what «Subir/Bajar de una montura» asks of a rider.</summary>
        private static async Task GetOffAsync(GameSession session)
        {
            var ridden = Equipment.All(session).FirstOrDefault(i => i.Position == Mounts.Slot && Mounts.Of(i.Template) != null);
            if (ridden == null) return;
            await EquipmentHandler.MoveItemAsync(session, ridden.Uid, Equipment.Bag);
        }
    }
}
