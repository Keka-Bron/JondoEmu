using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The items that take whoever uses them somewhere: the recall potion, the city, class and
    /// quest potions, the home potion and the anklas.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Measured in the captures that use one: «utilizar pocima de recuerdo», «utilizar pocima
    /// otomai», «pocima de meriana», «utilizar pocima de hogar» and the anklas of Anutropía and
    /// Sramvil. A potion that goes to a map answers the iuu with the map change (jru, lqu) and then
    /// spends itself (ivj or ium, iun); the client asks for the map (jrh) and gets it as from any
    /// other teleport.
    /// </para>
    /// <para>
    /// By effect: 600 the save point; 826 and 1155 a map reference of the client's data (189 is
    /// Bonta, 282 Brakmar); 830 at 5 one's own house and at 1 the guild's, entered with the house's
    /// jqw; 3008 a choice of destinations, which only spends the ankla once one is chosen; 4054 the
    /// guild hall. Not yet: the items that also do something else -- start a quest, give an item --,
    /// left to whoever does that.
    /// </para>
    /// </remarks>
    public static class TravelItemHandler
    {
        public const int RecallEffect = 600;
        public const int MapReferenceEffect = 826;
        public const int OtherMapReferenceEffect = 1155;
        public const int HouseEffect = 830;
        public const int ChoiceEffect = 3008;

        /// <summary>«Pócima de recibidor de gremio» (32472): into one's guild's hall.</summary>
        public const int GuildHallEffect = 4054;

        /// <summary>Effect 830's value for one's own house; 1 is the guild's.</summary>
        public const int OwnHouse = 5;
        public const int GuildHouse = 1;

        /// <summary>
        /// Effects that say something of the item and do nothing on use: 981 bound to the character,
        /// 983 exchangeable, 2818 no cooperative crafting, 630 a line said on use. They do not make a
        /// potion more than a potion.
        /// </summary>
        private static readonly HashSet<int> Markers = new() { 981, 983, 2818, BonusItemHandler.SaysLine };

        /// <summary>
        /// The travel an item makes, if it is a travel item and nothing else: its travel effect, or
        /// null.
        /// </summary>
        /// <remarks><paramref name="groupOf"/>: the drop groups' reader, <see cref="LootBoxes.GroupOf"/> unless a test gives one.</remarks>
        internal static DatabaseManager.ItemEffectData TravelOf(IReadOnlyList<DatabaseManager.ItemEffectData> effects,
            int template = 0, Func<int, LootBoxes.Group> groupOf = null)
        {
            var travel = effects.FirstOrDefault(e => e.EffectId is RecallEffect or MapReferenceEffect
                or OtherMapReferenceEffect or ChoiceEffect or GuildHallEffect
                || (e.EffectId == HouseEffect && e.Value is OwnHouse or GuildHouse));
            if (travel == null) return null;
            bool directTravel = travel.EffectId is MapReferenceEffect or OtherMapReferenceEffect;
            // Croquette Kipu (17650) names itself in effect 192. GoAsync already spends
            // one on landing. A cost in another item or a mixed exchange needs its own handler.
            if (directTravel && template > 0 && effects.Count == 2 &&
                effects.Any(e => e.EffectId == BonusItemHandler.UsedUp && e.DiceNum == template &&
                                 e.DiceSide == 0 && e.Value == 0))
                return travel;
            return effects.All(e => ReferenceEquals(e, travel) || Markers.Contains(e.EffectId)
                || (template == 21488 && directTravel && travel.Value == 349 &&
                    e.EffectId == RecoveryItemHandler.EnergyEffect && e.DiceNum == 1)
                || (directTravel && GivesItselfBack(e, template, groupOf))) ? travel : null;
        }

        private static bool ReturnsSingleItem(DatabaseManager.ItemEffectData effect, int template) =>
            template > 0 && effect.EffectId == BonusItemHandler.GainItems && effect.Value == template && effect.DiceSide == 1;

        /// <summary>
        /// Whether an effect hands the item itself back, one of it: a «Gana x1» of it (209), or a box
        /// (222) whose drop group holds only the item, one, always given. The Ocarina de las olas
        /// (35014, client 3.8) carries beside its 826 to the statues of the Source (map reference 828)
        /// a 222 of group 579, whose one entry is 35014 itself at weight -1: it is played again, not
        /// spent, and the box is not to be opened on top of the journey.
        /// </summary>
        internal static bool GivesItselfBack(DatabaseManager.ItemEffectData effect, int template,
            Func<int, LootBoxes.Group> groupOf = null)
        {
            if (ReturnsSingleItem(effect, template)) return true;
            if (template <= 0 || effect.EffectId != LootBoxes.OpensIntoEffect) return false;
            var group = (groupOf ?? LootBoxes.GroupOf)(effect.Value);
            if (group is not { GivesAll: true } || group.Items.Count != 1) return false;
            var only = group.Items[0];
            return only.ItemId == template && Math.Max(1, only.MinQuantity) == 1 && only.MaxQuantity <= 1;
        }

        /// <summary>
        /// A travel item used: false when the item is no such thing, so the caller tries the rest.
        /// </summary>
        public static async Task<bool> TryUseAsync(GameSession session, Equipment.Item item)
        {
            var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item.Template));
            var clock = effects.FirstOrDefault(e => TimeClocks.StepOf(e.EffectId) != 0);
            if (clock != null)
            {
                await TimeTravelAsync(session, item, TimeClocks.StepOf(clock.EffectId));
                return true;
            }

            // The native skis have scripted effect 999. Their use criteria name the allowed
            // Frigost subareas and exclude each ski's own destination map.
            long skiDestination = item.Template switch
            {
                11994 => 54167842, // Frigostian transport
                11995 => 54176049, // Royalmouth
                11996 => 54165815, // Royal Mastogob
                11997 => 54171950, // Northern entrance to the village
                _ => 0,
            };
            if (skiDestination != 0)
            {
                var skier = session.State;
                if (!skier.IsInFight && skier.FightId == 0
                    && await ItemUseHandler.CriterionHoldsAsync(session, item))
                    await GoAsync(session, item.Uid, skiDestination, -1);
                return true;
            }
            var travel = TravelOf(effects, item.Template);
            if (travel == null) return false;

            var me = session.State;
            if (me.IsInFight || me.FightId != 0) return true;
            if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;
            await BonusItemHandler.SayAsync(session, effects);

            switch (travel.EffectId)
            {
                case RecallEffect:
                {
                    var (map, cell) = FightHandler.SavePointOf(me.CharacterId, session.MapId);
                    await GoAsync(session, item.Uid, map, cell);
                    break;
                }
                case MapReferenceEffect:
                case OtherMapReferenceEffect:
                    // The key of a dungeon without a door takes you into its first room and starts the
                    // run there (the Gelatinous Dimension's Multygely).
                    if (!TravelData.TryMapReference(travel.Value, out long mapId, out int cellId))
                        Console.WriteLine($"[Travel] Item {item.Template}: map reference {travel.Value} is not in the data.");
                    else if (DungeonManager.KeyedInto(item.Template, mapId) is { } dungeon)
                        await DungeonHandler.EnterByItemAsync(session, dungeon, item.Uid, cellId);
                    else
                        await GoAsync(session, item.Uid, mapId, cellId,
                            consume: !effects.Any(e => GivesItselfBack(e, item.Template)), usedItem: item.Template);
                    break;
                case HouseEffect:
                    await HomeAsync(session, item, guildHouse: travel.Value == GuildHouse);
                    break;
                case ChoiceEffect:
                    await ProposeAsync(session, item, travel.Value);
                    break;
                case GuildHallEffect:
                    await GuildHallAsync(session, item);
                    break;
            }
            return true;
        }

        /// <summary>
        /// The guild hall potion: into one's guild's hall, its Function Room by the street door's
        /// way in, as the home potion goes home -- the use (hpp, hpq), then the potion spent once
        /// there. Without a guild hall it is refused.
        /// </summary>
        private static async Task GuildHallAsync(GameSession session, Equipment.Item item)
        {
            var me = session.State;
            var guild = GuildStore.GuildOf(me.CharacterId);
            var choice = guild == null ? null : GuildHalls.ChoiceOf(guild.Id);
            if (choice == null || GuildHalls.ById(choice.HallId) == null)
            {
                await RefuseAsync(session);
                Console.WriteLine($"[Travel] {me.CharacterName} has no guild hall to go to.");
                return;
            }
            if (await ConquestHandler.HoldsInAsync(session, ConquestHandler.NoTeleportInAWar)) return;

            await SendDelayedUseAsync(session, item);
            if (await GuildHallHandler.GoToOwnHallAsync(session))
                await ItemUseHandler.SpendOneAsync(session, item.Uid);
        }

        /// <summary>
        /// To a map, and the item spent once there: the capture's order, the jru first and the ivj
        /// after. Nothing is spent when the map change does not happen (a prisoner, a closed raid floor,
        /// a map the client does not have).
        /// </summary>
        private static async Task GoAsync(GameSession session, long itemUid, long mapId, int cellId, bool consume = true, int usedItem = 0)
        {
            long from = session.MapId;
            int landed = await TeleportHandler.ToMapAsync(session, mapId, cellId);
            if (landed < 0) return;
            if (consume) await ItemUseHandler.SpendOneAsync(session, itemUid);
            // Ankama beer returns to the cafeteria and restores one energy on arrival.
            if (consume && usedItem == 21488)
            {
                Energy.Set(session.CharacterId, Energy.Of(session.CharacterId) + 1);
                await CharacteristicsMessages.Live.SendAsync(session);
            }
            // Quest keys with a map reference (e.g. the prison on the Atoll)
            // go through this handler before ordinary quest items. Notify only
            // once the destination has accepted the move.
            if (usedItem > 0) await Quests.OnItemUsedAsync(session, usedItem);
            Console.WriteLine($"[Travel] {session.State.CharacterName}: {from} -> {mapId}, cell {landed}.");
        }

        /// <summary>
        /// A Xelorium watch: the same place one era forward or back (<see cref="TimeClocks"/>), on
        /// the cell the holder stands on, and the watch kept for the next jump. Where it leads
        /// nowhere it is refused.
        /// </summary>
        private static async Task TimeTravelAsync(GameSession session, Equipment.Item item, int step)
        {
            var me = session.State;
            if (me.IsInFight || me.FightId != 0) return;
            if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return;

            long to = TimeClocks.Destination(MapManager.GetMapInfo(me.MapId), step, MapManager.Maps.Values);
            if (to == 0)
            {
                await RefuseAsync(session);
                return;
            }
            long from = me.MapId;
            int landed = await TeleportHandler.ToMapAsync(session, to, me.CellId);
            if (landed >= 0)
                Console.WriteLine($"[Travel] {me.CharacterName}: watch {item.Template} {from} -> {to}, cell {landed}.");
        }

        // ─── Home ───────────────────────────────────────────────────────────────

        /// <summary>
        /// Both home potions announce use, spend the item, then enter the selected copy. A guild
        /// house must be shared with the actor's guild and allow teleportation.
        /// </summary>
        private static async Task HomeAsync(GameSession session, Equipment.Item item, bool guildHouse)
        {
            IEnumerable<HouseStore.House> candidates = !guildHouse ? HouseStore.OwnedBy(session.AccountId)
                : GuildStore.GuildOf(session.CharacterId) is { } guild ? HouseStore.SharedWith(guild.Id) : [];
            foreach (var house in candidates)
            {
                if (guildHouse && (house.GuildRights & HouseStore.GuildRights.Teleport) == 0) continue;
                if (!Houses.TryGetDoor(house.MapId, house.ElementId, out var door) || door.InteriorMapId == 0
                    || MapManager.GetMapInfo(door.InteriorMapId) == null) continue;
                if (Jail.HoldNotice(session) is { } notice)
                {
                    await session.SendAsync(InfoMessages.Notice(notice));
                    return;
                }
                if (await ConquestHandler.HoldsInAsync(session, ConquestHandler.NoTeleportInAWar)) return;
                await SendDelayedUseAsync(session, item);
                if (await ItemUseHandler.SpendOneAsync(session, item.Uid))
                    await HouseHandler.GoHomeAsync(session, HouseHandler.StreetDoorOf(house, door), house.Instance);
                return;
            }
            await RefuseAsync(session);
            Console.WriteLine($"[Travel] {session.State.CharacterName} has no eligible house to travel to.");
        }

        private static Task RefuseAsync(GameSession session) => session.SendAsync(new Protocol.Game.TextInformationEvent(
            Protocol.Game.TextInformationType.TextInformationError, InfoMessages.RequirementsNotMet, []));

        private static async Task SendDelayedUseAsync(GameSession session, Equipment.Item item)
        {
            await session.SendAsync(new Game.DelayedActionEvent(session.CharacterId, Game.DelayedActionType.ObjectUse,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), item.Template));
            await session.SendAsync(new Game.DelayedActionFinishedEvent(session.CharacterId));
        }

        // ─── The anklas' choice ─────────────────────────────────────────────────

        /// <summary>
        /// An ankla: its choice of destinations (kss). Nothing is spent until one is chosen.
        /// </summary>
        private static async Task ProposeAsync(GameSession session, Equipment.Item item, int choiceId)
        {
            var choice = TravelData.ChoiceOf(choiceId);
            if (choice == null || choice.Options.Count == 0)
            {
                Console.WriteLine($"[Travel] Item {item.Template}: choice {choiceId} is not in the data.");
                return;
            }
            if (MercenaryRewards.IsChest(item.Template))
            {
                choice = MercenaryRewards.Offer(item.Template, item.Uid, item.Quantity, choice);
                if (choice == null) return;
                session.State.MercenaryOffer = choice;
            }
            session.State.ItemChoice = (item.Uid, choice.Id);
            await session.SendAsync(ChoiceMessages.Offer(choice));
        }

        /// <summary>
        /// The option chosen (kso { f1: its place }): to its map reference, the ankla spent there;
        /// «No teletransportarse» keeps it. A kso with no choice pending is let go.
        /// </summary>
        internal static async Task ChooseAsync(GameSession session, Game.ChoiceAnswerRequest answer)
        {
            var me = session.State;
            var pending = me.ItemChoice;
            if (pending == null) return;

            bool chest = pending.Value.ChoiceId is >= 99 and <= 109;
            var choice = chest ? me.MercenaryOffer : TravelData.ChoiceOf(pending.Value.ChoiceId);
            if (choice == null || ChoiceMessages.Position(choice, answer) is not int place) return;
            me.ItemChoice = null;
            var option = choice.Options[place];
            if (chest)
            {
                me.MercenaryOffer = null;
                if (me.IsInFight || !me.EquipmentItems.TryGetValue(pending.Value.ItemUid, out var box) ||
                    box.Template != pending.Value.ChoiceId + 34185 || box.Quantity <= 0 ||
                    !MercenaryRewards.Resource(option, out int gid) || Forgemagic.TemplateOf(gid) == null) return;
                using var scope = SessionContext.Push(session);
                if (!await ItemUseHandler.SpendOneAsync(session, box.Uid)) return;
                if (await WorkshopHandler.GiveAsync(session.Stream, gid, 1))
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, gid));
                else await WorkshopHandler.GiveAsync(session.Stream, box.Template, 1);
                return;
            }
            if (option.RewardType != TravelData.GoToMapReference) return;

            if (!me.EquipmentItems.TryGetValue(pending.Value.ItemUid, out var item) || item.Quantity <= 0) return;
            if (!int.TryParse(option.RewardValue, out int reference) ||
                !TravelData.TryMapReference(reference, out long mapId, out int cellId))
            {
                Console.WriteLine($"[Travel] Choice {choice.Id}, option {option.Id}: no map reference «{option.RewardValue}».");
                return;
            }
            await GoAsync(session, pending.Value.ItemUid, mapId, cellId);
        }
    }
}
