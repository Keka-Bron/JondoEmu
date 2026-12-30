using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Fights a reply to an NPC starts, with who is in front, who fights beside the player and on
    /// which arena (content/fights/npc_fights.json).
    /// </summary>
    /// <remarks>
    /// The tutorial's last test: the celestial chafers of the combat room are NPCs, and «Empezar el
    /// combate contra los tres monstruos» (effect 911 beside it) puts the player on 241441797
    /// against a chafer explorer and two pikemen, with Master Darmas (monster 8018) on his side --
    /// fighter -1, 12 AP, 80 % resistances, in the jxg of the tutorial capture.
    /// </remarks>
    public static class NpcFights
    {
        /// <summary>The file, relative to the content root.</summary>
        public const string AuthoredFile = "fights/npc_fights.json";

        /// <summary>One fight a reply starts.</summary>
        public sealed class Fight
        {
            public int NpcId { get; init; }
            public long MapId { get; init; }
            public long Reply { get; init; }
            public long ArenaMapId { get; init; }
            public IReadOnlyList<(int Monster, int Grade)> Monsters { get; init; } = Array.Empty<(int, int)>();

            /// <summary>An optional pool drawn from when the fight actually starts.
            /// The Almanax archers, runners and Porkass bring two random enemies.</summary>
            public IReadOnlyList<(int Monster, int Grade)> MonsterPool { get; init; } = Array.Empty<(int, int)>();
            public int MonsterCount { get; init; }
            public int WagerKamas { get; init; }

            /// <summary>Fixed fights keep their members; pool fights draw each member independently.</summary>
            public IReadOnlyList<(int Monster, int Grade)> DrawMonsters(Random? random = null)
            {
                if (MonsterPool.Count == 0 || MonsterCount <= 0) return Monsters;
                // Fixed members (e.g. the nightmare anchor) accompany the random guards.
                var drawn = new List<(int Monster, int Grade)>(Monsters);
                var dice = random ?? Random.Shared;
                for (int i = 0; i < MonsterCount && drawn.Count < 8; i++) drawn.Add(MonsterPool[dice.Next(MonsterPool.Count)]);
                return drawn;
            }
            public IReadOnlyList<(int Monster, int Grade)> Allies { get; init; } = Array.Empty<(int, int)>();

            /// <summary>
            /// The cell of the fight's board the character starts on («playerCell»), or 0 for the
            /// board's placement: «Le jour des assassins» is won by putting the magypus to sleep in
            /// the first round, at range 1, and a drawn placement left him rows away from it.
            /// </summary>
            public int PlayerCell { get; init; }

            /// <summary>Each ally's start cell, in the order of <see cref="Allies"/> («allyCells»), 0 for none.</summary>
            public IReadOnlyList<int> AllyCells { get; init; } = Array.Empty<int>();

            /// <summary>Each monster's start cell, in the order of <see cref="Monsters"/> (its «cell»), 0 for none.</summary>
            public IReadOnlyList<int> MonsterCells { get; init; } = Array.Empty<int>();

            /// <summary>
            /// Whether each monster stands off the board («offBoard» beside its «cell»), in the
            /// order of <see cref="Monsters"/>: Zuhul and the Dards stand outside the fight's
            /// ground, where nobody walks and no placement cell is taken.
            /// </summary>
            public IReadOnlyList<bool> MonstersOffBoard { get; init; } = Array.Empty<bool>();

            /// <summary>Where the row starts its fighters, or null when the board's placement does it all.</summary>
            public StartCells? Start => PlayerCell > 0 || AllyCells.Any(c => c > 0) || MonsterCells.Any(c => c > 0)
                ? new StartCells(PlayerCell, AllyCells, MonsterCells, MonstersOffBoard)
                : null;

            /// <summary>Whether the fight is lost when one of the allies falls («alliesMustLive»).</summary>
            public bool AlliesMustLive { get; init; }

            public int ProtectedAlly { get; init; }
            public int SurviveUntilRound { get; init; }
            public bool InvulnerableEnemies { get; init; }

            /// <summary>Where a win leaves the character, if not where it fought («winMap», «winCell»).</summary>
            public long WinMapId { get; init; }

            /// <summary>The cell of <see cref="WinMapId"/>.</summary>
            public int WinCellId { get; init; }

            /// <summary>Where a scripted defeat leaves the character («loseMap», «loseCell»).</summary>
            public long LoseMapId { get; init; }

            /// <summary>The cell of <see cref="LoseMapId"/>.</summary>
            public int LoseCellId { get; init; }
            /// <summary>
            /// A mark the win notes among the character's used elements («marks»), which a reply's
            /// «afterElement» asks for: the heaps of filings of «Las primeras impresiones son
            /// engañosas» give their handful only once their moguis are beaten. Negative, so it
            /// never meets an element of a map.
            /// </summary>
            public int Marks { get; init; }

            /// <summary>Opt-in element encounter that owns its use before any quest click is credited.</summary>
            public bool BeforeQuest { get; init; }

            /// <summary>Opt-in fight after this pending click objective actually closes on the same element.
            /// An accepted use or a partial inspection is not a completion ("afterClickObjective").</summary>
            public int AfterClickObjective { get; init; }

            /// <summary>The original element use to credit on map return after its persisted victory.
            /// Only a distinct-element binding is replayed, so reconnects cannot count it twice.</summary>
            public int WinElement { get; init; }

            /// <summary>A mark a lost fight leaves on the character («loseMarks»), as «marks» does for a win.</summary>
            public int LoseMarks { get; init; }

            /// <summary>
            /// Items each winner is given, one of each («winItems»): the markers of a per-player
            /// respawn, which the NPC's criterion asks <c>PO!</c> and items/lifetimes.json wears off.
            /// </summary>
            public IReadOnlyList<int> WinItems { get; init; } = Array.Empty<int>();

            /// <summary>
            /// How often the fight breaks out («chance», out of a hundred), or 0 for always: the
            /// Branche pérenne of «Le creuset de Mériana», «des combats peuvent avoir lieu
            /// aléatoirement» (Dofus pour les noobs). When it does not, the NPC's reply does what its
            /// dialogue row says, and an element hands over <see cref="Spared"/>.
            /// </summary>
            public int Chance { get; init; }

            /// <summary>
            /// What the use spends, fight or not («takes»): one unit of the first of these items the
            /// character holds. The running water let down the well of [-1,0], whichever pond it came from.
            /// </summary>
            public IReadOnlyList<int> Takes { get; init; } = Array.Empty<int>();

            /// <summary>What the element gives there and then when the fight does not break out («spared»), one of each.</summary>
            public IReadOnlyList<int> Spared { get; init; } = Array.Empty<int>();

            /// <summary>Whether the fight breaks out this time; <paramref name="dice"/> rolls from 0 to one less than it is asked.</summary>
            public bool BreaksOut(Func<int, int> dice) => Chance <= 0 || dice(100) < Chance;

            /// <summary>
            /// Whether the monsters come at the grade of the character's level instead of the one written
            /// («byLevel»): the recruiting captains of Bonta and Brakmar duel whoever comes, and their
            /// monsters (6851, 6852) have one grade every 20 levels, from 20 to 200.
            /// </summary>
            public bool ByLevel { get; init; }

            /// <summary>
            /// The monster the character fights as, or 0 («incarnates»: { monster, grade,
            /// invulnerable }): «Barnabé en el espacio» makes him the Entrenador (3985) -- one life
            /// point, three AP, no MP, the gladiators' three calls, Esponja and Bronca --, «un
            /// épouvantail qui a 1PV 0PM 3PA mais vous êtes invulnérable» (Dofus pour les noobs).
            /// </summary>
            public int Incarnates { get; init; }

            /// <summary>The grade of <see cref="Incarnates"/>, 1-based.</summary>
            public int IncarnationGrade { get; init; } = 1;

            /// <summary>Whether the incarnation can take no blow (the client's state 269).</summary>
            public bool IncarnationInvulnerable { get; init; }

            /// <summary>
            /// The AP the incarnation fights with instead of its grade's («actionPoints»), zero for
            /// the grade's: the Minikron of «Le bonheur est dans le spray» (4947) carries 20 in every
            /// grade, where the fight gives «1 PV, 12 PA, 0 PM» (Dofus pour les noobs).
            /// </summary>
            public int IncarnationActionPoints { get; init; }

            /// <summary>
            /// Whether the character plays the allies by hand («alliesPlayed»): Barnabé,
            /// «contrôlable depuis la màj 2.70» (Fighter.IsPlayedAlly).
            /// </summary>
            public bool AlliesPlayed { get; init; }

            /// <summary>
            /// Whether losing costs nothing and leaves the character where it fought («defeatFree»):
            /// the prophetic fire of «El receptáculo de los dofus», «Si vous perdez le combat, vous ne
            /// perdez pas d'énergie et vous restez sur la map vous permettant de relancer le combat
            /// instantanément» (Dofus pour les noobs).
            /// </summary>
            public bool DefeatFree { get; init; }

            /// <summary>
            /// Whether the character plays it as somebody else (<see cref="Incarnates"/>), as in most of
            /// the guides' «combats tactiques». An Epic server says apart whether they kill for good.
            /// </summary>
            public bool Tactical => Incarnates > 0;

            /// <summary>
            /// Whom the row is for («criterion», in the client's language), or empty for anybody.
            /// Rows of the same reply are tried in order and the first that holds is the fight:
            /// Skalo's recruits face the first prisoner of the formation's year the character has
            /// captured -- «El prisionero al que hay que enfrentarse será seleccionado entre los que
            /// ya has capturado».
            /// </summary>
            public string Criterion { get; init; } = "";

            /// <summary>The exact spell that must be in the active selection ("activeSpell").
            /// Knowing either member of a pair, as PT does, is not enough.</summary>
            public int ActiveSpell { get; init; }

            /// <summary>
            /// Whether the fight is played alone («solo»): true, nobody comes in beside the character,
            /// his companions neither -- «Le combat se lance et s'effectue seul» (Dofus pour les noobs,
            /// «Mise à l'épreuve») --; false, a group may; absent, its board decides
            /// (<see cref="Handlers.FightHandler.PlayedAlone"/>). Keka-Bron/JondoEmu#209.
            /// </summary>
            public bool? Solo { get; init; }

            /// <summary>A solo fight that lets the opening player bring a companion, but no other player.</summary>
            public bool AllowCompanion { get; init; }

            /// <summary>Maximum opening players and companions for a group encounter, or zero for the map default.</summary>
            public int PeopleCap { get; init; }

            /// <summary>
            /// Monsters that come in later, each wave so many rounds after the one before
            /// («waves»: [{ "turns", "monsters" }]): Dark Vlad's chafers. An ally with a «wave»
            /// comes in with that wave instead of at the start (see <see cref="WaveOf"/>).
            /// </summary>
            public IReadOnlyList<Jondo.Unity.World.Fights.FightInstance.TimedWave> Waves { get; init; }
                = Array.Empty<Jondo.Unity.World.Fights.FightInstance.TimedWave>();

            /// <summary>
            /// What the quest adds to the fight («grants», «passives», «states», «winState»): see
            /// <see cref="Jondo.Unity.World.Fights.FightInstance.QuestRules"/>.
            /// </summary>
            public Jondo.Unity.World.Fights.FightInstance.QuestRules Rules { get; init; }
                = Jondo.Unity.World.Fights.FightInstance.QuestRules.None;

            /// <summary>
            /// The element of <see cref="MapId"/> whose use starts the fight («element»), for a row
            /// with no NPC: the old chest of the Xelorium [6,6], opened, ambushes whoever opened it.
            /// </summary>
            public int ElementId { get; init; }

            /// <summary>
            /// The interactive type the element is declared with while its fight is to be fought
            /// («type»), the client's name on hover; zero for the quest default.
            /// </summary>
            public int ElementType { get; init; }

            /// <summary>
            /// Whether the fight starts as the character comes onto <see cref="MapId"/> («enter»), for a
            /// row with no NPC, reply or element: the monsters waiting on the way of an escort, «Dès que
            /// vous arrivez sur la map vous vous faites agresser par un groupe de monstres» (Dofus pour
            /// les noobs, «Il est frais mon pichon»). Its criterion says when it waits there, and its
            /// «marks» that it is behind him once won; without a mark, a won ambush would wait again.
            /// </summary>
            public bool OnEnter { get; init; }

            /// <summary>
            /// How close a walk may pass to the NPC before he attacks («reach»), for a row with an NPC
            /// and no reply: the crocodailles on watch in Tikoltenak, «normalement vous êtes agressé à
            /// 1 case d'eux» (Dofus pour les noobs, «Le dragon noir»). The whole walk counts, not only
            /// where it ends. Its «marks» says that he has been beaten on this map.
            /// </summary>
            public int Reach { get; init; }

            /// <summary>
            /// The fight that starts as soon as this one is won and the character is back on the
            /// map («then», a row of its own without npc, reply or element): the Xelorium chest's
            /// second ambush, right after the first one's waves.
            /// </summary>
            public Fight? Then { get; init; }

            /// <summary>The last fight of the chain this one starts (itself without <see cref="Then"/>).</summary>
            public Fight Final => Then?.Final ?? this;

            /// <summary>
            /// Whether the whole chain is behind the character: its last fight leaves a mark
            /// (<see cref="Marks"/>) and <paramref name="marked"/> has it. An element's chain is fought once.
            /// </summary>
            public bool Done(Func<int, bool> marked) => Final.Marks != 0 && marked(Final.Marks);
        }

        /// <summary>
        /// The cells a row starts its fighters on, which win over the board's placement: the
        /// character's, each ally's and each monster's, in the order the row lists them; 0 leaves
        /// that one to the board. <c>MonstersOffBoard</c> marks the monsters whose cell
        /// is off the board's ground (none when null).
        /// </summary>
        public sealed record StartCells(int Player, IReadOnlyList<int> Allies, IReadOnlyList<int> Monsters,
                                        IReadOnlyList<bool>? MonstersOffBoard = null)
        {
            /// <summary>Whether the <paramref name="index"/>-th monster starts off the board.</summary>
            public bool OffBoard(int index) => MonstersOffBoard != null && index >= 0 && index < MonstersOffBoard.Count
                                               && MonstersOffBoard[index];
        }

        private static List<Fight>? _fights;
        private static readonly object _lock = new();

        /// <summary>The fight this reply to this NPC starts here, or null.</summary>
        public static Fight? For(int npcId, long mapId, long reply)
            => QuestHoles.OrAsItWas(() => AsThingsStand(npcId, mapId, reply));

        private static Fight? AsThingsStand(int npcId, long mapId, long reply)
        {
            if (mapId == SkaleTraining.Room && SkaleTraining.IsRecruit(npcId))
                return SkaleTraining.Match(Load(), npcId, reply);
            foreach (var fight in Load())
            {
                if (fight.ElementId != 0 || fight.OnEnter || fight.Reach > 0) continue;
                if (fight.NpcId != npcId || fight.Reply != reply || (fight.MapId != 0 && fight.MapId != mapId)) continue;
                if (fight.Criterion.Length > 0 && !PlayerCriteria.Met(fight.Criterion, mapId)) continue;
                if (!HasActiveSpell(fight.ActiveSpell)) continue;
                return fight;
            }
            return null;
        }

        /// <summary>
        /// The fight this element of this map starts for the session's character, or null: its row's
        /// criterion holds and its chain is not done yet (<see cref="Fight.Done"/>).
        /// </summary>
        public static Fight? ForElement(long mapId, int elementId, Func<int, bool> marked)
        {
            // Rows without an element are an NPC's or a map's, never an element's: an element the
            // client reports as 0 must not start the fight of a reply on that map.
            if (elementId == 0) return null;
            foreach (var fight in Load())
            {
                if (fight.ElementId != elementId || fight.MapId != mapId) continue;
                if (fight.Done(marked)) continue;
                // The opt-in stays closed on every dispatch path until its click objective is done.
                if (fight.AfterClickObjective > 0
                    && SessionContext.State.Quests?.ObjectiveDone(fight.AfterClickObjective) != true) continue;
                if (fight.Criterion.Length > 0 && !PlayerCriteria.Met(fight.Criterion, mapId)) continue;
                if (!HasActiveSpell(fight.ActiveSpell)) continue;
                return fight;
            }
            return null;
        }

        /// <summary>
        /// The fight that waits for the session's character on this map as he comes onto it, or null:
        /// a row with «enter», its criterion met and its chain not yet behind him.
        /// </summary>
        public static Fight? ForEntry(long mapId, Func<int, bool> marked)
        {
            return EntryAmong(Load(), mapId, marked, criterion => PlayerCriteria.Met(criterion, mapId), HasActiveSpell);
        }

        /// <summary>The «enter» row of <paramref name="fights"/> for this map, with the criterion tested by <paramref name="met"/>.</summary>
        internal static Fight? EntryAmong(IEnumerable<Fight> fights, long mapId, Func<int, bool> marked, Func<string, bool> met,
                                          Func<int, bool>? hasActiveSpell = null)
            => fights.FirstOrDefault(f => f.OnEnter && f.MapId == mapId && !f.Done(marked)
                                          && (f.Criterion.Length == 0 || met(f.Criterion))
                                          && (f.ActiveSpell == 0 || hasActiveSpell?.Invoke(f.ActiveSpell) == true));

        /// <summary>
        /// The fight of the NPC on watch this walk has come too close to, or null: a row with «reach»,
        /// its criterion met and its chain not yet behind him. <paramref name="crossed"/> are the
        /// cells walked over; the NPCs are the ones the session's character sees.
        /// </summary>
        public static Fight? ForWalk(long mapId, IReadOnlyCollection<int> crossed, Func<int, bool> marked)
        {
            if (crossed.Count == 0) return null;
            return WatchAmong(Load(), mapId, crossed, marked, criterion => PlayerCriteria.Met(criterion, mapId),
                npc => Npcs.OnMap(mapId).Where(spawn => spawn.NpcId == npc).Select(spawn => spawn.Cell));
        }

        /// <summary>The «reach» row of <paramref name="fights"/> this walk sets off, with the NPCs' cells given by <paramref name="cellsOf"/>.</summary>
        internal static Fight? WatchAmong(IEnumerable<Fight> fights, long mapId, IReadOnlyCollection<int> crossed,
                                          Func<int, bool> marked, Func<string, bool> met, Func<int, IEnumerable<int>> cellsOf)
            => fights.FirstOrDefault(f => f.Reach > 0 && f.MapId == mapId && !f.Done(marked)
                                          && (f.Criterion.Length == 0 || met(f.Criterion))
                                          && cellsOf(f.NpcId).Any(guard => crossed.Any(cell =>
                                              Jondo.Unity.World.Maps.MapGeometry.Distance(cell, guard) <= f.Reach)));

        private static bool HasActiveSpell(int spell)
        {
            if (spell == 0) return true;
            var session = SessionContext.Current;
            return session != null && SpellTable.KnownFor(session.State.Breed, session.State.CharacterLevel,
                SpellChoices.Chosen, LearnedSpells.OfSession()).Any(known => known.SpellId == spell);
        }

        /// <summary>The element rows of a map, to declare their elements usable.</summary>
        public static IEnumerable<Fight> OnMap(long mapId)
        {
            foreach (var fight in Load())
                if (fight.ElementId != 0 && fight.MapId == mapId) yield return fight;
        }

        /// <summary>For the tests: read the file again.</summary>
        internal static void Forget()
        {
            lock (_lock) _fights = null;
        }

        /// <summary>The rows the running world has everything for; for the tests.</summary>
        internal static IReadOnlyList<Fight> Loaded
        {
            get
            {
                return Load();
            }
        }

        /// <summary>The rows left out because the running world lacks one of their ids, each with what it lacks; for the tests.</summary>
        internal static IReadOnlyList<(Fight Fight, string Lacks)> LeftOut
        {
            get
            {
                Load();
                return _leftOut;
            }
        }

        private static IReadOnlyList<(Fight, string)> _leftOut = Array.Empty<(Fight, string)>();

        /// <summary>
        /// The rows, read if they are not yet. Returned rather than read again from the field: a
        /// content reload (<see cref="Forget"/>) may empty the field between the two.
        /// </summary>
        private static List<Fight> Load()
        {
            lock (_lock)
            {
                if (_fights != null) return _fights;
                var fights = new List<Fight>();
                var leftOut = new List<(Fight, string)>();
                try
                {
                    string path = Paths.ContentFile(AuthoredFile);
                    if (File.Exists(path))
                    {
                        var world = WorldIds.Read();
                        using var doc = JsonDocument.Parse(File.ReadAllText(path));
                        foreach (var row in doc.RootElement.GetProperty("fights").EnumerateArray())
                        {
                            var fight = Parse(row);
                            if (world.Lacks(fight) is { } lacks) leftOut.Add((fight, lacks));
                            else fights.Add(fight);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
                }
                if (leftOut.Count > 0)
                    Console.WriteLine($"[Content] {AuthoredFile}: {leftOut.Count} fight(s) left out, this world lacks their ids: " +
                                      string.Join("; ", leftOut.Select(l => $"npc {l.Item1.NpcId} map {l.Item1.MapId} reply {l.Item1.Reply} ({l.Item2})")));
                _leftOut = leftOut;
                _fights = fights;
                return fights;
            }
        }

        /// <summary>
        /// The ids the running world has. One content tree serves every client version: the
        /// Source's fights name monsters, NPCs and maps a world older than the island lacks, and
        /// such a row is left out rather than started half-built. A set that could not be read is
        /// empty, and nothing is judged by it.
        /// </summary>
        internal sealed record WorldIds(IReadOnlySet<long> Monsters, IReadOnlySet<long> Npcs, IReadOnlySet<long> Maps)
        {
            /// <summary>Reads the world's monsters, NPC templates and maps.</summary>
            public static WorldIds Read()
            {
                var none = new WorldIds(new HashSet<long>(), new HashSet<long>(), new HashSet<long>());
                // No world yet (a first start before the base is unpacked): nothing is opened, so
                // nothing is created in its place, and every fight is kept.
                if (!File.Exists(Paths.WorldDb)) return none;
                try
                {
                    using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
                    connection.Open();
                    return new WorldIds(IdsIn(connection, "SELECT Id FROM Monsters;"),
                                        IdsIn(connection, "SELECT Id FROM NpcTemplates;"),
                                        IdsIn(connection, "SELECT MapId FROM MapPositions;"));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Content] {AuthoredFile}: the world's ids could not be read ({ex.Message}); every fight is kept.");
                    return none;
                }
            }

            /// <summary>What of <paramref name="fight"/> (and the fight it chains to) this world lacks, or null when it has it all.</summary>
            public string? Lacks(Fight fight)
            {
                var lacks = new List<string>();
                if (fight.NpcId > 0 && Npcs.Count > 0 && !Npcs.Contains(fight.NpcId)) lacks.Add($"npc {fight.NpcId}");
                foreach (long map in new[] { fight.MapId, fight.ArenaMapId })
                    if (map > 0 && Maps.Count > 0 && !Maps.Contains(map)) lacks.Add($"map {map}");
                if (Monsters.Count > 0)
                    foreach (int monster in FightersOf(fight))
                        if (!Monsters.Contains(monster)) lacks.Add($"monster {monster}");
                if (fight.Then != null && Lacks(fight.Then) is { } then) lacks.Add(then);
                return lacks.Count == 0 ? null : string.Join(", ", lacks.Distinct());
            }

            /// <summary>Every monster template the fight puts on the board: in front, drawn, beside the player, in a wave or incarnated.</summary>
            private static IEnumerable<int> FightersOf(Fight fight)
                => fight.Monsters.Concat(fight.MonsterPool).Concat(fight.Allies)
                       .Concat(fight.Waves.SelectMany(w => w.Monsters.Concat(w.Allies)))
                       .Select(m => m.Monster)
                       .Concat(fight.Incarnates > 0 ? new[] { fight.Incarnates } : Array.Empty<int>())
                       .Where(m => m > 0);

            private static HashSet<long> IdsIn(Microsoft.Data.Sqlite.SqliteConnection connection, string sql)
            {
                var ids = new HashSet<long>();
                try
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = sql;
                    using var reader = command.ExecuteReader();
                    while (reader.Read()) ids.Add(reader.GetInt64(0));
                }
                catch (Microsoft.Data.Sqlite.SqliteException ex)
                {
                    Console.WriteLine($"[Content] {sql} could not be read: {ex.Message}");
                    ids.Clear();
                }
                return ids;
            }
        }

        /// <summary>One row of the file, and the fight it chains to («then»), read the same way.</summary>
        internal static Fight Parse(JsonElement row)
        {
            bool incarnates = row.TryGetProperty("incarnates", out var incarnation)
                              && incarnation.ValueKind == JsonValueKind.Object;
            return new Fight
            {
                NpcId = (int)Long(row, "npc"),
                MapId = Long(row, "map"),
                Reply = Long(row, "reply"),
                ArenaMapId = Long(row, "arena"),
                Monsters = Members(row, "monsters"),
                MonsterPool = Members(row, "monsterPool"),
                MonsterCount = Math.Clamp((int)Long(row, "monsterCount"), 0, 8),
                WagerKamas = checked((int)Long(row, "wagerKamas")),
                Allies = StartAllies(row),
                PlayerCell = Math.Max(0, (int)Long(row, "playerCell")),
                AllyCells = StartAllyCells(row),
                MonsterCells = MemberCells(row, "monsters"),
                MonstersOffBoard = MemberFlags(row, "monsters", "offBoard"),
                AlliesMustLive = row.TryGetProperty("alliesMustLive", out var must) && must.ValueKind == JsonValueKind.True,
                ProtectedAlly = Math.Max(0, (int)Long(row, "protectedAlly")),
                SurviveUntilRound = Math.Max(0, (int)Long(row, "surviveUntilRound")),
                InvulnerableEnemies = row.TryGetProperty("invulnerableEnemies", out var invulnerableEnemies)
                    && invulnerableEnemies.ValueKind == JsonValueKind.True,
                WinMapId = Long(row, "winMap"),
                WinCellId = (int)Long(row, "winCell"),
                LoseMapId = Long(row, "loseMap"),
                LoseCellId = (int)Long(row, "loseCell"),
                Marks = (int)Long(row, "marks"),
                BeforeQuest = row.TryGetProperty("beforeQuest", out var beforeQuest) && beforeQuest.ValueKind == JsonValueKind.True,
                AfterClickObjective = Math.Max(0, (int)Long(row, "afterClickObjective")),
                WinElement = (int)Long(row, "winElement"),
                LoseMarks = (int)Long(row, "loseMarks"),
                WinItems = ItemList(row, "winItems"),
                Chance = Math.Clamp((int)Long(row, "chance"), 0, 100),
                Takes = ItemList(row, "takes"),
                Spared = ItemList(row, "spared"),
                ByLevel = row.TryGetProperty("byLevel", out var byLevel) && byLevel.ValueKind == JsonValueKind.True,
                Incarnates = incarnates ? (int)Long(incarnation, "monster") : 0,
                IncarnationGrade = incarnates ? Math.Max(1, (int)Long(incarnation, "grade")) : 1,
                IncarnationInvulnerable = incarnates && incarnation.TryGetProperty("invulnerable", out var invulnerable)
                                          && invulnerable.ValueKind == JsonValueKind.True,
                IncarnationActionPoints = incarnates ? Math.Max(0, (int)Long(incarnation, "actionPoints")) : 0,
                AlliesPlayed = row.TryGetProperty("alliesPlayed", out var played) && played.ValueKind == JsonValueKind.True,
                DefeatFree = row.TryGetProperty("defeatFree", out var free) && free.ValueKind == JsonValueKind.True,
                Criterion = row.TryGetProperty("criterion", out var criterion) && criterion.ValueKind == JsonValueKind.String
                            ? criterion.GetString() ?? "" : "",
                ActiveSpell = (int)Long(row, "activeSpell"),
                Solo = row.TryGetProperty("solo", out var solo) && solo.ValueKind is JsonValueKind.True or JsonValueKind.False
                       ? solo.GetBoolean() : null,
                PeopleCap = (int)Math.Clamp(Long(row, "peopleCap"), 0L, 8L),
                AllowCompanion = row.TryGetProperty("allowCompanion", out var companion) && companion.ValueKind == JsonValueKind.True,
                Waves = Waves(row),
                Rules = RulesOf(row),
                ElementId = (int)Long(row, "element"),
                ElementType = (int)Long(row, "type"),
                OnEnter = row.TryGetProperty("enter", out var enter) && enter.ValueKind == JsonValueKind.True,
                Reach = Math.Clamp((int)Long(row, "reach"), 0, 10),
                Then = row.TryGetProperty("then", out var then) && then.ValueKind == JsonValueKind.Object ? Parse(then) : null,
            };
        }

        private static List<Jondo.Unity.World.Fights.FightInstance.TimedWave> Waves(JsonElement row)
        {
            var waves = new List<Jondo.Unity.World.Fights.FightInstance.TimedWave>();
            if (!row.TryGetProperty("waves", out var list) || list.ValueKind != JsonValueKind.Array) return waves;
            foreach (var wave in list.EnumerateArray())
            {
                var members = Members(wave, "monsters");
                var alliesAtTurn = Members(wave, "allies");
                if (members.Count > 0 || alliesAtTurn.Count > 0)
                    waves.Add(new Jondo.Unity.World.Fights.FightInstance.TimedWave(Math.Max(1, (int)Long(wave, "turns")), members)
                        { Allies = alliesAtTurn });
            }
            // The allies that arrive with a wave, on the players' side of it.
            var late = new Dictionary<int, List<(int, int)>>();
            foreach (var (ally, at) in AlliesWithWave(row))
            {
                int index = at - 2;
                if (index < 0 || index >= waves.Count) continue;
                if (!late.TryGetValue(index, out var joining)) late[index] = joining = new List<(int, int)>();
                joining.Add(ally);
            }
            foreach (var (index, allies) in late)
                waves[index] = waves[index] with { Allies = waves[index].Allies.Concat(allies).ToArray() };
            return waves;
        }

        /// <summary>
        /// The wave an ally comes in with («wave» on an «allies» entry), counted as the guides
        /// count them: 1 is the group the fight starts with, 2 the first of the «waves», and so on.
        /// 0, 1 or a wave the row does not have puts the ally on the board from the start.
        /// «Vence a la horda de sumergidos» (1943): the two Refuerzo steamers come at wave 3.
        /// </summary>
        internal static int WaveOf(int waveCount, JsonElement ally)
        {
            int at = (int)Long(ally, "wave");
            return at >= 2 && at - 2 < waveCount ? at : 1;
        }

        /// <summary>Each «allies» entry with the wave it comes in with (<see cref="WaveOf"/>), in order.</summary>
        private static List<((int, int) Ally, int Wave)> AlliesWithWave(JsonElement row)
        {
            var found = new List<((int, int), int)>();
            if (!row.TryGetProperty("allies", out var list) || list.ValueKind != JsonValueKind.Array) return found;
            int waveCount = WaveCount(row);
            foreach (var member in list.EnumerateArray())
            {
                int monster = (int)Long(member, "monster");
                if (monster != 0) found.Add(((monster, (int)Long(member, "grade")), WaveOf(waveCount, member)));
            }
            return found;
        }

        /// <summary>How many of a row's «waves» bring someone in: the ones <see cref="Waves"/> keeps.</summary>
        private static int WaveCount(JsonElement row)
        {
            if (!row.TryGetProperty("waves", out var list) || list.ValueKind != JsonValueKind.Array) return 0;
            return list.EnumerateArray().Count(wave => Members(wave, "monsters").Count > 0 || Members(wave, "allies").Count > 0);
        }

        /// <summary>The allies on the board from the start: those with no later wave.</summary>
        private static List<(int, int)> StartAllies(JsonElement row)
            => AlliesWithWave(row).Where(a => a.Wave <= 1).Select(a => a.Ally).ToList();

        /// <summary>The «allyCells» of the allies on the board from the start, in their order.</summary>
        private static List<int> StartAllyCells(JsonElement row)
        {
            var cells = Cells(row);
            var all = AlliesWithWave(row);
            var found = new List<int>();
            for (int i = 0; i < all.Count && i < cells.Count; i++)
                if (all[i].Wave <= 1) found.Add(cells[i]);
            return found;
        }

        /// <summary>
        /// A row's quest rules: «grants» [spell...], «passives» [{ monster, spell }], «states»
        /// [{ monster, state }], «winState», «sacrifice» { ally, message }, «winMessage» and
        /// «allyProof» [monster...], «antidotes» [{ item, spells }], «winOnFall» monster and
        /// «endsWhenOnly» [monster...].
        /// </summary>
        internal static Jondo.Unity.World.Fights.FightInstance.QuestRules RulesOf(JsonElement row)
        {
            var grants = new List<int>();
            if (row.TryGetProperty("grants", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var spell in list.EnumerateArray())
                    if (spell.ValueKind == JsonValueKind.Number && spell.GetInt32() > 0) grants.Add(spell.GetInt32());
            var allyProof = new List<int>();
            if (row.TryGetProperty("allyProof", out var proof) && proof.ValueKind == JsonValueKind.Array)
                foreach (var monster in proof.EnumerateArray())
                    if (monster.ValueKind == JsonValueKind.Number && monster.GetInt32() > 0) allyProof.Add(monster.GetInt32());
            var antidotes = new List<(int, IReadOnlyList<int>)>();
            if (row.TryGetProperty("antidotes", out var cures) && cures.ValueKind == JsonValueKind.Array)
                foreach (var cure in cures.EnumerateArray())
                {
                    if (cure.ValueKind != JsonValueKind.Object || Long(cure, "item") <= 0) continue;
                    var spells = new List<int>();
                    if (cure.TryGetProperty("spells", out var named) && named.ValueKind == JsonValueKind.Array)
                        foreach (var spell in named.EnumerateArray())
                            if (spell.ValueKind == JsonValueKind.Number && spell.GetInt32() > 0) spells.Add(spell.GetInt32());
                    if (spells.Count > 0) antidotes.Add(((int)Long(cure, "item"), spells));
                }
            bool sacrifice = row.TryGetProperty("sacrifice", out var sacrificed) && sacrificed.ValueKind == JsonValueKind.Object;
            var rules = new Jondo.Unity.World.Fights.FightInstance.QuestRules(
                grants, Pairs(row, "passives", "spell"), Pairs(row, "states", "state"), (int)Long(row, "winState"))
            {
                SacrificeAlly = sacrifice ? (int)Long(sacrificed, "ally") : 0,
                SacrificeMessage = sacrifice ? (int)Long(sacrificed, "message") : 0,
                SacrificeTakes = sacrifice ? (int)Long(sacrificed, "takes") : 0,
                WinMessage = (int)Long(row, "winMessage"),
                AllyProof = allyProof,
                Antidotes = antidotes,
                WinOnFall = (int)Long(row, "winOnFall"),
                UniformWin = ReadUniformWin(row),
                EndsWhenOnly = PositiveIds(row, "endsWhenOnly"),
            };
            return rules.IsEmpty ? Jondo.Unity.World.Fights.FightInstance.QuestRules.None : rules;
        }

        private static Jondo.Unity.World.Fights.FightInstance.UniformStateWin? ReadUniformWin(JsonElement row)
        {
            if (!row.TryGetProperty("uniformWin", out var rule) || rule.ValueKind != JsonValueKind.Object
                || !rule.TryGetProperty("minimum", out var minimumValue)
                || minimumValue.ValueKind != JsonValueKind.Number
                || !minimumValue.TryGetInt32(out int minimum) || minimum < 2)
                return null;

            var monsters = PositiveIds(rule, "monsters");
            var states = PositiveIds(rule, "states");
            return monsters.Length > 0 && states.Length > 0 ? new(monsters, states, minimum) : null;
        }

        private static int[] PositiveIds(JsonElement row, string property)
        {
            if (!row.TryGetProperty(property, out var ids) || ids.ValueKind != JsonValueKind.Array)
                return Array.Empty<int>();

            var result = new List<int>();
            foreach (var id in ids.EnumerateArray())
                if (id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int value) && value > 0)
                    result.Add(value);
            return result.Distinct().ToArray();
        }

        private static List<(int, int)> Pairs(JsonElement row, string name, string what)
        {
            var found = new List<(int, int)>();
            if (!row.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return found;
            foreach (var pair in list.EnumerateArray())
            {
                int monster = (int)Long(pair, "monster"), value = (int)Long(pair, what);
                if (monster != 0 && value != 0) found.Add((monster, value));
            }
            return found;
        }

        private static List<(int, int)> Members(JsonElement row, string name)
        {
            var found = new List<(int, int)>();
            if (!row.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return found;
            foreach (var member in list.EnumerateArray())
            {
                int monster = (int)Long(member, "monster");
                if (monster != 0) found.Add((monster, (int)Long(member, "grade")));
            }
            return found;
        }

        /// <summary>The «allyCells» of a row: one per ally, in order; 0 or a missing one leaves it to the board.</summary>
        private static List<int> Cells(JsonElement row)
        {
            var found = new List<int>();
            if (!row.TryGetProperty("allyCells", out var list) || list.ValueKind != JsonValueKind.Array) return found;
            foreach (var cell in list.EnumerateArray())
                found.Add(cell.ValueKind == JsonValueKind.Number && cell.TryGetInt32(out int n) && n > 0 ? n : 0);
            return found;
        }

        /// <summary>Each member's <paramref name="flag"/> (true or not), in the order <see cref="Members"/> reads them.</summary>
        private static List<bool> MemberFlags(JsonElement row, string name, string flag)
        {
            var found = new List<bool>();
            if (!row.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return found;
            foreach (var member in list.EnumerateArray())
                if (Long(member, "monster") != 0)
                    found.Add(member.TryGetProperty(flag, out var value) && value.ValueKind == JsonValueKind.True);
            return found;
        }

        /// <summary>Each member's «cell», 0 when it has none, in the order <see cref="Members"/> reads them.</summary>
        private static List<int> MemberCells(JsonElement row, string name)
        {
            var found = new List<int>();
            if (!row.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return found;
            foreach (var member in list.EnumerateArray())
                if (Long(member, "monster") != 0) found.Add(Math.Max(0, (int)Long(member, "cell")));
            return found;
        }

        private static IReadOnlyList<int> ItemList(JsonElement row, string name)
        {
            if (!row.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
                return Array.Empty<int>();
            var items = new List<int>();
            foreach (var value in array.EnumerateArray())
                if (value.TryGetInt32(out int item) && item > 0) items.Add(item);
            return items;
        }

        private static long Long(JsonElement row, string name)
            => row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : 0;
    }
}
