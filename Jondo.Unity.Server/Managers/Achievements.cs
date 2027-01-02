using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Achievements;
using Jondo.Unity.World.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The achievements: earning them, showing them in the window, and paying for them.
    /// </summary>
    /// <remarks>
    /// Same two halves as the quests. Ankama's catalogue is the same for everybody and is read once
    /// at startup; what one character has earned lives on <see cref="SessionState"/> and is reached
    /// through <c>SessionContext.State</c>. A static dictionary here would hand somebody else's
    /// badge to whoever logged in second.
    ///
    /// <b>Earning and being paid are two different things</b>, and the capture is what says so.
    /// <c>Logros\aceptar recompensas de un logro</c> is a player pressing the claim button: the
    /// client sends <c>mga {1: 8990}</c> and only then does the reward arrive. So the server marks
    /// an achievement earned when it is earned — <c>mfu</c>, and nothing else — and hands over the
    /// rewards when it is asked, closing with <c>mfs</c>.
    ///
    /// <b>What is looked at, and when.</b> The catalogue files every achievement under what its
    /// objectives mention, and each thing that happens asks only for its own: a finished quest,
    /// a new zone, a fight won, an item crafted, a job or a character level. Entering the world
    /// looks at everything once, so what a character did before this engine could judge it is
    /// recognised the next time they play.
    /// </remarks>
    public static class Achievements
    {
        /// <summary>
        /// The game type this server runs as, for <c>SC</c>: 0, "Clásico", or 4, "Épico", in the client's
        /// server_game_types table. The achievements written for Temporis (5) do not apply here.
        /// </summary>
        public static int ServerGameType => EpicMode.Enabled ? 4 : 0;

        /// <summary>
        /// The server's season, for <c>ST</c>: none, 0. Seasons belong to the Temporis servers
        /// (the client's ServerSeasons), and this one is classic.
        /// </summary>
        public const int ServerSeason = 0;

        /// <summary>
        /// Volatile, and assigned only once the catalogue is fully built: readers take no lock,
        /// so this assignment is what publishes it to them.
        /// </summary>
        private static volatile AchievementCatalogue? _book;
        private static readonly object _loadLock = new object();

        /// <summary>The catalogue, or null before <see cref="Load"/>.</summary>
        public static AchievementCatalogue? Book => _book;

        /// <summary>This character's badges. Null before entering the world.</summary>
        public static AchievementLog? Log => SessionContext.State.Achievements;

        /// <summary>Reads the catalogue. Once, at startup.</summary>
        public static void Load()
        {
            if (_book != null) return;
            lock (_loadLock)
            {
                if (_book != null) return;

                TemporisWaves.Start();
                var book = new AchievementCatalogue(null, Console.WriteLine,
                    OsatopiaSeason.Enabled ? TemporisWaves.Resolve : null);
                _book = book;

                if (!book.Ready)
                {
                    Console.WriteLine("[Achievements] There is no catalogue. None will be earned.");
                    return;
                }

                Console.WriteLine($"[Achievements] {book.Count:N0} achievements, {book.ObjectiveCount:N0} objectives, " +
                                  $"{book.RewardCount:N0} rewards, {book.FromQuestsCount:N0} " +
                                  $"earned by finishing quests, {book.LinkedCount} server objectives " +
                                  "tied to areas, levels and jobs.");
            }
        }

        /// <summary>
        /// Any character's achievement points, connected or not: what the guild members list shows in its
        /// «Logros» (Achievements) column.
        /// </summary>
        public static int PointsOf(long characterId)
        {
            if (_book == null || !_book.Ready) return 0;

            int total = 0;
            foreach (var (achievement, _) in DatabaseManager.LoadAchievements(characterId))
            {
                total += _book.Of(achievement)?.Points ?? 0;
            }

            return total;
        }

        /// <summary>Every character's achievement points, read at once: the ladder window's achievements tab.</summary>
        public static Dictionary<long, int> AllPoints()
        {
            var points = new Dictionary<long, int>();
            if (_book == null || !_book.Ready) return points;

            foreach (var (characterId, achievement) in DatabaseManager.LoadAllAchievements())
            {
                points[characterId] = points.GetValueOrDefault(characterId) + (_book.Of(achievement)?.Points ?? 0);
            }

            return points;
        }

        /// <summary>
        /// Puts this character's badges on, from the database, with the tallies they count.
        /// </summary>
        /// <remarks>
        /// Nothing is taken away on login, deliberately. An achievement earned under an older
        /// version of the rules stays earned: taking somebody's badge away because this emulator
        /// got better at judging is worse than leaving one that should not have been given.
        /// </remarks>
        public static void LoadFrom(long characterId)
        {
            var state = SessionContext.State;
            state.AchievementTallies = DatabaseManager.LoadAchievementCounters(characterId);
            state.ChallengesDone = DatabaseManager.LoadChallengesDone(characterId);
            state.AchievementLevelChecked = 0;
            state.AchievementsPending.Clear();

            if (_book == null || !_book.Ready)
            {
                state.Achievements = null;
                return;
            }

            var log = new AchievementLog(_book, new CharacterFacts()) { Owner = characterId };

            // The account's list: what one character of the account achieved shows for all of
            // them, with who did it (the captured lists name up to four different characters). The
            // character's own row is preferred, then a paid one. One another character did is still
            // his to earn and be paid for (AchievementLog.Owner), as the game has had it since 2.45:
            // dungeon, monster, event and seasonal Ovaton items are paid once per account.
            // On an Epic server each character has only his own.
            long account = EpicMode.Enabled ? 0 : DatabaseManager.GetCharacterById(characterId)?.AccountId ?? 0;
            var rowsOf = account != 0
                ? DatabaseManager.LoadAccountAchievements(account)
                : DatabaseManager.LoadAchievements(characterId)
                    .Select(r => (CharacterId: characterId, r.Achievement, r.Claimed, Level: 0)).ToList();

            int rows = 0;
            foreach (var group in rowsOf.GroupBy(r => r.Achievement))
            {
                // One every character earns for himself (the guided tutorial's «Primer tiempo»):
                // another character's leaves it to be earned and paid again.
                if (_book.Of(group.Key)?.EachCharacter == true && group.All(r => r.CharacterId != characterId)) continue;

                long achiever = group.Any(r => r.CharacterId == characterId) ? characterId
                                : group.Where(r => r.Claimed).Select(r => r.CharacterId).FirstOrDefault();
                if (achiever == 0) achiever = group.First().CharacterId;
                // Paid or not as the achiever's own row says: another character's claim is not his.
                bool claimed = group.Any(r => r.CharacterId == achiever && r.Claimed);
                log.Restore(group.Key, claimed, achiever);
                if (achiever == characterId && group.First().CharacterId is var first && first != characterId) log.NoteEarlier(group.Key, first);
                log.NoteLevel(group.Key, group.Where(r => r.CharacterId == achiever).Select(r => r.Level).FirstOrDefault());
                rows++;
            }

            state.Achievements = log;
            if (rows > 0)
            {
                Console.WriteLine($"[Achievements] {rows} in the showcase of character {characterId}, " +
                                  $"{log.Points} points.");
            }
        }

        // ─── Entering the world ───────────────────────────────────────────────────

        /// <summary>
        /// The character's achievements (mft), in place of the recorded account's 954, and then
        /// whatever they had already done without it being recognised.
        /// </summary>
        public static Task SendListAsync(GameSession session)
            => AchievementStateService.Live.SendListAsync(session);

        /// <summary>
        /// The list mft carries: every achievement of the account, sorted, each with the character
        /// that achieved it, the unpaid ones with the level.
        /// </summary>
        /// <remarks>
        /// The official list has one that two characters achieved twice, one entry each: with the entry of whoever was
        /// before him, the client does not show as his the rewards once per account (Ob). Where every character
        /// is paid, his own entry is the only one.
        /// </remarks>
        public static List<(int Achievement, long AchievedBy, int UnclaimedLevel)> ListOf(AchievementLog log, long characterId, int level)
        {
            var list = new List<(int, long, int)>();
            foreach (int id in log.Earned.OrderBy(i => i))
            {
                long by = log.AchieverOf(id);
                // The level it was earned at, which the window reckons the reward at; the
                // character's own for one earned before that was kept.
                int earnedAt = log.LevelOf(id);
                list.Add((id, by != 0 ? by : characterId, log.WasClaimed(id) ? 0 : LevelOnTheWire(earnedAt > 0 ? earnedAt : level)));
                if (RewardsOncePerAccount && log.Earlier.TryGetValue(id, out long earlier)) list.Add((id, earlier, 0));
            }

            return list;
        }

        /// <summary>
        /// The level an achievement message carries: the character's, stopping at 200. Measured:
        /// the two characters of the route captures hold the experience of omega 53 and omega 154,
        /// and all fifteen of their mfu say 200.
        /// </summary>
        public static int LevelOnTheWire(int level) => Math.Clamp(level, 1, RewardFormula.LevelCap);

        // ─── What moves them ─────────────────────────────────────────────────────

        /// <summary>A quest has just been finished. Grant whatever that earned.</summary>
        public static Task AfterQuestAsync(GameSession session, int questId)
        {
            using var context = SessionContext.Push(session);
            var book = _book;
            if (book == null) return Task.CompletedTask;

            // An alignment quest or an apprenticeship moves what «Pa>19» and «Pr=2|...» ask.
            var (level, rank) = Alignments.Moves(questId);
            return CheckAsync(session, book.WaitingOn("Qf", questId)
                .Concat(book.WaitingOn("Qc", questId))
                .Concat(book.WaitingOn("QF", questId))
                .Concat(book.WaitingOn("QQ"))
                .Concat(level ? book.WaitingOn("Pa") : Enumerable.Empty<int>())
                .Concat(rank ? book.WaitingOn("Pr") : Enumerable.Empty<int>()));
        }

        /// <summary>
        /// A dialogue reply has just left its mark («marks»): the achievements waiting on it (Ue).
        /// The silver egg taken from Rathrosk's hands is the last of «De Incarnam a Astrub» (1679).
        /// </summary>
        public static Task AfterMarkAsync(GameSession session, int mark)
        {
            var book = _book;
            return book == null ? Task.CompletedTask : CheckAsync(session, book.WaitingOn("Ue", mark));
        }

        /// <summary>
        /// A quest objective has just been validated: the achievements waiting on it (Qo). The
        /// tutorial's «Primer tiempo» is earned this way, on 2502's objective 19173.
        /// </summary>
        public static Task AfterObjectiveAsync(GameSession session, int objectiveId)
        {
            var book = _book;
            if (book == null) return Task.CompletedTask;
            var waiting = book.WaitingOn("Qo", objectiveId);
            return waiting.Count == 0 ? Task.CompletedTask : CheckAsync(session, waiting);
        }

        /// <summary>
        /// The character has arrived on a map: the zone it belongs to is explored, and what the
        /// level, the map and the bag now hold is looked at.
        /// </summary>
        /// <remarks>
        /// Exploration is the measured one: the long-route captures earn "Landas de Cania",
        /// "Bosque de Litneg" and fifteen more on arriving at a map of the subarea of that name.
        /// The level is looked at here too, and only when it changed, because this is where a
        /// character comes back to after the fight that gave it.
        /// </remarks>
        public static async Task OnMapEnteredAsync(GameSession session, long mapId, int subAreaId)
        {
            using var context = SessionContext.Push(session);
            var book = _book;
            var state = SessionContext.State;
            if (book == null || Log == null) return;

            await AerafalAuspices.EnterAsync(session, mapId);
            await IvoryColumns.Arrived(session, subAreaId);
            var candidates = ArrivedOn(book, mapId, subAreaId);
            await OsatopiaTrack.CheckAsync(session);

            if (state.AchievementLevelChecked != state.CharacterLevel)
            {
                state.AchievementLevelChecked = state.CharacterLevel;
                candidates.AddRange(book.WaitingOn("PL"));
            }

            // And whatever the last fight set aside.
            candidates.AddRange(state.AchievementsPending);
            state.AchievementsPending.Clear();

            await CheckAsync(session, candidates);
        }

        /// <summary>
        /// What arriving on a map may earn the character of the current context: the zone explored,
        /// the maps some achievement asks to have been on, and what he stands on and holds there.
        /// The zone and the maps are written down once, as his own.
        /// </summary>
        private static List<int> ArrivedOn(AchievementCatalogue book, long mapId, int subAreaId)
        {
            var candidates = new List<int>();
            if (subAreaId > 0 && Tally(AchievementCatalogue.ExploreKey, subAreaId) == 0)
            {
                SetTally(AchievementCatalogue.ExploreKey, subAreaId, 1);
                candidates.AddRange(book.WaitingOn(AchievementCatalogue.ExploreKey, subAreaId));
                candidates.AddRange(book.WaitingOn("ES", subAreaId));
            }

            // Where he stands and what he holds: his guild's hall (HP) and his best Koliseo league
            // (lB, which a Koliseo fight moves before he is back on a map).
            candidates.AddRange(book.WaitingOn("HP"));
            candidates.AddRange(book.WaitingOn("lB"));

            candidates.AddRange(book.WaitingOn("Pm", mapId));
            candidates.AddRange(book.WaitingOn("PO"));

            // A map some achievement asks to have been on (BI): Incarnam's «A lo largo y a lo
            // ancho», 421 objectives. Only those maps are written down, once.
            var onTheMap = book.WaitingOn(VisitedKind, mapId);
            if (onTheMap.Count > 0 && Tally(VisitedKind, mapId) == 0)
            {
                SetTally(VisitedKind, mapId, 1);
                candidates.AddRange(onTheMap);
            }
            return candidates;
        }

        /// <summary>
        /// A companion at his master's side again (Network.CompanionPresence): what his fights set aside and
        /// his level, looked at in his own session and announced on his master's client.
        /// </summary>
        /// <remarks>
        /// The list is the account's, and the master's log stands for it while the group lasts:
        /// what it earned since the companion was connected is shown to him before he is looked at, and
        /// what he earns is shown to the master after. Each earns and is paid for his own, the
        /// others' included (AchievementLog.Owner), as every character of an account may.
        ///
        /// Given the map he reached beside his master (<paramref name="mapId"/>), what arriving on
        /// it earns is his too: the zone he explored with him, the maps he has been on. Only the
        /// master's session gets the map's information, and the companions following him through a
        /// zone were left out of its exploration achievements (Keka-Bron/JondoEmu#213).
        /// </remarks>
        public static async Task ForCompanionAsync(GameSession master, GameSession companion, long mapId = 0, int subAreaId = 0)
        {
            var book = _book;
            var account = master.State.Achievements;
            if (book == null || master.Stream == null) return;

            using (SessionContext.Push(companion))
            {
                var state = SessionContext.State;
                var log = Log;
                if (log == null) return;

                var candidates = mapId != 0 ? ArrivedOn(book, mapId, subAreaId) : new List<int>();
                candidates.AddRange(state.AchievementsPending);
                state.AchievementsPending.Clear();
                if (state.AchievementLevelChecked != state.CharacterLevel)
                {
                    state.AchievementLevelChecked = state.CharacterLevel;
                    candidates.AddRange(book.WaitingOn("PL"));
                }
                if (candidates.Count == 0) return;

                // What the group earned since he was connected, shown as the others': his own is
                // left as it is, and the others' are still his to earn (AchievementLog.Owner).
                if (account != null)
                    foreach (int id in account.Earned.ToList())
                        if (book.Of(id)?.EachCharacter != true && !log.Has(id))
                            log.Restore(id, account.WasClaimed(id), account.AchieverOf(id) is var by && by != 0 ? by : master.CharacterId);

                var earned = log.CheckAll(candidates.Distinct());
                await AchievementStateService.Live.AnnounceAsync(companion, master, earned);

                if (account == null) return;
                foreach (int id in earned)
                {
                    if (book.Of(id)?.EachCharacter == true) continue;
                    account.Restore(id, false, state.CharacterId);
                    account.NoteLevel(id, LevelOnTheWire(state.CharacterLevel));
                }
            }
        }

        /// <summary>The character's level went up. The level achievements, looked at now.</summary>
        public static Task AfterLevelAsync(GameSession session)
        {
            var book = _book;
            if (book == null) return Task.CompletedTask;
            session.State.AchievementLevelChecked = session.State.CharacterLevel;
            return CheckAsync(session, book.WaitingOn("PL"));
        }

        /// <summary>Items crafted: the tally, and the achievements that count it or a job level.</summary>
        /// <remarks>
        /// Measured: the tutorial earns 120 "El prototipo", "Fabricar 1 objeto", right after its
        /// ring is crafted — after the job's level-up and the character sheet, which is where this
        /// is called from.
        /// </remarks>
        public static Task AfterCraftAsync(GameSession session, int itemId, int count)
        {
            using var context = SessionContext.Push(session);
            var book = _book;
            if (book == null || count <= 0) return Task.CompletedTask;

            SetTally(AchievementCatalogue.CraftKey, 0, Tally(AchievementCatalogue.CraftKey, 0) + count);
            var byItem = book.WaitingOn("EC", itemId);
            if (itemId > 0 && byItem.Count > 0)
                SetTally("EC", itemId, Tally("EC", itemId) + count);

            return CheckAsync(session, book.WaitingOn(AchievementCatalogue.CraftKey)
                .Concat(book.WaitingOn(AchievementCatalogue.JobKey))
                .Concat(book.WaitingOn("EC", 0))
                .Concat(byItem));
        }

        /// <summary>A job's level went up: the achievements that want jobs at a level.</summary>
        public static Task AfterJobLevelAsync(GameSession session)
        {
            var book = _book;
            if (book == null) return Task.CompletedTask;
            return CheckAsync(session, book.WaitingOn(AchievementCatalogue.JobKey));
        }

        /// <summary>Whether a challenge group is at least the character's own level.</summary>
        internal static bool HighLevelChallengeGroup(int groupLevel, int characterLevel)
            => groupLevel >= characterLevel;

        /// <summary>
        /// A fight is over. The monsters beaten are counted — all of them for <c>EM</c>, and again
        /// for <c>Ef</c> when a challenge was won — and the achievements that count them are set
        /// aside, to be looked at when the character is back on the map.
        /// </summary>
        /// <remarks>
        /// Set aside rather than announced here, because here is the middle of the fight's end:
        /// the challenge verdicts and the results screen are still to go, and an mfu in between
        /// would be the one message of that sequence no capture has in it. The map the character
        /// returns to is where exploration is judged anyway (<see cref="OnMapEnteredAsync"/>).
        ///
        /// La Source's adventure mode (client 3.8) counts its own: <c>Ek</c>, «Vencer a ... en modo
        /// aventura en su mazmorra» (9070, 9110-9114, all with the <c>d</c> flag), and <c>Eb</c>,
        /// «Vencer a los siguientes monstruos en el modo aventura superando un reto» (9068, 9127,
        /// 9129, 9131, 9133, 9135), the texts of those achievements. An adventure fight counts them
        /// INSTEAD of <c>EM</c>/<c>Ef</c>: every one of them has a twin on the same monsters with
        /// <c>EM</c>/<c>Ef</c> and <c>PL&gt;189</c> (9069, 9071...) for the advanced mode that 9104
        /// opens, and counting an adventure kill there too would earn it without that mode. INFERRED
        /// from that pairing: no source says whether the official server counts both.
        /// </remarks>
        /// <param name="monsters">Monster template to how many of it were beaten. Summons left out.</param>
        /// <param name="inDungeon">Whether the fight was in a dungeon room, for <c>EM&gt;id,0,d</c> and <c>Ek&gt;id,0,d</c>.</param>
        /// <param name="challengesWon">The challenges validated in this fight.</param>
        /// <param name="groupAtLeastPlayerLevel">Whether the challenged group's level is at least the character's.</param>
        /// <param name="adventure">Whether the fight was in adventure mode (<see cref="AdventureMode.IsAdventureMap"/>).</param>
        public static void AfterFight(IReadOnlyDictionary<int, int> monsters, bool inDungeon,
                                      IReadOnlyCollection<int> challengesWon, bool groupAtLeastPlayerLevel,
                                      bool adventure = false)
        {
            var book = _book;
            var state = SessionContext.State;
            if (book == null || Log == null) return;

            foreach (var (monster, count) in monsters)
            {
                if (monster <= 0 || count <= 0) continue;

                if (adventure)
                {
                    SetTally(AdventureKind, monster, Tally(AdventureKind, monster) + count);
                    if (inDungeon) SetTally(AdventureDungeonKind, monster, Tally(AdventureDungeonKind, monster) + count);
                    state.AchievementsPending.UnionWith(book.WaitingOn(AdventureKind, monster));
                    if (challengesWon.Count > 0)
                    {
                        SetTally(AdventureChallengeKind, monster, Tally(AdventureChallengeKind, monster) + count);
                        state.AchievementsPending.UnionWith(book.WaitingOn(AdventureChallengeKind, monster));
                    }
                    continue;
                }

                SetTally("EM", monster, Tally("EM", monster) + count);
                if (inDungeon) SetTally(DungeonKind, monster, Tally(DungeonKind, monster) + count);
                state.AchievementsPending.UnionWith(book.WaitingOn("EM", monster));

                if (challengesWon.Count > 0)
                {
                    SetTally("Ef", monster, Tally("Ef", monster) + count);
                    state.AchievementsPending.UnionWith(book.WaitingOn("Ef", monster));
                }
            }

            foreach (int challenge in challengesWon)
            {
                state.ChallengesDone.Add(challenge);
                state.AchievementsPending.UnionWith(book.WaitingOn("EH", challenge));
            }

            // And the challenges won against groups at least as strong as the character: both
            // counters, EA («With Hands Tied») and Ea (its dungeon counterpart), require that.
            if (challengesWon.Count > 0 && groupAtLeastPlayerLevel)
            {
                SetTally("EA", 0, Tally("EA", 0) + challengesWon.Count);
                state.AchievementsPending.UnionWith(book.WaitingOn("EA"));
                if (inDungeon)
                {
                    SetTally("Ea", 0, Tally("Ea", 0) + challengesWon.Count);
                    state.AchievementsPending.UnionWith(book.WaitingOn("Ea"));
                }
            }
        }

        /// <summary>
        /// The Infinite Dreams' tallies, «en intensidad X o superior»: kept per difficulty, a term's
        /// key the lowest one it takes (<c>ET&gt;4,999</c>, a Paradoja I or harder).
        /// </summary>
        private static readonly HashSet<string> FromIntensity = new() { "ET", "EY", "EW", "EZ", "Et", "Ez" };

        /// <summary>
        /// A dream's fight over, at its difficulty: the monsters and dungeon guardians it beat, and
        /// the dream fragments it paid -- counted too as «sin utilizar ninguna arena de Draconiros»
        /// and «sin comprar nada en la fuente» when the dream was so played. Looked at back on the map.
        /// </summary>
        public static void AfterDream(int difficulty, int monsters, int guardians, int fragments,
                                      bool spentSands, bool bought)
        {
            var book = _book;
            var state = SessionContext.State;
            if (book == null || Log == null || difficulty <= 0) return;

            void Add(string kind, int by)
            {
                if (by <= 0) return;
                SetTally(kind, difficulty, Tally(kind, difficulty) + by);
                for (int key = 1; key <= difficulty; key++) state.AchievementsPending.UnionWith(book.WaitingOn(kind, key));
            }

            Add("Et", monsters);
            Add("Ez", guardians);
            Add("ET", fragments);
            if (!spentSands) Add("EY", fragments);
            if (!bought) Add("EW", fragments);
            if (!spentSands && !bought) Add("EZ", fragments);
        }

        /// <summary>A dream tally at this intensity or a harder one.</summary>
        private static long AtIntensityOrHarder(string kind, long lowest)
        {
            long total = 0;
            for (int difficulty = (int)Math.Max(1, lowest); difficulty <= Dreams.MaximaDificultad; difficulty++)
                total += Tally(kind, difficulty);
            return total;
        }

        /// <summary>
        /// Something the achievements count happened -- the kind and key their criteria name:
        /// <c>EB</c> 0 a mount born, <c>HD</c> a ride caught (its item), <c>NC</c> a guild mission
        /// done (its super category), <c>NT</c> guild tokens obtained, <c>EI</c> an item used,
        /// <c>Eu</c> items broken into runes, <c>EJ</c> a dream trial won (its achievement) -- and
        /// the achievements waiting on it are looked at
        /// now; deferred checks run back on the map, as a fight's do.
        /// </summary>
        public static async Task CountAsync(GameSession session, string kind, long key, long by = 1, bool defer = false)
        {
            using var context = SessionContext.Push(session);
            var book = _book;
            if (book == null || Log == null || by <= 0 || SessionContext.State.CharacterId == 0) return;

            SetTally(kind, key, Tally(kind, key) + by);
            var waiting = book.WaitingOn(kind, key).Concat(Totals.Contains(kind) ? book.WaitingOn(kind) : Array.Empty<int>()).ToList();
            if (defer)
            {
                SessionContext.State.AchievementsPending.UnionWith(waiting);
                return;
            }
            await CheckAsync(session, waiting);
        }

        /// <summary>The kinds judged as one number (NT&gt;99), whatever key their term carries.</summary>
        private static readonly HashSet<string> Totals = new() { "EA", "Ea", "NT" };

        /// <summary>The best Koliseo league the character has reached this season, in any mode: lB.</summary>
        private static long BestLeague()
        {
            var state = SessionContext.State;
            int best = KoliseoLeagues.None;
            foreach (var standing in KoliseoLadder.AllOf(state.CharacterId, state.CharacterLevel))
                if (standing.BestLeague != KoliseoLeagues.None)
                    best = best == KoliseoLeagues.None ? standing.BestLeague : KoliseoLeagues.Higher(best, standing.BestLeague);
            return best;
        }

        /// <summary>Whether the character stands in his own guild's hall: HP=1,1, «Estás en tu casa».</summary>
        private static bool InOwnGuildHall()
        {
            var state = SessionContext.State;
            var guild = GuildStore.GuildOf(state.CharacterId);
            var hall = GuildHalls.OfRoom(state.MapId);
            return guild != null && hall != null && GuildHalls.ChoiceOf(guild.Id)?.HallId == hall.Id;
        }

        /// <summary>A map been on, by its id: <c>BI=85983744</c>.</summary>
        private const string VisitedKind = "BI";

        /// <summary>A year in minutes: how long every account has been subscribed, for OV.</summary>
        private const long SubscribedMinutes = 365L * 24 * 60;

        /// <summary>The tally kind for monsters beaten in their dungeon: EM with the "d" flag.</summary>
        private const string DungeonKind = "EMd";

        /// <summary>Monsters beaten in adventure mode (client 3.8): <c>Ek</c>; in their dungeon, <c>Ek</c> with the "d" flag.</summary>
        private const string AdventureKind = "Ek", AdventureDungeonKind = "Ekd";

        /// <summary>Monsters beaten in adventure mode with a challenge won: <c>Eb</c>.</summary>
        private const string AdventureChallengeKind = "Eb";

        /// <summary>Looks at these achievements and announces the ones earned.</summary>
        private static async Task CheckAsync(GameSession session, IEnumerable<int> candidates)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null) return;
            if (!session.HasTransport)
            {
                SessionContext.State.AchievementsPending.UnionWith(candidates);
                return;
            }

            var earned = log.CheckAll(candidates.Distinct());
            await AchievementStateService.Live.AnnounceAsync(session, session, earned);

            // Unity 3.6 hides the reward chest if only a seasonal badge remains.
            // Use the ordinary payout path, scoped to this world's wave badges.
            if (OsatopiaSeason.Enabled)
                foreach (int id in earned.Where(TemporisWaves.IsBadge))
                    await ClaimAsync(session, id);
        }

        // ─── The window ───────────────────────────────────────────────────────────

        /// <summary>Send the character's closest achievements and their objective progress.</summary>
        public static Task SendAlmostFinishedAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null) return Task.CompletedTask;

            return session.SendAsync(new Game.AchievementsAlmostFinishedDetailedEvent(
                log.AlmostFinished().Select(id => Detail(id, log.Progress(id))).ToArray()));
        }

        /// <summary>Jondo currently returns an empty list of pioneer ranks.</summary>
        public static Task SendPioneerRanksAsync(GameSession session, int uid)
            => session.SendAsync(new Game.AchievementsPioneerRanksResponse([]), uid);

        /// <summary>One category of the window (mff): every achievement in it, with its progress (mfo).</summary>
        public static Task CategoryAsync(GameSession session, int categoryId)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || _book == null) return Task.CompletedTask;

            return session.SendAsync(new Game.AchievementsDetailedEvent(CategoryList(log, categoryId)
                .Select(row => Detail(row.Achievement, row.Objectives)).ToArray()));
        }

        /// <summary>
        /// What mfo lists for a category: all of its achievements, the ones still to earn first,
        /// each in the category's own order — the order the capture's answer for category 40 has.
        /// </summary>
        public static List<(int Achievement, IReadOnlyList<ObjectiveProgress> Objectives)> CategoryList(
            AchievementLog log, int categoryId)
        {
            var open = new List<(int, IReadOnlyList<ObjectiveProgress>)>();
            var done = new List<(int, IReadOnlyList<ObjectiveProgress>)>();
            foreach (int category in WithDescendants(log.Book, categoryId))
            {
                foreach (var achievement in log.Book.InCategory(category))
                {
                    var progress = log.Progress(achievement.Id);
                    if (progress.Count == 0) continue;
                    (log.Has(achievement.Id) ? done : open).Add((achievement.Id, progress));
                }
            }

            open.AddRange(done);
            return open;
        }

        /// <summary>
        /// A category and every category under it. The capture asks for a category with no
        /// children; a parent asked for is answered with what hangs from it rather than with
        /// nothing — INFERRED, the capture does not show one.
        /// </summary>
        private static List<int> WithDescendants(AchievementCatalogue book, int categoryId)
        {
            var all = new List<int> { categoryId };
            for (int i = 0; i < all.Count; i++)
            {
                foreach (var category in book.Categories)
                {
                    if (category.ParentId == all[i] && category.Id != all[i] && !all.Contains(category.Id))
                    {
                        all.Add(category.Id);
                    }
                }
            }

            return all;
        }

        /// <summary>One achievement (mfm), answered with its objectives (mfg). INFERRED.</summary>
        public static Task DetailsAsync(GameSession session, int achievementId)
        {
            using var context = SessionContext.Push(session);
            var log = Log;
            if (log == null || achievementId <= 0 || _book?.Of(achievementId) == null) return Task.CompletedTask;

            return session.SendAsync(new Game.AchievementDetailsEvent(Detail(achievementId, log.Progress(achievementId))));
        }

        private static Game.Achievement Detail(int id, IEnumerable<ObjectiveProgress> objectives) => new(id,
            objectives.Select(o => new Game.AchievementObjective(o.ObjectiveId, o.Maximum, o.Done ? null : o.Current)).ToArray());

        // ─── Paying ───────────────────────────────────────────────────────────────

        /// <summary>
        /// The client is asking for the reward of an achievement it has earned (mga), or of all of
        /// them with -1.
        /// </summary>
        /// <remarks>
        /// Per achievement, in the order the captures show it: the kamas (ivf and the "gained"
        /// line), the level-up if there is one, the character sheet (kub) and the experience
        /// gained (kuf), the items, the emotes (khi), and last the mfs that says it is paid. The
        /// numbers come from <see cref="AchievementLog.Payout"/>, which is the client's own formula.
        ///
        /// Every character is offered all 539 titles and 167 ornaments already (see Titles); the
        /// titles a claim pays are written down for the character as well.
        /// </remarks>
        public static async Task ClaimAsync(GameSession session, int achievementId)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            var log = Log;
            if (log == null || _book == null) return;

            // Only what this character achieved: the client's «Recompensas» window lists the unpaid
            // achievements whose achiever (mft) is the character playing, and «Obtenerlo todo» (-1)
            // means those. Paying every unpaid one of the account handed a new character of an
            // account with others the rewards of a hundred achievements it was never shown.
            var state = SessionContext.State;
            bool Mine(int id) => log.AchieverOf(id) is var by && (by == 0 || by == state.CharacterId);

            var owed = new List<int>();
            if (achievementId > 0)
            {
                if (log.Has(achievementId) && !log.WasClaimed(achievementId) && Mine(achievementId)) owed.Add(achievementId);
            }
            else if (achievementId == -1)
            {
                owed.AddRange(log.Unclaimed().Where(Mine).OrderBy(i => i));
            }

            // The rewards that say «Ob!» are once per account unless the server's settings give them to every character.
            HashSet<int>? earnedByOthers = null;
            bool EarnedByAnother(int id) => RewardsOncePerAccount
                && (earnedByOthers ??= EarnedBefore(DatabaseManager.LoadAccountAchievements(session.AccountId), state.CharacterId)).Contains(id);

            bool levelled = false;
            foreach (int id in owed)
            {
                // With the character's experience bonus, which the client adds to what its window
                // shows: «Primer tiempo» is 115 there and in the capture, 110 without it.
                // At the level it was earned at, as the window shows it: «Segundo tiempo», earned at
                // level 1 by leaving the tutorial, shows 115 there and not the 241 of level 2.
                int earnedAt = log.LevelOf(id);
                var payout = log.Payout(id, earnedAt > 0 ? earnedAt : state.CharacterLevel,
                                        CombatExperience.BonusPercent(state), EarnedByAnother);
                bool wave = OsatopiaSeason.Enabled && TemporisWaves.IsBadge(id);
                if (wave && Forgemagic.TemplateOf(20763) == null)
                {
                    await session.SendAsync(InfoMessages.Notice(Handlers.CommandTexts.Get(state.Language, "temporis.no_tempoton")));
                    continue;
                }
                if (!log.MarkClaimed(id)) continue;
                Titles.Grant(state.CharacterId, payout.Titles);
                EarnedWardrobe.Grant(state.CharacterId, payout.Ornaments);
                // Paid on his own row: every character of the account is paid for what he achieved.
                DatabaseManager.SaveAchievement(state.CharacterId, id, claimed: true);

                await CharacterRewards.GiveKamasAsync(stream, payout.Kamas);
                levelled |= await CharacterRewards.GiveExperienceAsync(stream, payout.Experience);

                if (payout.ForAnother)
                    Console.WriteLine($"[Achievements] Another character of the account earned {id} before: its items once per account are not paid again.");
                foreach (var (item, count) in payout.Items)
                {
                    if (!await Equipment.GiveAsync(session, item, Math.Max(1, count)))
                    {
                        Console.WriteLine($"[Achievements] Item {item} of achievement {id} could not be given.");
                    }
                }

                foreach (int emote in payout.Emotes) await Emotes.LearnAsync(session, emote);

                if (payout.Experience > 0 || payout.Kamas > 0) CharacterRewards.Save();

                await session.SendAsync(new Jondo.Unity.Protocol.Game.AchievementRewardResultEvent(true, id));
                if (wave && !payout.ForAnother)
                    await session.SendAsync(InfoMessages.Notice(Handlers.CommandTexts.Get(state.Language, "temporis.reward",
                        id, payout.Items.Where(i => i.Item == 20763).Sum(i => i.Count))));

                Console.WriteLine($"[Achievements] {state.CharacterName} claims {id}: {payout.Experience} " +
                                  $"experience, {payout.Kamas} kamas, {payout.Items.Count} item(s), " +
                                  $"{payout.Emotes.Count} attitude(s)" +
                                  (payout.Titles.Count + payout.Ornaments.Count > 0
                                      ? $", {payout.Titles.Count} title(s) and {payout.Ornaments.Count} ornament(s) that are already offered to everybody."
                                      : "."));
            }

            await OsatopiaTrack.CheckAsync(session);
            if (levelled) await AfterLevelAsync(session);
        }

        /// <summary>Whether the rewards that say «Ob!» go to the first of the account only; on an Epic server each character has his own.</summary>
        private static bool RewardsOncePerAccount => ServerSettings.Current.AchievementRewardsOncePerAccount && !EpicMode.Enabled;

        /// <summary>
        /// The achievements another character of the account earned before this one did, or that he has not:
        /// whoever was first takes what is once per account. The rows come in the order they were earned.
        /// </summary>
        internal static HashSet<int> EarnedBefore(IEnumerable<(long CharacterId, int Achievement, bool Claimed, int Level)> rows, long characterId)
        {
            var own = new HashSet<int>();
            var others = new HashSet<int>();
            foreach (var row in rows)
            {
                if (row.CharacterId == characterId) own.Add(row.Achievement);
                else if (!own.Contains(row.Achievement)) others.Add(row.Achievement);
            }
            return others;
        }

        /// <summary>
        /// Whether a mark is all this character lacks of an achievement: the four of Astrub are his own, and only
        /// Rathrosk's silver egg («D'Incarnam à Astrub», 1679) is left.
        /// </summary>
        internal static bool LacksOnly(GameSession session, int mark)
        {
            if (_book is not { } book || session.State.Achievements is not { } log || session.State.ElementsUsed.Contains(mark)) return false;
            string asked = "Ue=" + mark;
            return book.WaitingOn("Ue", mark).Any(id => !log.HasHimself(id) && book.Of(id) is { } achievement
                && achievement.Objectives.All(one => one.Criterion.Split('&').Contains(asked) || log.ObjectiveState(one.Id) == World.Content.Answer.True));
        }

        // ─── Tallies ──────────────────────────────────────────────────────────────

        /// <summary>One of this character's tallies.</summary>
        public static long Tally(string kind, long key)
            => SessionContext.State.AchievementTallies.TryGetValue((kind, key), out long n) ? n : 0;

        /// <summary>Sets one of this character's tallies and writes it down.</summary>
        public static void SetTally(string kind, long key, long value)
        {
            var state = SessionContext.State;
            state.AchievementTallies[(kind, key)] = value;
            if (state.CharacterId != 0) DatabaseManager.SaveAchievementCounter(state.CharacterId, kind, key, value);
        }

        /// <summary>
        /// The character, as the achievement engine asks about it: the quest log for quests, and
        /// the session for everything the achievements count.
        /// </summary>
        /// <remarks>
        /// Read through the session on every question rather than captured when built, like the
        /// quest log's level and map: the same connection can come back with another character.
        /// </remarks>
        internal sealed class CharacterFacts : IQuestFacts
        {
            private static SessionState S => SessionContext.State;

            public int Level => S.CharacterLevel;
            public long MapId => S.MapId;
            public bool Finished(int questId) => S.Quests?.Finished(questId) ?? false;
            public bool Active(int questId) => S.Quests?.Active(questId) ?? false;
            public bool ObjectiveDone(int objectiveId) => S.Quests?.ObjectiveDone(objectiveId) ?? false;
            public bool ObjectivePending(int objectiveId) => S.Quests?.ObjectivePending(objectiveId) ?? false;

            public long? Scalar(string op) => op switch
            {
                "SC" => ServerGameType,

                // The life and the energy he has left, and how many characters stand on his map: the
                // spirits of «Terres sacrées» (2157) that only show to somebody at death's door.
                "CL" => SessionContext.Current is { } living
                    ? living.Combat.GetPlayerMaxHp() - RestingLife.MissingAt(S.CharacterId, DateTime.UtcNow) : null,
                "CE" => Energy.Of(S.CharacterId),
                "MK" => SessionRegistry.OnMap(S.MapId).Count,

                // The server's season, the client's SeasonCriterion: the current one of the server's
                // own seasons (Temporis), which a classic server has none of. «(SC!5|ST!5)» on the
                // young's equipment the monsters drop keeps it from the fifth Temporis only.
                "ST" => ServerSeason,

                // Sv needs a key. Only the sheet for Bo Peye's wager is identified.
                "Sv" => null,

                // The date on the server's clock, Paris's, the client's DayCriterion and
                // MonthCriterion: «SG=08&Sd>18&Sd<27», the end of August.
                "Sd" => QuestCriterion.OnParisClock(Almanax.Clock()).Day,
                "SG" => QuestCriterion.OnParisClock(Almanax.Clock()).Month,
                // Uppercase SD is a discrete day of week, Sunday=1 through Saturday=7.
                "SD" => (int)OsavoraSeasons.InParis(new DateTimeOffset(Almanax.Clock())).DayOfWeek + 1,

                // His class: «The Tymador Job» asks PG=13, the class quests and items theirs.
                "PG" => S.Breed,

                // The lineage he follows, by its id, 0 for none (Lineages): the Carne suprema de Saketsú's
                // «Qo=19685&BL=5&PO!6827» (34871, client 3.8). The client itself drops the term as
                // «unknown or unused» (PlayerCriteria, BL), so only the server judges it.
                "BL" => Lineages.FollowedBy(S.CharacterId, S.Breed),

                // His alignment (Alignments): the side, 0 neutral, 1 Bonta, 2 Brakmar; the level
                // its quests have raised; the rank its orders' apprenticeships have given.
                "Ps" => Alignments.CriterionSide(S.CharacterId),
                "Pa" => Alignments.Level(),
                "Pr" => Alignments.Rank(),

                // Every account is subscribed here: its end date is a year away (Subscription).
                "PZ" => 1,
                // Same account policy as Dofus2ItemCriteria. The 3.6 client supplies Pz=0
                // for Peltifera (2514) but does not define the server-side check.
                "Pz" => 0,

                // The client's AlwaysTrueCriterion (mw.ood): «BT=1» on 45 old quests.
                "BT" => 1,

                // The client's SexCriterion, KamaCriterion and SubareaCriterion (mw.ood): «PS=0»
                // a male, «PK>999» the kamas carried, «PB=4|PB=22» the subarea stood in.
                "PS" => S.Sex,
                "PK" => S.Kamas,
                "PB" => DatabaseManager.SubAreaOfMap(S.MapId),

                // SubscriptionDurationCriterion, in minutes («OV>2879», two days): every account
                // is subscribed here for a year (Subscription).
                "OV" => SubscribedMinutes,
                "QQ" => S.Quests?.Runs.Values.Count(r => r.Finished) ?? 0,
                "EA" or "Ea" or "NT" => Tally(op, 0),

                // The hour on the server's clock, Paris's: «SH>19|SH<8», the night.
                "SH" => QuestCriterion.ServerHour(Almanax.Clock()),
                "lB" => BestLeague(),
                AchievementCatalogue.CraftKey => Tally(AchievementCatalogue.CraftKey, 0),
                Almanax.DayOperator => Almanax.Scalar(op),
                _ => ItemCriteria.TotalBy(op, S),
            };

            public long? Count(string op, long key, string flag) => op switch
            {
                "PO" => Equipment.HowMany(SessionContext.Current, (int)key),
                // How many characters stand on the map named, «MK>205521925,3».
                // With a cell, only those who stand on it: «MK>205259265,306,0».
                "MK" => int.TryParse(flag, out int plate)
                    ? SessionRegistry.OnMap(key).Count(one => one.State.CellId == plate)
                    : SessionRegistry.OnMap(key).Count,
                // Worn, the client's «POE»: the Kama Baraka's Dados de la Suerte, the rikiki wand.
                "POE" => Equipment.HowManyWorn(SessionContext.Current, (int)key),

                // A world event going on (WorldEvents): «WE=230», Osavora's Repos.
                "WE" => WorldEvents.IsActive((int)key, new DateTimeOffset(Almanax.Clock())) ? 1 : 0,

                "Nf" when key == FossilAmber.Mission =>
                    FossilAmber.Available(S.CharacterId, new DateTimeOffset(QuestLog.Clock())) ? 0 : 1,

                // Use the same week as the NPC dialogue in PlayerCriteria and quest 758.
                "Sv" when key == 970 && flag == "" => VulkaniaWager.Sheet(QuestLog.Clock()),
                // Keep the rest of Sv unresolved until its world-quest event ID and state are mapped; guessing
                // here could turn the Grozilla and Grasmera door requirement into a false match.
                "Sv" => null,
                "PJ" when key == 0 && flag == "a" => S.Jobs.Values.Select(job => job.Level).DefaultIfEmpty(1).Max(),

                // A content switch, on, or a yearly event while it runs (SeasonalEvents): «Sc=967», Halouine.
                "Tw" => OsatopiaSeason.Enabled ? Tally("Tw", key) : 0,
                // 4012 and 4013 are waves of Temporis, never on in a world without its season: taken for on, its
                // achievements stood as almost finished for every beginner.
                "Sc" when key is 4012 or 4013 => OsatopiaSeason.Enabled && TemporisWaves.Current >= key - 4010 ? 1 : 0,
                "Sc" => SeasonalEvents.IsOn((int)key, Almanax.Clock()) ? 1 : 0,

                // The days since an item held was received (its 805): «DD>7,31582».
                "DD" => Equipment.DaysSinceReceived(SessionContext.Current, (int)key, Jondo.Unity.World.Quests.QuestCriterion.Now),
                "DH" => Equipment.HoursSinceReceived(SessionContext.Current, (int)key, Jondo.Unity.World.Quests.QuestCriterion.Now),
                "DM" => Equipment.MinutesSinceReceived(SessionContext.Current, (int)key, Jondo.Unity.World.Quests.QuestCriterion.Now),

                // An alteration carried, the client's «HA=88».
                "HA" => Alterations.Has(S.CharacterId, (int)key) ? 1 : 0,
                "EM" => Tally(flag == "d" ? DungeonKind : "EM", key),
                "Ef" => Tally("Ef", key),
                AdventureKind => Tally(flag == "d" ? AdventureDungeonKind : AdventureKind, key),
                AdventureChallengeKind => Tally(AdventureChallengeKind, key),
                "EH" => S.ChallengesDone.Contains((int)key) ? 1 : 0,
                "EB" or "HD" or "NC" or "EI" or "Eu" or "EJ" or VisitedKind => Tally(op, key),
                _ when FromIntensity.Contains(op) => AtIntensityOrHarder(op, key),
                "EC" => key == 0 ? Tally(AchievementCatalogue.CraftKey, 0) : Tally("EC", key),
                "ES" => Tally(AchievementCatalogue.ExploreKey, key),
                "HP" => key == 1 && InOwnGuildHall() ? 1 : 0,

                // Finished at least once is all the quest log keeps: "QF>1300,4", five times,
                // is then never met, which is the safe way to be wrong.
                "QF" => Finished((int)key) ? 1 : 0,

                // A job's level: «PJ>26,79», the alchemist past 79; «Pj» the same in the
                // Vulkania quests' «Pj>26,99».
                "PJ" or "Pj" => S.JobLevel((int)key),

                // An emote known, the client's EmoteCriterion: «PE!8», the scroll of an emote not
                // learnt yet.
                "PE" => S.Emotes.Contains((int)key) ? 1 : 0,

                // A mark among the character's used elements, the server's own («Ue!-1475001»): a
                // Tamiter larva of «La risueña miaumiena» caught stays gone from its map, the
                // reply that caught it having left the mark (DialogueChoice.Marks).
                "Rh" when key == 2047 => TreasureHunts.Get(SessionContext.Current.CharacterId, TreasureHunts.Legendary)?.Legendary is >= 53 and <= 56 ? 1 : 0,
                // The stuffed gull names one of the 41 areas. The persisted quest
                // draw keeps the same clue and the same pack after a reconnect.
                "Dk" when key is >= 1 and <= 41 => S.Quests?.Run(2091) is { Finished: false } run
                    && 1 + (uint)run.Seed % 41 == key ? 1 : 0,
                "Ak" when key is >= 1 and <= 10 => FossilAmber.Site(SessionContext.Current) + 1 == key ? 1 : 0,
                "Ks" when key == 2514 => KolossiumSouls.Carried(SessionContext.Current) != null ? 1 : 0,
                "Bp" when key == 714 => SainBallotin.Paired(S, false) ? 1 : 0,
                "Ue" => S.ElementsUsed.Contains((int)key) ? 1 : 0,

                AchievementCatalogue.ExploreKey => Tally(AchievementCatalogue.ExploreKey, key),
                AchievementCatalogue.JobKey => S.Jobs.Values.Count(j => j.Level >= key),
                _ => null,
            };
        }
    }
}
