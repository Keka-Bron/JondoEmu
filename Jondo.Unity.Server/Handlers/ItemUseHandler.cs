using System;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Using an item from the bag: a double click.
    ///
    ///   client  iuu { f3: uid }
    ///
    /// It was answered by nothing, whatever the item. What is handled here is the box, the item
    /// whose effect 222 says "¿Qué hay ahí dentro?" (<see cref="LootBoxes"/>): one box is spent
    /// and what it gives goes into the bag, each with its chat line. The answer has the shape of
    /// the captures' item uses ("utilizar pocima de recuerdo"): the spent stack's new total
    /// (ivj) -- or its leaving (ium) when it was the last --, then the bag's weight (iun); and
    /// each item that arrives, as the gathering and the shops hand them over, with "Has
    /// conseguido {0} '$item{1}'" (info 21).
    ///
    /// The travel items (<see cref="TravelItemHandler"/>), the ones that give back life or energy
    /// (<see cref="RecoveryItemHandler"/>), the characteristic scrolls (<see cref="ScrollItemHandler"/>),
    /// the books (<see cref="ReadingItemHandler"/>), the attitudes (<see cref="AttitudeItemHandler"/>)
    /// the experience scrolls (<see cref="ExperienceItemHandler"/>), the candies, dragobones and
    /// elixirs (<see cref="BonusItemHandler"/>) and the spell scrolls (<see cref="SpellItemHandler"/>)
    /// are handled too. Other uses -- the pets' croquettes, a few with mixed effects -- are still not
    /// handled, and are logged.
    /// </summary>
    public static class ItemUseHandler
    {
        public static async Task UseAsync(GameSession session, Game.ObjectUseRequest request)
        {
            using var context = SessionContext.Push(session);
            if (request.ObjectUid != 0) await UseOneAsync(session, request.ObjectUid);
        }

        /// <summary>
        /// «Utiliser plusieurs», the item's menu: ivs { f1 uid, f2 how many }, measured on the 44
        /// purses of 10000 kamas opened at once, which nothing answered. Each one is used as a
        /// double click uses it, until the count is reached or the stack is gone; one use that
        /// spends nothing -- a book read, an item refused -- stops it, so it is not done again.
        /// </summary>
        public static async Task UseSeveralAsync(GameSession session, Game.ObjectUseMultipleRequest request)
        {
            using var context = SessionContext.Push(session);
            var (uid, count) = request;
            if (uid == 0 || count <= 0) return;

            int used = 0;
            for (; used < count; used++)
            {
                int before = Equipment.ByUid(session, uid)?.Quantity ?? 0;
                if (before <= 0) break;
                await UseOneAsync(session, uid);
                if ((Equipment.ByUid(session, uid)?.Quantity ?? 0) >= before) break;
            }
            Console.WriteLine($"[Items] {SessionContext.State.CharacterName} uses {used} of {count} asked of uid {uid}.");
        }

        private static async Task UseOneAsync(GameSession session, long uid)
        {
            var stream = session.Stream;
            var item = Equipment.ByUid(session, uid);
            if (item == null || item.Quantity <= 0) return;

            if (item.Template == Jondo.Ascension.AscensionText.Gid)
            {
                await Mods.AscensionMod.Consume(session, item);
                return;
            }
            if (await OsatopiaDeck.Use(session, item)) return;
            if (item.Template is >= 34445 and <= 34459)
            {
                await FossilAmber.UseAsync(session, item.Template);
                return;
            }
            if (await SoulCaptureHandler.TryReleaseAsync(session, item)) return;

            if (await FleasterCacao.TryToggleRingAsync(session, item.Template)) return;
            if (await FleasterCacao.TryInvokeEnergyAsync(session, item.Template)) return;

            // The alliance's potions and the guild's: changing its name or its emblem opens the editor.
            if (await AllianceHandler.TryUsePotionAsync(session, item)) return;
            if (await GuildHandler.TryUsePotionAsync(session, item)) return;

            // A mimisymbic: its window opens, to turn a real item into an appearance one.
            if (await MimicryHandler.TryOpenAsync(session, item)) return;

            // A tax collector potion: one of the alliance's tax collectors where the user stands.
            if (await TaxCollectorHandler.TryPlaceAsync(session, item)) return;

            // An alliance prism: the subarea held by the alliance, the prism where the user stands.
            if (item.Template == 26142)
            {
                await NightmareInvestigation.RevealAnchorAsync(session, item);
                return;
            }
            if (await PrismHandler.TryPlaceAsync(session, item)) return;
            if (await ConquestHandler.UseRolePotionAsync(session, item)) return;

            // A travel item: the recall potion, a city's, one's home, an ankla's choice.
            if (await TravelItemHandler.TryUseAsync(session, item)) return;

            // Bread, meat, fish, a potion or a beer: life or energy back.
            if (await RecoveryItemHandler.TryUseAsync(session, item)) return;

            // A scroll, or a bread that raises a characteristic for good, within its bound.
            if (await ScrollItemHandler.TryUseAsync(session, item)) return;

            // A book: its document opens, and the book stays.
            if (await ReadingItemHandler.TryReadAsync(session, item)) return;

            // A compass: a flag on the world map where its map reference is, and the compass stays.
            // One that is also a quest objective (effect 30) goes on to it below: the detector of
            // «¿Dónde está Bizcana?» (15283) points the way and its use is objective 8373.
            if (await CompassItemHandler.TryUseAsync(session, item)
                && !DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item.Template))
                    .Any(e => e.EffectId == ReadingItemHandler.ObjectiveEffect && e.Value != 0)) return;

            // An item that starts a quest (effect 34, the quest in its value): the vibrating feather
            // of «Un gros cube, un p'ti cube» (555) is double-clicked to take the quest, and stays in
            // the bag until it is handed over.
            if (await TryStartQuestAsync(session, item)) return;

            // A tired quest item, woken once it has rested (TiredItems).
            if (await Managers.TiredItems.TryWakeAsync(session, item.Template)) return;

            // A quest item the client's catalogue gives no effect: what it does is the quest's (ItemUses).
            if (Managers.ItemUses.Of(item.Template) is { } use)
            {
                await UseForQuestAsync(session, item, use);
                return;
            }

            // A quest item whose use is an objective (effect 30): the signalling fairy of «Aquí
            // huele a gas» makes its noise in the mine (13995) and is gone.
            var itemEffects = DatabaseManager.GetItemEffectsData(
                DatabaseManager.GetItemTemplatePossibleEffects(item.Template));
            var objectiveEffects = itemEffects
                .Where(e => e.EffectId == ReadingItemHandler.ObjectiveEffect && e.Value != 0).ToList();
            var box = LootBoxes.BoxOf(item.Template);

            // One that also sets an alteration does both there, the alteration first: the flux switch
            // of Dofzzbz's laboratory (31559) opens the thermoprobe (HA=782) on every use, its
            // objective long ticked.
            if (objectiveEffects.Count > 0 && BonusItemHandler.GivesAlterations(itemEffects, item.Template)
                && await BonusItemHandler.TryUseAsync(session, item)) return;

            if (objectiveEffects.Count > 0 && box == null)
            {
                // Its own condition first: Nistracolamus' holy waters of «Eterno descanso» call
                // their spirit out only on its map («Qo=14181&Pm=190842368»).
                if (!await CriterionHoldsAsync(session, item)) return;
                bool any = false;
                foreach (var effect in objectiveEffects)
                    any |= await Quests.CompleteByReplyAsync(session, 0, effect.Value);
                if (any)
                {
                    await BonusItemHandler.SayAsync(session, itemEffects);

                    // And what it turns into, «Gana x#2 #3»: the next spirit's holy water, the sacred
                    // urn filled (209, the item in its third number), the sample of «Muestra de
                    // mejunje de test» (193, in its first). One that names the item itself keeps it:
                    // the torn page of «Guewa y Paz» is looked at (5599) and still to be shown.
                    var gains = itemEffects
                        .Where(e => e.EffectId is BonusItemHandler.GainItem or BonusItemHandler.GainItems)
                        .Select(e => (Template: e.EffectId == BonusItemHandler.GainItem ? e.DiceNum : e.Value,
                                      Count: Math.Max(1, e.DiceSide)))
                        .Where(g => g.Template > 0).ToList();
                    bool kept = gains.RemoveAll(g => g.Template == item.Template) > 0;
                    if (!kept) await Equipment.TakeAsync(session, item.Template, 1);
                    foreach (var (template, count) in gains)
                    {
                        // A follower walks behind the character instead of going to the bag: the
                        // Pikosonda of «Prestigio y contaminación» turns into the Pikosonda activada
                        // (type 32), «Vous obtenez alors la Pikosonde en personnage suiveur».
                        bool handed = Managers.QuestFollowers.IsFollower(template)
                            ? await Managers.QuestFollowers.GiveAsync(stream, template, count)
                            : await WorkshopHandler.GiveAsync(stream, template, count);
                        if (!handed) continue;
                        await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, count, template));
                    }

                    // And where it takes the character (826 or 1155, a map reference of the client's
                    // data): the fermented bamboo milk of «El despertar de Pandala» (23043, reference
                    // 379) knocks one out into the spirit's room, «vous vous réveillez dans une pièce
                    // où vous pouvez voir un esprit».
                    var journey = itemEffects.FirstOrDefault(e => e.EffectId is TravelItemHandler.MapReferenceEffect
                                                                      or TravelItemHandler.OtherMapReferenceEffect);
                    if (journey != null && Managers.TravelData.TryMapReference(journey.Value, out long toMap, out int toCell))
                        await TeleportHandler.ToMapAsync(session, toMap, toCell);

                    // And the fight it opens (905: the monster in its second number, its grade in the
                    // first): the «Muestra de mejunje» of «El remedio milagroso» (15140) brings out
                    // Deyek (3639), «Un combat se lance alors contre Déjé».
                    var fightEffect = itemEffects.FirstOrDefault(e => e.EffectId == FightEffect && e.DiceSide > 0);
                    if (fightEffect != null && journey == null
                        && MobSpawnManager.ComposeOffMap(new[] { (fightEffect.DiceSide, Math.Max(1, fightEffect.DiceNum)) }) is { } foes)
                        await FightHandler.InitiateFightFromMobCollision(stream, foes, SessionContext.State.MapId);
                }
                return;
            }

            // A name or sex change potion: the change waits for the next connection.
            if (await RemodelHandler.TryUseAsync(session, item)) return;

            // A native haven-bag pack: the item and its account theme unlock commit together.
            if (await HavenBagThemeItemHandler.TryUseAsync(session, item)) return;

            // A face, a body or a pose for the appearance window: unlocked for the account.
            if (await AppearanceUnlockItemHandler.TryUseAsync(session, item)) return;

            // An attitude scroll or potion: the attitude learnt.
            if (await AttitudeItemHandler.TryUseAsync(session, item)) return;

            // An experience scroll, the character's or a job's.
            if (await ExperienceItemHandler.TryUseAsync(session, item)) return;

            // A candy, a dragobone, an elixir: an alteration, or a boost food in its slot.
            if (await BonusItemHandler.TryUseAsync(session, item)) return;

            // A spell scroll: a special spell learnt.
            if (await SpellItemHandler.TryUseAsync(session, item)) return;

            // A companion's sign holder opens into the companion's sign, which is what the companions'
            // window counts as unlocked (the sign's effect 1161, in the bag or the companion slot).
            if (Companions.SignOfHolder(item.Template) is > 0 and var sign)
            {
                if (!await SpendOneAsync(session, uid)) return;
                if (await WorkshopHandler.GiveAsync(stream, sign, 1))
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, sign));
                Console.WriteLine($"[Items] Sign holder {item.Template} (uid {uid}) opened: sign {sign}.");
                return;
            }

            // A purse of kamas (effect 194, ┬½+#1 kamas┬╗): the Bourses de 1000, 5000 and 10000 Kamas.
            // Nothing handled it, and using one did nothing at all. A box with kamas besides (the
            // chest of the bandits of Cania: their three scales and 1510 kamas) opens as a box below.
            var purse = itemEffects.FirstOrDefault(e => e.EffectId == KamasEffect);
            long KamasOf(DatabaseManager.ItemEffectData p) => p.DiceSide > p.DiceNum ? Random.Shared.Next(p.DiceNum, p.DiceSide + 1)
                                              : p.DiceNum > 0 ? p.DiceNum : p.Value;
            if (purse != null && box == null)
            {
                long kamas = KamasOf(purse);
                if (kamas <= 0 || !await CriterionHoldsAsync(session, item)) return;
                if (!await SpendOneAsync(session, uid)) return;
                await Managers.CharacterRewards.GiveKamasAsync(stream, kamas);
                Console.WriteLine($"[Items] Purse {item.Template} (uid {uid}) opened: {kamas} kamas.");
                return;
            }

            // Effect 30 validates a quest's objective: the treasure chests' «Encuentra y abre el
            // cofre del día» and 315 other items. A box does it on being opened; an item that only
            // does that does it and stays.
            var objectives = QuestObjectivesOf(item.Template);
            if (box is not { } opened)
            {
                if (objectives.Count > 0 && await TickQuestObjectivesAsync(session, objectives)) return;
                if (objectives.Count == 0 && await TurnsIntoAnotherForAnObjectiveAsync(session, item, itemEffects)) return;
                // A box whose contents the client does not list and no source gives: it stays shut, and
                // the player is told, instead of a double click that does nothing.
                if (LootBoxes.IsUnknownBox(itemEffects))
                    await session.SendAsync(InfoMessages.Notice(SessionContext.State.Language switch
                    {
                        "fr" => "Le contenu de cet objet n'est pas connu sur ce serveur : il reste dans votre inventaire.",
                        "es" => "El contenido de este objeto no se conoce en este servidor: sigue en tu inventario.",
                        "pt" => "O conteúdo deste item não é conhecido neste servidor: ele continua no seu inventário.",
                        "ru" => "Содержимое этого предмета на этом сервере неизвестно: он остается в вашей сумке.",
                        _ => "What this item holds is not known on this server: it stays in your inventory.",
                    }));
                Console.WriteLine($"[Items] Using item {item.Template} (uid {uid}) is not handled yet.");
                return;
            }

            long character = SessionContext.State.CharacterId;
            // Its own criterion first, whatever the box: the Corazón del gólem turquesa (34980, client
            // 3.8) opens into its shell only «Qo=19736&PO=26075&PO!34990», at its step, with the sisters'
            // energy and without the shell yet; it has no effect 30, and was opened at any time. The
            // Dragopavo boxes (30467, 30468) ask «PL>59»; the recobotín boxes «SC=5», a Temporis server's.
            if (!await CriterionHoldsAsync(session, item)) return;

            var given = LootBoxes.Open(opened.Group, opened.Draws, Random.Shared);
            // A beer's disguise, a heritage, a stroke of luck: what comes out goes onto the character,
            // in its slot, and not into the bag.
            if (given.Exists(g => BonusSlots.SlotsFor(DatabaseManager.GetItemTemplateType(g.ItemId)).Count > 0))
            {
                await BonusItemHandler.GiveItemsAsync(session, item, given, []);
                return;
            }
            if (!await SpendOneAsync(session, uid)) return;

            TreasureQuests.ReplaceMilivarPoints(item.Template, given,
                Equipment.HowMany(session, TreasureQuests.MilivarPoint));
            foreach (var (gid, quantity) in given)
            {
                if (!await WorkshopHandler.GiveAsync(stream, gid, quantity)) continue;
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, quantity, gid));
            }

            // And its kamas, when it has some.
            if (purse != null && KamasOf(purse) is > 0 and var boxKamas)
                await Managers.CharacterRewards.GiveKamasAsync(stream, boxKamas);

            // The recobotín boxes give a job's experience besides: 614 beside their 222, the farmer's
            // or the alchemist's, 190 to 500 points.
            foreach (var effect in DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item.Template)))
            {
                if (effect.EffectId != ExperienceItemHandler.JobExperienceEffect || effect.DiceSide <= 0 || effect.Value <= 0) continue;
                if (!JobManager.TryGet(effect.DiceSide, out _)) continue;
                await WorkshopHandler.GiveJobExperienceAsync(session, effect.DiceSide, effect.Value, bonus: false);
                await session.SendAsync(InfoMessages.Message(InfoMessages.JobExperienceGained,
                    effect.Value.ToString(), effect.DiceSide.ToString()));
            }

            await InventoryMessages.WeighAsync(session);

            await TickQuestObjectivesAsync(session, objectives);
            // A box can be what a quest asks to use: The Memory of Water's turquoise heart (2573).
            await Quests.OnItemUsedAsync(session, item.Template);

            Console.WriteLine($"[Items] {character} opens a {item.Template} (group {opened.Group.Id}): " +
                              string.Join(", ", given.ConvertAll(g => $"{g.Quantity} x {g.ItemId}")) + ".");
        }

        /// <summary>«Valida el objetivo de misión»: the effect an item validates an objective with, the objective its value.</summary>
        public const int QuestObjectiveEffect = 30;

        /// <summary>Effect 194, ┬½+#1{{~1~2 a }}#2 kamas┬╗: a purse's kamas.</summary>
        public const int KamasEffect = 194;

        /// <summary>Effect 905: a fight against the monster of its second number, at the grade of its first.</summary>
        public const int FightEffect = 905;

        /// <summary>The objectives an item's effect 30 validates.</summary>
        /// <summary>
        /// A quest item with no effect 30 whose use a «use» binding ties to an objective, and which
        /// turns into another («Gana x#2 #3»): the Carne suprema of «La patrulla Kanino» (34871), which
        /// the Ignemikhal lineage caramelizes (objective 19685, its criterion «Qo=19685&amp;BL=5&amp;PO!6827»)
        /// into 6827, the meat handed to Skay next. Its other effects leave nothing on the character:
        /// the attitude it shows (2823, 107 «AnimEmoteFire»), 192 and 3003. False when nothing closes,
        /// and the item stays.
        /// </summary>
        private static async Task<bool> TurnsIntoAnotherForAnObjectiveAsync(GameSession session, Equipment.Item item,
                                                                            IReadOnlyList<DatabaseManager.ItemEffectData> effects)
        {
            var gains = effects.Where(e => e.EffectId is BonusItemHandler.GainItem or BonusItemHandler.GainItems)
                               .Select(e => (Template: e.EffectId == BonusItemHandler.GainItem ? e.DiceNum : e.Value,
                                             Count: Math.Max(1, e.DiceSide)))
                               .Where(g => g.Template > 0 && g.Template != item.Template).ToList();
            if (gains.Count == 0) return false;
            if (session.State.IsInFight || session.State.FightId != 0) return true;
            if (!await CriterionHoldsAsync(session, item)) return true;
            if (!await Quests.ItemUsedAsync(session, item.Template)) return false;

            var stream = session.Stream!;
            await SpendOneAsync(session, item.Uid);
            foreach (var (template, count) in gains)
            {
                if (!await WorkshopHandler.GiveAsync(stream, template, count)) continue;
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, count, template));
            }
            Console.WriteLine($"[Items] Item {item.Template} used for a quest: turned into {string.Join(", ", gains.Select(g => $"{g.Count} x {g.Template}"))}.");
            return true;
        }

        internal static List<int> QuestObjectivesOf(int template)
        {
            var found = new List<int>();
            foreach (var effect in DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(template)))
                if (effect.EffectId == QuestObjectiveEffect && effect.Value > 0) found.Add((int)effect.Value);
            return found;
        }

        /// <summary>
        /// Each objective ticked for the quest in hand that stands at its step. False when none was.
        /// </summary>
        internal static async Task<bool> TickQuestObjectivesAsync(GameSession session, IEnumerable<int> objectives)
        {
            using var context = SessionContext.Push(session);
            var log = Quests.Log;
            var book = Quests.Book;
            if (log == null || book == null) return false;
            bool ticked = false;
            foreach (int id in objectives)
            {
                var objective = book.Objective(id);
                var step = objective == null ? null : book.Step(objective.StepId);
                if (step == null || !log.Active(step.QuestId) || log.Run(step.QuestId)?.StepId != step.Id) continue;
                await Quests.TickAsync(session, step.QuestId, id);
                ticked = true;
            }
            return ticked;
        }

        /// <summary>
        /// One of a stack spent, as the captures' item uses tell it: the stack's new total (ivj), or
        /// its leaving (ium) when it was the last, and then the bag's weight (iun). Returns false if
        /// there was nothing to spend.
        /// </summary>
        /// <remarks>
        /// The weight is not decoration. Without it -- the prism and the tax collector spent their
        /// item with the ium alone -- the client took the item out of its inventory and the open bag
        /// kept drawing it until it was closed and opened again. Destroying an item, which never
        /// had that trouble, sends the same two.
        /// </remarks>
        internal static async Task<bool> SpendOneAsync(GameSession session, long uid, bool weigh = true)
        {
            using var context = SessionContext.Push(session);
            var item = Equipment.ByUid(session, uid);
            if (item == null || item.Quantity <= 0) return false;
            int left = item.Quantity - 1;
            if (!DatabaseManager.DestroyCharacterItem(session.CharacterId, uid, 1)) return false;
            Equipment.Remove(session, uid, 1);
            await ReportSpendAsync(session, item.Template, uid, left, 1, weigh);
            return true;
        }

        internal static async Task ReportSpendAsync(GameSession session, int template, long uid, int left, int quantity, bool weigh)
        {
            for (int used = 0; used < quantity; used++)
                await Achievements.CountAsync(session, "EI", template, defer: session.Stream == null);
            await session.SendAsync(InventoryMessages.StackRemaining(uid, left));
            if (weigh) await InventoryMessages.WeighAsync(session);
        }

        /// <summary>
        /// Whether the user meets the item's criterion; when not, he is told why -- «Logro necesario»
        /// for an achievement, «Tus características no te lo permiten.» for the characteristics, as
        /// the real server answers an ankla and a scroll, «No cumples los requisitos.» otherwise --
        /// and nothing is spent (<see cref="ItemCriteria.RefusalOf"/>).
        /// </summary>
        internal static async Task<bool> CriterionHoldsAsync(GameSession session, Equipment.Item item)
        {
            using var context = SessionContext.Push(session); // ItemCriteria reads the active character's facts.
            string criterion = DatabaseManager.GetItemTemplateCriterion(item.Template);
            if (ItemCriteria.Holds(criterion)) return true;
            await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationError, ItemCriteria.RefusalOf(criterion), []));
            Console.WriteLine($"[Items] {session.State.CharacterName} cannot use item {item.Template}: «{criterion}».");
            return false;
        }

        /// <summary>The client's «start a quest» effect: its value is the quest.</summary>
        internal const int StartQuestEffect = 34;

        /// <summary>The quest an item starts, or zero when it starts none.</summary>
        internal static int QuestStartedBy(IReadOnlyList<DatabaseManager.ItemEffectData> effects)
            => effects.FirstOrDefault(e => e.EffectId == StartQuestEffect && e.Value > 0)?.Value ?? 0;

        /// <summary>
        /// Whether a quest-starting item's criterion holds, its own quest's «Qc» left to the start
        /// (<see cref="Quests.StartAsync"/> asks whether the quest can be taken, with what this
        /// server can judge of it); every other term as the resolver answers it.
        /// </summary>
        internal static bool StartCriterionHolds(string criterion, int questId, Jondo.Unity.World.Content.Criterion.Resolver resolver)
        {
            if (string.IsNullOrWhiteSpace(criterion)) return true;
            return Jondo.Unity.World.Content.Criterion.Met(criterion, condition =>
                condition.Code == "Qc" && condition.Value == questId
                    ? (condition.Operator == '=' ? Jondo.Unity.World.Content.Answer.True : Jondo.Unity.World.Content.Answer.False)
                    : resolver(condition));
        }

        /// <summary>
        /// An item that starts a quest, used: the quest starts under the same conditions as from an
        /// NPC, and the item stays (the feather of 555 and the gum of 600 are handed over later).
        /// One already in hand gets info 626, as the document's button does. False when the item
        /// starts no quest.
        /// </summary>
        private static async Task<bool> TryStartQuestAsync(GameSession session, Equipment.Item item)
        {
            int questId = QuestStartedBy(DatabaseManager.GetItemEffectsData(
                DatabaseManager.GetItemTemplatePossibleEffects(item.Template)));
            if (questId == 0) return false;

            if (Quests.Log?.Active(questId) == true)
            {
                await session.SendAsync(InfoMessages.Error(QuestHandler.AlreadyStarted));
                return true;
            }

            // Its criterion: 20 of the 22 carry «Qc» for the very quest they start (the feather's
            // «Qc=555&Qa!555»), «can be started now», which the start itself judges just below --
            // and which the item criterion reader took for «finished», refusing every one of them.
            string criterion = DatabaseManager.GetItemTemplateCriterion(item.Template);
            if (!StartCriterionHolds(criterion, questId, PlayerCriteria.ResolverFor(SessionContext.State.MapId)))
            {
                await session.SendAsync(InfoMessages.Error(InfoMessages.RequirementsNotMet));
                Console.WriteLine($"[Items] {SessionContext.State.CharacterName} cannot start quest {questId} with item {item.Template}: «{criterion}».");
                return true;
            }

            if (!await Quests.StartSharedAsync(session, questId, () =>
                Equipment.HowMany(session, item.Template) > 0
                && StartCriterionHolds(criterion, questId, PlayerCriteria.ResolverFor(SessionContext.State.MapId))))
                Console.WriteLine($"[Items] {SessionContext.State.CharacterName} cannot start quest {questId} with item {item.Template}.");
            return true;
        }

        /// <summary>
        /// A quest item whose use is written in content/items/uses.json: under its own criterion it starts
        /// its quest or completes its objective, is spent, and leaves or takes its alteration. Nothing
        /// happens, and nothing is spent, when the quest cannot be started or the objective is not pending.
        /// </summary>
        private static async Task UseForQuestAsync(GameSession session, Equipment.Item item, Managers.ItemUses.Use use)
        {
            if (session.State.IsInFight || session.State.FightId != 0) return;
            if (use.StartsQuest != 0)
            {
                string criterion = DatabaseManager.GetItemTemplateCriterion(item.Template);
                bool Open() => Equipment.HowMany(session, item.Template) > 0
                    && StartCriterionHolds(criterion, use.StartsQuest, PlayerCriteria.ResolverFor(SessionContext.State.MapId));
                if (!Open() || !await Quests.StartSharedAsync(session, use.StartsQuest, Open))
                {
                    await session.SendAsync(InfoMessages.Error(InfoMessages.RequirementsNotMet));
                    return;
                }
            }
            else
            {
                if (!await CriterionHoldsAsync(session, item)) return;
                if (!await Quests.CompleteByReplyAsync(session, 0, use.Objective)) return;
            }

            await SpendOneAsync(session, item.Uid);
            if (use.Says != 0)
                await session.SendAsync(InfoMessages.Message(use.Says));
            if (use.TakesAlteration != 0) await AlterationHandler.LoseAsync(session, use.TakesAlteration);
            if (use.GivesAlteration != 0) await AlterationHandler.GainAsync(session, use.GivesAlteration);
        }

        /// <summary>
        /// The bag's weight (iun), for whoever spent with <c>weigh: false</c> to put something in
        /// between, as the Trool fair's potion does: ium, its kub, then the iun.
        /// </summary>
        internal static Task WeighAsync(NetworkStream stream)
            => InventoryMessages.WeighAsync(SessionContext.Current);
    }
}
