using Jondo.Unity.ServerMods;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The books and documents of the bag: effect 620, «Consultar #3», whose first number is the
    /// document to open.
    /// </summary>
    /// <remarks>
    /// Byte for byte «abrir libro el escudo de feca y leerlo»: the book (12360, document 217) used,
    /// the server answers kkt { f2: 217 } and nothing else -- the book stays --; the close button
    /// sends kla and gets an empty kld. The same kkt a notice on the map opens
    /// (<see cref="InteractiveActionHandler"/>). The books that also start a quest (effect 30) are
    /// left to whoever does that.
    /// </remarks>
    public static class ReadingItemHandler
    {
        public const int ReadEffect = 620;

        /// <summary>
        /// «Valida un objetivo»: the recipe of Incarnam's cake (16517) carries it with 9805, «Lee la
        /// receta de la torta de Incarnam», beside its 620 with document 437.
        /// </summary>
        public const int ObjectiveEffect = 30;

        /// <summary>Effects that say something of the item and do nothing on use.</summary>
        private static readonly HashSet<int> Markers = new() { 981, 983, 2818 };

        /// <summary>The document a book opens, or zero when the item is no book or does more than that.</summary>
        internal static int DocumentOf(IReadOnlyList<DatabaseManager.ItemEffectData> effects)
        {
            var read = effects.FirstOrDefault(e => e.EffectId == ReadEffect);
            if (read == null || !effects.All(e => e.EffectId == ReadEffect || e.EffectId == ObjectiveEffect
                                                  || Markers.Contains(e.EffectId))) return 0;
            return read.DiceNum;
        }

        /// <summary>A book used: its document opens. False when the item is no such thing.</summary>
        public static async Task<bool> TryReadAsync(GameSession session, Equipment.Item item)
        {
            using var context = SessionContext.Push(session);
            var effects = DatabaseManager.GetItemEffectsData(
                DatabaseManager.GetItemTemplatePossibleEffects(item.Template));
            int document = DocumentOf(effects);
            if (document == 0) return false;
            if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;

            if (item.Template == AerafalAuspices.Notebook)
                document = AerafalAuspices.Page(session.State.ElementsUsed);
            await OpenAsync(session, document, item.Template);

            // And the objective it validates, when the quest is in hand: reading the recipe.
            foreach (var effect in effects.Where(e => e.EffectId == ObjectiveEffect && e.Value != 0))
            {
                if (await Quests.CompleteByReplyAsync(session, 0, effect.Value))
                    await ShareReadingAsync(item.Template, effect.Value);
            }
            // Or the one a binding ties to reading this book (content/quests/objectives.json).
            await Quests.OnItemReadAsync(session, item.Template);

            int mark = GuildRaidSanctuary.PageMark(item.Template);
            if (mark != 0 && session.State.ElementsUsed.Add(mark))
            {
                DatabaseManager.RememberElement(session.CharacterId, mark);
                await Achievements.AfterMarkAsync(session, mark);
            }
            return true;
        }

        /// <summary>
        /// The companions beside him read it with him, each his own copy: the objective done for whoever
        /// shares quests and has the book in his bag too. The cake of the recipe asks for its reading
        /// to be crafted («Qa=1637&amp;Qo&gt;9805»), and a companion who was given the recipe with the
        /// quest but had not opened it himself was told nothing came out of the ingredients.
        /// </summary>
        private static async Task ShareReadingAsync(int template, int objectiveId)
        {
            var book = Quests.Book;
            var objective = book?.Objective(objectiveId);
            var step = objective == null ? null : book!.Step(objective.StepId);
            if (step == null) return;
            await QuestSharing.ShareQuestActionAsync(async companion =>
            {
                if (Equipment.HowMany(companion, template) > 0 && Quests.SharedObjective(step.QuestId, step.Id, objectiveId, out _))
                    await Quests.CompleteByReplyAsync(companion, step.QuestId, objectiveId);
            },
            quests: new[] { step.QuestId },
            explain: companion => Equipment.HowMany(companion, template) > 0 ? null
                : new LagCause(QuestLagReason.MissingItems, template, 1));
        }

        /// <summary>A document opened (kkt { f2 }), its close button awaited.</summary>
        internal static Task OpenAsync(GameSession session, int document, int itemTemplate = 0)
        {
            session.State.CloseDocument();
            session.State.DocumentOpen = true;
            session.State.DocumentItemTemplate = itemTemplate;
            return session.SendAsync(new DocumentReadingBeginEvent(document));
        }

        internal static async Task ReadElementAsync(GameSession session, int element, Readables.Readable notice)
        {
            long map = session.MapId;
            if (!notice.Asks && session.State.ElementsUsed.Add(element)) DatabaseManager.RememberElement(session.CharacterId, element);
            await MapStagings.PlayAsync(session, MapStagings.OfElement(map, element));
            await session.SendAsync(InteractiveUseMessages.Started(session, element, Readables.Skill));
            if (!notice.Asks)
            {
                await OpenAsync(session, notice.DocumentFor(session.CharacterId, q => session.State.Quests?.Active(q) == true));
                // A readable can also hand out a guarded quest marker. Opening its picture
                // must not swallow that consequence (the first two Source frescoes).
                // Reuse the ordinary hand-out checks, including criteria and duplicate limits.
                if (notice.HandOut && InteractiveMessages.Of(map, element) is { Gives.Length: > 0 } gift)
                    await InteractiveActionHandler.HandOutAsync(session, map, element, gift);
                await Quests.OnReadAsync(session, map, element);
                await InteractiveWaysHandler.RefreshAsync(session, map);
                return;
            }
            session.State.CloseDocument();
            session.State.NoticeOffer = (element, notice.Accept);
            await session.SendAsync(new DocumentReadingBeginEvent(notice.DocumentFor(session.CharacterId)));
            List<VisibleReply> replies = [new(notice.Accept, [])];
            if (notice.Decline != 0) replies.Add(new(notice.Decline, []));
            await session.SendAsync(new NpcDialogQuestionEvent(notice.Question, replies, []));
        }

        internal static async Task<bool> ReplyToNoticeAsync(GameSession session, int reply)
        {
            if (session.State.NoticeOffer is not { } offer) return false;
            if (reply == offer.Accept && session.State.ElementsUsed.Add(offer.Element))
                DatabaseManager.RememberElement(session.CharacterId, offer.Element);
            // A wrong reply cannot choose an NPC action behind the notice.
            await CloseAsync(session);
            return true;
        }

        /// <summary>
        /// The close button (kla) while a document is open: the empty kld. False when no document is
        /// open, so the kla goes on to whatever else is.
        /// </summary>
        public static async Task<bool> CloseAsync(GameSession session)
        {
            bool question = session.State.NoticeOffer.HasValue;
            if (!question && !session.State.DocumentOpen) return false;
            session.State.CloseDocument();
            await session.SendAsync(new DialogLeaveEvent(question ? DialogType.DialogDialog : DialogType.DialogBook));
            return true;
        }
    }
}
