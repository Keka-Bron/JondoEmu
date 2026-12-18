using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The dungeons of the divine dimensions (content/fights/dimension_dungeons.json): one room,
    /// whose boss is fought in waves that come by the clock.
    /// </summary>
    /// <remarks>
    /// Dofus pour les noobs, on every one of them: five waves, the next one every five turns or as
    /// soon as nobody is left in front; each as many monsters as there are fighters, the first led
    /// by the boss; every newcomer invulnerable until the end of its first turn and, from the second
    /// wave on, with a quarter less life. Until this, the room's group of eight came in at once.
    /// A row may write its own count, turns, sizes, life and boss wave (<see cref="Row"/>): La
    /// Source's wave dungeons (client 3.8) are fought the same way in three waves.
    /// </remarks>
    public static class DimensionDungeons
    {
        /// <summary>The file, relative to the content root.</summary>
        public const string AuthoredFile = "fights/dimension_dungeons.json";

        /// <summary>What every one of these dungeons follows.</summary>
        public sealed record Rules(int Waves, int EveryTurns, int ArrivalState, int LifePercentFromSecondWave,
                                   IReadOnlySet<int> Dungeons, IReadOnlyDictionary<int, IReadOnlyList<int>> Beside)
        {
            public static readonly Rules None = new(0, 0, 0, 100, new HashSet<int>(),
                                                    new Dictionary<int, IReadOnlyList<int>>());

            /// <summary>The dungeons that write their own later waves («waves» on their row).</summary>
            public IReadOnlyDictionary<int, Own> Owns { get; init; } = new Dictionary<int, Own>();

            /// <summary>What a dungeon's row writes over the rules (<see cref="Row"/>).</summary>
            public IReadOnlyDictionary<int, Row> Rows { get; init; } = new Dictionary<int, Row>();

            /// <summary>The life a dungeon's later waves come with: its own, or the rules'.</summary>
            public int LifePercentFor(int dungeon)
                => Rows.TryGetValue(dungeon, out var row) && row.LifePercent is int life ? life : LifePercentFromSecondWave;

            /// <summary>
            /// How many waves a dungeon's fight has in all, the first included: one more than it
            /// writes out (<see cref="Own"/>), its row's count, or the rules'.
            /// </summary>
            public int WavesFor(int dungeon)
                => Owns.TryGetValue(dungeon, out var own) ? own.Waves.Count + 1
                 : Rows.TryGetValue(dungeon, out var row) && row.WaveCount is int count ? count
                 : Waves;

            /// <summary>The turns between two of a dungeon's drawn waves: its row's, or the rules'.</summary>
            public int EveryTurnsFor(int dungeon)
                => Rows.TryGetValue(dungeon, out var row) && row.EveryTurns is int turns ? turns : EveryTurns;

            /// <summary>
            /// How many monsters each of a dungeon's waves brings beside its bosses for that many
            /// fighters, when its row counts them («waveSizes»); null when it follows the rules,
            /// each later wave as many as the first.
            /// </summary>
            public int? WaveSizeFor(int dungeon, int fighters)
                => Rows.TryGetValue(dungeon, out var row) && row.WaveSizes is { Count: > 0 } sizes
                    ? sizes[Math.Clamp(fighters, 1, sizes.Count) - 1] : null;

            /// <summary>The wave a dungeon's bosses come with («bossInWave»): 0 for the first, the room's group.</summary>
            public int BossInWaveFor(int dungeon)
                => Rows.TryGetValue(dungeon, out var row) ? row.BossInWave : 0;
        }

        /// <summary>
        /// A dungeon that is not one of the Twelve's but is fought the same way, with waves of its
        /// own: the Memoria de Orukam, in the Dragon's dimension, has three, each written out.
        /// </summary>
        /// <param name="Waves">The waves after the first, in order: the turns before each and who comes.</param>
        public sealed record Own(IReadOnlyList<(int Turns, IReadOnlyList<int> Monsters)> Waves);

        /// <summary>
        /// What a dungeon's row writes over the rules, null (0 for the bosses' wave) where it
        /// follows them. La Source's wave dungeons (client 3.8) have three waves, not five («3
        /// vagues au lieu de 5», the guide of its update), and Dofus pour les noobs gives their
        /// adventure mode three monsters a wave for one or two characters and four from three;
        /// the Pozo de las Sombralmas has no life cut and its boss comes only with the last wave.
        /// </summary>
        /// <param name="WaveCount">«waveCount»: the waves in all, the first included.</param>
        /// <param name="EveryTurns">«everyTurns»: the turns between two drawn waves.</param>
        /// <param name="WaveSizes">
        /// «waveSizes»: the monsters every wave brings beside the bosses, by fighters 1, 2, 3 and
        /// on, the last repeating; the first wave's too (<see cref="RoomOf"/>).
        /// </param>
        /// <param name="LifePercent">«lifePercentFromSecondWave»: the life its later waves come with.</param>
        /// <param name="BossInWave">«bossInWave»: the wave its bosses wait for, from the second; 0 with the first.</param>
        public sealed record Row(int? WaveCount, int? EveryTurns, IReadOnlyList<int>? WaveSizes, int? LifePercent,
                                 int BossInWave);

        /// <summary>
        /// The monsters a dimension dungeon's boss starts the fight with («beside»): King Nidas's
        /// Bobolsa. They come with him, once, and never in the later waves.
        /// </summary>
        public static IReadOnlyList<int> BesideTheBoss(int dungeon)
            => Current.Beside.TryGetValue(dungeon, out var beside) ? beside : Array.Empty<int>();

        private static Rules? _rules;
        private static readonly object _lock = new();

        /// <summary>The rules as written, read once.</summary>
        public static Rules Current
        {
            get
            {
                Load();
                return _rules!;
            }
        }

        /// <summary>
        /// Whether a fight against this map's group is a dimension dungeon's: the map is the boss
        /// room of one of the listed dungeons.
        /// </summary>
        public static bool FightsInWaves(long roleplayMapId)
        {
            var rules = Current;
            if (!DungeonManager.IsLoaded) return false;
            var dungeon = DungeonManager.OfRoom(roleplayMapId);
            if (dungeon == null) return false;
            int follows = RulesOf(dungeon);
            return rules.Dungeons.Contains(follows) && rules.WavesFor(follows) >= 2 && dungeon.LastRoom == roleplayMapId;
        }

        /// <summary>
        /// How a dungeon's room fought in waves is composed by its row: the monsters every wave
        /// brings beside the bosses, by fighters («waveSizes», the first wave's too), and whether
        /// its bosses wait for a later wave («bossInWave»). Nothing for a room that is not fought
        /// in waves, or a row that writes neither.
        /// </summary>
        internal static (IReadOnlyList<int>? Sizes, bool BossesWait) RoomOf(DungeonManager.Dungeon dungeon, long room)
        {
            if (dungeon.Bosses.Count == 0 || room != dungeon.LastRoom) return default;
            var rules = Current;
            int follows = RulesOf(dungeon);
            if (!rules.Dungeons.Contains(follows) || rules.WavesFor(follows) < 2
                || !rules.Rows.TryGetValue(follows, out var row)) return default;
            return (row.WaveSizes, row.BossInWave >= 2);
        }

        /// <summary>
        /// The dungeon whose row a dungeon's fight follows: an expedition follows the one it is
        /// named after. Gamosaurus on the Bravery Expedition of the Drhossil's Caves: the dungeon
        /// is done as usual, the Drhossil killed last in the first wave.
        /// </summary>
        public static int RulesOf(DungeonManager.Dungeon dungeon)
            => dungeon.BaseId != 0 ? dungeon.BaseId : dungeon.Id;

        /// <summary>
        /// The waves after the first, for a fight against <paramref name="group"/>: one fewer than
        /// the dungeon's count (<see cref="Rules.WavesFor"/>), each of <paramref name="size"/>
        /// monsters drawn from the group's own -- every kind once in a shuffled order, then drawn
        /// again -- at their grades; the bosses never come back, nor what came beside them
        /// (<see cref="BesideTheBoss"/>, in <paramref name="bosses"/> too). Each comes
        /// <see cref="Rules.EveryTurnsFor"/> turns after the one before.
        /// </summary>
        /// <remarks>
        /// A dungeon that writes its own waves (<see cref="Own"/>) gets those instead: each as
        /// written, then, for more people than it names, drawn again from its own monsters; each
        /// monster at its grade in the group, or else at the group's.
        /// The bosses that waited out of the first wave (<paramref name="waiting"/>,
        /// <see cref="Rules.BossInWaveFor"/>) lead the wave they come with, on top of its count.
        /// </remarks>
        public static List<FightInstance.TimedWave> Plan(IReadOnlyList<MobSpawnManager.MobMember> group,
                                                         IReadOnlyCollection<int> bosses, int size, long seed,
                                                         int dungeon = 0,
                                                         IReadOnlyList<(int Monster, int Grade)>? waiting = null)
        {
            var rules = Current;
            var waves = new List<FightInstance.TimedWave>();
            int count = rules.WavesFor(dungeon);
            if (count < 2 || size <= 0) return waves;
            if (rules.Owns.TryGetValue(dungeon, out var own))
                return WithTheWaiting(Written(own, group, bosses, size, seed), waiting, rules.BossInWaveFor(dungeon));

            var kinds = group.Where(m => m.Monster != null && !bosses.Contains(m.Monster.Id))
                             .GroupBy(m => m.Monster!.Id)
                             .Select(g => (Monster: g.Key, Grade: g.First().GradeIndex))
                             .OrderBy(k => k.Monster)
                             .ToList();
            if (kinds.Count == 0) return waves;

            var dice = new Random(unchecked((int)(seed ^ (seed >> 32))));
            for (int wave = 1; wave < count; wave++)
            {
                var members = new List<(int Monster, int Grade)>();
                foreach (var kind in kinds.OrderBy(_ => dice.Next()))
                {
                    if (members.Count >= size) break;
                    members.Add(kind);
                }
                while (members.Count < size) members.Add(kinds[dice.Next(kinds.Count)]);
                waves.Add(new FightInstance.TimedWave(Math.Max(1, rules.EveryTurnsFor(dungeon)), members));
            }
            return WithTheWaiting(waves, waiting, rules.BossInWaveFor(dungeon));
        }

        /// <summary>
        /// The waves with the bosses that waited out of the first at the head of the wave they
        /// come with, on top of its count: «La vague 3 apparaît au tour 11 avec l'Amertume de la
        /// Psychopompe» (Dofus pour les noobs, «Puits des Ombrâmes»). INFERRED that she is not one
        /// of its three or four: the Arena's adventure boss is not one of its first wave's
        /// («les 3 monstres de la première vague», then the boss). The last wave when the row's
        /// is past it.
        /// </summary>
        private static List<FightInstance.TimedWave> WithTheWaiting(List<FightInstance.TimedWave> waves,
                                                                    IReadOnlyList<(int Monster, int Grade)>? waiting,
                                                                    int bossInWave)
        {
            if (waiting is not { Count: > 0 } || waves.Count == 0) return waves;
            int at = Math.Clamp(bossInWave, 2, waves.Count + 1) - 2;
            waves[at] = waves[at] with { Monsters = waiting.Concat(waves[at].Monsters).ToList() };
            return waves;
        }

        private static List<FightInstance.TimedWave> Written(Own own, IReadOnlyList<MobSpawnManager.MobMember> group,
                                                             IReadOnlyCollection<int> bosses, int size, long seed)
        {
            var grades = group.Where(m => m.Monster != null)
                              .GroupBy(m => m.Monster!.Id).ToDictionary(g => g.Key, g => g.First().GradeIndex);
            int common = group.Where(m => m.Monster != null && !bosses.Contains(m.Monster.Id))
                              .GroupBy(m => m.GradeIndex).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key)
                              .Select(g => g.Key).DefaultIfEmpty(0).First();
            int GradeOf(int monster) => grades.TryGetValue(monster, out int grade) ? grade : common;

            var dice = new Random(unchecked((int)(seed ^ (seed >> 32))));
            var waves = new List<FightInstance.TimedWave>();
            foreach (var (turns, monsters) in own.Waves)
            {
                var members = monsters.Take(size).Select(m => (m, GradeOf(m))).ToList();
                while (members.Count < size)
                {
                    int m = monsters[dice.Next(monsters.Count)];
                    members.Add((m, GradeOf(m)));
                }
                waves.Add(new FightInstance.TimedWave(Math.Max(1, turns), members));
            }
            return waves;
        }

        /// <summary>For the content reload and the tests: read the file again.</summary>
        internal static void Forget()
        {
            lock (_lock) _rules = null;
        }

        private static void Load()
        {
            lock (_lock)
            {
                if (_rules != null) return;
                var rules = Rules.None;
                try
                {
                    string path = Paths.ContentFile(AuthoredFile);
                    if (File.Exists(path))
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(path));
                        var root = doc.RootElement;
                        var dungeons = new HashSet<int>();
                        var beside = new Dictionary<int, IReadOnlyList<int>>();
                        var owns = new Dictionary<int, Own>();
                        var rows = new Dictionary<int, Row>();
                        if (root.TryGetProperty("dungeons", out var list) && list.ValueKind == JsonValueKind.Array)
                            foreach (var row in list.EnumerateArray())
                            {
                                if (!row.TryGetProperty("dungeon", out var id) || id.ValueKind != JsonValueKind.Number) continue;
                                dungeons.Add(id.GetInt32());
                                if (row.TryGetProperty("beside", out var with) && with.ValueKind == JsonValueKind.Array)
                                {
                                    var monsters = with.EnumerateArray().Where(m => m.TryGetInt32(out int v) && v > 0)
                                                       .Select(m => m.GetInt32()).Distinct().ToList();
                                    if (monsters.Count > 0) beside[id.GetInt32()] = monsters;
                                }
                                if (OwnOf(row) is Own written) owns[id.GetInt32()] = written;
                                if (RowOf(row) is Row its) rows[id.GetInt32()] = its;
                            }
                        rules = new Rules(Int(root, "waves", 0), Int(root, "everyTurns", 0), Int(root, "arrivalState", 0),
                                          Int(root, "lifePercentFromSecondWave", 100), dungeons, beside)
                                { Owns = owns, Rows = rows };

                        // One content tree for every client: La Source's rows (client 3.8) name
                        // dungeons a 3.6 catalogue does not have, and no room of it fights in them.
                        if (DungeonManager.IsLoaded)
                        {
                            var absent = dungeons.Where(d => !DungeonManager.All.ContainsKey(d)).OrderBy(d => d).ToList();
                            if (absent.Count > 0)
                                Console.WriteLine($"[Content] {AuthoredFile}: {absent.Count} row(s) for dungeons this client's " +
                                                  $"catalogue does not have, which never fight here: {string.Join(", ", absent)}.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
                }
                _rules = rules;
            }
        }

        /// <summary>A row's own waves: «waves» [{ turns, monsters [id...] }].</summary>
        private static Own? OwnOf(JsonElement row)
        {
            if (!row.TryGetProperty("waves", out var list) || list.ValueKind != JsonValueKind.Array) return null;
            var waves = new List<(int, IReadOnlyList<int>)>();
            foreach (var wave in list.EnumerateArray())
            {
                if (wave.ValueKind != JsonValueKind.Object || !wave.TryGetProperty("monsters", out var who)
                    || who.ValueKind != JsonValueKind.Array) continue;
                var monsters = who.EnumerateArray().Where(m => m.TryGetInt32(out int v) && v > 0)
                                  .Select(m => m.GetInt32()).ToList();
                if (monsters.Count > 0) waves.Add((Int(wave, "turns", 5), monsters));
            }
            return waves.Count == 0 ? null : new Own(waves);
        }

        /// <summary>
        /// What a row writes over the rules (<see cref="Row"/>): «waveCount», «everyTurns»,
        /// «waveSizes» [count by fighters...], «lifePercentFromSecondWave» and «bossInWave». A
        /// value that is not a positive number (a wave size of 1 to 8, a boss wave from the
        /// second) is left to the rules. Null for a row that writes none of them.
        /// </summary>
        private static Row? RowOf(JsonElement row)
        {
            int? Positive(string name)
                => row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
                   && value.TryGetInt32(out int n) && n > 0 ? n : null;

            IReadOnlyList<int>? sizes = null;
            if (row.TryGetProperty("waveSizes", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                var counts = list.EnumerateArray()
                                 .Select(c => c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out int n) ? n : 0).ToList();
                if (counts.Count > 0 && counts.All(n => n is > 0 and <= MobSpawnManager.DungeonGroupSize)) sizes = counts;
            }
            int boss = Positive("bossInWave") is int wave && wave >= 2 ? wave : 0;
            var its = new Row(Positive("waveCount"), Positive("everyTurns"), sizes, Positive("lifePercentFromSecondWave"), boss);
            return its == new Row(null, null, null, null, 0) ? null : its;
        }

        private static int Int(JsonElement root, string name, int otherwise)
            => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : otherwise;
    }
}
