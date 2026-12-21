using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The grinder's other skill: breaking items into runes.
    /// </summary>
    /// <remarks>
    /// ─── How many runes ─────────────────────────────────────────────────────────────────────
    ///
    /// Every characteristic of the item gives runes of its own base rune -- the smallest one of
    /// that characteristic: Fu for strength, Vi (+5) for vitality, Ini (+10) for initiative:
    ///
    ///     runes = (3 · value · weight · item level / 200 + 1) · coefficient / weight of the rune
    ///
    /// and the fraction left is the chance of one more. It is the community's formula, and it
    /// holds on the seven lines of the grinder capture (Interactivos varios/"triturador-romper
    /// objetos"), each with the coefficient the server itself reported in kfp:
    ///
    ///     Amuleto campesino, level 20, 40.3%   initiative 64 -> 1.18 Ini   got 1
    ///                                          chance 11     -> 1.73 Sue   got 2
    ///                                          evasion 3     -> 0.46 Hui   got 0
    ///                                          water damage 2 -> 0.32      got 0
    ///     Capa de esponja,   level 20, 65.5%   chance 25     -> 5.57 Sue   got 6
    ///                                          agility 15    -> 3.60 Agi   got 3
    ///     Broche Heta,       level 28, 236%    wisdom 17     -> 17.6 Sa    got 18
    ///                                          intelligence 2 -> 4.34 Inte got 5
    ///
    /// Maluses, weapon damage and characteristics without a rune give nothing.
    ///
    /// ─── Focus ──────────────────────────────────────────────────────────────────────────────
    ///
    /// Focusing a characteristic turns the others into it: the focused line keeps its own
    /// weight and takes half of every other's, all of it given in runes of the focused
    /// characteristic, the others giving nothing. That is how players describe it on the official
    /// forum ("le poids des autres caractéristiques est pris en compte, à 50 %"); no capture
    /// focuses. An item without the focused characteristic breaks as if there were no focus.
    ///
    /// ─── The coefficient ────────────────────────────────────────────────────────────────────
    ///
    /// On the official servers it is per item and moves with how much the whole server breaks it,
    /// between 1% and 4000%, and an item nobody breaks keeps rising (the Broche Heta of the
    /// capture was at 236%). Nobody outside Ankama knows the rule, so this is this server's own:
    ///
    ///     - a template nobody has broken yet starts at 100% the first time it is asked for;
    ///     - every unit broken takes 1% of what it has, never below 1%;
    ///     - below 100% it grows back 3 points an hour;
    ///     - from 100% on it keeps growing 1 point an hour (24 a day), up to 4000%: an item left
    ///       alone at 100% reaches the capture's 236% in under six days.
    ///
    /// Each template's coefficient and the time it was last set are kept in world.db
    /// (BreakingCoefficients), written whenever they change; the growth since then is worked out
    /// on every read, so time keeps passing while the server is down.
    /// </remarks>
    public static class Breaking
    {
        /// <summary>"Romper objetos", the grinder's second skill.</summary>
        public const int Skill = 181;

        /// <summary>100%: where a template starts, and where recovery turns into growth.</summary>
        public const double FullCoefficient = 1.0;

        /// <summary>1%: the floor breaking never goes under.</summary>
        public const double LeastCoefficient = 0.01;

        /// <summary>4000%: the ceiling growth never goes over.</summary>
        public const double MostCoefficient = 40.0;

        /// <summary>What a unit broken takes off its template's coefficient, as a share of it.</summary>
        public const double DropPerUnit = 0.01;

        /// <summary>What the coefficient grows back each hour while it is under full (3 points).</summary>
        public const double RecoveryPerHour = 0.03;

        /// <summary>What the coefficient keeps growing each hour from full on (1 point, 24 a day).</summary>
        public const double GrowthPerHour = 0.01;

        /// <summary>A template's coefficient as it was last set, and when.</summary>
        private sealed class Coefficient
        {
            public double Value;
            public DateTime At;
            public Coefficient(double value, DateTime at) { Value = value; At = at; }
        }

        private static readonly ConcurrentDictionary<int, Coefficient> _coefficients = new ConcurrentDictionary<int, Coefficient>();
        private static readonly object _loading = new object();
        private static bool _tableReady;
        private static Dictionary<int, Forgemagic.Rune>? _baseRunes;
        private static readonly object _lock = new object();

        /// <summary>
        /// Where a coefficient set to <paramref name="value"/> stands <paramref name="hours"/>
        /// later: 3 points an hour up to full, then 1 point an hour up to the ceiling. Adding the
        /// hours in one go or in pieces gives the same value.
        /// </summary>
        public static double Advance(double value, double hours)
        {
            if (hours <= 0) return value;
            if (value < FullCoefficient)
            {
                double toFull = (FullCoefficient - value) / RecoveryPerHour;
                if (hours <= toFull) return value + hours * RecoveryPerHour;
                hours -= toFull;
                value = FullCoefficient;
            }
            return Math.Min(MostCoefficient, value + hours * GrowthPerHour);
        }

        /// <summary>The coefficient an item template breaks at right now.</summary>
        public static double CoefficientOf(int gid, DateTime? now = null)
        {
            var when = now ?? DateTime.UtcNow;
            var c = Load(gid, when);
            lock (c) return Advance(c.Value, (when - c.At).TotalHours);
        }

        /// <summary>Some units of a template have just been broken.</summary>
        public static void Broke(int gid, int units, DateTime? now = null)
        {
            if (units <= 0) return;
            var when = now ?? DateTime.UtcNow;
            var c = Load(gid, when);
            lock (c)
            {
                double current = Advance(c.Value, (when - c.At).TotalHours);
                c.Value = Math.Max(LeastCoefficient, current * Math.Pow(1 - DropPerUnit, units));
                c.At = when > c.At ? when : c.At;
                Store(gid, c.Value, c.At, replace: true);
            }
        }

        /// <summary>
        /// A template's coefficient from memory or, the first time since the start, from world.db.
        /// Without a row it is full from <paramref name="now"/>, and that row is written at once so
        /// a restart does not move the start.
        /// </summary>
        private static Coefficient Load(int gid, DateTime now)
        {
            if (_coefficients.TryGetValue(gid, out var known)) return known;
            lock (_loading)
            {
                if (_coefficients.TryGetValue(gid, out known)) return known;
                var c = Read(gid);
                if (c == null)
                {
                    c = new Coefficient(FullCoefficient, now);
                    Store(gid, c.Value, c.At, replace: false);
                }
                _coefficients[gid] = c;
                return c;
            }
        }

        private static Coefficient? Read(int gid)
        {
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Coefficient, UpdatedAt FROM BreakingCoefficients WHERE Template = $gid;";
                command.Parameters.AddWithValue("$gid", gid);
                using var reader = command.ExecuteReader();
                if (!reader.Read()) return null;
                var at = DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                double value = Math.Clamp(reader.GetDouble(0), LeastCoefficient, MostCoefficient);
                return new Coefficient(value, at.ToUniversalTime());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Breaking] Could not read the coefficient of {gid}: {ex.Message}");
                return null;
            }
        }

        /// <summary>Writes a template's coefficient; <paramref name="replace"/> false only adds a missing row.</summary>
        private static void Store(int gid, double value, DateTime at, bool replace)
        {
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = (replace ? "INSERT OR REPLACE" : "INSERT OR IGNORE") +
                                      " INTO BreakingCoefficients (Template, Coefficient, UpdatedAt) VALUES ($gid, $value, $at);";
                command.Parameters.AddWithValue("$gid", gid);
                command.Parameters.AddWithValue("$value", value);
                command.Parameters.AddWithValue("$at", at.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Breaking] Could not store the coefficient of {gid}: {ex.Message}");
            }
        }

        /// <summary>A connection to world.db, with the table made the first time.</summary>
        private static SqliteConnection Open()
        {
            var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            if (_tableReady) return connection;
            using var create = connection.CreateCommand();
            create.CommandText = "CREATE TABLE IF NOT EXISTS BreakingCoefficients (" +
                                 "Template INTEGER PRIMARY KEY, Coefficient REAL NOT NULL, UpdatedAt TEXT NOT NULL);";
            create.ExecuteNonQuery();
            _tableReady = true;
            return connection;
        }

        /// <summary>For tests: forget every coefficient held in memory, as a restart would.</summary>
        internal static void Forget() => _coefficients.Clear();

        /// <summary>For tests: drop a template's coefficient from memory and from world.db.</summary>
        internal static void Erase(int gid)
        {
            _coefficients.TryRemove(gid, out _);
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM BreakingCoefficients WHERE Template = $gid;";
                command.Parameters.AddWithValue("$gid", gid);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Breaking] Could not erase the coefficient of {gid}: {ex.Message}");
            }
        }

        /// <summary>For tests: the base runes declared by hand.</summary>
        internal static void Declare(params Forgemagic.Rune[] runes)
        {
            lock (_lock) _baseRunes = runes.ToDictionary(r => r.Effect);
        }

        /// <summary>The smallest rune of a characteristic: the one breaking gives.</summary>
        public static Forgemagic.Rune? BaseRuneOf(int effect)
        {
            var runes = BaseRunes();
            return runes.TryGetValue(effect, out var rune) ? rune : null;
        }

        private static Dictionary<int, Forgemagic.Rune> BaseRunes()
        {
            lock (_lock)
            {
                if (_baseRunes != null) return _baseRunes;
                var found = new Dictionary<int, Forgemagic.Rune>();
                try
                {
                    using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT Id FROM ItemTemplates WHERE Type = $type;";
                    command.Parameters.AddWithValue("$type", Forgemagic.RuneType);
                    var ids = new List<int>();
                    using (var reader = command.ExecuteReader())
                        while (reader.Read()) ids.Add(reader.GetInt32(0));

                    foreach (int gid in ids)
                    {
                        var rune = Forgemagic.RuneOf(gid);
                        if (rune == null) continue;
                        var r = rune.Value;
                        if (!found.TryGetValue(r.Effect, out var had) || r.Points < had.Points) found[r.Effect] = r;
                    }
                    Console.WriteLine($"[Breaking] {found.Count} characteristics with a base rune.");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Breaking] Could not read the runes: {ex.Message}");
                }
                _baseRunes = found;
                return found;
            }
        }

        /// <summary>
        /// The runes one unit of an item gives at a coefficient: rune template -> how many. The
        /// fraction of each line is rolled for one more.
        /// </summary>
        public static Dictionary<int, int> Yield(int level, IEnumerable<Equipment.ItemEffect> effects,
                                                 double coefficient, Random dice, int focus = 0)
        {
            // What each line weighs once broken, and the rune it turns into.
            var lines = new List<(int Effect, double Weight, Forgemagic.Rune Rune)>();
            foreach (var line in effects)
            {
                if (line.Effect <= 0 || line.Text != null || line.DiceNum != 0 || line.DiceSide != 0 || line.Value <= 0)
                    continue;
                var info = Forgemagic.InfoOf(line.Effect);
                if (info.Weight <= 0 || info.IsMalus || info.IsWeaponDamage) continue;
                var rune = BaseRuneOf(line.Effect);
                if (rune == null || rune.Value.Weight <= 0) continue;
                lines.Add((line.Effect, (3.0 * line.Value * info.Weight * level / 200 + 1) * coefficient, rune.Value));
            }

            if (focus != 0 && lines.Any(l => l.Effect == focus))
            {
                var focused = lines.First(l => l.Effect == focus);
                double weight = lines.Sum(l => l.Effect == focus ? l.Weight : l.Weight * FocusShare);
                lines = new List<(int, double, Forgemagic.Rune)> { (focus, weight, focused.Rune) };
            }

            var runes = new Dictionary<int, int>();
            foreach (var (_, weight, rune) in lines)
            {
                double count = weight / rune.Weight;
                int whole = (int)Math.Floor(count);
                if (dice.NextDouble() < count - whole) whole++;
                if (whole <= 0) continue;
                runes[rune.Gid] = (runes.TryGetValue(rune.Gid, out int had) ? had : 0) + whole;
            }
            return runes;
        }

        /// <summary>What a focused breaking keeps of every other characteristic.</summary>
        public const double FocusShare = 0.5;

        /// <summary>Whether an item gives anything at all: a characteristic with a rune of its own.</summary>
        public static bool Breakable(IEnumerable<Equipment.ItemEffect> effects)
            => effects.Any(e => e.Effect > 0 && e.Text == null && e.Value > 0 && Forgemagic.InfoOf(e.Effect).Weight > 0
                                && !Forgemagic.InfoOf(e.Effect).IsWeaponDamage && BaseRuneOf(e.Effect) != null);
    }
}
