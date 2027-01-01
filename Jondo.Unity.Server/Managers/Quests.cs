using Jondo.Unity.ServerMods;
﻿using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The quest engine: what a character has in hand, and what moves it on.
    /// </summary>
    /// <remarks>
    /// Two halves that must not be confused. The <b>catalogue</b> is Ankama's — 1,976 quests, the
    /// same for everybody, read once at startup and never written — so it is static. The
    /// <b>progress</b> is one player's, so it lives on <see cref="SessionState"/> and is reached
    /// through <c>SessionContext.State</c>. Putting progress in a static field is the exact bug
    /// the August 2026 session refactor removed, and it would not show up with one client
    /// connected: talking to an NPC would advance somebody else's quest.
    ///
    /// The rules about what happens live in <see cref="QuestLog"/>, in the shared project, where
    /// they can be tested without a server. This class is the join between those rules, the
    /// database and the wire, and it owns exactly one thing of its own: the decision of which
    /// packets each change is worth.
    /// </remarks>
    public static class Quests
    {
        private const int EternalHarvestQuestId = 439;

        /// <summary>
        /// Volatile, and assigned only once <see cref="QuestCatalogue"/> is fully built: readers
        /// take no lock, so this assignment is what publishes the catalogue to them. Without it a
        /// reader could hold a non-null Book whose innards were still being filled in.
        /// </summary>
        private static volatile QuestCatalogue? _book;
        private static readonly object _loadLock = new object();

        /// <summary>«Misión terminada»: the lqn every finished quest of the captures opens its close with, the quest as its parameter.</summary>
        public const int QuestFinishedMessage = 56;

        /// <summary>«Nueva misión»: the lqn before every ief of the tutorial capture, the quest as its parameter.</summary>
        public const int QuestStartedMessage = 54;

        /// <summary>«Misión actualizada»: the lqn before every idz and ieb of the tutorial capture.</summary>
        public const int QuestUpdatedMessage = 55;

        /// <summary>An info line naming a quest: lqn 54, 55 or 56.</summary>
        private static Task TellAsync(GameSession session, int message, int questId)
            => session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                message, [questId.ToString(CultureInfo.InvariantCulture)]));

        /// <summary>Line of dialogue to the steps it hands over.</summary>
        /// <remarks>
        /// Built once at load. The catalogue itself has no index from a dialogue line back to a
        /// step — only <c>Of(questId)</c> and <c>Step(stepId)</c> — and asking the question the
        /// other way round on every line of every conversation would walk 2,225 steps each time.
        ///
        /// A list rather than a single step because nothing guarantees a line belongs to one quest,
        /// and 1,260 steps declare one. Measured on the real catalogue it is one step per line
        /// everywhere, but a data file is not a promise.
        /// </remarks>
        private static readonly Dictionary<long, List<QuestStep>> HandedOverBy
            = new Dictionary<long, List<QuestStep>>();

        /// <summary>Ankama's catalogue. Null until <see cref="Load"/> has run.</summary>
        public static QuestCatalogue? Book => _book;

        // DPLN «Simulations périlleuses». Each native list is a set of alternatives.
        // Match the dungeon catalogue to the character's level. The exact widths of
        // the level bands are inferred, so use the nearest pair if a band is sparse.
        private static int DrawTiwabbit(QuestRun run, int level, int previous = 0)
        {
            var step = _book?.Step(run.StepId);
            if (step == null) return 0;
            var options = step.Objectives.Where(o => o.MonsterId > 0)
                .Select(o => (o.Id, Level: DungeonManager.All.Values
                    .Where(d => d.Bosses.Contains(o.MonsterId) && d.OptimalLevel > 0)
                    .Select(d => d.OptimalLevel).DefaultIfEmpty(0).Min()))
                .Where(o => o.Level > 0 && o.Id != previous)
                .OrderBy(o => Math.Abs(o.Level - level)).ToList();
            var pool = options.Where(o => o.Level >= level - 20 && o.Level <= level + 10).ToList();
            if (pool.Count == 0) pool = options.Take(2).ToList();
            return pool.Count == 0 ? 0 : pool[Random.Shared.Next(pool.Count)].Id;
        }

        internal static async Task<long> ChangeTiwabbitAsync(GameSession session, long next, long reply)
        {
            var (quest, refusal) = reply switch
            {
                50163 => (2103, 38477),
                50238 => (2104, 38533),
                50223 => (2105, 38526),
                _ => (0, 0)
            };
            if (quest == 0) return next;
            var run = Log?.Run(quest);
            long now = new DateTimeOffset(QuestLog.Clock()).ToUnixTimeSeconds();
            if (run == null || run.Finished || run.Done.Contains(run.Seed)
                || (run.AttemptStartedAt > 0 && now - run.AttemptStartedAt < 86400)) return refusal;
            int pick = DrawTiwabbit(run, session.State.CharacterLevel, run.Seed);
            if (pick == 0) return refusal;
            run.Seed = pick;
            run.AttemptStartedAt = now;
            Save(quest, run);
            await SendStepAsync(session, quest, progressUpdate: true);
            return next;
        }


        /// <summary>This character's log. Null before entering the world.</summary>
        public static QuestLog? Log => SessionContext.State.Quests;

        /// <summary>
        /// Reads the catalogue. Once, at startup: it is 3 MB of JSON and it never changes.
        /// </summary>
        /// <remarks>
        /// THE CATALOGUE IS PUBLISHED LAST, once its two side tables are built. It used to be
        /// assigned the moment it was constructed, several lines before HandedOverBy and GivenBy
        /// were filled from it, so anybody who checked Ready in that window got a catalogue whose
        /// indexes were still empty -- an NPC that hands over a quest step would have had nothing
        /// to hand over, and said nothing about it.
        /// </remarks>
        public static void Load()
        {
            if (_book != null) return;
            lock (_loadLock)
            {
                if (_book != null) return;

                // No ClientText: the server has no use for translated quest names, and handing it
                // one would make it read a 339,342-entry language file it would never look at.
                var book = new QuestCatalogue(null, Console.WriteLine);
                if (!book.Ready)
                {
                    Console.WriteLine("[Quests] There is no catalogue. Nobody will be able to take a quest.");
                    _book = book;   // published anyway: Ready stays false and Load does not retry
                    return;
                }

                Build(book);
                _book = book;
            }
        }

        /// <summary>Fills the indexes that hang off the catalogue, before it is published.</summary>
        private static void Build(QuestCatalogue book)
        {
            HandedOverBy.Clear();
            foreach (var quest in book.All())
            {
                foreach (var step in quest.Steps)
                {
                    if (step.DialogId <= 0) continue;

                    if (!HandedOverBy.TryGetValue(step.DialogId, out var steps))
                    {
                        HandedOverBy[step.DialogId] = steps = new List<QuestStep>();
                    }

                    steps.Add(step);
                }
            }

            GivenBy.Clear();
            foreach (var quest in book.All())
            {
                foreach (var giver in quest.Givers)
                {
                    if (giver.NpcId == 0) continue;
                    if (!GivenBy.TryGetValue(giver.NpcId, out var mine))
                    {
                        GivenBy[giver.NpcId] = mine = new List<(int, long)>();
                    }

                    mine.Add((quest.Id, giver.MapId));
                }
            }

            Bindings = QuestBindingContent.Load(
                Jondo.Unity.Launcher.Paths.ContentFile(QuestBindingContent.AuthoredFile),
                Console.WriteLine);

            Console.WriteLine($"[Quests] {book.QuestCount:N0} quests, {book.StepCount:N0} steps, " +
                              $"{HandedOverBy.Count:N0} lines that hand one out, " +
                              $"{GivenBy.Count:N0} NPCs that give them.");

            if (Bindings.Count > 0)
            {
                Console.WriteLine($"[Quests] {Bindings.Count} objective(s) tied to something to click, " +
                                  $"on {Bindings.ElementCount} element(s).");
            }
        }

        /// <summary>
        /// Puts this character's quest log on, from the database.
        /// </summary>
        /// <remarks>
        /// Called on entering the world. It replaces the log rather than adding to it, because the
        /// same connection can go back to the character list and come in with a different
        /// character of the same account — and a log that was merged instead of replaced would give
        /// the second one the first one's quests.
        /// </remarks>
        public static void LoadFrom(long characterId)
        {
            if (_book == null || !_book.Ready)
            {
                SessionContext.State.Quests = null;
                return;
            }

            // The session is read through when asked, not captured: the same connection can come
            // back in with another character, and these must answer for whoever is playing.
            // And the character as the achievements know him: his class (PG, the class quests),
            // his jobs (PJ), what he holds (PO), the server's type (SC) and his alignment.
            var facts = new Achievements.CharacterFacts();
            var log = new QuestLog(_book,
                () => SessionContext.State.CharacterLevel,
                () => SessionContext.State.MapAsked,
                op => OsatopiaSeason.Enabled && op == "SC" ? 5 :
                      OsatopiaSeason.Enabled && op == "ST" ? 7 :
                      Almanax.Scalar(op) ?? facts.Scalar(op),
                achievement => SessionContext.State.Achievements?.Has(achievement) ?? false,
                (op, key, flag) => facts.Count(op, key, flag));

            int rows = 0;
            foreach (var row in DatabaseManager.LoadQuestProgress(characterId))
            {
                if (EternalHarvestNeedsReset(row))
                {
                    DatabaseManager.DeleteQuestProgress(characterId, EternalHarvestQuestId);
                    Console.WriteLine($"[Quests] Resetting Eternal Harvest for character {characterId}: " +
                                      $"step {row.StepId} asks for a soul that can no longer be captured.");
                    continue;
                }

                log.Restore(row.QuestId, row.StepId, row.Objectives, row.Completed,
                    row.CompletedAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(row.CompletedAt).LocalDateTime : default);
                rows++;
            }

            SessionContext.State.Quests = log;
            if (rows > 0) Console.WriteLine($"[Quests] {rows} in the journal of character {characterId}.");
        }

        private static bool EternalHarvestNeedsReset(DatabaseManager.QuestRow row)
        {
            if (row.QuestId != EternalHarvestQuestId || row.Completed) return false;
            var step = _book?.Step(row.StepId);
            return step == null || step.QuestId != EternalHarvestQuestId
                || HasClassicSoulObjective(step, Archimonsters.Is, DungeonManager.IsBoss);
        }

        internal static bool HasClassicSoulObjective(
            QuestStep step, Func<int, bool> isArchmonster, Func<int, bool> isDungeonBoss)
            => step.Objectives.Any(objective => objective.SoulMonster is var monster && monster > 0
                && !isArchmonster(monster) && !isDungeonBoss(monster));

        /// <summary>The steps a line of dialogue hands over. Empty for the other 53,777 lines.</summary>
        public static IReadOnlyList<QuestStep> StepsHandedOverBy(long dialogId)
            => HandedOverBy.TryGetValue(dialogId, out var steps)
                ? steps
                : (IReadOnlyList<QuestStep>)Array.Empty<QuestStep>();

        /// <summary>
        /// The player has picked a reply while on a line that hands a quest over.
        /// </summary>
        /// <remarks>
        /// The capture puts the start after the reply, not on arriving at the line: the server
        /// walks the conversation to line 50071, the player picks reply 66788, and only then does
        /// <c>ief {2432}</c> go out.
        ///
        /// <b>Any reply on that line starts it, and that is a simplification.</b> A real
        /// conversation could offer "yes" and "no thanks" on the same line and only one of them
        /// ought to hand the quest over, and nothing in Ankama's data says which — the extra field
        /// their replies carry is not a quest marker, it is on 184 of the 429 captured replies and
        /// almost none of them are quest lines. Since the dialogue trees here are authored by hand,
        /// the honest fix when it matters is to say so in the tree; until then a quest line should
        /// be written with one reply.
        /// </remarks>
        public static async Task OnReplyAsync(GameSession session, long dialogId)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || dialogId <= 0) return;

            int npcId = SessionContext.State.OpenDialogueNpcId;
            foreach (var step in StepsHandedOverBy(dialogId))
            {
                await StartSharedAsync(session, step.QuestId, () => CanShareNpc(npcId));
            }

            // The Almanax offering and «El año del dragón» are Ontoral's own replies now
            // (Handlers.AlmanaxOfferingHandler): any reply of his used to take them, his farewell too.
        }

        /// <summary>
        /// The player is talking to an NPC. Tick off any objective that just wanted that.
        /// </summary>
        /// <remarks>
        /// Types 1 and 9 — "go and see #1" and "go back and see #1" — are 5,012 of the 15,547
        /// objectives, the second biggest kind after free text, and nothing was closing them.
        /// Without this a quest whose next step is "go and see Tek Abir" stops there for ever,
        /// however faithfully its dialogue is written.
        ///
        /// Only the step in hand is looked at, which <see cref="QuestLog.Tick"/> enforces anyway:
        /// walking past an NPC a later step will want must not skip the steps in between.
        /// </remarks>
        public static async Task OnTalkingToAsync(GameSession session, int npcId)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null || npcId == 0) return;

            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;

                foreach (var objective in step.Objectives)
                {
                    if (objective.NpcId != npcId) continue;
                    if (!await CompleteNpcObjectiveAsync(session, step, objective, run, npcId,
                            team: () => QuestSharing.PoolQuestItemsAsync(session, new[] { (objective.ItemId, objective.ItemCount) },
                                companion => CanShareNpc(npcId) && SharedObjective(run.QuestId, step.Id, objective.Id, out _))))
                        continue;

                    await QuestSharing.ShareQuestActionAsync(async companion =>
                    {
                        if (CanShareNpc(npcId) && SharedObjective(run.QuestId, step.Id, objective.Id, out var pending))
                            await CompleteNpcObjectiveAsync(companion, step, objective, pending, npcId);
                    },
                    quests: new[] { run.QuestId },
                    explain: companion => MissingFor(companion, objective));
                }

                if (run.QuestId == Almanax.Dragon.Quest) continue;

                // And the free-text ones that are a conversation in all but the catalogue's type:
                // "Parler à un vieux de la vieille" is a talk objective Ankama wrote as prose.
                foreach (var objective in step.Objectives)
                {
                    var binding = Bindings.Of(objective.Id);
                    if (binding == null || binding.Kind != QuestBindingKind.Talk) continue;
                    if (binding.NpcId != npcId) continue;
                    if (binding.MapId != 0 && binding.MapId != SessionContext.State.MapId) continue;

                    await CloseSharedAsync(session, binding, () => CanShareNpc(npcId));
                }
            }
        }

        internal static bool CanShareNpc(int npcId)
            => QuestSharing.Policy?.CanShareNpc(npcId) == true;

        private static async Task<bool> CompleteNpcObjectiveAsync(GameSession session, QuestStep step,
                                                                  QuestObjective objective, QuestRun run, int npcId,
                                                                  Func<Task<bool>>? team = null)
        {
            if (run.Finished || run.StepId != step.Id || run.Done.Contains(objective.Id)) return false;
            if (run.QuestId == Almanax.Dragon.Quest
                || run.QuestId == Handlers.AlmanaxOfferingHandler.CompensationQuest
                || !Revealed(step, objective, run)) return false;

            long mapId = SessionContext.State.MapId;
            var tree = NpcDialogues.For(npcId, mapId);
            // Authored replies and the Almanax offering handle their own hand-ins.
            if (tree?.HasReplyFor(objective.Id) == true || NpcDialogues.AnyHasReplyFor(npcId, objective.Id)) return false;
            if (Bindings.Of(objective.Id)?.Kind == QuestBindingKind.Reply) return false;
            var authoredOrder = Bindings.Of(objective.Id);
            if (authoredOrder?.Kind == QuestBindingKind.Order &&
                ((authoredOrder.NpcId != 0 && authoredOrder.NpcId != npcId) ||
                 (authoredOrder.MapId != 0 && authoredOrder.MapId != mapId))) return false;
            // «Go and see #1» that the guide makes a fight: the win closes it, not the hello
            // (1584's timorous Vintydes, 9309, is stopped by fighting him alone).
            if (Bindings.Of(objective.Id)?.Kind == QuestBindingKind.Beat) return false;
            if (Almanax.IsOffering(run.QuestId)
                && (npcId == Almanax.Giver || !Handlers.AlmanaxOfferingHandler.MaySeeTheSaint(run.QuestId))) return false;
            if (objective.MapId != 0 && objective.MapId != mapId && StandsOn(npcId, objective.MapId)) return false;

            if (objective.ItemId != 0 && objective.ConsumesItems
                && Handlers.DungeonHandler.TakesAtTheDoor(npcId, mapId, objective.ItemId)) return false;
            // The master's: what he and the companions following him lack, out of the team's bags.
            if (objective.ItemId != 0 && objective.ConsumesItems && team != null && !await team()) return false;
            if (objective.ItemId != 0 && !await HandOverAsync(session, objective)) return false;
            if (objective.SoulMonster != 0 && !await HandOverSoulsAsync(session, objective)) return false;

            await TickAsync(session, run.QuestId, objective.Id);
            return true;
        }

        /// <summary>
        /// Whether the NPC stands on that map at all. A conversation objective naming a map he is
        /// never on -- 1631's «go back and see Ganymed» on the temple's book room -- is the catalogue
        /// being older than the world, and talking to him wherever he stands does it.
        /// </summary>
        private static bool StandsOn(int npcId, long mapId)
        {
            foreach (var spawn in Npcs.Of(mapId))
            {
                if (spawn.NpcId == npcId) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a conversation objective has come up yet in its step.
        /// </summary>
        /// <remarks>
        /// The real server reveals a step's objectives as they become relevant (a growing prefix,
        /// see Shown), and a hello only closes the ones that are there. 1629
        /// asks to see Master Curro twice -- 9656 on arriving, 10015 with the ring -- and one hello
        /// closed both, the quest done before a single resource was gathered. So «go back and see
        /// #1» (type 9) waits for everything listed before it, and «go and see #1» (type 1) for
        /// whatever before it is not another conversation: five people to visit in one step
        /// («Un pueblo sobre las nubes») are still visited in any order. A reply, a hand-over and a
        /// fight wait for the visits before them too: Nowa was taken to the militia by whoever had
        /// never talked to him. What a row of its own closes -- a book read, a place reached -- does not.
        /// </remarks>
        private static bool Revealed(QuestStep step, QuestObjective objective, QuestRun run)
            => Revealed(Log, step, objective, run);

        private static bool Revealed(QuestLog? log, QuestStep step, QuestObjective objective, QuestRun run)
        {
            if (!run.IncludesObjective(objective.Id)) return false;
            // What its binding asks to come first: the castle's gate of «Jamais deux sans trois» is
            // gone to once the three wabbits have been heard out, though the catalogue lists it
            // after three conversations, which never hold anything back -- a walk past the castle
            // ticked it before the first wabbit.
            var own = Bindings.Of(objective.Id);
            if (own != null && own.Kind != QuestBindingKind.Objectives
                && own.AfterObjectives.Any(before => !run.Done.Contains(before) && log?.ObjectiveDone(before) != true))
                return false;

            bool anyOrder = own?.AnyOrder == true;
            bool pastVisits = objective.TypeId == QuestCatalogue.GoToSee
                || own is { Kind: not (QuestBindingKind.Order or QuestBindingKind.Beat) } && objective.TypeId != QuestCatalogue.GoBackToSee;
            foreach (var before in step.Objectives)
            {
                if (before.Id == objective.Id) return true;
                if (!run.IncludesObjective(before.Id) || run.Done.Contains(before.Id)) continue;
                if (anyOrder && Bindings.Of(before.Id)?.AnyOrder == true) continue;
                if (Bindings.Of(before.Id)?.AfterObjectives.Contains(objective.Id) == true) continue;
                if (before.TypeId != QuestCatalogue.GoToSee || !pastVisits) return false;
            }
            return true;
        }

        /// <summary>
        /// The items an objective asks for, checked and — when it says so — taken.
        /// </summary>
        /// <remarks>
        /// The difference between the two types is the whole of it. "Montrer à X" is shown and kept;
        /// "Ramener à X" is handed over and gone. Treating them alike either robs a player of
        /// something they were only asked to display, or lets one objective be finished five times
        /// with the same five ortie.
        ///
        /// Silent when the items are not there, because this runs on every hello: saying "you are
        /// missing three ortie" to somebody who only walked past would be chat noise on every step
        /// of every quest that ends at an NPC.
        /// </remarks>
        /// <summary>
        /// Whether an objective of a quest in hand is still behind others of its step: a reply
        /// that does it is not offered yet. Erty's «Hablarle de la conversación con Ramón Santo»
        /// showed from the first talk and did nothing. False for an objective of no quest in hand,
        /// so the replies written to be always there keep their old behaviour.
        /// </summary>
        public static bool NotYetRevealed(int objectiveId)
        {
            var log = Log;
            if (log == null || _book == null || objectiveId == 0) return false;
            foreach (var run in log.Doing())
            {
                var step = _book.Step(run.StepId);
                var objective = step?.Objectives.FirstOrDefault(o => o.Id == objectiveId);
                if (step == null || objective == null) continue;
                return !run.Done.Contains(objectiveId) && !Revealed(step, objective, run);
            }
            return false;
        }

        /// <summary>
        /// Those of <paramref name="objectives"/> that the step of <paramref name="objectiveId"/> lists
        /// after it, in the order it lists them: they may open only once it is done.
        /// </summary>
        internal static IReadOnlyList<int> ListedBehind(int objectiveId, IReadOnlyList<int> objectives)
        {
            var own = _book?.Objective(objectiveId);
            var step = own == null ? null : _book!.Step(own.StepId);
            if (step == null) return Array.Empty<int>();
            return step.Objectives.Select(o => o.Id).SkipWhile(id => id != objectiveId).Skip(1)
                                  .Where(objectives.Contains).ToList();
        }

        // The client uses Poolay ticks for both outcomes. The spy actually gives
        // stolen documents. Existing characters who received ticks instead can still turn them in.
        internal static int DeliveryItem(GameSession session, QuestObjective objective)
            => objective.Id == 2738 && objective.ItemId == 9978 && Equipment.HowMany(session, 9113) > 0
                ? 9113 : objective.ItemId;

        /// <summary>
        /// Whether what an objective asks to hand over is carried: true for one that asks for no
        /// item nor soul. A reply that does a «bring» objective is offered only then -- Cindy Cato's
        /// fifteen boxes, Kerubim's purse for Primir, the Professor's soul of Thor Pestruz.
        /// </summary>
        public static bool CanHandOver(int objectiveId)
        {
            if (_book == null || objectiveId == 0) return true;
            if (Log?.ObjectiveDone(objectiveId) == true) return true;
            if (!MapClearForReply(Bindings.Of(objectiveId), SessionContext.State.MapId, MobSpawnManager.HasGroups)) return false;
            var objective = _book.Objective(objectiveId);
            if (objective == null) return true;
            if (objective.SoulMonster != 0) return SoulsCarried(objective.SoulMonster) >= objective.SoulCount;
            if (objective.ItemId == 0) return true;
            return Equipment.HowMany(SessionContext.Current, DeliveryItem(SessionContext.Current, objective)) >= Math.Max(1, objective.ItemCount);
        }

        /// <summary>How many souls of a monster the full soul stones carried hold.</summary>
        private static long SoulsCarried(int monster)
            => Equipment.All(SessionContext.Current).Sum(stone => (long)stone.Effects.Count(e => SoulCapture.MonsterOf(e) == monster)
                                          * Math.Max(0, stone.Quantity));

        /// <summary>
        /// Whether a reply that does these objectives can be offered for what is carried: all their
        /// items, or -- a partial hand-over -- the items or souls of one still to do: Tungusa takes
        /// whichever of the five souls for Talma Esmya are brought, the rest another time.
        /// </summary>
        public static bool HandsOverEnough(IEnumerable<int> objectiveIds, bool partial)
        {
            if (!partial) return objectiveIds.All(CanHandOver);
            var log = Log;
            return objectiveIds.Any(id =>
            {
                if (log?.ObjectiveDone(id) == true) return false;
                var objective = _book?.Objective(id);
                if (objective == null) return false;
                if (objective.SoulMonster != 0) return SoulsCarried(objective.SoulMonster) >= objective.SoulCount;
                return objective.ItemId != 0
                       && Equipment.HowMany(SessionContext.Current, DeliveryItem(SessionContext.Current, objective)) >= Math.Max(1, objective.ItemCount);
            });
        }

        private static async Task<bool> HandOverAsync(GameSession session, QuestObjective objective)
        {
            var stream = session.Stream;
            int itemId = DeliveryItem(session, objective);
            int wanted = Math.Max(1, objective.ItemCount);
            if (Equipment.HowMany(session, itemId) < wanted) return false;

            if (!objective.ConsumesItems) return true;

            // A follower handed over leaves his slot and the character is drawn without him:
            // Mimicandy given to Riberico («Tesorfanato») kept walking behind the player.
            bool taken = await QuestFollowers.TakeAsync(stream, itemId, wanted);
            if (!taken)
            {
                Console.WriteLine($"[Quests] Could not collect {wanted}x{itemId} " +
                                  $"for objective {objective.Id}; it is left unmarked.");
                return false;
            }

            // What a hand-over takes is said in the chat, as when a conversation takes an item.
            await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, wanted, itemId));
            return true;
        }

        /// <summary>
        /// The souls an objective asks for, taken out of the full soul stones that hold them.
        /// </summary>
        /// <remarks>
        /// A full stone keeps one 623 (4058 for named stones) a soul (SoulCapture): the monster
        /// in value and its grade in diceNum. Only the souls asked for leave the stone, and the stone
        /// goes when it holds none: Otomai's assistant says she takes nothing but what she needs
        /// (50379), and a guide to the quest that a stone can be filled with several monsters before
        /// she is seen (next-stage.fr, «Quête Dofus Ocre»). INFERRED for anyone else who asks for a
        /// soul. Stones holding the fewest souls go first, other effects stay, and
        /// all of it goes in one transaction. The earlier server-generated field order is also recognized.
        /// </remarks>
        private static async Task<bool> HandOverSoulsAsync(GameSession session, QuestObjective objective)
        {
            int monster = objective.SoulMonster, wanted = objective.SoulCount;
            var changes = SoulCapture.PlanHandOver(Equipment.All(session), monster, wanted, DatabaseManager.NextItemUid);
            if (changes == null) return false;
            if (!DatabaseManager.ApplySoulStoneChanges(session.CharacterId, changes))
            {
                Console.WriteLine($"[Quests] Could not collect souls for objective {objective.Id}; it is left unmarked.");
                return false;
            }
            var removed = changes.Select(c => (c.Original.Template,
                Count: c.Original.Quantity - c.Remaining.Sum(p => p.Quantity))).ToList();
            Equipment.ApplySoulStoneChanges(session, changes);
            foreach (var change in changes)
            {
                if (change.Remaining.Count == 0)
                    await session.SendAsync(InventoryMessages.StackRemaining(change.Original.Uid, 0));
                else
                {
                    await session.SendAsync(new Game.ObjectModifiedEvent(
                        InventoryMessages.FromCatalogue.InventoryItem(change.Original)));
                    foreach (var part in change.Remaining.Skip(1))
                        await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                            InventoryMessages.FromCatalogue.InventoryItem(Equipment.ByUid(session, part.Uid)!)));
                }
            }
            foreach (var (template, count) in removed)
                for (int n = 0; n < count; n++)
                    await Achievements.CountAsync(session, "EI", template, defer: session.Stream == null);
            await InventoryMessages.WeighAsync(session);
            Console.WriteLine($"[Quests] {wanted} soul(s) of {monster} handed over for objective {objective.Id}.");
            return true;
        }

        /// <summary>The bindings from free-text objectives to the things that finish them.</summary>
        public static QuestBindingBook Bindings { get; private set; } = new QuestBindingBook();

        /// <summary>
        /// The quests' authored content read again -- the bindings and the criteria -- while the
        /// server runs: the harness's «reload», so that a quest being written can be played without
        /// a restart throwing every client out. The catalogue itself is the client's and stays.
        /// </summary>
        public static void ReloadContent()
        {
            Bindings = QuestBindingContent.Load(
                Jondo.Unity.Launcher.Paths.ContentFile(QuestBindingContent.AuthoredFile),
                Console.WriteLine);
            Jondo.Unity.World.Quests.QuestCriteria.Forget();
        }

        /// <summary>
        /// The player has clicked something a quest cares about.
        /// </summary>
        /// <remarks>
        /// This is what the tutorial capture shows and what nothing did before. Six clicks on the
        /// six elements 541424-541429, and after each one the client asks <c>ieo {1629}</c> — where
        /// has quest 1629 got to. It asks because the click moved it on.
        ///
        /// Only the step in hand counts, which <see cref="QuestLog.Tick"/> enforces: clicking a
        /// stele a later step will want must not skip the steps in between, and clicking one from a
        /// quest already finished must do nothing at all.
        ///
        /// Returns whether anything happened, so the caller knows whether the click was answered.
        /// </remarks>
        public static async Task<bool> OnInteractiveUsedAsync(GameSession session, long mapId, int elementId, int skillInstanceId = 0,
            Action<QuestBinding>? completedInspection = null, Action<QuestBinding>? continuedInspection = null,
            Action? refusedInspection = null)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            var log = Log;
            if (log == null || _book == null) return false;

            bool moved = false;
            QuestBinding? refused = null;

            // A prop of the scene: its use is already noted down (InteractiveActionHandler), and it may
            // be what another element of the row was waiting for, so the map's elements go out again.
            // Its row's mark is noted down too: an element once used is remembered for good, so a scene
            // that asks again for the same one (Badmorva's barrel) waits for the mark of its own quest.
            var props = Bindings.PropAt(mapId, elementId).Where(ShouldSee).ToList();
            if (props.Count > 0)
            {
                foreach (var prop in props)
                    if (prop.Marks != 0 && SessionContext.State.ElementsUsed.Add(prop.Marks))
                        DatabaseManager.RememberElement(GameState.CharacterId, prop.Marks);
                var ficha = DatabaseManager.GetCharacterById(GameState.CharacterId);
                if (ficha != null)
                {
                    await MapInformationService.Live.RefreshActorsAsync(session, ficha);
                }
                Console.WriteLine($"[Quests] Element {elementId} of map {mapId} used for the scene.");
                return true;
            }

            // One objective per press: the cellar's tap is looked at first and filled with lemonade
            // on a second press, two iwo in «Matarratas»' capture.
            foreach (var binding in Bindings.At(mapId, elementId))
            {
                if (binding.AfterElement != 0 && !SessionContext.State.ElementsUsed.Contains(binding.AfterElement)) continue;
                // Lucius Drago. The ritual summons a speaking NPC. Only winning
                // his fight closes the objective, so retreat and defeat can be retried.
                if (binding.QuestId == 125 && binding.ObjectiveId == 10190)
                {
                    if (log.Run(125) == null || !log.ObjectiveDone(10189) || log.ObjectiveDone(10190)
                        || !ItemCriteria.Holds("PO=17269")) continue;
                    if (!session.State.ElementsUsed.Contains(-12501))
                    {
                        if (!DragoCircleReady(session) ||
                            !await Equipment.TakeAndRememberUseAsync(session, 17268, 1, -12501)) return false;
                    }
                    await Handlers.NpcHandler.ComesInAsync(session, binding.ShowsNpc, includeQuestActors: true);
                    return true;
                }
                // A random pick («pick»): a candidate the draw left out does nothing for the quest,
                // the dud traps of «The Hunt Is On!».
                if (!PickCounts(binding, QuestPicks.ElementKey(mapId, elementId))) continue;
                // A fight fought elsewhere: the Purple Dofus's stele of «Como alma en pena» takes the
                // character to the labyrinth room where the age-old minogolem waits.
                if (binding.Kind == QuestBindingKind.Beat && binding.Fight != null)
                {
                    if (await FightElsewhereAsync(session, binding)) { moved = true; break; }
                    continue;
                }
                // A fight's element: pressing it brings the monsters out, and beating them is what
                // does the objective (the old stump of «Restauración rápida» and its two milimulous).
                if (binding.Kind == QuestBindingKind.Beat && binding.SpawnsMonster != 0)
                {
                    // Won already, and its element pressed again: what the fight earned is picked
                    // up («marks»), the soul dust of a tomb of «Examen de paso».
                    // Ticked here and not closed: closing a row with monsters brings them out again.
                    if (binding.Marks != 0 && SessionContext.State.ElementsUsed.Contains(binding.Marks))
                    {
                        if (!InHand(binding)) continue;
                        await TickAsync(session, binding.QuestId, binding.ObjectiveId);
                        moved = true;
                        break;
                    }
                    if (await BringOutAsync(session, binding)) { moved = true; break; }
                    continue;
                }
                if (binding.Kind != QuestBindingKind.Click) continue;
                if (binding.ObjectiveId == 4628 && !SainBallotin.Paired(session.State, true)) continue;
                if (binding.QuestId == SnowmanContestQuest && !PlayerCriteria.Met("Qt<642,300", mapId)) continue;
                if (!binding.AppliesToClick(condition => ItemCriteria.Holds(condition))) continue;
                // Only the named action counts: «Ir a Astrub.» of a temple's statue is a way, not a prayer.
                var elementAction = binding.ElementActions.GetValueOrDefault((mapId, elementId));
                if (elementAction.Read) continue;
                int skillName = elementAction.SkillName == 0 ? binding.SkillName : elementAction.SkillName;
                if (skillName != 0
                    && (!InteractiveRegistry.TryResolveUse(mapId, elementId, skillInstanceId, out _, out var picked)
                        || picked.SkillNameId != skillName)) continue;
                // It asks something the character does not have, and has said so.
                if (InHand(binding) && await RefusesAsync(session, binding)) { refused = binding; continue; }
                // These personal consequences (e.g. Ougah's blessed mushroom) are rolled
                // only after an eligible click actually validates its own pending objective.
                // Neither a teammate nor a replay of an already-completed objective can roll.
                if (binding.ClickOutcomes.Count > 0)
                {
                    if (SessionContext.State.IsInFight || SessionContext.State.FightId != 0
                        || !InHand(binding)) continue;
                    if (!await CloseAsync(session, binding)) continue;
                    if (Log?.ObjectiveDone(binding.ObjectiveId) == true)
                        await PlayClickOutcomeAsync(session, binding);
                    moved = true;
                    break;
                }
                // A room to clear first: with a group still on the map the element does nothing.
                if (binding.MapCleared && MobSpawnManager.HasGroups(mapId))
                {
                    Console.WriteLine($"[Quests] Objective {binding.ObjectiveId}: element {elementId} of map {mapId} pressed with monsters still there.");
                    continue;
                }
                // A trail («within»): each map's clue only while the previous one is fresh, the
                // tuft of grass and the tree of «L'allégorie de la taverne».
                if (binding.Within > 0)
                {
                    if (await FollowTrailAsync(session, binding, mapId, elementId)) { moved = true; break; }
                    continue;
                }
                // Some objectives require distinct props even on the same map, and must survive a relog.
                if (binding.AllElements)
                {
                    if (await UseDistinctElementAsync(session, binding, mapId, elementId))
                    {
                        if (Log?.ObjectiveDone(binding.ObjectiveId) == true) completedInspection?.Invoke(binding);
                        else continuedInspection?.Invoke(binding);
                        await ReleaseInspectionAsync(session, binding, mapId, elementId, skillInstanceId);
                        moved = true;
                        break;
                    }
                    continue;
                }
                // One item per element, up to the row's count: a leaf from each of the four bushes.
                if (binding.GivesEach)
                {
                    if (binding.DepleteOnGather)
                    {
                        if (!InHand(binding)) continue;
                        Task<bool> Give() => GiveEachAsync(session, binding, mapId, elementId);
                        // A bag that already holds all it may is told so at once, without the gesture.
                        if (WouldGiveEach(session, binding, mapId, elementId))
                            await QuestHarvests.GatherAsync(session, binding, mapId, elementId, async () =>
                            {
                                if (!await Give()) return false;
                                await AfterGivingEachAsync(session, binding, mapId, elementId);
                                return true;
                            });
                        else await QuestHarvests.UseAsync(session, binding, mapId, elementId, Give);
                        return true;
                    }
                    else
                    {
                        if (!binding.RepeatGives && SessionContext.State.QuestElementsTaken.Contains((binding.ObjectiveId, elementId))) continue;
                        if (!await GiveEachAsync(session, binding, mapId, elementId))
                        {
                            if (!binding.OnlyGives && InHand(binding) && CarriesEveryOne(binding))
                            {
                                await TickAsync(session, binding.QuestId, binding.ObjectiveId);
                                moved = true;
                                break;
                            }
                            continue;
                        }
                        if (binding.RepeatGives) await ReleaseInspectionAsync(session, binding, mapId, elementId, skillInstanceId);
                        else SessionContext.State.QuestElementsTaken.Add((binding.ObjectiveId, elementId));
                    }
                    await AfterGivingEachAsync(session, binding, mapId, elementId);
                    moved = true;
                    break;
                }
                // One press per map of the row's list, and the objective is done with the last map's:
                // the four bushes of «Sigue la pista de las bayas». Noted for the session only, as the
                // elements of a «givesEach» row are; a character who comes back inspects them again.
                if (binding.AllMaps)
                {
                    if (!InHand(binding)) continue;
                    var taken = SessionContext.State.QuestElementsTaken;
                    taken.Add((binding.ObjectiveId, elementId));
                    bool everyMap = binding.Elements.GroupBy(e => e.MapId)
                        .All(maps => maps.Any(e => taken.Contains((binding.ObjectiveId, e.ElementId))));
                    if (!everyMap)
                    {
                        continuedInspection?.Invoke(binding);
                        await ReleaseInspectionAsync(session, binding, mapId, elementId, skillInstanceId);
                        Console.WriteLine($"[Quests] Objective {binding.ObjectiveId}: element {elementId} of map {mapId} inspected, more to go.");
                        moved = true;
                        break;
                    }
                }
                // Several presses for one objective («hazlo tres veces»): each one counted, the last
                // one ticks it.
                if (binding.Times > 1)
                {
                    if (!InHand(binding)) continue;
                    var counting = Log?.Run(binding.QuestId);
                    if (counting == null) continue;
                    if (!CountTowards(counting, binding.ObjectiveId, binding.Times))
                    {
                        // A partial inspection still owns the click, including StayOnMap.
                        // It must not be reported as a completed objective or open scenery.
                        continuedInspection?.Invoke(binding);
                        await ReleaseInspectionAsync(session, binding, mapId, elementId, skillInstanceId);
                        Console.WriteLine($"[Quests] Objective {binding.ObjectiveId}: element {elementId} of map {mapId} pressed, {counting.Counted[binding.ObjectiveId]} of {binding.Times}.");
                        moved = true;
                        break;
                    }
                }
                if (await CloseSharedAsync(session, binding,
                    () => binding.AfterElement == 0 || SessionContext.State.ElementsUsed.Contains(binding.AfterElement)))
                {
                    if (binding.Lots != null && Log?.ObjectiveDone(binding.ObjectiveId) != true)
                    {
                        // Revealing the tokens and placing each partial offering leave the
                        // same objective pending. Release its interaction for the next lot.
                        continuedInspection?.Invoke(binding);
                        await ReleaseInspectionAsync(session, binding, mapId, elementId, skillInstanceId);
                        moved = true;
                        break;
                    }
                    completedInspection?.Invoke(binding);
                    // Tick refreshes the map, but does not end the client's pending use.
                    // Passive quest props need the same release as an inspection sharing a
                    // registered action: the cellar barrel has a second click on this map.
                    // Registered travel still acknowledges its own use in the caller.
                    if (session.MapId == mapId && (binding.StayOnMap || !InteractiveRegistry.HasActionsAt(mapId, elementId)))
                        await ReleaseInspectionAsync(session, binding, mapId, elementId, skillInstanceId);
                    moved = true;
                    break;
                }
            }

            if (moved) return true;
            SayWhyNot(mapId, elementId);
            if (refused == null) return false;

            // The refusal is the whole answer: Otomaï's grindstone is also a miner's workshop, and
            // whoever was told their trade is too low was shown its recipes right after.
            refusedInspection?.Invoke();
            await ReleaseInspectionAsync(session, refused, mapId, elementId, skillInstanceId);
            return true;
        }

        /// <summary>Whether a click's element asks for something the character does not have; if so, it is said.</summary>
        private static async Task<bool> RefusesAsync(GameSession session, QuestBinding binding)
        {
            if (binding.Kind != QuestBindingKind.Click || binding.Criterion.Length == 0 || ItemCriteria.Holds(binding.Criterion))
                return false;
            Console.WriteLine($"[Quests] Objective {binding.ObjectiveId}: «{binding.Criterion}» not met.");
            await session.SendAsync(binding.Refuses != 0
                ? new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, binding.Refuses, [])
                : new Game.TextInformationEvent(Game.TextInformationType.TextInformationError, ItemCriteria.RefusalOf(binding.Criterion), []));
            return true;
        }

        /// <summary>
        /// Whether a candidate of a row counts for the character playing: always for a row with no
        /// «pick», otherwise only if this character's draw of the run in hand picked it. A quest
        /// not in hand picks nothing.
        /// </summary>
        public static bool PickCounts(QuestBinding binding, string candidate)
        {
            if (binding.Pick == 0) return true;
            return IsPicked(binding.QuestId, binding.PickName, candidate);
        }

        /// <summary>
        /// Whether <paramref name="candidate"/> (<see cref="QuestPicks.ElementKey"/> or
        /// <see cref="QuestPicks.MapKey"/>) is picked for this character in the draw
        /// <paramref name="name"/> of a quest, for whatever needs the same draw as the quest's
        /// objectives: the poacher's direction of «The Hunt Is On!» deciding which of its teleport
        /// or fight rows applies. False when the quest is not in hand.
        /// </summary>
        public static bool IsPicked(int questId, string name, string candidate)
        {
            var run = Log?.Run(questId);
            if (run == null || run.Finished) return false;
            return Bindings.IsPicked(questId, name, candidate, SessionContext.State.CharacterId, run.Seed);
        }

        // Finish a quest-owned use that returns without travelling. A map snapshot
        // does not acknowledge the action; the client must be released explicitly.
        private static async Task ReleaseInspectionAsync(GameSession session, QuestBinding binding,
            long mapId, int elementId, int skillInstanceId)
        {
            int skill = binding.SkillId;
            if (InteractiveRegistry.TryResolveUse(mapId, elementId, skillInstanceId, out _, out var action))
                skill = action.SkillId;
            var source = Interactives.ByElementId(mapId, elementId);
            await session.SendAsync(InteractiveUseMessages.Started(session, elementId, skill));
            if (InteractiveRegistry.HasActionsAt(mapId, elementId))
                await InteractiveUseMessages.ReleaseAsync(session, elementId, skill, source.Cell, binding.TypeId);
            else
            {
                // Recompute the remaining quest actions, not the one just completed.
                // After the barrel's first use the lemonade action remains; after the
                // second it is passive decor again. A partial inspection keeps its skill.
                var declaration = MapInteractiveMessages.Snapshot(mapId, session.AccountId).Elements
                    .FirstOrDefault(element => element.ElementId == elementId);
                await session.SendAsync(InteractiveUseMessages.Ended(elementId));
                await session.SendAsync(new Game.StatedElementUpdatedEvent(new(elementId, source.Cell, 0, true)));
                if (declaration != null)
                    await session.SendAsync(new Game.InteractiveElementUpdatedEvent(declaration));
            }
        }

        private static async Task PlayClickOutcomeAsync(GameSession session, QuestBinding binding)
        {
            var outcome = QuestClickOutcome.Pick(binding.ClickOutcomes, n => Random.Shared.Next(n));
            if (outcome == null) return;
            Console.WriteLine($"[Quests] Objective {binding.ObjectiveId} consequence: item={outcome.Item}, monster={outcome.Monster}, map={outcome.ToMap}.");
            if (outcome.Item > 0)
            {
                // The frozen present awards a shop consumable on each eligible
                // completion, even if a previous day's reward is still in the bag.
                if (binding.QuestId == KwismasPrison.Quest || Equipment.HowMany(session, outcome.Item) == 0)
                    await QuestFollowers.GiveAsync(session.Stream, outcome.Item, 1);
            }
            else if (outcome.Monster > 0)
            {
                await Handlers.ScriptedFightHandler.StartAsync(session,
                    new NpcFights.Fight
                    {
                        Monsters = new[] { (outcome.Monster, outcome.Grade) },
                        Solo = true
                    }, SessionContext.State.MapId);
            }
            else if (outcome.ToMap > 0)
                await Handlers.TeleportHandler.ToMapAsync(session, outcome.ToMap, outcome.ToCell);
        }

        /// <summary>
        /// A quest's element pressed to no effect: one line per row of it saying what held it back,
        /// so a click that does nothing can be told apart from one the quest is not at yet.
        /// </summary>
        private static void SayWhyNot(long mapId, int elementId)
        {
            var rows = Bindings.At(mapId, elementId);
            if (rows.Count == 0) return;
            var log = Log;
            foreach (var binding in rows)
            {
                var run = log?.Run(binding.QuestId);
                int waits = run == null ? 0
                    : binding.AfterObjectives.FirstOrDefault(b => !run.Done.Contains(b) && log?.ObjectiveDone(b) != true);
                string why = log == null ? "no journal"
                    : run == null ? "quest not under way"
                    : run.Finished ? "quest finished"
                    : run.Done.Contains(binding.ObjectiveId) ? "objective already done"
                    : _book?.Step(run.StepId)?.Objectives.Any(o => o.Id == binding.ObjectiveId) != true ? $"objective not in step {run.StepId}"
                    : waits != 0 ? $"waits for objective {waits}"
                    : binding.AfterElement != 0 && !SessionContext.State.ElementsUsed.Contains(binding.AfterElement)
                        ? $"waits for element {binding.AfterElement}"
                    : binding.Gives.Count > 0 && binding.Gives.All(g => Equipment.HowMany(SessionContext.Current, g.Item) >= (binding.GivesEach ? g.Count : 1)) ? "what it gives is already carried"
                    : "refused further on";
                Console.WriteLine($"[Quests] Element {elementId} of map {mapId} pressed for objective {binding.ObjectiveId} " +
                                  $"of quest {binding.QuestId}: {why}.");
            }
        }

        /// <summary>
        /// Whether a binding's objective is the character's to do now: its quest under way, the objective
        /// on the step in hand, revealed, not done, and every objective it waits for done.
        /// </summary>
        private static bool InHand(QuestBinding binding)
        {
            var log = Log;
            if (log == null || _book == null) return false;
            var run = log.Run(binding.QuestId);
            if (run == null || run.Finished || run.Done.Contains(binding.ObjectiveId)) return false;
            var step = _book.Step(run.StepId);
            var objective = step?.Objectives.FirstOrDefault(o => o.Id == binding.ObjectiveId);
            if (step == null || objective == null || !Revealed(step, objective, run)) return false;
            foreach (int before in binding.AfterObjectives)
            {
                if (!run.Done.Contains(before) && !log.ObjectiveDone(before)) return false;
            }
            return true;
        }

        /// <summary>
        /// Whether every item a «givesEach» row hands over is in the bag: one of each element's own,
        /// or the row's count of what it gives.
        /// </summary>
        private static async Task<bool> UseDistinctElementAsync(GameSession session, QuestBinding binding, long mapId, int elementId)
        {
            if (!InHand(binding) || binding.Requires.Any(r => Equipment.HowMany(session, r.Item) < r.Count)
                || binding.Worn.Any(w => Equipment.HowManyWorn(session, w.Item) < w.Count)) return false;
            var run = Log?.Run(binding.QuestId);
            if (run == null) return false;
            var elements = binding.Elements.Distinct().OrderBy(e => e.MapId).ThenBy(e => e.ElementId).ToArray();
            // Signed int masks are intentionally limited to 30 elements. Malformed content cannot count anything.
            if (elements.Length == 0 || elements.Length > 30) return false;
            int index = Array.FindIndex(elements, e => e.MapId == mapId && e.ElementId == elementId);
            if (index < 0) return false;
            int bit = 1 << index;
            int old = run.Counted.GetValueOrDefault(binding.ObjectiveId);
            if ((old & bit) != 0) return binding.ElementActions.Count > 0;
            if (binding.GivesEach && !await GiveEachAsync(session, binding, mapId, elementId)) return false;
            int next = old | bit;
            if (binding.GivesEach && binding.OnlyGives)
            {
                // Gathering sites are personal and persisted even after the last prop.
                // The native bring-item objective stays pending until its actual hand-in.
                run.Counted[binding.ObjectiveId] = next;
                Save(run.QuestId, run);
            }
            else if (next == (1 << elements.Length) - 1)
            {
                if (binding.GivesEach && !CarriesEveryOne(binding)) return false;
                run.Counted.Remove(binding.ObjectiveId);
                if (binding.GivesEach)
                    await TickAsync(session, binding.QuestId, binding.ObjectiveId);
                else if (!await CloseAsync(session, binding))
                {
                    if (old != 0) run.Counted[binding.ObjectiveId] = old;
                    return false;
                }
            }
            else
            {
                run.Counted[binding.ObjectiveId] = next;
                Save(run.QuestId, run);
            }
            if (binding.GivesEach && binding.SpawnAt(mapId, elementId) is { } wakes
                && (wakes.Chance == 0 || Random.Shared.Next(100) < wakes.Chance))
                await SpawnAsync(session, binding, wakes);
            return true;
        }

        /// <summary>Whether a press on a «givesEach» row's element has something left to hand over.</summary>
        private static bool WouldGiveEach(GameSession session, QuestBinding binding, long mapId, int elementId)
            => binding.Requires.All(r => Equipment.HowMany(session, r.Item) >= r.Count)
               && (binding.ElementItems.TryGetValue((mapId, elementId), out int own)
                   ? Equipment.HowMany(session, own) < 1
                   : binding.Gives.Any(g => Equipment.HowMany(session, g.Item) < g.Count));

        private static async Task AfterGivingEachAsync(GameSession session, QuestBinding binding, long mapId, int elementId)
        {
            // What guards the element: the dostrogo a dodoune egg wakes up, now and then.
            if (binding.SpawnAt(mapId, elementId) is { } wakes
                && (wakes.Chance == 0 || Random.Shared.Next(100) < wakes.Chance))
                await SpawnAsync(session, binding, wakes);
            if (!binding.OnlyGives && CarriesEveryOne(binding))
                await TickAsync(session, binding.QuestId, binding.ObjectiveId);
        }

        private static bool CarriesEveryOne(QuestBinding binding)
            => binding.ElementItems.Count > 0
                ? binding.ElementItems.Values.Distinct().All(item => Equipment.HowMany(SessionContext.Current, item) >= 1)
                : binding.Gives.All(g => Equipment.HowMany(SessionContext.Current, g.Item) >= g.Count);

        /// <summary>
        /// One of a «givesEach» row's items, when its objective is the character's to do and fewer
        /// than the row's count are carried. Nothing is marked.
        /// </summary>
        private static async Task<bool> GiveEachAsync(GameSession session, QuestBinding binding, long mapId, int elementId)
        {
            if (binding.RepeatGives && binding.Criterion.Length > 0 && !ItemCriteria.Holds(binding.Criterion)) return false;
            var stream = session.Stream;
            var log = Log;
            if (log == null || _book == null) return false;
            var run = log.Run(binding.QuestId);
            if (run == null || run.Finished || run.Done.Contains(binding.ObjectiveId)) return false;
            var step = _book.Step(run.StepId);
            var objective = step?.Objectives.FirstOrDefault(o => o.Id == binding.ObjectiveId);
            if (step == null || objective == null || !Revealed(step, objective, run)) return false;
            // What the gathering is done with: the eternales' powder comes off with Dlim's dust catcher.
            foreach (var (needed, count) in binding.Requires)
            {
                if (Equipment.HowMany(session, needed) >= count) continue;
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationError, InfoMessages.MissingItem, []));
                return false;
            }
            bool gave = false;
            var gives = binding.ElementItems.TryGetValue((mapId, elementId), out int own)
                ? new[] { (own, 1) }
                : binding.Gives.ToArray();
            foreach (var (item, count) in gives)
            {
                int amount = Math.Min(binding.EachCount, count - Equipment.HowMany(session, item));
                if (amount <= 0) continue;
                if (!await QuestFollowers.GiveAsync(stream, item, amount)) continue;
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, amount, item));
                gave = true;
            }
            // What the place says when it gives: each of the goblin's four hiding places has its own line.
            int says = binding.ElementSays.TryGetValue((mapId, elementId), out int line) ? line : binding.Says;
            if (gave && binding.AllElements && binding.SpendsRequired)
                await SpendAsync(session, binding);

            if (gave && says != 0)
            {
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, says, []));
            }
            return gave;
        }

        /// <summary>
        /// One press on an element of a trail («within»): its clue handed over when it is the next map
        /// of the trail and the previous clue is fresh; nothing at all when the trail has gone cold,
        /// until a reply rearms it (<see cref="RearmTrailAsync"/>).
        /// </summary>
        private static async Task<bool> FollowTrailAsync(GameSession session, QuestBinding binding, long mapId, int elementId)
        {
            if (!InHand(binding)) return false;
            int Held(int gid) => Equipment.HowMany(session, gid);
            long Age(int gid) => Equipment.MinutesSinceReceived(session, gid, Jondo.Unity.World.Quests.QuestCriterion.Now);
            var verdict = binding.Trail(mapId, elementId, Held, Age);
            if (verdict != QuestTrail.Next)
            {
                Console.WriteLine($"[Quests] Objective {binding.ObjectiveId}: trail element {elementId} of map {mapId} is {verdict}.");
                return false;
            }
            if (!await GiveEachAsync(session, binding, mapId, elementId)) return false;
            SessionContext.State.QuestElementsTaken.Add((binding.ObjectiveId, elementId));
            Console.WriteLine($"[Quests] Objective {binding.ObjectiveId}: trail followed at element {elementId} of map {mapId}.");
            // Without «onlyGives» the last clue is the objective; with it, something else closes it
            // (the arrival in the cave of «L'allégorie de la taverne»).
            if (!binding.OnlyGives && binding.TrailWarm(Held, Age))
                await TickAsync(session, binding.QuestId, binding.ObjectiveId);
            return true;
        }

        /// <summary>
        /// Starts the trail of that objective over: its clues are taken back, the session forgets the
        /// elements pressed, and what it starts from (the row's «requires») is handed over new, so its
        /// minutes count from now. Ave Centura's «It seems you took too long» (25043) and her new
        /// sheets of paper in «L'allégorie de la taverne».
        /// </summary>
        public static async Task<bool> RearmTrailAsync(GameSession session, int objectiveId)
        {
            using var context = SessionContext.Push(session);
            var binding = Bindings.TrailOf(objectiveId);
            if (binding == null || !InHand(binding)) return false;
            var stream = session.Stream;
            for (int step = 0; step < binding.TrailMaps.Count; step++)
            {
                int clue = binding.TrailItem(step);
                int carried = clue == 0 ? 0 : Equipment.HowMany(session, clue);
                if (carried > 0) await QuestFollowers.TakeAsync(stream, clue, carried);
            }
            SessionContext.State.QuestElementsTaken.RemoveWhere(taken => taken.Objective == objectiveId);
            foreach (var (item, count) in binding.Requires)
            {
                int carried = Equipment.HowMany(session, item);
                if (carried > 0) await QuestFollowers.TakeAsync(stream, item, carried);
                if (!await QuestFollowers.GiveAsync(stream, item, count)) continue;
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, count, item));
            }
            Console.WriteLine($"[Quests] Objective {objectiveId}: trail rearmed.");
            return true;
        }

        /// <summary>Whether a row's «waited» objective is done and its minutes have gone by; true without one.</summary>
        internal static bool WaitedEnough(QuestBinding binding, QuestLog log)
            => binding.Waited.Count != 2 || log.WaitedSince(binding.Waited[0], binding.Waited[1]);

        /// <summary>
        /// Marks a bound objective off, if this character is really on it.
        /// </summary>
        /// <remarks>
        /// The guard is the whole safety of the binding file. A row is a claim that clicking
        /// something finishes an objective; without checking the run, a player who has never taken
        /// the quest would finish an objective of it by walking past a stele, and one who finished
        /// it last week would do it again.
        /// </remarks>
        /// <summary>
        /// Brings out a beat binding's monsters, when its objective is the character's to do now:
        /// nothing is marked, the fight does it.
        /// </summary>
        private static async Task<bool> BringOutAsync(GameSession session, QuestBinding binding)
        {
            var stream = session.Stream;
            var log = Log;
            if (log == null || _book == null) return false;
            var run = log.Run(binding.QuestId);
            if (run == null || run.Finished || run.Done.Contains(binding.ObjectiveId)) return false;
            var step = _book.Step(run.StepId);
            var objective = step?.Objectives.FirstOrDefault(o => o.Id == binding.ObjectiveId);
            if (step == null || objective == null || !Revealed(step, objective, run)) return false;
            foreach (int before in binding.AfterObjectives)
            {
                if (!run.Done.Contains(before) && !log.ObjectiveDone(before)) return false;
            }
            await SpawnAsync(session, binding);
            return true;
        }

        /// <summary>
        /// Starts the fight a «beat» row's element names («fight»): its monsters, on its arena, the
        /// character as the monster it incarnates; a win leaves him on the row's win map, a loss --
        /// free when the row says so -- where he pressed. Only while the objective is his to do.
        /// </summary>
        private static async Task<bool> FightElsewhereAsync(GameSession session, QuestBinding binding)
        {
            var stream = session.Stream;
            var log = Log;
            var fight = binding.Fight;
            if (log == null || _book == null || fight == null || binding.AnyOfMonsters.Count == 0) return false;
            var run = log.Run(binding.QuestId);
            if (run == null || run.Finished || run.Done.Contains(binding.ObjectiveId)) return false;
            var step = _book.Step(run.StepId);
            var objective = step?.Objectives.FirstOrDefault(o => o.Id == binding.ObjectiveId);
            if (step == null || objective == null || !Revealed(step, objective, run)) return false;
            foreach (int before in binding.AfterObjectives)
            {
                if (!run.Done.Contains(before) && !log.ObjectiveDone(before)) return false;
            }

            var group = MobSpawnManager.ComposeOffMap(binding.AnyOfMonsters.Select(m => (m, 0)));
            if (group == null) return false;
            if (fight.Incarnates != 0)
                Handlers.FightHandler.IncarnateInNextFight(GameState.CharacterId, fight.Incarnates,
                                                           fight.IncarnationGrade, false);
            await Handlers.FightHandler.InitiateFightFromMobCollision(stream, group, SessionContext.State.MapId,
                arenaMapId: fight.ArenaMapId, winMapId: fight.WinMapId, winCellId: fight.WinCellId,
                defeatFree: fight.DefeatFree, solo: fight.Solo,
                loseMapId: fight.LoseMapId, loseCellId: fight.LoseCellId, tactical: fight.Incarnates != 0);
            // Taken by the fight when it was built; one that did not start leaves none for the next.
            Handlers.FightHandler.TakeNextIncarnation(GameState.CharacterId);
            Console.WriteLine($"[Quests] Objective {binding.ObjectiveId}: its fight on {fight.ArenaMapId}.");
            return true;
        }

        private static async Task<bool> CloseSharedAsync(GameSession session, QuestBinding binding,
                                                          Func<bool>? canShare = null, Handlers.SharedReply? reply = null)
        {
            int stepId = Log?.Run(binding.QuestId)?.StepId ?? 0;
            bool shared = binding.SpawnsMonster == 0 && !binding.OnlyGives;
            Func<Task<bool>>? team = shared && binding.Starts == 0
                ? () => QuestSharing.PoolQuestItemsAsync(session, binding.Requires,
                    companion => canShare?.Invoke() != false && SharedObjective(binding.QuestId, stepId, binding.ObjectiveId, out _))
                : null;
            if (!await CloseAsync(session, binding, team)) return false;

            if (shared)
            {
                await QuestSharing.ShareQuestActionAsync(async companion =>
                {
                    if (canShare?.Invoke() == false) return;

                    if (binding.Starts != 0)
                    {
                        await CloseAsync(companion, binding);
                    }
                    else if (SharedObjective(binding.QuestId, stepId, binding.ObjectiveId, out _)
                             && reply?.CanPay(companion) != false
                             && await CloseAsync(companion, binding) && reply != null)
                    {
                        await reply.MovedOnAsync(companion);
                    }
                },
                quests: new[] { binding.Starts != 0 ? binding.Starts : binding.QuestId },
                explain: companion => reply?.Why(companion, _book?.Objective(binding.ObjectiveId)) ?? MissingFor(companion, binding)
                                 ?? (binding.Starts != 0 ? QuestSharing.CouldNotStart(companion, binding.Starts) : null));
            }
            return true;
        }

        /// <summary>
        /// How far a character is in a quest, to compare a companion's with his master's: -1 without it,
        /// the step's place in the quest then the objectives ticked on it, the most once it is over.
        /// </summary>
        internal static int ProgressOf(GameSession session, int questId)
        {
            var run = session.State.Quests?.Run(questId);
            if (run == null) return -1;
            if (run.Finished) return int.MaxValue;
            var steps = _book?.Of(questId)?.Steps;
            int index = 0;
            if (steps != null)
            {
                for (int i = 0; i < steps.Count; i++)
                {
                    if (steps[i].Id == run.StepId) { index = i; break; }
                }
            }
            return index * 1000 + Math.Min(999, run.Done.Count);
        }

        /// <summary>
        /// Why a companion could not hand an objective over with his master: the items it asks for, when
        /// he has fewer of them than it takes. Null when that is not what stopped him.
        /// </summary>
        internal static LagCause? MissingFor(GameSession companion, QuestObjective objective)
        {
            if (objective.ItemId == 0) return null;
            int wanted = Math.Max(1, objective.ItemCount);
            int has = Equipment.HowMany(companion, objective.ItemId);
            return has < wanted
                ? new LagCause(QuestLagReason.MissingItems, objective.ItemId, wanted - has)
                : null;
        }

        /// <summary>The same for an element or a binding that asks to carry items: the first one he lacks.</summary>
        internal static LagCause? MissingFor(GameSession companion, QuestBinding binding)
        {
            foreach (var (item, count) in binding.Requires)
            {
                int has = Equipment.HowMany(companion, item);
                if (has < count) return new LagCause(QuestLagReason.MissingItems, item, count - has);
            }
            return null;
        }

        /// <summary>The objectives in hand that saying this reply to this NPC closes, each with its step.</summary>
        internal static IEnumerable<(QuestBinding Binding, int Step)> BoundToReply(GameSession session, long reply, int npcId)
        {
            if (_book == null || session.State.Quests is not { } log) yield break;
            foreach (var run in log.Doing())
            {
                if (_book.Step(run.StepId) is not { } step) continue;
                foreach (var objective in step.Objectives)
                {
                    if (run.Done.Contains(objective.Id) || Bindings.Of(objective.Id) is not { Kind: QuestBindingKind.Reply } binding) continue;
                    if (!binding.Replies.Contains((int)reply) || (npcId != 0 && binding.NpcId != 0 && binding.NpcId != npcId)) continue;
                    if (binding.SpawnsMonster == 0 && !binding.OnlyGives && Revealed(log, step, objective, run)) yield return (binding, step.Id);
                }
            }
        }

        /// <summary>
        /// The quests whose step in hand still asks this character for an item he has not enough of: to
        /// show it or bring it, or to have it on him for something else.
        /// </summary>
        internal static IEnumerable<(int Quest, int Step, int Objective)> AsksFor(GameSession session, int item)
        {
            if (_book == null || item == 0 || session.State.Quests is not { } log) yield break;
            int has = Equipment.HowMany(session, item);
            foreach (var run in log.Doing())
            {
                if (_book.Step(run.StepId) is not { } step) continue;
                foreach (var objective in step.Objectives)
                {
                    if (run.Done.Contains(objective.Id) || !AppliesTo(log, objective.Id)) continue;
                    int wanted = objective.ItemId == item && objective.TypeId is QuestCatalogue.ShowItems or QuestCatalogue.BringItems ? Math.Max(1, objective.ItemCount) : 0;
                    foreach (var (required, count) in Bindings.Of(objective.Id)?.Requires ?? [])
                        if (required == item) wanted = Math.Max(wanted, count);
                    if (has < wanted) yield return (run.QuestId, step.Id, objective.Id);
                }
            }
        }

        internal static bool SharedObjective(int questId, int stepId, int objectiveId, out QuestRun run)
        {
            run = Log?.Run(questId)!;
            if (run == null || run.Finished || run.StepId != stepId || run.Done.Contains(objectiveId))
                return false;

            var step = _book?.Step(stepId);
            var objective = step?.Objectives.FirstOrDefault(o => o.Id == objectiveId);
            return step != null && objective != null && AppliesTo(Log!, objectiveId)
                   && Revealed(step, objective, run);
        }

        /// <summary>A map-clear reply is only valid on the authored map with no remaining roleplay group.</summary>
        public static bool MapClearForReply(QuestBinding? binding, long mapId, Func<long, bool> hasGroups)
            => binding == null || !binding.MapCleared || binding.Kind is not (QuestBindingKind.Reply or QuestBindingKind.Order)
                || (binding.MapId != 0 && binding.MapId == mapId && !hasGroups(mapId));

        // A separate Osamodas with Soul Capture and an alchemist stand
        // either side of the altar. Evaluate skills in each helper's session.
        private static bool TerraCircleReady(GameSession owner)
        {
            bool osa = false, alchemist = false;
            var cells = new HashSet<int>();
            foreach (var member in SessionRegistry.OnMap(owner.MapId))
            {
                if (member.CharacterId == owner.CharacterId || member.State.IsInFight ||
                    member.State.CharacterLevel < 60 || member.State.CellId is not (341 or 343) ||
                    !cells.Add(member.State.CellId)) continue;
                using var scope = SessionContext.Push(member);
                bool captures = member.State.Breed == 2 && ItemCriteria.KnowsSpell(SoulCapture.Spell);
                bool mixes = member.State.JobLevel(26) > 100;
                if ((captures && alchemist) || (mixes && osa)) return true;
                osa |= captures;
                alchemist |= mixes;
            }
            return false;
        }

        private static bool DragoCircleReady(GameSession owner)
        {
            var cells = new HashSet<int>();
            foreach (var member in SessionRegistry.OnMap(owner.MapId))
            {
                if (member.CharacterId == owner.CharacterId || member.State.IsInFight ||
                    member.State.CellId is not (354 or 395 or 428 or 480)) continue;
                using var scope = SessionContext.Push(member);
                if (PlayerCriteria.Met("Ps=2", owner.MapId)) cells.Add(member.State.CellId);
            }
            return cells.Count == 4;
        }

        private static async Task<bool> CloseAsync(GameSession session, QuestBinding binding,
                                                   Func<Task<bool>>? team = null)
        {
            var stream = session.Stream;
            var log = Log;
            if (log == null || _book == null) return false;

            if (!MapClearForReply(binding, session.MapId, MobSpawnManager.HasGroups)) return false;
            if (binding.QuestId == 113 && binding.ObjectiveId == 2961 && !TerraCircleReady(session)) return false;

            // This opt-in is a personal deposit, never a reward, quest start or combat action.
            // A single required entry keeps a failed debit from marking a partially spent recipe.
            // Malformed nonzero declarations must not fall back to the old unmarked spend.
            if (binding.UseMarks != 0 &&
                (binding.UseMarks >= 0 || binding.Kind != QuestBindingKind.Click ||
                 !binding.OnlyGives || !binding.SpendsRequired || binding.Gives.Count != 0 ||
                 binding.SpawnsMonster != 0 || binding.Starts != 0 || binding.ThenStarts != 0 ||
                 binding.Requires.Count != 1 || binding.Requires[0].Item <= 0 ||
                 binding.Requires[0].Count <= 0 || QuestFollowers.IsFollower(binding.Requires[0].Item) ||
                 CarriedFollowers.IsCarried(binding.Requires[0].Item) ||
                 binding.Lots != null || binding.GivesEach ||
                 binding.AllElements || binding.ClickOutcomes.Count != 0 ||
                 session.State.IsInFight || session.State.FightId != 0 ||
                 session.State.ElementsUsed.Contains(binding.UseMarks)))
                return false;

            // What has to be carried: if it is not met, the element does NOTHING -- neither hands out,
            // nor marks, nor brings out the creature --, which is the difference between «pressing the
            // tap with the lemonade» and «pressing the tap». Asked only once the objective is this
            // character's to do: a cawotte clicked long after «Ça sent la cawotte» says nothing about
            // the syringe.
            async Task<bool> CarriesWhatItAsksAsync()
            {
                foreach (var (item, count) in binding.Requires)
                {
                    if (Equipment.HowMany(session, item) >= count) continue;

                    Console.WriteLine($"[Quests] Objective {binding.ObjectiveId} asks for {count}x{item} " +
                                      $"and it is not being carried.");
                    // A hello says nothing about it: valet Doz greeted before the livery is sewn is not
                    // a tap pressed without the lemonade.
                    if (binding.Kind != QuestBindingKind.Talk && binding.Kind != QuestBindingKind.Enter)
                        await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationError, InfoMessages.MissingItem, []));
                    return false;
                }
                foreach (var (item, count) in binding.Worn)
                {
                    if (Equipment.HowManyWorn(session, item) >= count) continue;
                    Console.WriteLine($"[Quests] Objective {binding.ObjectiveId} asks for {item} worn and it is not.");
                    // Silent on a hello or on arriving, as for what is carried.
                    if (binding.Kind != QuestBindingKind.Talk && binding.Kind != QuestBindingKind.Enter)
                        await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationError, InfoMessages.MissingItem, []));
                    return false;
                }
                return true;
            }

            // An element that hands out the quest: it is taken here and that is it: there is no objective to
            // mark yet, because the first step starts right now.
            if (binding.Starts != 0)
            {
                // A book may be present before its owner hands over the quest.
                if (log.Run(binding.Starts) != null ||
                    (binding.Criterion.Length > 0 && !PlayerCriteria.Met(binding.Criterion, session.MapId))) return false;
                if (!await CarriesWhatItAsksAsync()) return false;

                Console.WriteLine($"[Quests] Quest {binding.Starts} starts on clicking an element.");
                if (!await StartAsync(session, binding.Starts)) return false;
                // And what it hands over with the quest: the Moonies' first parchment, found among
                // the wreck's books.
                foreach (var (item, count) in binding.Gives)
                {
                    if (Equipment.HowMany(session, item) > 0 || !await QuestFollowers.GiveAsync(stream, item, count)) continue;
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, count, item));
                }

                // A quest that ends as it starts: the straw parasol of the castaways' island hands
                // «El secreto de los charcosos» out and is also its only objective, so the same
                // press does both (Dofus pour les noobs: «la quête se termine aussitôt lancée»).
                foreach (var (where, element) in binding.Elements)
                {
                    foreach (var same in Bindings.At(where, element))
                    {
                        if (same.QuestId == binding.Starts && same.Starts == 0 && same.Kind == QuestBindingKind.Click)
                            await CloseAsync(session, same);
                    }
                }
                return true;
            }

            var run = log.Run(binding.QuestId);
            if (run == null || run.Finished) return false;
            if (run.Done.Contains(binding.ObjectiveId)) return false;

            var step = _book.Step(run.StepId);
            if (step == null) return false;

            bool wanted = false;
            foreach (var objective in step.Objectives)
            {
                if (objective.Id == binding.ObjectiveId) { wanted = true; break; }
            }

            if (!wanted) return false;

            // What has to come first, for a kind that is not itself waiting on them.
            if (binding.Kind != QuestBindingKind.Objectives)
            {
                foreach (int before in binding.AfterObjectives)
                {
                    if (!run.Done.Contains(before) && !log.ObjectiveDone(before)) return false;
                }
            }

            // And the time it waits after one of them: the brew ferments for an hour first.
            if (!WaitedEnough(binding, log)) return false;

            // An element that asks something of whoever presses it: the Iop mallet of the Trool fair only
            // rings for more than 600 strength, and says so to anyone weaker.
            if (await RefusesAsync(session, binding)) return false;

            // The master's: what he and the companions following him lack, out of the team's bags.
            if (team != null && binding.SpendsRequired && binding.Requires.Count > 0 && !await team()) return false;
            if (!await CarriesWhatItAsksAsync()) return false;

            // A well fed lot by lot: the last lot falls through and closes the objective.
            if (binding.Lots != null && !await FeedLotAsync(session, binding)) return true;

            int says = binding.SaysFor(gid => Equipment.HowMany(session, gid));
            if (says != 0)
            {
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, says, []));
            }

            // What it puts in the bag, before the tick: the item is the reason the objective is
            // finished, so a hand-out that fails must not leave it marked done. Not so for a
            // conversation that hands things over: the conversation is the reason, and the
            // tutorial capture validates Ganymed's step (idz 3169) before his six items arrive.
            // An element that only hands something over: given once, the objective left alone.
            if (binding.OnlyGives)
            {
                // Or that only takes what it asks for: each of the four pillars of Furyha's rock
                // takes its totem («Placez vos totems sur chaque piliers», DPLN, «Une âme en
                // colère»), and the step is the conch's, used once no totem is carried.
                if (binding.SpendsRequired && (binding.Gives?.Count ?? 0) == 0 && binding.SpawnsMonster == 0)
                {
                    if (binding.UseMarks != 0)
                    {
                        var (item, count) = binding.Requires[0];
                        if (!await Equipment.TakeAndRememberUseAsync(session, item, count, binding.UseMarks)) return false;
                        await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, count, item));
                        // The use mark changes the actor criteria without ticking the quest.
                        if (binding.ShowsNpc != 0)
                            await Handlers.NpcHandler.ComesInAsync(session, binding.ShowsNpc, includeQuestActors: true);
                        return true; // The native follow-up reply, not this deposit, closes the objective.
                    }
                    await SpendAsync(session, binding);
                    return true;
                }

                bool gave = false;
                foreach (var (item, count) in binding.Gives)
                {
                    if (Equipment.HowMany(session, item) > 0) continue;
                    if (!await QuestFollowers.GiveAsync(stream, item, count)) continue;
                    gave = true;
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, count, item));
                }
                // Or that takes what it asks for in exchange: the brazier of «L'union sacrée» burns the
                // three graogarm scales and the fire it stirs is what the spirit's offering asks for.
                // Spent only once the hand-out arrived, so a full bag costs nothing.
                if (gave && binding.SpendsRequired && binding.SpawnsMonster == 0)
                    await SpendAsync(session, binding);
                // Or that only wakes what guards it: the broken crate of «Remordimientos de eternala»
                // brings out the araknespíritu whose drop is the spiritual cloth, and the objective is
                // still the handing over to Dlim. Not once the cloth is carried, nor a second one.
                if (binding.SpawnsMonster != 0 && !gave)
                {
                    var aimed = step.Objectives.First(o => o.Id == binding.ObjectiveId);
                    if (aimed.ItemId != 0 && Equipment.HowMany(session, aimed.ItemId) >= Math.Max(1, aimed.ItemCount)) return false;
                    if (MobSpawnManager.GetMobsForMap(SessionContext.State.MapId)
                        .Any(g => g.Members.Any(m => m.Monster != null && m.Monster.Id == binding.SpawnsMonster)))
                        return false;
                    await SpawnAsync(session, binding);
                    return true;
                }
                return gave;
            }

            // A conversation closes its objective before handing anything over: Ganymed's «Buscar en tu
            // bolsa los objetos y equipártelos» in the tutorial capture is idz 3169, then the six items,
            // and the client only validates «Equipa a tu personaje» for items that arrive with that
            // step already in hand.
            bool talkFirst = binding.Kind == QuestBindingKind.Talk || binding.Kind == QuestBindingKind.Reply;
            if (talkFirst) await TickAsync(session, binding.QuestId, binding.ObjectiveId);
            var gifts = binding.ObjectiveId == 4628
                ? new[] { (Item: SainBallotin.Amulet(session.State.Sex), Count: 1) }
                : binding.QuestId == 748 && binding.ObjectiveId == 4731
                ? VulkaniaInvestigation.Analysis(log.Run(748)!.Seed, gid => Equipment.HowMany(session, gid))
                : binding.Gives;
            foreach (var (item, count) in gifts)
            {
                if (await QuestFollowers.GiveAsync(stream, item, count))
                {
                    // «Has conseguido 1 '...'», after each one, as the capture has it (lqn 21).
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, count, item));
                    continue;
                }

                Console.WriteLine($"[Quests] Objective {binding.ObjectiveId} had to give " +
                                  $"{count}x{item} and could not" + (talkFirst ? "." : "; it is not marked."));
                if (!talkFirst) return false;
            }

            // And what is required is spent, if the row says so. After handing out and before marking,
            // for the same reason: spending the lemonade and then having the rest fail would be the worst of all.
            if (binding.SpendsRequired) await SpendAsync(session, binding);
            await TakeHeldItemsAsync(session, binding);

            if (!talkFirst) await TickAsync(session, binding.QuestId, binding.ObjectiveId);

            if (binding.GivesKamas > 0)
            {
                await CharacterRewards.GiveKamasAsync(stream, binding.GivesKamas);
                // The objective is already on disk, and it pays only once: the purse goes with it.
                DatabaseManager.SaveCurrentCharacter();
            }

            if (binding.SpawnsMonster != 0
                && (binding.SpawnsChance == 0 || Random.Shared.Next(100) < binding.SpawnsChance))
                await SpawnAsync(session, binding);

            if (binding.ShowsNpc != 0)
                await Handlers.NpcHandler.ComesInAsync(session, binding.ShowsNpc);

            if (binding.ThenStarts != 0 && log.Run(binding.ThenStarts) == null)
                await StartAsync(session, binding.ThenStarts);

            return true;
        }

        /// <summary>
        /// Brings out the monster an element makes appear, and makes the client see it.
        /// </summary>
        /// <remarks>
        /// The actor list has to be sent again. The group is drawn when the map is loaded, and here
        /// the player is already standing on it: without this the creature exists for the server and is not
        /// on the screen, which is the worse of the two halves.
        ///
        /// It is only sent to whoever triggered it. It is his quest, his element and his creature; nothing
        /// appears for the others in the middle of the map.
        /// </remarks>
        private static Task SpawnAsync(GameSession session, QuestBinding binding)
            => binding.RowSpawn is { } spawn ? SpawnAsync(session, binding, spawn) : Task.CompletedTask;

        /// <summary>The same, for what one element of the row brings out.</summary>
        private static Task SpawnAsync(GameSession session, QuestBinding binding, QuestSpawn spawn)
            => SpawnForAsync(session, binding.ObjectiveId, spawn);

        /// <summary>
        /// What an objective brings out on the character's map, by whoever deals with it: the time
        /// explosives' guardians (TimeExplosivesHandler) as well as a row's own spawn.
        /// </summary>
        public static async Task SpawnForAsync(GameSession session, int objectiveId, QuestSpawn spawn)
        {
            var stream = session.Stream;
            long mapId = SessionContext.State.MapId;
            var grupo = MobSpawnManager.SpawnNamed(mapId, spawn.Monster, spawn.Count, spawn.With.ToArray());

            if (grupo == null)
            {
                Console.WriteLine($"[Quests] Objective {objectiveId} had to bring out " +
                                  $"monster {spawn.Monster} and could not.");
                return;
            }

            var ficha = DatabaseManager.GetCharacterById(GameState.CharacterId);
            if (ficha == null) return;

            await MapInformationService.Live.RefreshActorsAsync(session, ficha);

            Console.WriteLine($"[Quests] Monster {spawn.Monster} comes out " +
                              $"(x{spawn.Count}) on cell {grupo.CellId}.");

            // And, when they come out attacking, the fight starts right there: the yellow puddle
            // of «Cien por cien natural» is a fight, not a group left standing to be clicked.
            // «alone»: the playful puceronde is fought by whoever sampled its egg, nobody else.
            if (spawn.Attacks)
                await Handlers.FightHandler.InitiateFightFromMobCollision(stream, grupo, mapId, solo: spawn.Alone, questFight: true);
        }

        /// <summary>
        /// Whether a click this character's quests still wait for is written on this element:
        /// the arms crates of «Edge of Tomorrow» are the time explosives' workshop, which a quest
        /// may ask to look at while no explosive is wanted.
        /// </summary>
        public static bool ClickWaits(long mapId, int elementId)
        {
            var log = Log;
            return log != null && _book != null
                && Bindings.At(mapId, elementId).Any(b => b.Kind == QuestBindingKind.Click && log.ObjectivePending(b.ObjectiveId));
        }

        /// <summary>
        /// Whether this character should be shown a quest element on this map at all.
        /// </summary>
        /// <remarks>
        /// The stele appears when the quest is taken and goes when it is done, which is how the
        /// real game behaves and the reason this is asked per player rather than baked into the
        /// map. Answered from the step in hand, so it also goes as soon as that objective is
        /// ticked off rather than lingering until the whole quest ends.
        /// </remarks>
        public static bool ShouldSee(QuestBinding binding)
        {
            var log = Log;
            if (log == null || _book == null) return false;

            // An element that HANDS OUT the quest goes the other way round from all the rest: it is shown
            // while one does not have it, and disappears as soon as it is taken. The tavern notice
            // cannot ask for the quest to be in progress to let itself be pressed, because it is the one that
            // puts it in progress.
            if (binding.Starts != 0)
            {
                var yaVa = log.Run(binding.Starts);
                return yaVa == null && (binding.Criterion.Length == 0 ||
                    PlayerCriteria.Met(binding.Criterion, SessionContext.State.MapId));
            }

            var run = log.Run(binding.QuestId);
            if (run == null || run.Finished) return false;
            if (run.Done.Contains(binding.ObjectiveId)) return false;

            var step = _book.Step(run.StepId);
            if (step == null) return false;

            foreach (var objective in step.Objectives)
            {
                if (objective.Id == binding.ObjectiveId) return true;
            }

            return false;
        }

        /// <summary>
        /// The character has arrived on a map: whatever that finishes, and the marks for here.
        /// </summary>
        /// <remarks>
        /// Two kinds close by walking, and neither closed before:
        ///
        ///   4  "Découvrir la carte : X"   765 of the 874 carry the map on the objective itself.
        ///                                 The other 109 name it only as text and stay open.
        ///   5  "Découvrir la zone X"      five in the game, all naming a real subarea.
        ///
        /// The green marks go out from here too. They used to be sent once, on entering the world,
        /// so walking to the next map left every NPC on it unmarked until the next relog — which
        /// looked exactly like "this map has no quests".
        /// </remarks>
        public static async Task OnMapEnteredAsync(GameSession session, long mapId, int subAreaId)
        {
            using var context = SessionContext.Push(session);
            await NightmareInvestigation.LeaveAnchorAsync(session);
            await OldCharacterReachesTheDofusariumAsync(session, mapId);
            var log = Log;

            // A quest the map itself hands out: «Des pwinces pas très charmants» starts on going
            // through the door of the wabbit guardian's ledge, with no giver («Position de lancement :
            // Aucune - Il suffit de franchir la porte», Dofus pour les noobs). Its own condition says
            // who: whoever has finished the quest before.
            if (log != null && mapId != 0)
            {
                foreach (var starter in Bindings.StartedOn(mapId))
                {
                    if (log.Run(starter.Starts) != null) continue;
                    if (starter.Starts is 311 or 312) continue; // Only after the journey closes below.
                    if (!await StartSharedAsync(session, starter.Starts, () => Log?.Run(starter.Starts) == null)) continue;
                    Console.WriteLine($"[Quests] Quest {starter.Starts} starts on arriving on {mapId}.");
                }
            }

            // An objective waiting on others that were done before it was in hand -- a sub-quest
            // finished while the main one was elsewhere, or a log older than the binding -- has no
            // tick left to close it: every arrival looks again, as the start and the ticks do.
            if (log != null && session.HasTransport) await AfterObjectivesAsync(session);
            if (log != null && _book != null && mapId != 0)
            {
                foreach (var run in new List<QuestRun>(log.Doing()))
                {
                    var step = _book.Step(run.StepId);
                    if (step == null) continue;

                    foreach (var objective in step.Objectives)
                    {
                        bool here = objective.DiscoverMapId == mapId
                                    || (subAreaId != 0 && objective.DiscoverAreaId == subAreaId);

                        // Only once it is the character's to do: Erty's cellar, «Quien siembra vientos
                        // recoge Artempestad», is watered at the start and must be gone down to again
                        // for the rose much later -- it used to tick on the first visit.
                        // A map that only counts with something carried or worn (the Gödelian scans,
                        // done with the cube detector) is left to its «enter» row, which asks for it.
                        var guarded = Bindings.Of(objective.Id);
                        // A discovery objective explicitly bound to a fight credits only its victory.
                        if (guarded?.Kind == QuestBindingKind.Beat) continue;
                        if (guarded != null && guarded.Kind == QuestBindingKind.Enter
                            && (guarded.Requires.Count > 0 || guarded.Worn.Count > 0)) continue;
                        if (here && !run.Done.Contains(objective.Id) && Revealed(step, objective, run))
                        {
                            await TickAsync(session, run.QuestId, objective.Id);
                            await QuestSharing.ShareQuestActionAsync(async companion =>
                            {
                                if (SharedObjective(run.QuestId, step.Id, objective.Id, out _))
                                    await TickAsync(companion, run.QuestId, objective.Id);
                            },
                            quests: new[] { run.QuestId });
                        }
                    }

                    // And the free-text ones that are an arrival: "Pénétrer dans l'antre du
                    // Milimilou", "Entrer dans la taverne d'Astrub". These are the safest kind of
                    // binding there is, because the map is not guessed — the objective carries it.
                    foreach (var objective in step.Objectives)
                    {
                        var binding = Bindings.Of(objective.Id);
                        if (binding == null || binding.Kind != QuestBindingKind.Enter) continue;
                        if (!ArrivesOn(binding, mapId) && !binding.EntrySubAreas.Contains(subAreaId)) continue;
                        // Once it is the character's to do, as a map to discover: the tavern of «El
                        // receptáculo de los dofus» (16271), reached by the Pandala zaap before the
                        // bridge is crossed and the palace seen, ticked ahead of both.
                        if (run.Done.Contains(objective.Id) || !Revealed(step, objective, run)) continue;
                        // An "all" itinerary (the Trool Fair survey) records distinct visits
                        // across logins. Its negative marks start at the configured base.
                        if (binding.AllMaps && binding.Marks < 0 && binding.PickMaps.Count > 0)
                        {
                            var visited = SessionContext.State.ElementsUsed;
                            int mark = binding.Marks;
                            bool complete = true;
                            foreach (long stop in binding.PickMaps)
                            {
                                if (stop == mapId && visited.Add(mark))
                                    DatabaseManager.RememberElement(GameState.CharacterId, mark);
                                complete &= visited.Contains(mark--);
                            }
                            if (!complete) continue;
                        }
                        // An arrival at the end of a trail counts only with its last clue fresh: the
                        // White Shadow's cave, reached with the Second Clue under two minutes old.
                        if (Bindings.TrailOf(objective.Id) is { } trail && !trail.TrailWarm(gid => Equipment.HowMany(session, gid),
                            gid => Equipment.MinutesSinceReceived(session, gid, Jondo.Unity.World.Quests.QuestCriterion.Now))) continue;

                        await CloseSharedAsync(session, binding);
                    }

                    // And a «beat» row with no element to press: its monsters come out when the
                    // character arrives on its map, once it is theirs to do -- the old gorkoko of «Un
                    // parfum de vacances», who only shows himself once three of his kind are beaten.
                    foreach (var objective in step.Objectives)
                    {
                        var binding = Bindings.Of(objective.Id);
                        if (binding == null || binding.Kind != QuestBindingKind.Beat || binding.SpawnsMonster == 0) continue;
                        if (binding.Elements.Count > 0 || binding.MapId != mapId) continue;
                        if (MobSpawnManager.GetMobsForMap(mapId).Any(g => g.Members.Any(m => m.Monster != null && m.Monster.Id == binding.SpawnsMonster)))
                            continue;
                        await BringOutAsync(session, binding);
                    }
                }
            }

            // The arrival itself completes 310. Pick just one of the two mutually
            // exclusive follow-ups, including when a player reconnects on the map.
            if (log != null && mapId == 164103171 && log.WoundedSpyFollowup() is 311 or 312)
            {
                int next = log.WoundedSpyFollowup();
                if (Bindings.StartedOn(mapId).Any(b => b.Starts == next))
                    await StartSharedAsync(session, next, () => Log?.WoundedSpyFollowup() == next);
            }

            // The marks for this map went out BEFORE the actor list, which is where the captures
            // put them -- see the caller in GameNodeProxy. What arriving finishes or starts sends
            // them again itself (TickAsync, StartAsync), as the captures do after every ieb.
        }

        // Bonta 79. Surivitna's reply 40510 splits the water in two.
        // Nibé transmutes one half; the other is needed for the final delivery.
        // Filling the two portions does not itself finish Surivitna's instruction.
        internal static int SacredWaterNeeded(int carried, bool transmuted, bool forged)
            => Math.Max(0, (transmuted || forged ? 1 : 2) - carried);

        /// <summary>
        /// The character has finished a walk on a map: an objective bound as «walk» there is done.
        /// The guided tutorial's 19534 closes this way, server-side, after the client's jqi.
        /// </summary>
        public static async Task OnWalkedAsync(GameSession session, long mapId, int cellId = -1)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null || mapId == 0) return;

            if (mapId == 207622156 && cellId == 373 && log.Active(456)
                && log.ObjectiveDone(3103) && !log.ObjectiveDone(3104))
            {
                int portions = SacredWaterNeeded(Equipment.HowMany(session, 10206),
                    Equipment.HowMany(session, 10221) > 0, Equipment.HowMany(session, 10223) > 0);
                if (portions > 0) await Equipment.GiveAsync(session, 10206, portions);
            }

            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    var binding = Bindings.Of(objective.Id);
                    if (binding == null || binding.Kind != QuestBindingKind.Walk || !ArrivesOn(binding, mapId)) continue;
                    if (!EndsOn(binding, cellId) || !ItemCriteria.Holds(binding.Criterion)) continue;
                    await CloseSharedAsync(session, binding,
                        () => EndsOn(binding, SessionContext.State.CellId) && ItemCriteria.Holds(binding.Criterion));
                }
            }
        }

        /// <summary>
        /// An emote has been played: an objective bound as «emote» on this map closes once every
        /// emote it names was played there and the items it names are worn.
        /// </summary>
        public static async Task OnEmoteAsync(GameSession session, long mapId, int emoteId)
        {
            using var context = SessionContext.Push(session);
            var state = SessionContext.State;
            if (state.MapEmotesMap != mapId) { state.MapEmotes.Clear(); state.MapEmotesMap = mapId; }
            state.MapEmotes.Add(emoteId);
            var log = Log;
            if (log == null || _book == null) return;
            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    var binding = Bindings.Of(objective.Id);
                    if (binding == null || binding.Kind != QuestBindingKind.Emote || binding.MapId != mapId) continue;
                    if (run.Done.Contains(objective.Id) || !Revealed(step, objective, run)) continue;
                    if (!binding.Emotes.All(state.MapEmotes.Contains)) continue;
                    if (!binding.Wears.All(item => Equipment.All(session).Any(i => i.Template == item && Equipment.IsWorn(i.Position)))) continue;
                    await CloseAsync(session, binding);
                }
            }
        }

        /// <summary>A lineage has been chosen: the objectives bound as «lineage» in hand close.</summary>
        public static async Task OnLineageChosenAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null) return;
            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    var binding = Bindings.Of(objective.Id);
                    if (binding == null || binding.Kind != QuestBindingKind.Lineage) continue;
                    if (run.Done.Contains(objective.Id) || !Revealed(step, objective, run)) continue;
                    await CloseAsync(session, binding);
                }
            }
        }

        /// <summary>
        /// Whether an «enter» or «walk» row is waiting for this map: its own map, or one of the maps
        /// it picks from that this character's draw made live («pick» with «maps»).
        /// </summary>
        internal static bool ArrivesOn(QuestBinding binding, long mapId)
            => binding.PickMaps.Count > 0
                ? binding.PickMaps.Contains(mapId) && PickCounts(binding, QuestPicks.MapKey(mapId))
                : binding.MapId == mapId;

        /// <summary>Whether a walk that ended on this cell is the one a «walk» binding asks for.</summary>
        internal static bool EndsOn(QuestBinding binding, int cellId)
            => binding.Cells.Count == 0 || binding.Cells.Contains(cellId);

        /// <summary>
        /// A document has been read: an objective bound to reading every one of its elements closes
        /// once the last is read (the Dofusarium's statues, the temple's book).
        /// </summary>
        public static async Task OnReadAsync(GameSession session, long mapId, int elementId = 0)
        {
            using var context = SessionContext.Push(session);
            // Read beside him by the companions who followed him from one to the next.
            foreach (var binding in ReadObjectivesReady()) await CloseSharedAsync(session, binding);
            if (elementId == 0) return;
            foreach (var binding in Bindings.At(mapId, elementId))
            {
                if (binding.Kind == QuestBindingKind.Click && binding.AllElements
                    && binding.ElementActions.GetValueOrDefault((mapId, elementId)).Read)
                    await UseDistinctElementAsync(session, binding, mapId, elementId);
            }
            // An objective that only asks for the click is content with the document opened by it: the
            // frescoes of 2557 and the museum's book of 1612 were shown and never counted.
            if (ClickedByReading(Bindings.At(mapId, elementId), mapId, elementId))
                await OnInteractiveUsedAsync(session, mapId, elementId, 0);
        }

        /// <summary>Whether a quest waits for a plain click on an element that opens a document.</summary>
        internal static bool ClickedByReading(IEnumerable<QuestBinding> bindings, long mapId, int elementId)
            => bindings.Any(binding => binding.Kind == QuestBindingKind.Click
                && !binding.ElementActions.GetValueOrDefault((mapId, elementId)).Read);

        private static IEnumerable<QuestBinding> ReadObjectivesReady()
        {
            var log = Log;
            if (log == null || _book == null) yield break;
            var used = SessionContext.State.ElementsUsed;
            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    var binding = Bindings.Of(objective.Id);
                    if (binding == null || binding.Kind != QuestBindingKind.Read || binding.Elements.Count == 0) continue;
                    if (run.Done.Contains(objective.Id)) continue;
                    if (binding.Elements.All(e => used.Contains(e.ElementId))) yield return binding;
                }
            }
        }

        /// <summary>
        /// A book of the bag has been read: an objective bound to reading it («read» with an «item»)
        /// closes. The blank book of «Las primeras impresiones son engañosas», leafed through to its
        /// empty last page, sends the character back to complain to Primir.
        /// </summary>
        public static Task OnItemReadAsync(GameSession session, int itemId)
            => OnItemAsync(session, itemId, QuestBindingKind.Read);

        /// <summary>
        /// An item of the bag has been used: an objective bound to using it («use» with an «item»)
        /// closes. For the items that validate it with no effect 30: the Élixir des Trépasseurs of
        /// «Jusqu'à leur dernier soupir», «Bebe el elixir de los barquerontes», only gives its
        /// alteration.
        /// </summary>
        public static Task OnItemUsedAsync(GameSession session, int itemId)
            => OnItemAsync(session, itemId, QuestBindingKind.Use);

        /// <summary>The same, saying whether an objective closed.</summary>
        public static Task<bool> ItemUsedAsync(GameSession session, int itemId)
            => OnItemAsync(session, itemId, QuestBindingKind.Use);

        private static async Task<bool> OnItemAsync(GameSession session, int itemId, QuestBindingKind kind)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            bool closed = false;
            if (log == null || _book == null || itemId == 0) return false;
            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    var binding = Bindings.Of(objective.Id);
                    if (binding == null || binding.Kind != kind || binding.ItemId != itemId) continue;
                    if (run.Done.Contains(objective.Id) || !Revealed(step, objective, run)) continue;
                    if (!await CloseAsync(session, binding)) continue;
                    closed = true;
                    // And by the companions beside him who carry the book too, each his own copy: as the
                    // recipe of Incarnam's cake (ReadingItemHandler).
                    int stepId = run.StepId;
                    await QuestSharing.ShareQuestActionAsync(async companion =>
                    {
                        if (Equipment.HowMany(companion, itemId) > 0 && SharedObjective(binding.QuestId, stepId, binding.ObjectiveId, out _))
                            await CloseAsync(companion, binding);
                    },
                    quests: new[] { binding.QuestId },
                    explain: companion => Equipment.HowMany(companion, itemId) > 0 ? null
                        : new LagCause(QuestLagReason.MissingItems, itemId, 1));
                }
            }
            return closed;
        }

        /// <summary>
        /// A dungeon guardian has taken the key at his door: an objective that asks for it to be
        /// handed to him is done, with nothing more taken -- the door has spent the key already.
        /// </summary>
        /// <remarks>
        /// The keyring does not count: no key changed hands. Tassa wants the laboratory's key the
        /// first time, and the keyring does not stand in for it.
        /// </remarks>
        public static async Task OnKeyHandedOverAsync(GameSession session, int npcId, int itemId)
        {
            using var context = SessionContext.Push(session);
            if (KeyObjective(session, npcId, itemId) is { } awaited) await TickAsync(session, awaited.QuestId, awaited.ObjectiveId);
        }

        /// <summary>
        /// Whether a quest of whoever is in session waits for that key to be handed to that guardian:
        /// The dungeon admission policy uses this when planning the follower's dungeon entry.
        /// </summary>
        internal static bool AwaitsKey(GameSession session, int npcId, int itemId) => KeyObjective(session, npcId, itemId) != null;

        private static (int QuestId, int ObjectiveId)? KeyObjective(GameSession session, int npcId, int itemId)
        {
            var log = session.State.Quests;
            if (log == null || _book == null || npcId == 0 || itemId == 0) return null;
            foreach (var run in log.Doing())
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    if (objective.NpcId != npcId || objective.ItemId != itemId || !objective.ConsumesItems) continue;
                    if (run.Done.Contains(objective.Id) || !Revealed(log, step, objective, run)) continue;
                    return (run.QuestId, objective.Id);
                }
            }
            return null;
        }

        /// <summary>
        /// A reply that does a conversation objective (DialogueChoice.Completes) has been chosen:
        /// it is done if it is in hand and has come up, and what it asks to be handed over is.
        /// </summary>
        public static async Task<bool> CompleteByReplyAsync(GameSession session, int questId, int objectiveId)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null || objectiveId == 0) return false;

            // A reply everyone is offered names no quest: the one in hand that has the objective.
            if (questId == 0)
            {
                foreach (var doing in log.Doing())
                {
                    if (_book.Step(doing.StepId)?.Objectives.Any(o => o.Id == objectiveId) == true)
                    {
                        questId = doing.QuestId;
                        break;
                    }
                }
                if (questId == 0) return false;
            }

            var run = log.Run(questId);
            if (run == null || run.Finished || run.Done.Contains(objectiveId)) return false;
            var step = _book.Step(run.StepId);
            if (step == null) return false;
            foreach (var objective in step.Objectives)
            {
                if (objective.Id != objectiveId) continue;
                if (!Revealed(step, objective, run)) return false;
                if (!MapClearForReply(Bindings.Of(objectiveId), session.MapId, MobSpawnManager.HasGroups)) return false;
                int reward = 0;
                if (OsatopiaSeason.Enabled && questId == OsatopiaSeason.DailyQuest)
                {
                    reward = OsatopiaSeason.DailyReward();
                    if (reward == 0 || session.MapId != objective.MapId ||
                        session.State.OpenDialogueNpcId != objective.NpcId) return false;
                }
                if (objective.ItemId != 0 && !await HandOverAsync(session, objective)) return false;
                if (objective.SoulMonster != 0 && !await HandOverSoulsAsync(session, objective)) return false;
                if (!await UsedWithWhatItTakesAsync(session, objectiveId)) return false;
                await TickAsync(session, questId, objectiveId);
                if (reward != 0 && run.Finished) await OsatopiaSeason.GrantAsync(session, reward);
                // Whoever the use brings out: the spirit the holy water calls up.
                var used = Bindings.Of(objectiveId);
                if (used != null && used.Kind == QuestBindingKind.Use && used.ShowsNpc != 0)
                    await Handlers.NpcHandler.ComesInAsync(session, used.ShowsNpc);
                return true;
            }
            return false;
        }

        /// <summary>
        /// What a «use» binding asks to be carried when its item is used, checked and -- when it
        /// says so -- spent (<see cref="QuestBindingKind.Use"/>). True when the objective has no
        /// such binding.
        /// </summary>
        private static async Task<bool> UsedWithWhatItTakesAsync(GameSession session, int objectiveId)
        {
            var binding = Bindings.Of(objectiveId);
            if (binding == null || binding.Kind != QuestBindingKind.Use) return true;
            // Where the objective says, when it names a place the item carries no condition for:
            // «Activa la pikosonda cerca del templo de Pandawa» (7979) at [4,-2], not anywhere.
            if (binding.MapId != 0 && SessionContext.State.MapId != binding.MapId)
            {
                Console.WriteLine($"[Quests] Objective {objectiveId} is done on map {binding.MapId}, " +
                                  $"not on {SessionContext.State.MapId}.");
                await session.SendAsync(InfoMessages.Error(InfoMessages.RequirementsNotMet));
                return false;
            }
            foreach (var (item, count) in binding.Requires)
            {
                if (Equipment.HowMany(session, item) >= count) continue;
                Console.WriteLine($"[Quests] Objective {objectiveId} asks for {count}x{item} and it is not being carried.");
                await session.SendAsync(InfoMessages.Error(InfoMessages.MissingItem));
                return false;
            }
            if (binding.SpendsRequired) await SpendAsync(session, binding);
            return true;
        }

        /// <summary>
        /// One click on an element fed by lots (<see cref="QuestBinding.Lots"/>). Without a token
        /// it hands the tokens over; with one it takes a lot of any of the kinds asked for and a
        /// token, as many of the most plentiful kind first. True only when that was the last token,
        /// so the objective closes; a click without a full lot takes nothing.
        /// </summary>
        private static async Task<bool> FeedLotAsync(GameSession session, QuestBinding binding)
        {
            var stream = session.Stream;
            var lots = binding.Lots!;
            int tokens = Equipment.HowMany(session, lots.Token);
            if (tokens == 0)
            {
                if (await QuestFollowers.GiveAsync(stream, lots.Token, lots.Count))
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, lots.Count, lots.Token));
                return false;
            }

            var held = lots.AnyOf.Distinct()
                .Select(item => (Item: item, Count: Equipment.HowMany(session, item)))
                .Where(h => h.Count > 0)
                .OrderByDescending(h => h.Count)
                .ToList();
            if (held.Sum(h => h.Count) < lots.Each)
            {
                Console.WriteLine($"[Quests] Objective {binding.ObjectiveId} takes a lot of {lots.Each} " +
                                  $"of {string.Join("/", lots.AnyOf)} and fewer are carried.");
                await session.SendAsync(InfoMessages.Error(InfoMessages.MissingItem));
                return false;
            }

            int left = lots.Each;
            foreach (var (item, count) in held)
            {
                if (left == 0) break;
                int take = Math.Min(left, count);
                if (!await QuestFollowers.TakeAsync(stream, item, take)) continue;
                left -= take;
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, take, item));
            }
            if (left > 0 || !await QuestFollowers.TakeAsync(stream, lots.Token, 1)) return false;
            await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, 1, lots.Token));
            return Equipment.HowMany(session, lots.Token) == 0;
        }

        /// <summary>
        /// Takes what a binding spends, each with the «Has perdido» the client words (lqn 22),
        /// as when a conversation takes an item: the Bonta honey left in the bear-man's barrels.
        /// </summary>
        private static async Task SpendAsync(GameSession session, QuestBinding binding)
        {
            var stream = session.Stream;
            foreach (var (item, count) in binding.Requires)
            {
                if (!await QuestFollowers.TakeAsync(stream, item, count)) continue;
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, count, item));
            }
        }

        /// <summary>
        /// A reply has been chosen in a conversation: an objective bound to it closes.
        /// </summary>
        /// <param name="npcId">Who heard it. A goodbye is said to many: 7846 closed both 4298, of
        /// Circé, and 4302, of Mac Givré on another map. Zero when nobody in particular did.</param>
        /// <returns>The objectives it closed, so a reply that also «completes» one of them still hands its gift.</returns>
        internal static async Task<List<int>> OnReplyChosenAsync(GameSession session, long reply, Func<bool>? canShare = null,
            int npcId = 0, Handlers.SharedReply? shared = null)
        {
            using var context = SessionContext.Push(session);
            var closed = new List<int>();
            var log = Log;
            if (log == null || _book == null || reply <= 0) return closed;
            // Puja's father sends the winner away for thirteen hours. Start the
            // persisted Qt clock here, not at acceptance or when the duel ends.
            if (reply == 64481 && log.Run(404) is { Finished: false, StepId: 755, AttemptStartedAt: 0 } duel
                && duel.Done.Contains(1577) && SessionContext.State.ElementsUsed.Contains(-404001))
            {
                duel.AttemptStartedAt = new DateTimeOffset(QuestLog.Clock()).ToUnixTimeSeconds();
                Save(404, duel);
            }
            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    var binding = Bindings.Of(objective.Id);
                    if (binding == null || binding.Kind != QuestBindingKind.Reply) continue;
                    if (!binding.Replies.Contains((int)reply)) continue;
                    if (npcId != 0 && binding.NpcId != 0 && binding.NpcId != npcId) continue;
                    bool done = canShare == null ? await CloseAsync(session, binding)
                                                 : await CloseSharedAsync(session, binding, canShare, shared);
                    if (done) closed.Add(objective.Id);
                }
            }
            return closed;
        }

        /// <summary>
        /// Something has been gathered, or has dropped in a fight, on a map: an objective bound to
        /// obtaining it there closes (the tutorial's five resources of the jobs room, the
        /// P'Koutoulou of 1765). Each item obtained closes one objective of a quest: the ten
        /// chained «Recupera 1 trozo de cofrefuerte» of 1501 each want their own piece, and the
        /// next one is only revealed once the one before closes, so without the count a single
        /// piece would close the whole chain.
        /// </summary>
        public static async Task OnGatheredAsync(GameSession session, int itemId, long mapId, int count = 1)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null || count <= 0) return;
            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                int left = count;
                foreach (var objective in step.Objectives)
                {
                    if (left == 0) break;
                    var binding = Bindings.Of(objective.Id);
                    if (binding == null || binding.Kind != QuestBindingKind.Gather || binding.ItemId != itemId) continue;
                    if (binding.MapId != 0 && binding.MapId != mapId) continue;
                    // Wait for the complete stack before closing a collection objective.
                    if (Equipment.HowMany(session, itemId) < binding.GatherCount) continue;
                    if (!run.Done.Contains(objective.Id) && await CloseAsync(session, binding)) left--;
                }
            }
        }

        /// <summary>
        /// A workshop has been closed after making these items: «Fabricar #2 #1 y cerrar la
        /// interfaz» (type 17) is done for each the bench made enough of.
        /// </summary>
        public static async Task OnCraftedAsync(GameSession session, IReadOnlyDictionary<int, int> made)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null) return;
            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    // A free-text «Fabrica...» objective bound as obtaining the item on the bench's map
                    // (the giant soap of 1588): the bench's output closes it, after what comes before it.
                    var gathered = Bindings.Of(objective.Id);
                    if (gathered != null && gathered.Kind == QuestBindingKind.Gather && made.ContainsKey(gathered.ItemId)
                        && (gathered.MapId == 0 || gathered.MapId == SessionContext.State.MapId)
                        && Revealed(step, objective, run))
                    {
                        await CloseAsync(session, gathered);
                        continue;
                    }
                    if (objective.TypeId != QuestCatalogue.CraftItem) continue;
                    // After what comes before it: the cake made before the recipe is read does not
                    // count (Dofus pour les noobs warns of exactly that).
                    if (!Revealed(step, objective, run)) continue;
                    if (run.Done.Contains(objective.Id) || !made.TryGetValue(objective.ItemId, out int count) || count <= 0) continue;
                    // Count bench output across batches. Materials already owned when the recipe
                    // becomes available must not count towards this objective.
                    if (!CountTowards(run, objective.Id, objective.ItemCount, count)) continue;
                    await TickAsync(session, run.QuestId, objective.Id);
                }
            }
        }

        /// <summary>
        /// Closes the objectives in hand bound to others being done (QuestBindingKind.Objectives):
        /// the tutorial's 19253, once 1629's five resources are gathered. Also those bound to a quest
        /// that is done only once and was finished before they came up («Las cuatro voluntades», 2122,
        /// taken after the riders' last quests): it will not finish again to close them.
        /// </summary>
        internal static async Task AfterObjectivesAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null) return;
            foreach (var run in new List<QuestRun>(log.Doing()))
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    var binding = Bindings.Of(objective.Id);
                    if (binding == null || run.Done.Contains(objective.Id)) continue;
                    bool ready = binding.Kind switch
                    {
                        QuestBindingKind.Objectives => binding.Met(log.ObjectiveDone, ItemCriteria.Holds),
                        QuestBindingKind.Beat when binding.VictoryQuest != 0 =>
                            log.Finished(binding.VictoryQuest) && binding.AfterObjectives.All(log.ObjectiveDone)
                            && (binding.Criterion.Length == 0 || ItemCriteria.Holds(binding.Criterion)),
                        QuestBindingKind.Lineage => Lineages.OfBreed(SessionContext.State.Breed).Count == 0,
                        QuestBindingKind.Quests => binding.Quests.Any(DoneForGood)
                            && binding.AfterObjectives.All(before => run.Done.Contains(before) || log.ObjectiveDone(before))
                            && (binding.Criterion.Length == 0 || ItemCriteria.Holds(binding.Criterion)),
                        _ => false,
                    };
                    if (!ready) continue;
                    if (binding.Kind == QuestBindingKind.Quests && binding.Gives.Count == 0)
                        await TickAsync(session, run.QuestId, objective.Id);
                    else await CloseAsync(session, binding);
                }
            }

            bool DoneForGood(int quest) => log.Finished(quest) && _book.Of(quest) is { Repeatable: false };
        }

        /// <summary>
        /// Closes active objectives bound to <paramref name="finishedQuestId"/> finishing
        /// (<see cref="QuestBindingKind.Quests"/>): e.g. Frigost's daily harvest and craft
        /// meta-quests 1268 and 1269 closing alongside the village quest that launched them.
        /// </summary>
        private static async Task AfterQuestFinishedAsync(GameSession session, int finishedQuestId)
        {
            if (finishedQuestId == 2501) await Handlers.Minawax.ClearAsync(session);
            if (finishedQuestId == 2546) await FossilAmber.FinishAsync(session);
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null) return;
            if (finishedQuestId == KwismasRace.Quest)
                await KwismasRace.ClearAsync(session);
            if (KwismasOrders.IsOrder(finishedQuestId))
                await KwismasOrders.DeliveredAsync(session, finishedQuestId);
            foreach (var binding in Bindings.ClosedByQuest(finishedQuestId))
            {
                if (binding.QuestId == finishedQuestId) continue;
                var run = log.Run(binding.QuestId);
                if (run == null || run.Finished || run.Done.Contains(binding.ObjectiveId)) continue;
                if (binding.Criterion.Length > 0 && !ItemCriteria.Holds(binding.Criterion)) continue;
                if (binding.AfterObjectives.Any(before => !run.Done.Contains(before) && !log.ObjectiveDone(before))) continue;
                // A linked quest may earn a one-time parent reward in addition
                // to its repeatable step reward (the Met'Hache prototype).
                if (binding.Gives.Count != 0) await CloseAsync(session, binding);
                else await TickAsync(session, binding.QuestId, binding.ObjectiveId);
            }
        }

        /// <summary>
        /// «Abandonar el tutorial», confirmed (idt): every quest of the tutorial validated in the
        /// journal, the «Set del intrépido» given, and the character put where the tutorial ends
        /// (content/quests/tutorial.json).
        /// </summary>
        /// <remarks>
        /// The client's confirmation says it: «Conseguirás inmediatamente el set del intrépido»; and
        /// Dofus pour les noobs, that the tutorial's quests are then all validated, done or not. No
        /// capture shows where the real server puts the character; the tutorial's own end is used.
        /// A character with nothing of the tutorial left to do is not touched.
        /// </remarks>
        /// <summary>
        /// A quest ended there and then with none of its rewards, started first if it was not in hand:
        /// «La quête se termine dès que vous lancez le combat. Pour ce choix vous obtenez aucune
        /// récompense» (Dofus pour les noobs, «Les Gobelins de la Manufacture»).
        /// </summary>
        public static async Task<bool> ForfeitAsync(GameSession session, int questId)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            var log = Log;
            if (log == null || questId == 0 || log.Finished(questId)) return false;
            var run = log.Run(questId) ?? log.Start(questId);
            if (run == null) return false;
            for (int guard = 0; guard < 40 && log.Active(questId); guard++) log.FinishStep(questId);
            Save(questId, run);
            await TellAsync(session, QuestFinishedMessage, questId);
            await session.SendAsync(new Game.QuestValidatedEvent(questId));
            FollowedQuests.Unfollow(SessionContext.State.CharacterId, questId);
            await SendJournalAsync(session);
            await Achievements.AfterQuestAsync(session, questId);
            Console.WriteLine($"[Quests] Quest {questId} ends with nothing paid.");
            return true;
        }

        public static async Task LeaveTutorialAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            var log = Log;
            var tutorial = TutorialContent.Load();
            if (log == null || tutorial == null) return;
            if (tutorial.Quests.TrueForAll(log.Finished)) return;
            if (!InTheTutorial(log, tutorial))
            {
                Console.WriteLine($"[Quests] {SessionContext.State.CharacterName} is not in the tutorial: " +
                                  "its «Abandonar el tutorial» is ignored.");
                return;
            }

            foreach (int questId in tutorial.Quests)
            {
                if (log.Finished(questId)) continue;
                var run = log.Run(questId) ?? log.Start(questId);
                if (run == null) continue;
                for (int guard = 0; guard < 40 && log.Active(questId); guard++) log.FinishStep(questId);
                Save(questId, run);
                await TellAsync(session, QuestFinishedMessage, questId);
                await session.SendAsync(new Game.QuestValidatedEvent(questId));
                FollowedQuests.Unfollow(SessionContext.State.CharacterId, questId);
            }
            await SendJournalAsync(session);

            foreach (int item in tutorial.Items)
            {
                if (Equipment.HowMany(session, item) > 0) continue;
                if (await Equipment.GiveAsync(session, item, 1) && !Equipment.IsInvisible(item))
                    await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                        InfoMessages.ItemGained, ["1", item.ToString(CultureInfo.InvariantCulture)]));
            }
            await InventoryMessages.WeighOwedAsync(session);

            foreach (int questId in tutorial.Quests)
                await Achievements.AfterQuestAsync(session, questId);

            // The mysterious voice's line is still on screen: the client takes it down only on a kld,
            // and in the Dofusarium it would hang over the new character for good.
            if (SessionContext.State.OpenDialogueNpcId != 0)
                await Handlers.NpcHandler.CloseAsync(session);

            if (tutorial.MapId != 0)
                await Handlers.TeleportHandler.ToMapAsync(session, tutorial.MapId, tutorial.Cell);
            Console.WriteLine($"[Quests] {SessionContext.State.CharacterName} leaves the tutorial.");
        }

        /// <summary>
        /// Whether the character playing is in the middle of the tutorial: one of its quests in hand,
        /// or none started yet and the character on the maps where a new one wakes up.
        /// </summary>
        /// <remarks>
        /// The client sends its idt again on the next character's entry when the one before was
        /// switched out mid-tutorial (main menu, «Cambiar de personaje»). Honoured as it came, a
        /// level-200 character in Cania had the tutorial validated, the set given and was put in
        /// the Dofusarium while its client confirmed the map it stood on, which closed the
        /// connection.
        /// </remarks>
        private static bool InTheTutorial(QuestLog log, TutorialContent tutorial)
        {
            if (tutorial.Quests.Exists(log.Active)) return true;
            if (tutorial.Quests.Exists(log.Finished)) return false;
            long mapId = SessionContext.State.MapId;
            return mapId == Handlers.CharacterCreationHandler.TutorialMap
                   || (mapId != 0 && DatabaseManager.SubAreaOfMap(mapId)
                       == DatabaseManager.SubAreaOfMap(Handlers.CharacterCreationHandler.TutorialMap));
        }

        /// <summary>
        /// A character who did the tutorial before 3.6 validates the quests 3.6 added to it on
        /// reaching the Dofusarium (content/quests/tutorial.json, «oldCharacters»).
        /// </summary>
        private static async Task OldCharacterReachesTheDofusariumAsync(GameSession session, long mapId)
        {
            var stream = session.Stream;
            var log = Log;
            if (log == null || mapId == 0) return;
            var tutorial = TutorialContent.Load();
            if (tutorial == null || tutorial.OldCharactersMap != mapId || tutorial.OldCharactersQuests.Count == 0) return;
            if (tutorial.OldCharactersQuests.TrueForAll(log.Finished)) return;
            var verdict = QuestCriterion.Judge(tutorial.OldCharactersWhen, log);
            if (verdict.Broke || !verdict.Met) return;

            foreach (int questId in tutorial.OldCharactersQuests)
            {
                if (log.Finished(questId)) continue;
                var run = log.Run(questId) ?? log.Start(questId);
                if (run == null) continue;
                for (int guard = 0; guard < 40 && log.Active(questId); guard++) log.FinishStep(questId);
                Save(questId, run);
                await TellAsync(session, QuestFinishedMessage, questId);
                await session.SendAsync(new Game.QuestValidatedEvent(questId));
                await Achievements.AfterQuestAsync(session, questId);
            }
            Console.WriteLine($"[Quests] {SessionContext.State.CharacterName} validates the tutorial's new quests in the Dofusarium.");
        }

        /// <summary>The guided tutorial as «Abandonar el tutorial» ends it (content/quests/tutorial.json).</summary>
        public sealed class TutorialContent
        {
            public List<int> Quests { get; init; } = new();
            public List<int> Items { get; init; } = new();
            public long MapId { get; init; }
            public int Cell { get; init; }

            /// <summary>Where a character from before 3.6 validates the tutorial's new quests, when, and which.</summary>
            public long OldCharactersMap { get; init; }
            public string OldCharactersWhen { get; init; } = "";
            public List<int> OldCharactersQuests { get; init; } = new();

            public static TutorialContent? Load()
            {
                string path = Jondo.Unity.Launcher.Paths.ContentFile("quests/tutorial.json");
                if (!System.IO.File.Exists(path)) return null;
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
                    var root = doc.RootElement;
                    var quests = new List<int>();
                    foreach (var q in root.GetProperty("quests").EnumerateArray()) quests.Add(q.GetInt32());
                    var items = new List<int>();
                    foreach (var i in root.GetProperty("items").EnumerateArray()) items.Add(i.GetInt32());
                    var old = new List<int>();
                    long oldMap = 0;
                    string when = "";
                    if (root.TryGetProperty("oldCharacters", out var o))
                    {
                        oldMap = o.TryGetProperty("map", out var om) ? om.GetInt64() : 0;
                        when = o.TryGetProperty("when", out var ow) ? ow.GetString() ?? "" : "";
                        if (o.TryGetProperty("quests", out var oq))
                            foreach (var q in oq.EnumerateArray()) old.Add(q.GetInt32());
                    }
                    return new TutorialContent
                    {
                        Quests = quests,
                        Items = items,
                        MapId = root.TryGetProperty("map", out var m) ? m.GetInt64() : 0,
                        Cell = root.TryGetProperty("cell", out var c) ? c.GetInt32() : -1,
                        OldCharactersMap = oldMap,
                        OldCharactersWhen = when,
                        OldCharactersQuests = old,
                    };
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Content] quests/tutorial.json is unreadable: {ex.Message}");
                    return null;
                }
            }
        }

        internal static async Task<bool> StartSharedAsync(GameSession session, int questId, Func<bool>? canShare = null)
        {
            using var context = SessionContext.Push(session);
            if (!await StartAsync(session, questId)) return false;
            await QuestSharing.ShareQuestActionAsync(async companion =>
            {
                if (canShare?.Invoke() != false)
                    await StartAsync(companion, questId);
            },
            quests: new[] { questId },
            explain: companion => QuestSharing.CouldNotStart(companion, questId));
            return true;
        }

        /// <summary>
        /// Starts a quest and tells the client, if the character is allowed it.
        /// </summary>
        public static async Task<bool> StartAsync(GameSession session, int questId, bool ignoreCriteria = false)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            var log = Log;
            if (log == null) return false;

            if (OfferedAlreadyToday(questId)) return false;

            if (!log.CanStart(questId, out var verdict, ignoreCriteria))
            {
                if (verdict.Broke)
                {
                    Console.WriteLine($"[Quests] The condition of quest {questId} is not understood: " +
                                      $"{_book?.Of(questId)?.Criterion}");
                }

                return false;
            }

            await using var npcChanges = CriterionActors.TrackQuestNpcs(session);
            int interview = questId == 750 ? VulkaniaInvestigation.Interview(gid => Equipment.HowMany(session, gid)) : 0;
            if (questId == 750 && interview == 0 && !ignoreCriteria) return false;

            // Do not replace a previous, completed hunt if the new ticket cannot be issued.
            if (QuestLog.IsShellHunt(questId) && !await VulkaniaShells.IssueTicketAsync(session)) return false;
            var wagerTime = questId == VulkaniaWager.Quest ? QuestLog.Clock() : default;
            if (questId == VulkaniaWager.Quest && !await VulkaniaWager.PrepareAsync(session, wagerTime)) return false;
            var previous = log.Run(questId);
            var run = log.Start(questId, ignoreCriteria);
            if (run == null) return false;
            if (interview != 0) run.Seed = interview;
            if (SkaleTraining.IsYear(questId))
                run.Seed = SkaleTraining.Draw(QuestCriterion.OnParisClock(QuestLog.Clock()));
            if (questId is >= 2103 and <= 2105)
                run.Seed = DrawTiwabbit(run, session.State.CharacterLevel);
            // Catalogue 936: a retained Broken Heart selects Matt, otherwise Régisse.
            if (questId == 936) run.Seed = Equipment.HowMany(session, 12524) > 0 ? 1453 : 1451;
            if (questId == VulkaniaWager.Quest)
            {
                run.Seed = VulkaniaWager.Sheet(wagerTime);
                run.AttemptStartedAt = new DateTimeOffset(wagerTime).ToUnixTimeSeconds();
            }
            if (questId is SnowmanContestQuest or KwismasRace.Quest || KwismasOrders.IsOrder(questId))
            {
                run.AttemptStartedAt = new DateTimeOffset(QuestLog.Clock()).ToUnixTimeSeconds();
                if (previous is { Finished: true } && previous.FinishedAt != default)
                    run.PreviousCompletion = new DateTimeOffset(previous.FinishedAt).ToUnixTimeSeconds();
            }
            // 2528's only pick is the recipe. Keep the actual choice, including an
            // operator's season override. Zero is reserved for old saves. The season is read on
            // the server's clock, the one the season's world event of its start condition (WE=228,
            // 229 or 230, or 252, 254 or 255) was just judged on (Achievements.CharacterFacts), or
            // a moved clock hands one season's quest over with another season's recipe.
            if (questId == 2528)
                run.Seed = 1 + (int)OsavoraSeasons.At(new DateTimeOffset(Almanax.Clock()));

            // A quest taken again gathers afresh: the fresh carrots of a daily are there for the
            // picking the next day too, and were remembered as taken for the whole session.
            SessionContext.State.QuestElementsTaken.RemoveWhere(taken => Bindings.Of(taken.Objective)?.QuestId == questId);

            // The same day's next Almanax activity is a fresh run too: Isidowe's colour and
            // other conversation/fight marks belong to the previous run, not to the character.
            if (AlmanaxActivities.RepeatsDuringEvent(questId))
            {
                int first = -(questId * QuestMarkSpan + QuestMarkSpan - 1), last = -(questId * QuestMarkSpan);
                if (SessionContext.State.ElementsUsed.RemoveWhere(e => e >= first && e <= last) > 0)
                    DatabaseManager.ForgetElements(SessionContext.State.CharacterId, first, last);
            }

            // Said once per start rather than swallowed: a quest handed out on a condition that was
            // only half read is a different thing from one whose condition passed, and the person
            // running the server is the only one who can judge whether it matters.
            if (!verdict.FullyJudged)
            {
                Console.WriteLine($"[Quests] Quest {questId} is given without checking {string.Join(", ", verdict.Skipped)}: " +
                                  "this emulator does not model that.");
            }

            Save(questId, run);

            if (QuestLog.IsVulkaniaDen(questId))
            {
                // A return to Malikila before victory changes the chosen fight. Keep prior
                // victories intact and remove only an unfinished attempt at another tier.
                var otherDens = log.Doing().Where(q => q.QuestId != questId && QuestLog.IsVulkaniaDen(q.QuestId)).ToList();
                foreach (var other in otherDens)
                {
                    Forget(other.QuestId);
                    FollowedQuests.Unfollow(session.State.CharacterId, other.QuestId);
                }
                if (otherDens.Count != 0 && session.HasTransport) await SendJournalAsync(session);
            }

            await TellAsync(session, QuestStartedMessage, questId);
            await QuestStateService.SendProgressAsync(session, new Game.QuestStartedEvent(questId));

            // A companion's run, socketless, settles the objectives that are not his all the same
            // (SendStepAsync writes nothing without a stream): «Consejo de clase» started for a
            // companion by his master's talk asks his own class's master only.
            await SendStepAsync(session, questId, progressUpdate: true);

            if (QuestLog.IsShellHunt(questId) && MayTake(VulkaniaShells.Stamp))
                await StartAsync(session, VulkaniaShells.Stamp);
            if (questId == KwismasRace.Quest)
                await KwismasRace.StartAsync(session);
            if (questId == KwismasOrders.Daily)
                await KwismasOrders.IssueAsync(session, exchange: false);

            // Companion quests that launch automatically alongside this one
            // (content/quests/objectives.json, kind "quests" with "starts"): each obeys its own
            // repeat schedule and criterion through StartAsync, socketless runs included.
            foreach (var companion in Bindings.StartedByQuest(questId))
            {
                if (companion.Starts == 0 || companion.Starts == questId) continue;
                await StartAsync(session, companion.Starts);
            }

            if (!session.HasTransport) return true;

            // Objectives that wait on others already done: «Bienvenido a Frigost» (649) is taken once
            // the mayor's four quests are finished, and their four objectives close as it starts, since
            // no later tick will ever come to close them.
            await AfterObjectivesAsync(session);

            // And the green mark of the one who just gave it is switched off.
            await SendMarksAsync(session, session.MapId);
            await RedrawQuestElementsAsync(session, questId);

            // A treasure quest of Dhain's: the box beside him offers its hunt.
            await Handlers.TreasureHuntHandler.OnQuestStartedAsync(session, questId);

            Console.WriteLine($"[Quests] Quest {questId} starts, at step {run.StepId}.");
            return true;
        }

        /// <summary>Whether an objective is this character's (QuestCriteria.OfObjective).</summary>
        internal static bool AppliesTo(QuestLog log, int objectiveId)
        {
            // Suivre son instinct. Draw once from the nine pairs using the saved
            // run seed, so the clue, prey, catalyst and tool survive a reconnect.
            if (objectiveId is >= 19379 and <= 19384 or >= 19416 and <= 19418
                && log.Run(2525) is { } hunt)
                return OsavoraSeasons.HuntApplies(objectiveId, hunt.Seed);
            // Le gourmet solitaire: the catalogue lists all three recipes in one step.
            // Keep the accepted recipe across reconnects and Monday's season change.
            if (objectiveId is >= 19428 and <= 19445 or >= 19449 and <= 19451
                && log.Run(2528) is { } gourmet)
            {
                var accepted = gourmet.AttemptStartedAt > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(gourmet.AttemptStartedAt)
                    : new DateTimeOffset(QuestLog.Clock());
                return OsavoraSeasons.RecipeApplies(objectiveId, accepted, gourmet.Seed);
            }
            string criterion = QuestCriteria.OfObjective(objectiveId);
            return criterion.Length == 0 || QuestCriterion.Judge(criterion, log).Met;
        }

        /// <summary>
        /// The objectives of a step the client is shown: the done ones, and the outstanding ones the
        /// character has reached -- one whose binding waits for others (afterObjectives) is held back
        /// until they are done.
        /// </summary>
        /// <remarks>
        /// The real server reveals a step's objectives as they become relevant (a growing prefix).
        /// Which ones it holds back is not in the client's data, but a
        /// binding that waits for others says it for the quests written here: «En la encrucijada de los
        /// mundos» listed the audience with the Daimia and the shield to craft from the start, while
        /// the game only lets them be done after the three recommendations. An «objectives» binding
        /// (closed by others being done) is shown as before. If holding back would leave the step with
        /// nothing outstanding on screen, the whole list goes out: a step that looks finished and is
        /// not is worse than one shown early.
        /// </remarks>
        internal static List<int> Shown(IReadOnlyList<int> objectives, IReadOnlyCollection<int> done,
                                        Func<int, QuestBinding?> bindingOf, Func<int, bool> doneElsewhere)
        {
            bool Reached(int objective)
            {
                var binding = bindingOf(objective);
                return binding == null || binding.Kind == QuestBindingKind.Objectives
                    || binding.AfterObjectives.All(before => done.Contains(before) || doneElsewhere(before));
            }

            var shown = objectives.Where(o => done.Contains(o) || Reached(o)).ToList();
            return shown.Any(o => !done.Contains(o)) ? shown : objectives.ToList();
        }

        /// <summary>The same, for a quest of this character's journal.</summary>
        private static List<int> Shown(QuestLog log, QuestRun run, QuestStep step, IReadOnlyList<int> objectives)
            => Shown(step, run, objectives, before => log.ObjectiveDone(before));

        /// <summary>
        /// The objectives of a journal step: the done ones, and the outstanding ones something can
        /// close now.
        /// </summary>
        /// <remarks>
        /// A talk, a bring or an element pressed closes only what <see cref="Revealed"/> lets through,
        /// so the journal holds the rest back the same way: quest 894 listed all eleven
        /// objectives of its step while only the first could be done. Monsters side by side are beaten
        /// in any order (QuestWatcher.BehindOtherWork), and a pick-up only waits for its row's
        /// afterObjectives. Those stay on screen while they can be won, or a step of three monsters
        /// would list one and tick the other two out of nowhere. If nothing outstanding would be
        /// left, the whole list goes out, as before.
        /// </remarks>
        internal static List<int> Shown(QuestStep step, QuestRun run, IReadOnlyList<int> objectives,
                                        Func<int, bool> doneElsewhere)
        {
            bool Reached(int id)
            {
                var objective = step.Objectives.FirstOrDefault(o => o.Id == id);
                if (objective == null) return false;
                if (Revealed(step, objective, run)) return true;

                var binding = Bindings.Of(id);

                // If AfterObjectives is explicitely set, make sure all objectives are done before the current is reached
                if (binding != null && binding.Kind != QuestBindingKind.Objectives
                    && binding.AfterObjectives.Any(before => !run.Done.Contains(before) && !doneElsewhere(before)))
                    return false;

                if (objective.MonsterId != 0 && binding?.Lost != true || binding?.Kind == QuestBindingKind.Beat)
                    return !Handlers.QuestWatcher.BehindOtherWork(step, objective, run);

                return binding != null
                       && binding.Kind == QuestBindingKind.Gather
                       && binding.AfterObjectives.All(before => run.Done.Contains(before) || doneElsewhere(before));
            }

            // Things to hand one person, one after another in the step, are a single list: «Le repos
            // est dans le champ» asks Nistracolamus for sage, clover, water, nettles and powder, and
            // the journal showed the sage alone. What closes them is unchanged (one reply does all
            // five); only the list on screen is whole.
            static bool HandOver(QuestObjective o)
                => o.TypeId is QuestCatalogue.BringItems or QuestCatalogue.ShowItems or QuestCatalogue.BringSouls;
            var listed = new HashSet<int>();
            QuestObjective? previous = null;
            bool previousListed = false;
            foreach (var objective in step.Objectives)
            {
                bool isListed = run.Done.Contains(objective.Id) || Reached(objective.Id)
                    || (previousListed && previous != null && HandOver(previous) && HandOver(objective)
                        && previous.NpcId != 0 && previous.NpcId == objective.NpcId);
                if (isListed) listed.Add(objective.Id);
                previous = objective;
                previousListed = isListed;
            }

            var shown = objectives.Where(run.IncludesObjective).Where(listed.Contains).ToList();
            return shown.Any(id => !run.Done.Contains(id)) ? shown : objectives.Where(run.IncludesObjective).ToList();
        }

        /// <summary>
        /// Tells the client where a quest has got to (idu), which is what the ieo asks for.
        /// </summary>
        public static async Task SendStepAsync(GameSession session, int questId, bool progressUpdate = false)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            var log = Log;
            var run = log?.Run(questId);
            if (log == null || run == null || run.Finished || _book == null) return;

            var step = _book.Step(run.StepId);
            if (step == null) return;

            // The ones that are not this character's are out of his step, done without a word:
            // «Consejo de clase» asks each class for its own master.
            var objectives = new List<int>(step.Objectives.Count);
            bool settled = false;
            foreach (var objective in step.Objectives)
            {
                if (!AppliesTo(log, objective.Id))
                {
                    settled |= run.Done.Add(objective.Id);
                    continue;
                }
                objectives.Add(objective.Id);
            }
            if (settled) Save(questId, run);

            var information = new Game.QuestStepInformationEvent(
                QuestMessages.Active(questId, run.StepId, Shown(log, run, step, objectives), run.Done));
            if (progressUpdate) await QuestStateService.SendProgressAsync(session, information);
            else await session.SendAsync(information);
        }

        /// <summary>
        /// The map's elements again, when the quest that just started or moved has one on the map
        /// the character stands on.
        /// </summary>
        /// <remarks>
        /// A quest's elements go out with the map, on arrival (MapInteractiveMessages),
        /// and only to whoever should see them then. Taking «A la leche caliente, batir de repente»
        /// from Apísafe is done beside the golden milk bucket it asks for, and the bucket stayed
        /// unclickable until the character left the refuge and came back. The same for an element
        /// a later objective of the same map reveals.
        /// </remarks>
        internal static async Task RedrawQuestElementsAsync(GameSession session, int questId)
        {
            var stream = session.Stream;
            long mapId = SessionContext.State.MapId;
            if (mapId == 0 || SessionContext.State.IsInFight) return;
            bool hasOne = false;
            foreach (var binding in Bindings.OnMap(mapId))
            {
                if (binding.QuestId != questId) continue;
                foreach (var (where, _) in binding.Elements) hasOne |= where == mapId;
                foreach (var (where, _) in binding.Props) hasOne |= where == mapId;
            }
            if (!hasOne) return;

            var ficha = DatabaseManager.GetCharacterById(GameState.CharacterId);
            if (ficha == null) return;
            await MapInformationService.Live.RefreshActorsAsync(session, ficha);
            Console.WriteLine($"[Quests] Elements of map {mapId} sent again for quest {questId}.");
        }

        /// <summary>Show a quest interactive unlocked by a dialogue on this map.</summary>
        internal static async Task RedrawElementsAfterMarkAsync(GameSession session, int mark)
        {
            long mapId = SessionContext.State.MapId;
            session.OwesMarks = true;
            if (mapId == 0 || SessionContext.State.IsInFight) return;
            var affected = Bindings.OnMap(mapId)
                .Where(binding => binding.AfterElement == mark && ShouldSee(binding))
                .SelectMany(binding => binding.Elements)
                .Where(element => element.MapId == mapId)
                .Select(element => element.ElementId).ToHashSet();
            await MapInteractiveMessages.RefreshElementsAsync(session, affected);
        }

        /// <summary>
        /// Puts the green mark over the NPCs of a map that have something to offer.
        /// </summary>
        /// <remarks>
        /// The NPCs of the map's whole subarea. Sent on arriving and again whenever a quest starts, because the mark going out
        /// is the same message with an empty list — that is how the captures do it, and 235 of the
        /// 380 of them are exactly that.
        ///
        /// Only NPCs with offered or in-progress quests are named. An empty replacement clears
        /// the index; NPC appearances carry their own markers separately.
        ///
        /// The question asked per NPC is the real one — <see cref="QuestLog.CanStart"/> — so a
        /// quest whose level or prerequisite is not met does not light the mark up.
        ///
        /// What lights it up is <see cref="QuestsOfferedBy"/> and not the catalogue, which is the
        /// difference between a mark and a promise. The catalogue names a giver for 1,958
        /// quest-and-NPC pairs and only 70 of them can be handed over by a conversation this server
        /// can hold; marking the other 1,888 would put a green mark over most of the world that
        /// never goes out however long the player talks, because the line that hands the quest over
        /// is not one anybody can reach.
        /// </remarks>
        public static Task SendMarksAsync(GameSession session, long mapId)
            => QuestStateService.Live.SendMarksAsync(session, mapId);

        internal static Game.NpcsMapQuestStatusUpdateEvent? MarksSnapshot(GameSession session, long mapId)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null || mapId == 0) return null;

            // Every NPC of the subarea that has something, his map beside him: in the captures each list keeps to
            // one subarea and leaves none of it out (Astrub's twelve maps, indoors too), and it comes on entering
            // the subarea. With only the map underfoot in it, the client's world map showed no other mark, and
            // the one it showed moved with the player. Whoever stops having anything disappears from the list,
            // and that is what removes his mark: the captures never name one with nothing.
            // With the quests under way that want something from each, as they carry them (f3).
            int subArea = MapManager.GetMapInfo(mapId)?.SubAreaId ?? 0;
            var maps = subArea == 0 ? [] : Npcs.MapsOfSubArea(subArea).Where(map => map != mapId);
            var state = SessionContext.State;
            try
            {
                return QuestMessages.Marks(maps.Prepend(mapId).Select(map =>
                {
                    state.AskedOfMap = map;
                    var marks = new List<(long Actor, IReadOnlyList<int> Offers, IReadOnlyList<int> InProgress)>();
                    foreach (var npc in Npcs.OnMap(map))
                    {
                        var (offers, waiting) = MarksOver(npc, map);
                        if (offers.Count > 0 || waiting.Count > 0) marks.Add((npc.ContextualId, offers, waiting));
                    }
                    return (map, (IEnumerable<(long, IReadOnlyList<int>, IReadOnlyList<int>)>)marks);
                }));
            }
            finally { state.AskedOfMap = 0; }
        }

        /// <summary>
        /// The quests marked over an NPC's head: the ones he offers and the ones waiting on him. Somebody without a
        /// figure has no head to mark, and the two captures of the tutorial send its voice with no quests both for a
        /// new character, who has 2545 to take from it, and with 2545 under way. The client waits for the figure
        /// before it puts a mark on, and a mark left waiting ends up over whoever comes next: the player.
        /// </summary>
        internal static (List<int> Offers, List<int> InProgress) MarksOver(Npcs.Spawn npc, long mapId)
        {
            if (npc.Bones == Npcs.NoFigure) return ([], []);
            var state = SessionContext.State;
            long asked = state.AskedOfMap;
            state.AskedOfMap = mapId;
            try { return (OfferedRightNowBy(npc.NpcId, mapId), InProgressWith(npc.NpcId, mapId)); }
            finally { state.AskedOfMap = asked; }
        }

        /// <summary>
        /// What this NPC can hand over to THIS character right now, conditions included.
        /// </summary>
        /// <remarks>
        /// Two callers and they must never disagree: the green mark travels in the NPC's own actor
        /// record inside the jss -- see <c>MapActorMessages.Npc</c>, which is what actually
        /// draws it -- and the iom carries the same list again as a sub-area index. Two copies of
        /// this filter would be two chances to drift.
        /// </remarks>
        public static List<int> OfferedRightNowBy(int npcId, long mapId)
        {
            var log = Log;
            var offers = new List<int>();
            if (log == null) return offers;

            // Ontoral's talk is his own (AlmanaxOfferingHandler), whatever else is written for him.
            if (npcId == Almanax.Giver) return Handlers.AlmanaxOfferingHandler.OfferedNow();

            foreach (int questId in QuestsOfferedBy(npcId, mapId))
                if (!OfferedAlreadyToday(questId) && log.CanStart(questId, out _)) offers.Add(questId);

            // And of those, the ones his talk leads to: the tutorial's Ganymed showed 2511's mark from the
            // welcome on, though only his line after the first fight gives it.
            if (offers.Count > 0 && NpcDialogues.For(npcId, mapId) is { } tree)
            {
                var handedOver = Handlers.DialogueResume.HandsOver(tree, npcId, mapId);
                offers.RemoveAll(quest => !handedOver.Contains(quest));
            }

            return offers;
        }

        /// <summary>
        /// Whether this is an Almanax offering this character already made today. The offerings
        /// are repeatable — a saint's day comes back every year — so the quest log alone would let
        /// the same one be taken again the moment it was handed in.
        /// </summary>
        private static bool OfferedAlreadyToday(int questId)
            => OsatopiaSeason.Enabled && questId == OsatopiaSeason.DailyQuest ? OsatopiaSeason.DailyReward() == 0
                : QuestLog.IsShellHunt(questId) ? VulkaniaShells.TicketCoolingDown(SessionContext.Current)
                : Almanax.IsOffering(questId) && Almanax.OfferedToday(SessionContext.State.AchievementTallies, questId);

        /// <summary>Whether this character may take that quest now: not in hand, allowed, and not an offering already made today.</summary>
        public static bool MayTake(int questId)
        {
            var log = Log;
            return log != null && questId != 0 && log.Run(questId) is not { Finished: false }
                   && !OfferedAlreadyToday(questId) && log.CanStart(questId, out _);
        }

        /// <summary>
        /// Quests already in hand whose current step wants something from this NPC here.
        /// </summary>
        /// <remarks>
        /// The other half of the marker over an NPC's head: measured in the captures as f1 of the
        /// same block that carries the offered list in f3, and it is what turns the mark into the
        /// "come back and tell me" one rather than the "I have work for you" one.
        ///
        /// The question is the same one <see cref="OnTalkingToAsync"/> asks when the player
        /// actually walks up, so the mark cannot promise a conversation that then does nothing.
        /// </remarks>
        public static List<int> InProgressWith(int npcId, long mapId)
        {
            var log = Log;
            var doing = new List<int>();
            if (log == null || _book == null || npcId == 0) return doing;

            foreach (var run in log.Doing())
            {
                var step = _book.Step(run.StepId);
                if (step == null) continue;

                bool wants = false;
                foreach (var objective in step.Objectives)
                {
                    if (run.Done.Contains(objective.Id)) continue;

                    if (objective.NpcId == npcId && ClosesWith(npcId, mapId, objective) && Revealed(step, objective, run))
                    {
                        wants = true;
                        break;
                    }

                    // A free-text objective (no NPC in the catalogue) that one of this NPC's replies does:
                    // «Busca personas que estén buscando al estafador» is closed by the investigator's
                    // «Explicarle el plan», and he has to carry the mark while it is open.
                    if (objective.NpcId == 0 && Bindings.Of(objective.Id) == null
                        && NpcDialogues.For(npcId, mapId)?.HasReplyFor(objective.Id) == true
                        && Revealed(step, objective, run))
                    {
                        wants = true;
                        break;
                    }

                    var binding = Bindings.Of(objective.Id);
                    if (binding != null && binding.NpcId == npcId
                        && (binding.MapId == 0 || binding.MapId == mapId)
                        && (binding.Kind == QuestBindingKind.Talk
                            || ((binding.Kind == QuestBindingKind.Beat || binding.Kind == QuestBindingKind.Reply)
                                && binding.MapId != 0 && Revealed(step, objective, run))))
                    {
                        wants = true;
                        break;
                    }
                }

                if (wants) doing.Add(run.QuestId);
            }

            return doing;
        }

        /// <summary>
        /// Whether an objective that names an NPC is done with him here, by the rules of
        /// <see cref="CompleteNpcObjectiveAsync"/>: the row that gives it an order or a reply may name somebody
        /// else or another map, and the reply that does it may be written for only one of the maps he stands on.
        /// </summary>
        private static bool ClosesWith(int npcId, long mapId, QuestObjective objective)
        {
            var row = Bindings.Of(objective.Id) is { Kind: QuestBindingKind.Order or QuestBindingKind.Reply } written ? written : null;
            if (row != null && (row.NpcId != 0 && row.NpcId != npcId || row.MapId != 0 && row.MapId != mapId)) return false;
            // The map our own row gives it, before the catalogue's.
            bool onItsMap = row?.MapId == mapId || objective.MapId == 0 || objective.MapId == mapId || !StandsOn(npcId, objective.MapId);
            if (!NpcDialogues.AnyHasReplyFor(npcId, objective.Id)) return onItsMap;

            // The reply decides where. The catalogue's map may be one where he only stands for another moment of
            // the story: Martalo's objectives of «Vigilante bajo vigilancia» (2133) name the map 2135 brings him to.
            return NpcDialogues.For(npcId, mapId) is { } tree && tree.HasReplyFor(objective.Id)
                && (onItsMap || tree.MapId == mapId || !Npcs.OnMap(objective.MapId).Any(other => other.NpcId == npcId));
        }

        /// <summary>
        /// What this NPC will really hand over here: what the mark is drawn from.
        /// </summary>
        /// <remarks>
        /// Two sources, and the tree is the one that decides. The catalogue names a giver, which is
        /// where the list starts, but a name is not a conversation and most of those quests cannot
        /// be reached — see <see cref="CanBeTakenFrom"/>. And the tree can offer a quest the
        /// catalogue names nobody for: 155 quests have no giver at all, and "Mort au rat !" is one
        /// of them even though the tavern keeper declares the reply "Dire que vous avez vu
        /// l'affiche placardée dehors". Where the catalogue has no opinion, the tree is the only
        /// thing that knows.
        /// </remarks>
        public static List<int> QuestsOfferedBy(int npcId, long mapId)
        {
            var offers = new List<int>();

            foreach (int questId in QuestsGivenBy(npcId, mapId))
            {
                if (CanBeTakenFrom(npcId, mapId, questId)) offers.Add(questId);
            }

            var written = NpcDialogues.For(npcId, mapId);
            if (written != null)
            {
                foreach (var line in written.Lines)
                {
                    foreach (var choice in line.Choices)
                    {
                        foreach (int started in choice.QuestsItStarts())
                        {
                            if (!offers.Contains(started)) offers.Add(started);
                        }
                    }
                }
            }

            return offers;
        }

        /// <summary>
        /// Whether a conversation with this NPC can really hand that quest over.
        /// </summary>
        /// <remarks>
        /// The catalogue says who gives what. It does not say whether the giving can happen, and on
        /// this server it usually cannot: a quest is handed over on the line its first step names,
        /// and 1,092 of those 1,260 lines are not declared in any NPC template, so without a
        /// written tree there is no way to walk to them.
        ///
        /// Which of the two rules applies is decided by whether anything is written, and
        /// <see cref="Handlers.NpcHandler.ReplyAsync"/> is where that happens:
        ///
        ///   a tree is written   only a reply marked startsQuest hands anything over. The step's
        ///                       own dialogId is not consulted, which is deliberate — a written
        ///                       tree is meant to be exact — and it is also how a quest whose
        ///                       first step names no line can be given at all.
        ///   nothing is written  the old rule: any reply on the line the step names. The only line
        ///                       anybody can reach is then the template's opening, since every
        ///                       reply is dumped underneath it, so the quest is takeable exactly
        ///                       when that opening happens to be the line its step declares. That
        ///                       is 70 quests in the whole game.
        ///
        /// So a tree that carries the declared line without marking a reply on it loses the quest,
        /// silently. <c>AuthoredDialoguesTests</c> refuses that combination for the trees on disk.
        /// </remarks>
        public static bool CanBeTakenFrom(int npcId, long mapId, int questId)
        {
            var quest = _book?.Of(questId);
            if (quest == null) return false;

            if (npcId == Almanax.Giver && questId == Handlers.AlmanaxOfferingHandler.CompensationQuest)
                return true;

            var written = NpcDialogues.For(npcId, mapId);
            if (written != null)
            {
                foreach (var line in written.Lines)
                {
                    foreach (var choice in line.Choices)
                    {
                        if (choice.QuestsItStarts().Contains(questId)) return true;
                    }
                }

                return false;
            }

            long declared = quest.Steps.Count > 0 ? quest.Steps[0].DialogId : 0;

            // The Almanax offerings declare no line at all; their giver hands over today's on his
            // opening conversation, and only today's. See OnReplyAsync.
            if (declared == 0 && npcId == Almanax.Giver && Almanax.IsOffering(questId))
            {
                return questId == Almanax.TodaysOffering();
            }

            var template = Npcs.TemplateOf(npcId);
            return declared != 0 && template != null && template.DialogMessageId == declared;
        }

        /// <summary>Which quests an NPC hands out, on that map or anywhere.</summary>
        /// <remarks>
        /// Built once at load, like the dialogue index and for the same reason: asking it the other
        /// way round would walk 1,976 quests every time somebody steps onto a map.
        /// </remarks>
        public static IReadOnlyList<int> QuestsGivenBy(int npcId, long mapId)
        {
            if (!GivenBy.TryGetValue(npcId, out var mine)) return Array.Empty<int>();

            var here = new List<int>();
            foreach (var (questId, where) in mine)
            {
                if (where == 0 || where == mapId) here.Add(questId);
            }

            return here;
        }

        /// <summary>NPC to the quests it hands out, with the map each one is offered on.</summary>
        private static readonly Dictionary<int, List<(int Quest, long Map)>> GivenBy
            = new Dictionary<int, List<(int, long)>>();

        /// <summary>
        /// Sends this character's whole journal, then the followed tracker only at entry.
        /// </summary>
        /// <remarks>
        /// Sent on entering the world, in place of what the replayed capture used to carry. That
        /// capture holds 261 idu frames in the first block and 4 more in the map block, and every
        /// one of them belongs to the account somebody recorded — so before this, anybody who
        /// logged in was shown a stranger's quest journal, and once there was an engine those
        /// quests would also have been ones the server did not think they had.
        ///
        /// A loaded but empty journal is still sent as a replacement.
        ///
        /// The followed quests' box (iel) goes with it only on entering the world («box»): later
        /// in the session the client adds what an iel brings to what its box already shows, and
        /// each journal sent again -- a quest forfeited, the tutorial left -- showed the followed
        /// quests once more. Once in the world the client keeps the box itself: it follows a quest
        /// as it starts, and the ied of a finished one takes it out.
        /// </remarks>
        public static Task SendJournalAsync(GameSession session, bool box = false)
            => QuestStateService.Live.SendJournalAsync(session, box);

        /// <summary>The journal of a companion just taken in hand, the box the one played before left made his.</summary>
        public static Task SendSwitchedJournalAsync(GameSession session, long before)
            => QuestStateService.Live.SendSwitchedJournalAsync(session, before);

        internal static Game.QuestsEvent? JournalSnapshot(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            var book = _book;
            if (log == null || book == null) return null;

            // One idr with the lot, which is how the captured block does it, rather than one idu
            // per quest. Sending it even when it is empty matters: the client fills the window from
            // this message, and an empty one is what says "this character has no journal".
            var doing = new List<Game.QuestActive>();
            foreach (var run in log.Doing())
            {
                var step = book.Step(run.StepId);
                if (step == null) continue;

                var objectives = step.Objectives.Select(objective => objective.Id).ToArray();
                doing.Add(QuestMessages.Active(run.QuestId, run.StepId, Shown(log, run, step, objectives), run.Done));
            }

            var finished = new List<int>();
            foreach (var pair in log.Runs)
            {
                if (pair.Value.Finished) finished.Add(pair.Key);
            }

            return QuestMessages.Journal(doing, finished);
        }

        /// <summary>
        /// Ticks an objective off and sends whatever that changed.
        /// </summary>
        /// <remarks>
        /// One method for both ways an objective can be finished — the client saying so, and the
        /// server working it out — so that the packets that follow cannot differ between them.
        /// </remarks>
        /// <summary>
        /// One more towards an objective that wants several of something its catalogue does not
        /// count (a beat binding's «times»): saved, and true once it is the last one.
        /// </summary>
        public static bool CountTowards(QuestRun run, int objectiveId, int needed, int amount = 1)
        {
            run.Counted.TryGetValue(objectiveId, out int already);
            if (already + amount >= needed)
            {
                run.Counted.Remove(objectiveId);
                return true;
            }
            run.Counted[objectiveId] = already + amount;
            Save(run.QuestId, run);
            return false;
        }

        public static async Task TickAsync(GameSession session, int questId, int objectiveId,
                                           int amount = 0)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            var log = Log;
            if (log == null) return;

            await using var npcChanges = CriterionActors.TrackQuestNpcs(session);
            var move = log.Tick(questId, objectiveId, amount);
            if (move.Nothing) return;

            await AfterMoveAsync(session, questId, move);
            if (move.TickedObjective == objectiveId)
                await TiredItems.ObjectiveDoneAsync(session, questId, objectiveId, log.ObjectiveDone);

            if (move.TickedObjective == objectiveId && KwismasOrders.IsOrder(questId)
                && Book?.Objective(objectiveId)?.MonsterId > 0)
                await KwismasOrders.WonAsync(session);

            // What an «order» row says comes of the objective once done: Escualo El Rojo's
            // boot-licking potion, brewed from the ingredients handed over on a hello. And what a
            // fight wins: the burnt book saved from the forge's fire, the sniffing tofu's feather.
            var binding = Bindings.Of(objectiveId);
            if (!move.Nothing && binding?.Kind is QuestBindingKind.Order or QuestBindingKind.Beat)
            {
                // What it hands over is taken, when the row says so: the fat tofu's egg and the
                // fattening potion left with Vil Smis («Tomber sur un bec»).
                if (binding.SpendsRequired) await SpendAsync(session, binding);
                if (binding.Kind == QuestBindingKind.Beat && move.TickedObjective == objectiveId)
                    await TakeHeldItemsAsync(session, binding);
                foreach (var (item, count) in binding.Gives)
                {
                    if (!await QuestFollowers.GiveAsync(stream, item, count)) continue;
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, count, item));
                }
            }
        }

        private static async Task TakeHeldItemsAsync(GameSession session, QuestBinding binding)
        {
            foreach (int item in binding.Takes)
            {
                int held = Equipment.HowMany(session, item);
                if (held > 0 && await QuestFollowers.TakeAsync(session.Stream, item, held))
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, held, item));
            }
        }

        private static async Task AfterMoveAsync(GameSession session, int questId, QuestMove move)
        {
            var stream = session.Stream;
            var run = Log?.Run(questId);
            if (run == null) return;

            Save(questId, run);

            if (move.StepFinished && !move.QuestFinished)
            {
                // idz names the step that WAS in hand, not the one now in hand, and it goes out
                // before the next step does. The tutorial shows that order 21 times, each after
                // the lqn 55 that names the quest.
                await TellAsync(session, QuestUpdatedMessage, questId);
                await QuestStateService.SendProgressAsync(session, new Game.QuestStepValidatedEvent(questId, move.FinishedStep));
            }
            else if (move.ObjectiveTicked && !move.StepFinished && move.TickedObjective != 0)
            {
                // An objective done with more of the step to go: lqn 55 and ieb, as the tutorial's
                // 2511 and 1629 go, objective by objective.
                await TellAsync(session, QuestUpdatedMessage, questId);
                await QuestStateService.SendProgressAsync(session, new Game.QuestObjectiveValidatedEvent(questId, move.TickedObjective));
            }

            // A step that leaves the quest under way pays before the next step goes out; the quest's
            // last one pays after «misión terminada» and ied, as «Matarratas»' capture closes:
            // lqn 56, ied 1633, then lqn 45 with the kamas and lqn 21 with the items.
            if (move.StepFinished && !move.QuestFinished) await PayAsync(session, move.FinishedStep);

            if (!move.QuestFinished)
            {
                await SendStepAsync(session, questId, progressUpdate: true);   // settles a companion's foreign objectives too

                // And the marks again, as after every ieb and idz of the captures.
                if (session.HasTransport && (move.ObjectiveTicked || move.StepFinished))
                {
                    await SendMarksAsync(session, session.MapId);
                    await RedrawQuestElementsAsync(session, questId);
                }
            }
            else
            {
                Console.WriteLine($"[Quests] Quest {questId} finished.");

                // As every finished quest of the captures closes: «misión terminada» (lqn 56 with
                // the quest) and ied, which takes it out of the client's quests under way and out
                // of its followed box -- without it the box went on asking for an objective long
                // done. Then the marks, which the quest done may change.
                await TellAsync(session, QuestFinishedMessage, questId);
                await QuestStateService.SendProgressAsync(session, new Game.QuestValidatedEvent(questId));
                if (move.StepFinished) await PayAsync(session, move.FinishedStep);
                FollowedQuests.Unfollow(SessionContext.State.CharacterId, questId);
                if (session.HasTransport) await SendMarksAsync(session, session.MapId);

                // An Almanax offering is made once a day: the day is written down, so the same
                // quest is not handed out again until the saint comes round next year.
                if (Almanax.IsOffering(questId))
                {
                    Achievements.SetTally(Almanax.OfferingKind, questId, Almanax.DayKey(Almanax.Clock()));

                    // A page of the calendar for whoever is on «El año del dragón».
                    var dragon = Almanax.Dragon;
                    if (dragon.Quest != 0 && Log?.Run(dragon.Quest) is { Finished: false }
                        && !await Equipment.GiveAsync(session, dragon.Page, 1))
                        Console.WriteLine($"[Almanax] The calendar page {dragon.Page} could not be given.");
                }

                // An alignment quest raises the alignment level, an order's apprenticeship the rank.
                await Handlers.AlignmentHandler.AfterQuestAsync(stream, questId);

                // And whatever that finished quest has earned. 259 achievements hang from finishing one, and
                // the tutorial's 8518 «Primer tiempo» is literally (Qf=2511).
                await Achievements.AfterQuestAsync(session, questId);

                // Objectives closed by this quest finishing (kind "quests").
                await AfterQuestFinishedAsync(session, questId);
            }

            // What a validated objective earns (Qo): the tutorial's «Primer tiempo» follows idz 3173.
            if (move.TickedObjective != 0)
            {
                await Achievements.AfterObjectiveAsync(session, move.TickedObjective);
                await AfterObjectivesAsync(session);
            }

            // And an NPC of the map who speaks on his own once that step is done (the tutorial's
            // voice, idz 3226 then ioc and ios with no iov between).
            if (move.StepFinished && stream != null)
                await QuestStateService.PushAfterStepAsync(session, move.FinishedStep);
        }

        /// <summary>
        /// Hands over what a finished step promised.
        /// </summary>
        /// <remarks>
        /// Items with their quantity, titles, emotes, and the experience and kamas the reward's ratios are
        /// ratios of. The base is the client's own formula (<see cref="RewardFormula"/>), with the
        /// step's optimal level and duration: the tutorial's quest 1629 pays 141 experience at
        /// level 2 in the capture, and that is what it gives here.
        ///
        /// Only the rewards whose level bracket holds the character are paid. 4,555 of the 6,707
        /// rewards carry one, and the Almanax offerings list ten, from level 9-29 to 190-200 — paid
        /// all together they would be every bracket's items at once.
        ///
        /// Nothing here can fail the step. A bag with no room, or an item id the database does not
        /// know, must not leave a quest half advanced — the step is already validated by the time
        /// this runs, on purpose.
        /// </remarks>
        private static async Task PayAsync(GameSession session, int stepId)
        {
            if (SessionContext.State.CharacterId == 0) return;
            var stream = session.Stream;
            var step = _book?.Step(stepId);
            if (step == null || step.Rewards.Count == 0) return;

            int level = SessionContext.State.CharacterLevel;
            long experience = 0, kamas = 0;
            var items = new List<(int Item, int Count)>();

            foreach (var reward in step.Rewards)
            {
                if (!reward.For(level)) continue;

                // With the character's experience bonus, as the client reckons it (the capture's
                // 141 for 1629's step 2249 at level 2, 135 without it), his worn items' included.
                experience += RewardFormula.Experience(level, step.OptimalLevel, reward.ExperienceRatio,
                                                       step.Duration, CombatExperience.BonusPercent(SessionContext.State));
                kamas += RewardFormula.Kamas(reward.KamasScale ? level : step.OptimalLevel,
                                             reward.KamasRatio, step.Duration);
                items.AddRange(reward.Items);
                if (reward.Titles.Count > 0) Titles.Grant(session.State.CharacterId, reward.Titles);
                foreach (int emote in reward.Emotes) await Emotes.LearnAsync(session, emote);
            }

            // The Almanax days that raise what quests pay, when they do so unconditionally.
            experience = Almanax.WithBonus(Almanax.BonusType.QuestExperience, experience);
            kamas = Almanax.WithBonus(Almanax.BonusType.QuestKamas, kamas);

            bool paid = await CharacterRewards.GiveKamasAsync(stream, kamas);
            // Under the player's limit: the client warns about it beside a quest's experience.
            bool levelled = await CharacterRewards.GiveExperienceAsync(stream, experience, limited: true);
            paid |= experience > 0;

            {
                foreach (var (item, count) in items)
                {
                    bool given = await Equipment.GiveAsync(session, item, Math.Max(1, count));
                    if (!given)
                    {
                        Console.WriteLine($"[Quests] Item {item} of step {stepId} could not " +
                                          "be given.");
                        continue;
                    }

                    // «Has conseguido 5 'Cenizas eternas'», as for what a conversation hands over.
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, Math.Max(1, count), item));
                }
            }

            if (paid)
            {
                CharacterRewards.Save();
                Console.WriteLine($"[Quests] Step {stepId} pays {experience} experience and {kamas} kamas.");
            }

            if (levelled) await Achievements.AfterLevelAsync(session);
        }

        internal static async Task RepeatMarketCircuitAsync(GameSession session)
        {
            if (Log?.Run(2109) is not { Finished: false } run || !run.Done.Contains(15674)) return;
            run.Done.RemoveWhere(id => id >= 15675 && id <= 15680);
            // The six second-pass markets own the nine marks numbered 11 to 19.
            if (SessionContext.State.ElementsUsed.RemoveWhere(e => e >= -2109019 && e <= -2109011) > 0)
                DatabaseManager.ForgetElements(SessionContext.State.CharacterId, -2109019, -2109011);
            Save(2109, run);
            await SendJournalAsync(session);
        }

        internal static async Task AbandonAttemptAsync(GameSession session, int questId)
        {
            if (Log is not { } log || log.Run(questId) is not { Finished: false } run) return;
            await QuestAdmin.DropFromTheBoxAsync(session.Stream, questId);
            if (run.PreviousCompletion > 0)
            {
                // All exchangeable assignments have a single step. Restore only the old
                // completion, with no reward or completion callbacks for this attempt.
                var previous = DateTimeOffset.FromUnixTimeSeconds(run.PreviousCompletion).UtcDateTime;
                Save(questId, log.Restore(questId, run.StepId, null, true, previous));
            }
            else Forget(questId);
            await SendJournalAsync(session);
        }

        /// <summary>A finished quest taken out of the character's log, so that it is offered again.</summary>
        public static void Forget(int questId)
        {
            var log = Log;
            long characterId = SessionContext.State.CharacterId;
            if (log == null || characterId == 0 || !log.Forget(questId)) return;
            DatabaseManager.DeleteQuestProgress(characterId, questId);
            // And the marks its conversations and fights left, numbered after it (-894001 is the
            // first of «Las primeras impresiones son engañosas»): the heaps of filings would never
            // fight again on the quest played anew.
            int first = -(questId * QuestMarkSpan + QuestMarkSpan - 1), last = -(questId * QuestMarkSpan);
            int cleared = SessionContext.State.ElementsUsed.RemoveWhere(e => e >= first && e <= last);
            if (cleared > 0) DatabaseManager.ForgetElements(characterId, first, last);
            Console.WriteLine($"[Quests] Quest {questId} is offered again" +
                              (cleared > 0 ? $", its {cleared} mark(s) wiped." : "."));
        }

        /// <summary>How many marks a quest numbers after itself: -894001 to -894999 are 894's.</summary>
        private const int QuestMarkSpan = 1000;

        /// <summary>
        /// A quest's run written to the base as the log holds it now: the test routes' «finish»
        /// closes steps on the log alone, and after a restart the character found those quests
        /// still under way -- every quest it asked for undone again.
        /// </summary>
        internal static void SaveAsItStands(int questId)
        {
            var run = Log?.Run(questId);
            if (run != null) Save(questId, run);
        }

        /// <summary>
        /// The test API's «untick»: an objective of the step in hand marked undone again, to play
        /// it once more after changing how it is done. False when it was not done.
        /// </summary>
        internal static bool UntickForTest(int questId, int objectiveId)
        {
            var run = Log?.Run(questId);
            if (run == null || run.Finished || !run.Done.Remove(objectiveId)) return false;
            Save(questId, run);
            return true;
        }

        internal static async Task RenewWagerAsync(GameSession session)
        {
            var run = Log?.Run(VulkaniaWager.Quest);
            var now = QuestLog.Clock();
            if (run == null || run.Finished || VulkaniaWager.Current(run, now)) return;
            if (!await VulkaniaWager.PrepareAsync(session, now)) return;
            run.Done.Clear();
            run.DoneAt.Clear();
            run.Counted.Clear();
            run.Seed = VulkaniaWager.Sheet(now);
            run.AttemptStartedAt = new DateTimeOffset(now).ToUnixTimeSeconds();
            Save(run.QuestId, run);
            await SendStepAsync(session, run.QuestId, progressUpdate: true);
        }

        private const int SnowmanContestQuest = 642;

        internal static async Task RestartSnowmanContestAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var run = Log?.Run(SnowmanContestQuest);
            if (run == null || run.Finished || run.StepId != 1182) return;
            run.Done.Clear();
            run.DoneAt.Clear();
            run.Counted.Clear();
            run.AttemptStartedAt = new DateTimeOffset(QuestLog.Clock()).ToUnixTimeSeconds();
            Save(SnowmanContestQuest, run);
            await SendStepAsync(session, SnowmanContestQuest, progressUpdate: true);
        }

        private static void Save(int questId, QuestRun run)
        {
            long characterId = SessionContext.State.CharacterId;
            if (characterId == 0) return;

            long finishedAt = run.Finished && run.FinishedAt != default
                ? new DateTimeOffset(run.FinishedAt).ToUnixTimeSeconds()
                : 0;
            DatabaseManager.SaveQuestProgress(characterId, new DatabaseManager.QuestRow(
                questId, run.StepId, QuestLog.Pack(run), run.Finished, finishedAt));
        }
    }
}
