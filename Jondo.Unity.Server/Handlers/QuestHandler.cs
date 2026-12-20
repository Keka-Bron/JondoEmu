using System;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The three things the client says about quests.
    /// </summary>
    /// <remarks>
    /// All three shapes were read off the captures, and the reading is not a guess: across the 401
    /// files, every one of the 448 <c>idu</c> frames names a step that really belongs to the quest
    /// it names, and every one of the 1,479 objectives really belongs to that step. The
    /// repository's own notes filed <c>ieo</c>/<c>idu</c> as interactive-element traffic and
    /// <c>idz</c>/<c>idw</c> as connection extras; that was an old guess and it is wrong.
    ///
    /// <b>The client is trusted about some objectives, and it has to be.</b> <c>idw</c> is the client
    /// saying an objective is finished, and 5,670 of the game's 15,547 objectives are free text —
    /// "click the thing" — which the server never sees happen. Two things keep that from being a
    /// hole: <see cref="QuestClaims"/> takes the client's word only for a free-text objective nothing
    /// on the server watches, and <see cref="QuestLog.Tick"/> only for one of the step the character
    /// is actually on.
    /// </remarks>
    public static class QuestHandler
    {
        /// <summary>
        /// The client says an objective is done (idw): f1 quest, f2 objective.
        /// </summary>
        public static async Task ObjectiveAsync(GameSession session, int questId, int objectiveId)
        {
            if (questId <= 0 || objectiveId <= 0) return;

            // Only an objective the client alone can know is done (QuestClaims): a fight, an item
            // handed over or anything else the server works out is not taken on its word.
            if (!QuestClaims.ClientMayClaim(Quests.Book?.Objective(objectiveId), Quests.Bindings.Of(objectiveId)))
            {
                Console.WriteLine($"[Quest] {session.State.CharacterName} claimed objective {objectiveId} " +
                                  $"of quest {questId}, which the client cannot finish. Ignored.");
                return;
            }

            await Quests.TickAsync(session, questId, objectiveId);
        }

        /// <summary>
        /// The client follows one of its quests or an objective within it.
        /// </summary>
        /// <remarks>
        /// Seen 7 times across 4 captures, always right after a quest starts -- the client follows a
        /// quest as it starts -- and always with -1: its quest tracker (epw) sends it when a quest
        /// or an objective is followed, and idv when it no longer is (epm.basn). Answered with the
        /// current step, which is what the box draws, and kept so the box comes back on entering
        /// the world (<see cref="FollowedQuests"/>).
        /// </remarks>
        public static async Task DetailAsync(GameSession session, int questId)
        {
            using var context = SessionContext.Push(session);
            if (questId <= 0) return;

            if (session.State.Quests?.Active(questId) == true) FollowedQuests.Follow(session.CharacterId, questId);
            await Quests.SendStepAsync(session, questId);
        }

        /// <summary>
        /// The client no longer follows a quest (idv): f1 quest, f2 -1. The real server answers
        /// nothing («barco hacia vulkania», five of them).
        /// </summary>
        public static void Unfollow(GameSession session, int questId, int objectiveId)
        {
            if (questId > 0 && objectiveId == -1) FollowedQuests.Unfollow(session.CharacterId, questId);
        }

        /// <summary>
        /// The «start the quest» button of a document (ido { f1 quest }): a wanted poster, a
        /// book's page. The client's document window sends it (ScrollUI.OnStartQuest), and so
        /// does a quest link inside the text, followed by kla to close the window.
        /// </summary>
        /// <remarks>
        /// «carteles de se busca» presses it on the three posters of Astrub, quests 1563 to 1565,
        /// all three already started: the real server answers lqn { 1, 626 }, «No puedes empezar
        /// una misión ya empezada», and the kld that closes the window. The start itself is
        /// <see cref="Quests.StartAsync"/>, under the same conditions as from an NPC. Only with a
        /// document open: the button exists nowhere else.
        /// </remarks>
        public static async Task StartFromDocumentAsync(GameSession session, Protocol.Game.QuestStartRequest request)
        {
            using var context = SessionContext.Push(session);
            int questId = request.QuestId;
            if (!session.State.DocumentOpen || questId <= 0) return;

            if (Quests.Log?.Active(questId) == true)
            {
                await session.SendAsync(new Protocol.Game.TextInformationEvent(Protocol.Game.TextInformationType.TextInformationError, AlreadyStarted, []));
                return;
            }

            int itemTemplate = SessionContext.State.DocumentItemTemplate;
            if (!await Quests.StartSharedAsync(session, questId, () => itemTemplate == 0
                || (Equipment.HowMany(session, itemTemplate) > 0 && ItemCriteria.Holds(DatabaseManager.GetItemTemplateCriterion(itemTemplate)))))
                Console.WriteLine($"[Quests] {SessionContext.State.CharacterName} cannot start quest {questId} from a document.");
        }

        /// <summary>Info 626, a warning: «No puedes empezar una misión ya empezada».</summary>
        public const int AlreadyStarted = 626;

    }
}
