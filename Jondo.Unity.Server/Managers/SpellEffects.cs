using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Jondo.Unity.World.Combat;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// An entry of a spell's EffectsJson, just as it comes, uninterpreted.
    ///
    /// The emulator already read this JSON, but kept only three things —the damage, the push and the
    /// characteristics— and threw the rest away: the trigger, the target mask and the
    /// effect's identifier. Without those three nothing of what the dofus and the
    /// boosts do can be done, so the whole entry is kept here.
    /// </summary>
    public sealed class SpellEffect
    {
        public int EffectId { get; init; }

        /// <summary>A copy of the row, for changing what firing or arming it reads -- its delay, its mask.</summary>
        internal SpellEffect Copia() => (SpellEffect)MemberwiseClone();

        /// <summary>
        /// The same row under another effect number, everything else kept: a share of a blow
        /// goes out as the one of its family in the blow's element (1223 as 1227).
        /// </summary>
        internal SpellEffect ComoEfecto(int effectId) => ComoEfecto(effectId, DiceNum, DiceSide, Value);

        /// <summary>The same row under another effect number and with numbers of its own.</summary>
        internal SpellEffect ComoEfecto(int effectId, int diceNum, int diceSide, int value) => new SpellEffect
        {
            EffectId = effectId,
            EffectUid = EffectUid,
            Value = value,
            DiceNum = diceNum,
            DiceSide = diceSide,
            Duration = Duration,
            TriggerDuration = TriggerDuration,
            Delay = Delay,
            Element = Element,
            Dispellable = Dispellable,
            Triggers = Triggers,
            TargetMask = TargetMask,
            CeldasFijas = CeldasFijas,
            RelativeOffsets = RelativeOffsets,
            RelativeWrittenFor = RelativeWrittenFor,
            Forma = Forma,
            Tamano = Tamano,
            TamanoMinimo = TamanoMinimo,
            ParaEnElObjetivo = ParaEnElObjetivo,
            SoloEnLineaDeVista = SoloEnLineaDeVista,
            DireccionForzada = DireccionForzada,
            DireccionFija = DireccionFija,
            PasoDeCaida = PasoDeCaida,
            TopeDeCaida = TopeDeCaida,
            MaxStack = MaxStack,
            Probabilidad = Probabilidad,
            Sorteo = Sorteo,
            Flags = Flags,
        };
        public int EffectUid { get; init; }
        public int Value { get; init; }
        public int DiceNum { get; init; }
        public int DiceSide { get; init; }
        public int Duration { get; init; }

        /// <summary>
        /// How many rounds a row waiting on a trigger stays on its bearer when it has no duration
        /// of its own (<c>effectTriggerDuration</c>): Blakjak's "curas recibidas" under H is
        /// "duration 0, trigger duration 2", and its capture's row cast in round 5 drops in 7.
        /// </summary>
        public int TriggerDuration { get; init; }

        /// <summary>
        /// The DELAY in turns: the effect does not start on casting, but that many rounds later.
        ///
        /// This catalogue key was not read anywhere in the emulator, and that is why the Flecha
        /// Castigadora was broken: its delayed effects were applied on the spot and dropped on the
        /// next round, so since the spell can only be cast once per turn, the
        /// bonus was born and died within the same turn and was of absolutely no use.
        ///
        /// Measured against spells whose text says so: Precipitación carries delay 1 —«en el turno
        /// siguiente»— and Palabra Secreta delay 2 —«dentro de 2 turnos»—.
        /// </summary>
        public int Delay { get; set; }

        public int Element { get; init; }

        /// <summary>Whether it can be dispelled. It goes to the client minus one, which is how it was measured.</summary>
        public int Dispellable { get; init; }

        /// <summary>When it fires: "I" on the spot, "TB" at the start of the turn, "TE" at its end,
        /// "DBE" when he is hit... An effect can bring several separated by bars.</summary>
        public string Triggers { get; init; } = "I";

        /// <summary>Who it goes to: "C" the caster, "a"/"A" the opponents, and with "e519" or
        /// "E519" attached, only if he does NOT have or DOES have that state.</summary>
        public string TargetMask { get; set; } = "";

        /// <summary>The cells a ';' zone names, map cells; empty for every other shape.</summary>
        public IReadOnlyList<int> CeldasFijas { get; init; } = Array.Empty<int>();

        /// <summary>
        /// The (dx, dy) pairs of a relative zone ('c', <see cref="Jondo.Unity.World.Maps.Zone.Relative"/>),
        /// flat as its <c>cellIds</c> carry them; empty for every other shape.
        /// </summary>
        public IReadOnlyList<int> RelativeOffsets { get; init; } = Array.Empty<int>();

        /// <summary>
        /// The way a relative zone is written for, its raw <c>forcedDirection</c> (-1 for none):
        /// cast another way it turns (<see cref="Jondo.Unity.World.Maps.Zone.RelativeCells"/>).
        /// </summary>
        public int RelativeWrittenFor { get; init; } = -1;

        /// <summary>
        /// The SHAPE of the zone, which is a letter stored as its code: 'P' a point, 'C' a
        /// circle, 'X' a cross, 'L' a line... and <see cref="Tamano"/> is its radius or its length.
        ///
        /// Without this, a zone spell only touched whoever was right on the targeted cell:
        /// Ojo de Topo showed the preview over the two pious and then did nothing
        /// to the second.
        /// </summary>
        public int Forma { get; init; } = 'P';
        public int Tamano { get; init; } = 1;

        /// <summary>
        /// The zone's inner edge (<c>param2</c>): cells nearer than this to the centre are left
        /// out. Patada's three rings are X3/3, X2/2 and X1/1 -- the push grows as the ring
        /// shrinks -- and Imantación's X6/1 is a cross without its centre, which is where the
        /// bomb it is cast on stands and "no afecta al lanzador". See Zone.Casillas.
        /// </summary>
        public int TamanoMinimo { get; init; }

        /// <summary>Whether the zone is cut on reaching the target, for lines.</summary>
        public bool ParaEnElObjetivo { get; init; }

        /// <summary>
        /// Its zone reaches only who is in sight of its centre (zoneDescr.onlyAffectIfInSightLine):
        /// the Princesa Maldita's Aura, "tous les personnages en ligne de vue" (DPLN).
        /// </summary>
        public bool SoloEnLineaDeVista { get; init; }

        /// <summary>
        /// Its zone does not take somebody carried (zoneDescr.includeCarried at 0). The Pandawa's throws
        /// strike the one thrown with a row of his own ("98 on A,K") and the zone around with another
        /// ("98 on A, X1") that has this off: «pandawa-pandikulacion» hits him once, not twice.
        /// </summary>
        public bool LeavesTheCarriedOut { get; init; }

        /// <summary>
        /// The line does not follow the cast (zoneDescr.forcedDirection): an L or a '/' set so runs
        /// every way from its centre, the four straight rays or the four diagonal ones. The data
        /// keeps only the flag, and its users are all "who stands in line, or in diagonal, with
        /// it": the Champion of the Crimson Dawn's chronomorphs, hit with one element, take the
        /// invulnerability off those in line with them, and with another off those in diagonal
        /// («alignés» / «en diagonale», Dofus pour les noobs).
        /// </summary>
        public bool DireccionForzada { get; init; }

        /// <summary>
        /// The one way a forced line runs, numbered as <see cref="Jondo.Unity.World.Maps.Zone.Direcciones"/>,
        /// or -1 when it runs every way. The data keeps no direction (the client stores the zone's
        /// direction as "is not -1" and nothing more), but a level that writes the same forced line
        /// four or eight times means one per way: four summons of one creature around the caster,
        /// four pushes, eight sides of a glyph each behind its own state. Four of one shape take
        /// its four ways in order (the L the straight ones 1, 3, 5, 7, the '/' the diagonal ones
        /// 0, 2, 4, 6); eight take all eight in order, as Sumowa's eight sides (18793/18794),
        /// each of which takes his resistance down once. A line written fewer times, as the
        /// Crimson Dawn's chronomorphs' single ones, still runs every way.
        /// </summary>
        public int DireccionFija { get; internal set; } = -1;

        /// <summary>
        /// How much damage it loses for each cell one is away from the zone's centre, as a
        /// percentage, and how many cells at most are counted.
        ///
        /// It comes from the <c>zoneDescr</c> and goes PER SPELL: sixteen of the Cra's zone effects
        /// carry ten per cent with a cap of four steps, and another seven carry zero, that is
        /// they hit the same across their whole reach —Diamantes Destructores is one of those—.
        /// </summary>
        public int PasoDeCaida { get; init; }
        public int TopeDeCaida { get; init; }

        /// <summary>
        /// Maximum number of identical rows the spell level allows to coexist: minus one is no cap,
        /// zero and one refresh, a larger value is a real stack limit. A monster spell's zero is
        /// read as minus one when loaded.
        /// </summary>
        public int MaxStack { get; init; }

        /// <summary>
        /// The probability of this effect coming up, as a percentage, and the draw it
        /// belongs to.
        ///
        /// It is what makes Invocación de Arakna bring out an ordinary Arakna eighty per
        /// cent of the time and a greater Arakna twenty: they are TWO 181 effects, one with
        /// template 246 and a random of 80, and another with 2630 and a random of 20. Without looking at this
        /// both came out at once.
        /// </summary>
        public double Probabilidad { get; init; }
        public int Sorteo { get; init; }

        /// <summary>
        /// The client's <c>EffectInstanceFlags</c> of the row: 1 visible in the tooltip, 2 in
        /// the buff panel, 4 in the fight log, 8 on the terrain, 16 for the client only.
        /// </summary>
        public int Flags { get; init; }

        /// <summary>The bit of <see cref="Flags"/> that marks a row the server never runs.</summary>
        public const int ForClientOnlyFlag = 16;

        /// <summary>
        /// A row that is the SHEET'S COPY of something the spell really does elsewhere, and
        /// that the server never runs.
        /// </summary>
        /// <remarks>
        /// The client's enum names the bit ForClientOnly, and the catalogue is written on it:
        /// Furor carries a "+20 de daños básicos" with the bit next to a 1160 that casts 28604,
        /// where the real +20 lives; Vitalidad its two "+N% vitalidad" next to the 1160s that
        /// cast 25215; Manticolmillo its "+15 huida" next to the 1160 that casts 24012 on each
        /// enemy; Virtud its shield and its "-50 potencia" next to 29723. In the Furor capture
        /// the rows that go out are 28604's alone -- the state, the +20, the hooked 1160 --
        /// and never 13156's; in the Vitalidad capture only 25215's +230; in the Virtud
        /// capture only 29723's. Run, the copy doubled every one of them: Furor gave +60.
        /// Remisión's push "under DM" is the same thing, which is what the engine had already
        /// read off its capture case by case.
        /// </remarks>
        public bool ForClientOnly => (Flags & ForClientOnlyFlag) != 0;

        /// <summary>
        /// The triggers one blow has already set off on the fighter now answering it. A blow
        /// sets off several at once -- damage (D), then melee damage (DCAC), the element's, a
        /// spell's -- and a row that waits on more than one of them is still ONE reaction to
        /// that blow: the Proto-Noxine's "1017 under D|DCAC" went off twice on a melee hit,
        /// took 2 % of the attacker's vitality twice and teleported him past the bomb and back.
        /// Set by FightHandler.DispararLosDelGolpeAsync for the blow it is going through.
        /// </summary>
        public static readonly System.Threading.AsyncLocal<HashSet<string>> AlreadyFiredByTheBlow = new();

        /// <summary>
        /// Whether this row goes off on <paramref name="disparador"/>: it is one of its triggers,
        /// and the blow being answered has not already set the row off through another of them.
        /// </summary>
        public bool RespondeA(string disparador)
        {
            var ya = AlreadyFiredByTheBlow.Value;
            bool toca = false;
            foreach (var d in Disparadores())
            {
                if (string.Equals(d, disparador, StringComparison.OrdinalIgnoreCase)
                    || SpellHalos.AnswersTheCounter(d, disparador)
                    || IsLifeChangedByAHeal(d, disparador)) toca = true;
                else if (ya != null && ya.Contains(d)) return false;
            }
            return toca;
        }

        /// <summary>
        /// A heal is a change of life points too, and ONE event: the rows on LPU go off with those
        /// on H, in the order they were laid. The horsemen's fight needs that order: 21090 (LPU)
        /// counts the heal made next to Corruption before 15381 (H|LPU) pushes her a cell away.
        /// </summary>
        private static bool IsLifeChangedByAHeal(string trigger, string fired)
            => string.Equals(trigger, EffectEngine.LifePointsChanged, StringComparison.OrdinalIgnoreCase)
               && string.Equals(fired, EffectEngine.AlSerCurado, StringComparison.OrdinalIgnoreCase);

        public IEnumerable<string> Disparadores()
        {
            if (string.IsNullOrEmpty(Triggers)) { yield return "I"; yield break; }
            foreach (var t in Triggers.Split('|'))
            {
                string limpio = t.Trim();
                if (limpio.Length > 0) yield return limpio;
            }
        }
    }

    /// <summary>
    /// A spell's effects, at one grade, read from SpellLevels.
    ///
    /// It is cached by (spell, grade) because during a fight they are asked for many times and the table does not
    /// change while the server is up.
    /// </summary>
    public static class SpellEffects
    {
        private static readonly Dictionary<(int, int), List<SpellEffect>> _cache
            = new Dictionary<(int, int), List<SpellEffect>>();

        private static readonly Dictionary<(int, int), List<SpellEffect>> _criticos
            = new Dictionary<(int, int), List<SpellEffect>>();

        private static readonly object _candado = new object();

        /// <summary>A critical effect's uid -> the uid of the same effect in the normal list.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, int> _normalDelCritico = new();

        /// <summary>
        /// The uid a row piles up under: a critical effect's, its normal twin's. The critical
        /// list carries its own uids (Lanzamiento de Pala's -4 range is 211001, critical 211002),
        /// and a maxStack of one let a critical row live beside the normal one -- two of a spell
        /// that holds one.
        /// </summary>
        public static int StackUidOf(int effectUid) => _normalDelCritico.TryGetValue(effectUid, out int normal) ? normal : effectUid;

        static SpellEffects()
        {
            Jondo.Unity.World.Fights.Buffs.UidDeLaPila = StackUidOf;
            Jondo.Unity.World.Fights.Buffs.CapOfOneOnEveryGrade = CapsOneOnEveryGrade;
            Jondo.Unity.World.Fights.Buffs.DispellableOfItsRow = row => DispellableOf(row.HechizoOrigen, row.NivelOrigen, row.EffectUid);
            Jondo.Unity.World.Fights.Buffs.HookOutlivesItsCaster = hook =>
                hook.Filas is { Count: > 0 } rows
                && rows.All(uid => DispellableOf(hook.Hechizo, hook.Grado, uid) >= Jondo.Unity.World.Fights.Buffs.DispellableByStrongDispelOnly);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int Spell, int Effect), bool> _capOfOne = new();

        /// <summary>
        /// Whether every grade of a spell has a maxStack of exactly one and puts at most one row of
        /// an effect, all for the same time: the steps of one ladder, as Julith's 11971. Read once
        /// per spell and effect from SpellLevels.
        /// </summary>
        public static bool CapsOneOnEveryGrade(int spell, int effect)
            => spell > 0 && _capOfOne.GetOrAdd((spell, effect), key =>
            {
                try
                {
                    using var conexion = new SqliteConnection(DatabaseManager.WorldConnectionString);
                    conexion.Open();
                    var orden = conexion.CreateCommand();
                    orden.CommandText = "SELECT Grade, MaxStack FROM SpellLevels WHERE SpellId = $id;";
                    orden.Parameters.AddWithValue("$id", key.Spell);
                    var grades = new List<int>();
                    using (var lector = orden.ExecuteReader())
                        while (lector.Read())
                        {
                            if (lector.IsDBNull(1) || lector.GetInt64(1) != 1) return false;
                            grades.Add(lector.GetInt32(0));
                        }
                    var steps = new List<SpellEffect>();
                    foreach (int grade in grades)
                    {
                        var rows = De(key.Spell, grade).Where(e => e.EffectId == key.Effect).ToList();
                        if (rows.Count > 1) return false;
                        steps.AddRange(rows);
                    }
                    return steps.Count > 0 && steps.All(e => e.Duration == steps[0].Duration);
                }
                catch (Exception) { return false; }
            });

        /// <summary>
        /// The "dispellable" of a spell's row by its effect uid, in the normal list or the critical
        /// one, or zero when the spell has no such row -- an effect of the engine's own, a weapon
        /// line. Every one of the catalogue's 127,300 rows has a uid of its own, so the spell, the
        /// grade and the uid name one row.
        /// </summary>
        public static int DispellableOf(int spell, int grade, int effectUid)
        {
            if (spell == 0 || effectUid == 0) return 0;
            foreach (var row in De(spell, grade))
                if (row.EffectUid == effectUid) return row.Dispellable;
            foreach (var row in Criticos(spell, grade))
                if (row.EffectUid == effectUid) return row.Dispellable;
            return 0;
        }

        /// <summary>
        /// Rows written in the content for a spell whose client rows do not do what its text says
        /// (content/fights/idol_rules.json): the quest idols' spells carry only the marker 666, and
        /// their descriptions are the fight's rules. Read before the database for that spell and grade.
        /// </summary>
        private static readonly Dictionary<(int, int), string> _written = new();

        /// <summary>
        /// Spell rows from outside the world database: another game version's spells, under ids of their
        /// own, read in place of the database's for the spells they claim.
        /// </summary>
        public interface IRowSource
        {
            /// <summary>A grade's rows, written as the EffectsJson and CriticalEffectsJson of SpellLevels.</summary>
            bool TryRead(int spell, int grade, out string effects, out string criticals, out int maxStack);

            /// <summary>Whether the spell is a class spell or reached from one (see <see cref="PlayerSpells"/>).</summary>
            bool IsPlayerSpell(int spell);
        }

        private static readonly List<IRowSource> _sources = new();

        /// <summary>Adds a source of rows, read before the world database.</summary>
        public static void AddSource(IRowSource source)
        {
            lock (_candado) if (!_sources.Contains(source)) _sources.Add(source);
        }

        /// <summary>Whether a source claims the spell as a class spell or one reached from it.</summary>
        internal static bool SourceHasPlayerSpell(int spell)
        {
            lock (_candado) return _sources.Any(source => source.IsPlayerSpell(spell));
        }

        /// <summary>Writes a spell grade's rows, as the EffectsJson of SpellLevels, over the client's.</summary>
        public static void Write(int spell, int grade, string effectsJson)
        {
            var key = (spell, Math.Max(1, grade));
            lock (_candado)
            {
                _written[key] = effectsJson;
                _cache.Remove(key);
                _criticos.Remove(key);
            }
        }

        /// <summary>Drops every written row, so the client's are read again (the content reload).</summary>
        public static void ForgetWritten()
        {
            lock (_candado)
            {
                foreach (var key in _written.Keys)
                {
                    _cache.Remove(key);
                    _criticos.Remove(key);
                }
                _written.Clear();
                _writtenThroughPrisons.Clear();
            }
        }

        /// <summary>The grades a test wrote as going through the prisons, beside the database's.</summary>
        private static readonly HashSet<(int, int)> _writtenThroughPrisons = new();

        /// <summary>The database's answer, per grade, once asked.</summary>
        private static readonly Dictionary<(int, int), bool> _throughPrisons = new();

        /// <summary>The world database last asked whether it has the column, and its answer.</summary>
        private static (string Database, bool Has)? _prisonColumn;

        /// <summary>Writes a spell grade as one that goes through the prisons, as its client level would say.</summary>
        public static void WriteGoesThroughPrisons(int spell, int grade)
        {
            lock (_candado) _writtenThroughPrisons.Add((spell, Math.Max(1, grade)));
        }

        /// <summary>
        /// Whether this world can tell the spells that go through a prison's walls: its SpellLevels
        /// has the client's ignorePrisonGlyph (client 3.8 on, AssetImport/catalogue.py), or a test
        /// wrote some. Without it no spell can be told, and the prisons' spell rule is not applied
        /// (FightPrisons.MayCast): the Titan's own machinery, which goes through them, would be stopped.
        /// </summary>
        public static bool KnowsWhoGoesThroughPrisons()
        {
            lock (_candado) if (_writtenThroughPrisons.Count > 0) return true;
            return HasPrisonColumn();
        }

        /// <summary>
        /// The client level's ignorePrisonGlyph: the spell is cast into and out of a prison, and its
        /// area reaches across its walls. 179 levels of client 3.8.2.5 carry it, none of them a
        /// class spell: the Titans' (Zuhul's square and its kill, 33376-33384, 33604), the Reina's.
        /// </summary>
        public static bool GoesThroughPrisons(int spell, int grade)
        {
            var key = (spell, Math.Max(1, grade));
            lock (_candado)
            {
                if (_writtenThroughPrisons.Contains(key)) return true;
                if (_throughPrisons.TryGetValue(key, out bool known)) return known;
            }
            bool goes = false;
            if (HasPrisonColumn())
            {
                try
                {
                    using var conexion = new SqliteConnection(DatabaseManager.WorldConnectionString);
                    conexion.Open();
                    var orden = conexion.CreateCommand();
                    orden.CommandText = "SELECT IgnorePrisonGlyph FROM SpellLevels WHERE SpellId = $id AND Grade = $g LIMIT 1;";
                    orden.Parameters.AddWithValue("$id", key.Item1);
                    orden.Parameters.AddWithValue("$g", key.Item2);
                    goes = orden.ExecuteScalar() is long value && value != 0;
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Effects] Could not read whether spell {spell} grade {grade} goes through prisons: {ex.Message}");
                }
            }
            lock (_candado) _throughPrisons[key] = goes;
            return goes;
        }

        private static bool HasPrisonColumn()
        {
            string database = DatabaseManager.WorldConnectionString;
            lock (_candado)
                if (_prisonColumn is { } known && known.Database == database) return known.Has;
            bool has = false;
            try
            {
                using var conexion = new SqliteConnection(database);
                conexion.Open();
                var orden = conexion.CreateCommand();
                orden.CommandText = "PRAGMA table_info(SpellLevels);";
                using var lector = orden.ExecuteReader();
                while (lector.Read())
                    if (string.Equals(lector.GetString(1), "IgnorePrisonGlyph", StringComparison.OrdinalIgnoreCase)) has = true;
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Effects] Could not read the SpellLevels columns: {ex.Message}");
            }
            lock (_candado)
            {
                if (_prisonColumn is not { } before || before.Database != database) _throughPrisons.Clear();
                _prisonColumn = (database, has);
            }
            return has;
        }

        public static IReadOnlyList<SpellEffect> De(int hechizo, int grado)
            => Leer(hechizo, grado).Normales;

        public static IReadOnlyList<SpellEffect> Criticos(int hechizo, int grado)
            => Leer(hechizo, grado).Criticos;

        /// <summary>
        /// The Germildiou's death (19932, grade 2) puts "Bouillie bordelaise" (2385) on the Esprit de
        /// contagion, has the other germs take 2385 off (19933) and takes his invulnerability from
        /// whoever carries it (19934). Played down the list, each death wiped the state it had just
        /// put and none ever found it, so he could not be hurt at all. «Si un autre Germildiou est
        /// éliminé alors que l'Esprit de Contagion possède l'état Bouillie Bordelaise, il devient
        /// vulnérable pour 2 tours» (Dofus pour les noobs): a death judges the state the one before
        /// left, and its own goes on last. INFERRED from the guide, and kept to this spell: many
        /// others put a state for the very rows below to read.
        /// </summary>
        private static void JudgeTheStateBeforeIt(int spell, int grade, List<SpellEffect> rows)
        {
            const int GermsDeath = 19932, Slurry = 2385;
            if (spell != GermsDeath || grade != 2 || rows.Count != 3) return;
            if (rows[0].EffectId == EffectSupport.AddState && rows[0].Value == Slurry) rows.Reverse();
        }

        private static (List<SpellEffect> Normales, List<SpellEffect> Criticos)
            Leer(int hechizo, int grado)
        {
            var clave = (hechizo, Math.Max(1, grado));
            lock (_candado)
            {
                if (_cache.TryGetValue(clave, out var ya)) return (ya, _criticos[clave]);

                var normales = new List<SpellEffect>();
                var criticos = new List<SpellEffect>();
                if (_written.TryGetValue(clave, out string? written))
                {
                    Parsear(written, normales, -1);
                    _cache[clave] = normales;
                    _criticos[clave] = criticos;
                    return (normales, criticos);
                }
                foreach (var source in _sources)
                {
                    if (!source.TryRead(hechizo, clave.Item2, out string effects, out string criticals, out int stack)) continue;
                    Parsear(effects, normales, stack);
                    Parsear(criticals, criticos, stack);
                    JudgeTheStateBeforeIt(hechizo, clave.Item2, normales);
                    _cache[clave] = normales;
                    _criticos[clave] = criticos;
                    return (normales, criticos);
                }
                try
                {
                    using var conexion = new SqliteConnection(DatabaseManager.WorldConnectionString);
                    conexion.Open();

                    var orden = conexion.CreateCommand();
                    orden.CommandText =
                        "SELECT EffectsJson, CriticalEffectsJson, MaxStack FROM SpellLevels " +
                        "WHERE SpellId = $id AND Grade = $g LIMIT 1;";
                    orden.Parameters.AddWithValue("$id", hechizo);
                    orden.Parameters.AddWithValue("$g", clave.Item2);

                    using var lector = orden.ExecuteReader();
                    if (lector.Read())
                    {
                        int maxStack = lector.IsDBNull(2) ? -1 : lector.GetInt32(2);
                        // A monster spell's zero is no cap: the Otomai's Ark barrels (1080) start at
                        // 2 AP and cast 261, +1 AP for six turns, once a turn; the guides have them
                        // cast Rhum Fourbe (938, 4 AP) on their third turn, so its +1 piles up.
                        // Replaced, they stayed at 3 AP for good. The class spells keep the zero
                        // their captures were measured with.
                        if (maxStack == 0 && !PlayerSpells.Contains(hechizo)) maxStack = -1;
                        Parsear(lector.IsDBNull(0) ? "" : lector.GetString(0), normales, maxStack);
                        Parsear(lector.IsDBNull(1) ? "" : lector.GetString(1), criticos, maxStack);
                    }
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Effects] Could not read the ones of spell {hechizo} " +
                                     $"grade {grado}: {ex.Message}");
                }

                JudgeTheStateBeforeIt(hechizo, clave.Item2, normales);
                _cache[clave] = normales;
                _criticos[clave] = criticos;
                // Each critical row to its normal twin: the same place in the list, the same effect.
                for (int i = 0; i < Math.Min(normales.Count, criticos.Count); i++)
                    if (criticos[i].EffectId == normales[i].EffectId && criticos[i].EffectUid != 0 && normales[i].EffectUid != 0)
                        _normalDelCritico[criticos[i].EffectUid] = normales[i].EffectUid;
                return (normales, criticos);
            }
        }

        private static void Parsear(string json, List<SpellEffect> donde, int maxStack)
        {
            if (string.IsNullOrEmpty(json)) return;
            int inicio = donde.Count;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return;

                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    // The sheet's copies stay on the sheet: a row for the client only is not
                    // read into the list at all, so nothing downstream can run it by mistake.
                    int flags = Entero(e, "m_flags");
                    if ((flags & SpellEffect.ForClientOnlyFlag) != 0) continue;

                    int forma = 'P', tamano = 1, minimo = 0, paso = 0, tope = 0;
                    bool para = false, enLineaDeVista = false, forzada = false, withoutTheCarried = false;
                    var fijas = new List<int>();
                    IReadOnlyList<int> relativas = Array.Empty<int>();
                    int escritaPara = -1;
                    if (e.TryGetProperty("zoneDescr", out var z) && z.ValueKind == JsonValueKind.Object)
                    {
                        // The ';' zone names its cells outright, map cells: the summons a boss
                        // puts on fixed cells, its runes, its fixed-cell blows.
                        if (z.TryGetProperty("cellIds", out var celdas))
                        {
                            var lista = celdas.ValueKind == JsonValueKind.Object && celdas.TryGetProperty("Array", out var dentro)
                                ? dentro : celdas;
                            if (lista.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var c in lista.EnumerateArray())
                                    if (c.ValueKind == JsonValueKind.Number) fijas.Add(c.GetInt32());
                            }
                        }
                        int f = Entero(z, "shape");
                        if (f > 0) forma = f;
                        tamano = Entero(z, "param1");
                        minimo = Entero(z, "param2");
                        para = Entero(z, "isStopAtTarget") != 0;
                        enLineaDeVista = Entero(z, "onlyAffectIfInSightLine") != 0;
                        withoutTheCarried = z.TryGetProperty("includeCarried", out _) && Entero(z, "includeCarried") == 0;
                        forzada = Entero(z, "forcedDirection") > 0;
                        paso = Entero(z, "damageDecreaseStepPercent");
                        tope = Entero(z, "maxDamageDecreaseApplyCount");
                        // A relative zone's cellIds are (dx, dy) pairs, not cells: they must not
                        // read as a ';' zone's cells, and its raw forcedDirection is a way.
                        if (forma == Jondo.Unity.World.Maps.Zone.Relative)
                        {
                            relativas = fijas;
                            fijas = new List<int>();
                            escritaPara = z.TryGetProperty("forcedDirection", out var fd) && fd.TryGetInt32(out int way) ? way : -1;
                            forzada = false;
                        }
                    }

                    donde.Add(new SpellEffect
                    {
                        EffectId = Entero(e, "effectId"),
                        EffectUid = Entero(e, "effectUid"),
                        Value = Entero(e, "value"),
                        DiceNum = Entero(e, "diceNum"),
                        DiceSide = Entero(e, "diceSide"),
                        Duration = Entero(e, "duration"),
                        TriggerDuration = Entero(e, "effectTriggerDuration"),
                        Delay = Entero(e, "delay"),
                        Dispellable = Entero(e, "dispellable"),
                        Element = e.TryGetProperty("effectElement", out var el) && el.TryGetInt32(out int v) ? v : -1,
                        Triggers = Texto(e, "triggers", "I"),
                        TargetMask = Texto(e, "targetMask", ""),
                        CeldasFijas = fijas,
                        RelativeOffsets = relativas,
                        RelativeWrittenFor = escritaPara,
                        Forma = forma,
                        Tamano = tamano,
                        TamanoMinimo = minimo,
                        ParaEnElObjetivo = para,
                        SoloEnLineaDeVista = enLineaDeVista,
                        LeavesTheCarriedOut = withoutTheCarried,
                        DireccionForzada = forzada,
                        PasoDeCaida = paso,
                        TopeDeCaida = tope,
                        MaxStack = maxStack,
                        Probabilidad = e.TryGetProperty("random", out var rnd) &&
                                       rnd.TryGetDouble(out double p) ? p : 0,
                        Sorteo = Entero(e, "group"),
                        Flags = flags,
                    });
                }
                FijarDirecciones(donde, inicio);
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Effects] Unreadable effects JSON: {ex.Message}");
            }
        }

        /// <summary>
        /// Gives each forced line of a level written four or eight times its own way
        /// (<see cref="SpellEffect.DireccionFija"/>): the rows are grouped by effect and by shape,
        /// and the n-th of a group takes the n-th way.
        /// </summary>
        private static void FijarDirecciones(List<SpellEffect> donde, int inicio)
        {
            var grupos = new Dictionary<(int, int), List<SpellEffect>>();
            for (int i = inicio; i < donde.Count; i++)
            {
                var e = donde[i];
                if (!e.DireccionForzada) continue;
                if (e.Forma != Jondo.Unity.World.Maps.Zone.Linea && e.Forma != Jondo.Unity.World.Maps.Zone.DiagonalLine) continue;
                if (!grupos.TryGetValue((e.EffectId, e.Forma), out var g)) grupos[(e.EffectId, e.Forma)] = g = new List<SpellEffect>();
                g.Add(e);
            }
            foreach (var ((_, forma), g) in grupos)
            {
                if (g.Count == 8)
                    for (int n = 0; n < 8; n++) g[n].DireccionFija = n;
                else if (g.Count == 4)
                    for (int n = 0; n < 4; n++) g[n].DireccionFija = 2 * n + (forma == Jondo.Unity.World.Maps.Zone.Linea ? 1 : 0);
            }
            FixTheWaysLeft(donde, inicio);
        }

        /// <summary>
        /// The way of a forced line whose twin is not forced. The twin runs down and to the right, the way
        /// a line aimed at its own caster does; the flag says «another way», not which.
        ///
        ///   one and one, same mask    the line runs both ways from its centre: the violet glyph of the
        ///                             small wheels of «Ce qui sera» (11877), as the guide's picture has it.
        ///   three and one             the four ways, one each: the steps of 17175 and 28471, drawn by lot,
        ///                             and the one a small wheel takes when it is struck (11879), one way
        ///                             for each of its four colours. Which colour goes which way is
        ///                             INFERRED: in turn from the one that is not forced.
        ///                             Rows that name their caster only: the balls of «Quemadura
        ///                             celestial» (11664) take their way from the board's glyphs.
        /// </summary>
        private static void FixTheWaysLeft(List<SpellEffect> level, int start)
        {
            const int downRight = 1;
            foreach (var lines in level.Skip(start).Where(e => e.Forma == Jondo.Unity.World.Maps.Zone.Linea)
                                       .GroupBy(e => (e.EffectId, e.Tamano, e.DiceNum, e.DiceSide)).Select(g => g.ToList()))
            {
                int free = lines.FindIndex(e => !e.DireccionForzada);
                if (free < 0 || lines.Count(e => !e.DireccionForzada) != 1) continue;
                if (lines.Count == 2 && lines[0].TargetMask == lines[1].TargetMask)
                    lines[1 - free].DireccionFija = downRight + 4;
                else if (lines.Count == 4 && lines.All(e => e.TargetMask.Split(',').Contains("C")))
                    for (int n = 0; n < 4; n++) lines[n].DireccionFija = downRight + 2 * ((n - free + 4) % 4);
            }
        }

        private static int Entero(JsonElement e, string nombre)
            => e.TryGetProperty(nombre, out var v) && v.TryGetInt32(out int n) ? n : 0;

        private static string Texto(JsonElement e, string nombre, string porDefecto)
            => e.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String
                ? (v.GetString() ?? porDefecto)
                : porDefecto;

        /// <summary>
        /// The grade a character has unlocked of a spell, and that row's identifier.
        /// It comes from SpellLevels by MinPlayerLevel, which is where the client itself takes it from.
        /// </summary>
        public static (int Grado, int NivelId, int Coste) GradoDe(int hechizo, int nivelDelPersonaje)
        {
            try
            {
                using var conexion = new SqliteConnection(DatabaseManager.WorldConnectionString);
                conexion.Open();
                var orden = conexion.CreateCommand();
                orden.CommandText = "SELECT Grade, Id, APCost FROM SpellLevels WHERE SpellId = $id " +
                                    "AND MinPlayerLevel <= $lvl ORDER BY Grade DESC LIMIT 1;";
                orden.Parameters.AddWithValue("$id", hechizo);
                orden.Parameters.AddWithValue("$lvl", Math.Max(1, nivelDelPersonaje));
                using var lector = orden.ExecuteReader();
                if (lector.Read())
                {
                    return ((int)lector.GetInt64(0), (int)lector.GetInt64(1), (int)lector.GetInt64(2));
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Effects] Could not look up the grade of spell {hechizo}: {ex.Message}");
            }
            return (1, 0, 0);
        }

        /// <summary>
        /// The attitudes the equipped items give away: each one's 1175 effect carries in its
        /// <c>diceNum</c> the spell it gives. From there come those of the six dofus and those of the
        /// trophies, and with them the Ochre's rule —"at the start of each turn, an AP if you have not been
        /// hit"— without writing a single line about the Ochre.
        /// </summary>
        public const int EfectoQueRegalaHechizo = 1175;

        /// <summary>The slots that are real equipment; from 63 onwards it is the bag.</summary>
        private const int UltimaCasillaDeEquipo = 62;

        public static List<int> ActitudesDelEquipo(long personaje)
        {
            var items = new List<(int Position, int Template, IReadOnlyList<Equipment.ItemEffect> Effects)>();
            try
            {
                using var conexion = new SqliteConnection(DatabaseManager.WorldConnectionString);
                conexion.Open();
                var orden = conexion.CreateCommand();
                orden.CommandText = "SELECT Position, Gid, Effects FROM CharacterItems WHERE CharacterId = $id " +
                                    "AND Position >= 0 AND Position <= $ultima;";
                orden.Parameters.AddWithValue("$id", personaje);
                orden.Parameters.AddWithValue("$ultima", UltimaCasillaDeEquipo);

                using var lector = orden.ExecuteReader();
                while (lector.Read())
                {
                    // The raw effect is needed and not the inventory summary: the spell the item
                    // gives away travels in the DIE, not in the value.
                    items.Add((lector.GetInt32(0), lector.GetInt32(1),
                               Equipment.ParseEffects(lector.IsDBNull(2) ? "" : lector.GetString(2))));
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Effects] Could not look up the team attitudes: {ex.Message}");
            }
            return AttitudesOf(items, ItemSets.BonusesFor);
        }

        /// <summary>
        /// The attitudes of these items: each one's 1175, and those of the sets they make up, since a
        /// set bonus can give a spell too. The Source sets of client 3.8 give a dofus's with two pieces
        /// and keep it with three -- «Recuerdos de Ninma» (1121) Amarillo Ocre's 8394, beside its AP --,
        /// and item_sets.json carries it as «[1175, 8394]». Only the worn slots make up a set, as on
        /// the sheet (Equipment.BonusesOf). A spell is given once, however many give it: the Ochre
        /// Dofus worn with two pieces of Ninma is one Amarillo Ocre.
        /// </summary>
        internal static List<int> AttitudesOf(
            IEnumerable<(int Position, int Template, IReadOnlyList<Equipment.ItemEffect> Effects)> items,
            Func<IEnumerable<int>, IEnumerable<(int Effect, long Value)>> setBonuses)
        {
            var given = new List<int>();
            void Give(long spell)
            {
                if (spell > 0 && spell <= int.MaxValue && !given.Contains((int)spell)) given.Add((int)spell);
            }

            var all = items.ToList();
            foreach (var (_, _, effects) in all)
            {
                foreach (var effect in effects)
                    if (effect.Effect == EfectoQueRegalaHechizo) Give(effect.DiceNum);
            }

            // A set bonus keeps its number where the client's set row has its die's first: the spell.
            var worn = all.Where(item => Equipment.IsWorn(item.Position)).Select(item => item.Template);
            foreach (var (effect, number) in setBonuses(worn))
            {
                if (effect == EfectoQueRegalaHechizo) Give(number);
            }
            return given;
        }
    }
}
