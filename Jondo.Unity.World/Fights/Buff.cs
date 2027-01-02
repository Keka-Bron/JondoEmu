using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.World.Fights
{
    /// <summary>
    /// What a buff that does not touch a single characteristic affects.
    ///
    /// The three come from the client's effects catalogue and share a shape: the affected spell
    /// travels in the <c>diceNum</c> and what is added to it, in the <c>value</c>.
    ///
    ///   293  "#1: +#3 de daños básicos"     280  "+#3 de alcance mínimo"
    ///   281  "#1: +#3 de alcance máximo"
    /// </summary>
    public enum SpellAspect
    {
        Nada = 0,
        DanoBase = 293,
        AlcanceMinimo = 280,
        AlcanceMaximo = 281,

        // The rest of the catalogue's category 3, "a modifier of one spell", all of the same
        // shape: the spell in the dice, the amount -- or 1, for a switch -- in the value.

        /// <summary>282, "#1: alcance modificable".</summary>
        RangeModifiable = 282,

        /// <summary>285, "#1: -#3 PA": the spell costs that much less.</summary>
        ApCostDown = 285,

        /// <summary>286, "#1: -#3 de reactivación": that much off the spell's cast interval.</summary>
        CastIntervalDown = 286,

        /// <summary>287, "#1: +#3% de crítico".</summary>
        CriticalUp = 287,

        /// <summary>289, "#1: línea de visión desactivada".</summary>
        LineOfSightOff = 289,

        /// <summary>290, "#1: +#3 lanzamiento(s) por turno".</summary>
        CastsPerTurnUp = 290,

        /// <summary>291, "#1: +#3 lanzamiento(s) por objetivo".</summary>
        CastsPerTargetUp = 291,

        /// <summary>294, "#1: -#3 de alcance máximo".</summary>
        MaxRangeDown = 294,

        /// <summary>295, "#1: -#3 de alcance mínimo".</summary>
        MinRangeDown = 295,

        /// <summary>296, "#1: +#3 PA": the spell costs that much more.</summary>
        ApCostUp = 296,

        /// <summary>297, "#1: casilla ocupada necesaria desactivada".</summary>
        OccupiedCellOff = 297,

        /// <summary>299, "#1: casilla libre necesaria activada".</summary>
        FreeCellOn = 299,

        /// <summary>314, "#1: casilla ocupada necesaria activada".</summary>
        OccupiedCellOn = 314,

        /// <summary>798, "#1: objetivo visible necesario activado".</summary>
        VisibleTargetOn = 798,

        /// <summary>2905, "#1: alcance máximo fijado en #3": the maximum IS that, whatever else.</summary>
        MaxRangeSet = 2905,

        /// <summary>2906, "#1: alcance mínimo fijado en #3".</summary>
        MinRangeSet = 2906,

        /// <summary>2935, "#1: +#3 de curas básicas": the heal's twin of 293.</summary>
        BaseHeal = 2935,
    }

    /// <summary>
    /// A buff: what a spell leaves placed on someone, and until when.
    ///
    /// There is no hand-written spell list behind this. Each buff comes from an
    /// entry of the spell's <c>EffectsJson</c>, and what the effect number means is said by
    /// the client's <c>Effects</c> table. Here only what is already resolved is kept.
    /// </summary>
    public sealed class Buff
    {
        /// <summary>The consecutive number it travels to the client with, starting at one.</summary>
        public int Numero { get; set; }

        public int EffectId { get; set; }
        public int EffectUid { get; set; }

        /// <summary>The characteristic it touches, or zero if its thing goes another way.</summary>
        public int Caracteristica { get; set; }

        /// <summary>How much, already with its sign.</summary>
        public int Cuanto { get; set; }

        /// <summary>If it affects a specific spell, which one and in what way.</summary>
        public SpellAspect Sobre { get; set; }
        public int HechizoAfectado { get; set; }

        /// <summary>The state it sets or removes, if it is one of those that do that.</summary>
        public int Estado { get; set; }

        /// <summary>The temporary appearance imposed by effect 335, or zero.</summary>
        public int Apariencia { get; set; }

        public int HechizoOrigen { get; set; }
        public int NivelOrigen { get; set; }
        public long Quien { get; set; }
        public string Disparador { get; set; } = "I";

        /// <summary>The round in which it drops. Minus one is "until the fight ends".</summary>
        public int CaducaEnRonda { get; set; }

        /// <summary>
        /// A row its caster put outside his own turn, kept through his next one: it falls once that
        /// turn is over, at the next turn start of anybody else (FightHandler.AguantaSuTurno).
        /// </summary>
        public bool CaeAlAcabarSuTurno { get; set; }

        /// <summary>
        /// A row its caster put in this round before his own turn: that turn is the first it lives,
        /// so it drops a round earlier than its duration counted from the round it was put
        /// (FightHandler.AguantaSuTurno). Set once, so that an additional turn does not count twice.
        /// </summary>
        public bool CountsHisTurnThisRound { get; set; }

        /// <summary>
        /// The round in which it STARTS to count. For almost all it is the cast's; for the
        /// delayed ones, that many rounds later as the effect's delay says.
        ///
        /// Without this there was no way of expressing «this starts in two turns», which is what
        /// the Flecha Castigadora does, and the buff was applied whole on the spot.
        /// </summary>
        public int EmpiezaEnRonda { get; set; }

        /// <summary>
        /// Whether it is added to an identical one already there instead of replacing it. Carried by the ones a spell
        /// keeps putting every time something happens —each step, each hit taken—, which pile up.
        /// </summary>
        public bool Apila { get; set; }

        /// <summary>
        /// How many equivalent rows may coexist on the bearer: the spell level's
        /// <c>maxStack</c>. Minus one is no limit, zero and one are "the new one replaces the
        /// old", and a larger number is the cap, the oldest giving way.
        /// </summary>
        /// <remarks>
        /// Measured on the Yopuka captures: Fervor (-1) cast twice in a turn keeps both
        /// shields, rows 10 and 11; Pugilato (-1) its two "+18 de daños básicos"; Tumulto (-1)
        /// puts one "+20" per enemy hit, rows 103 and 104 in one cast. Espada del Juicio (1)
        /// cast again drops its shield -- jya 9, jwe 514 -- and puts row 13; Sentencia (1) the
        /// same with its state. Presión and Espada Destructora are 2, which is what "erosiona"
        /// twice on one target adds up to.
        /// </remarks>
        public int MaxStacks { get; set; }

        /// <summary>
        /// An instantaneous heal waiting for <see cref="EmpiezaEnRonda"/>. The amount is resolved
        /// when the spell is cast, like every other delayed buff, but missing-life capping is done
        /// only when the heal becomes due.
        /// </summary>
        public int PendingHealPoints { get; set; }

        /// <summary>
        /// A row that is only WAITING: the effect has a delay and nothing of it applies until
        /// <see cref="EmpiezaEnRonda"/>. The real server registers it with trigger "Y", hidden
        /// from the panel, and drops it when the effect goes off: the kill of a beacon two
        /// rounds after its birth, the script marker and the +1 MP of Paso de Cacería on the
        /// next turn. What it will do is in <see cref="EffectId"/>, <see cref="Caracteristica"/>
        /// and <see cref="Cuanto"/>, and how long it will then last in <see cref="Duracion"/>.
        /// </summary>
        public bool Pendiente { get; set; }

        /// <summary>
        /// A row of vitality put as a SHARE of the life (1078, 1033, 2844 -- Último Aliento's
        /// "-50% de vitalidad máxima"): it never takes him down as it lands. A flat loss does --
        /// the astral shadow's every jump costs a point of vitality, and the one that leaves her
        /// at none loses the fight.
        /// </summary>
        public bool ShareOfLife { get; set; }

        // A delayed sub-cast fixed to the original aimed cell rather than its buff bearer.
        public int? PendingCastCell { get; init; }

        /// <summary>
        /// A wait born of a monster's behaviour -- its starting spell, or what its hooks for good
        /// fire --: when its round comes, what it casts is the monster's behaviour still, its hooks
        /// for good (the Flor Maldita's threshold, put again as it comes back).
        /// </summary>
        public bool DeConducta { get; set; }

        /// <summary>
        /// The catalogue numbers of the row, kept for the frames: the dice, the value, and how
        /// dispellable it is. A pending row announces them twice, once waiting and once live.
        /// </summary>
        public int Dado { get; set; }
        public int Cara { get; set; }
        public int Valor { get; set; }

        /// <summary>The parameters announced for this live effect, including meaningful zeros.</summary>
        public (int Param1, int Param2, int Param3)? AnnouncedParameters { get; set; }

        /// <summary>
        /// The catalogue's "dispellable" of the spell row this one was put from (see
        /// <see cref="Buffs.DispellableByADispel"/> and the three after it), filled from that row
        /// as it is put when its creator left it out. Zero is a row of the engine's own, from no
        /// spell row: nothing dispels it.
        /// </summary>
        public int Dispellable { get; set; }

        /// <summary>How many rounds a pending row lasts once it goes off.</summary>
        public int Duracion { get; set; }

        /// <summary>
        /// Whether the row is a critical list's, for the f9 of its frames: a waiting row keeps
        /// it and hands it to the live row it turns into (Espada del Destino's "+40" waits
        /// flagged and goes off flagged, row 29 off row 28 in its capture).
        /// </summary>
        public bool Critico { get; set; }

        /// <summary>
        /// The pending row this one came out of, for the client to link the two: the activated
        /// +1 MP of Paso de Cacería carries the number of its "Y" row. Zero when it has none.
        /// </summary>
        public int Padre { get; set; }

        /// <summary>
        /// Whether the row counts right now: started, and still on the bearer. Expiry is the
        /// sweep's business, not this one's -- a row whose round has come stays in force until
        /// the sweep takes it at its caster's turn, which is when the real server drops it.
        /// </summary>
        public bool Vivo(int ronda) => ronda >= EmpiezaEnRonda && !Pendiente;
    }

    /// <summary>
    /// The buffs and states one carries, and the attitudes one's items give.
    ///
    /// It goes apart from the <see cref="Fighter"/> so that one can see at a glance what is on and
    /// who put it there, which is exactly what the client draws in the buffs panel.
    /// </summary>
    public sealed class Buffs
    {
        private readonly List<Buff> _puestos = new List<Buff>();
        private readonly HashSet<int> _estados = new HashSet<int>();

        /// <summary>
        /// The spells the items give away: the attitudes of the dofus and the trophies, which
        /// come from each item's effect 1175. They are registered on starting the fight and are the ones
        /// that fire at the start and at the end of each turn.
        /// </summary>
        public List<int> Actitudes { get; } = new List<int>();

        /// <summary>
        /// The grade an attitude is held at, for the few that have one: the initial spells of a
        /// character's own choices are cast at his grade of the choice -- 25200 "Explobomba" at
        /// grade 3 for the Tymador who has Explobomba at 3 -- while an item's attitude and a
        /// class passive are always their grade one.
        /// </summary>
        private readonly Dictionary<int, int> _gradosDeActitud = new Dictionary<int, int>();

        /// <summary>
        /// The round an attitude was given in, for the ones given during the fight: a summon's own
        /// spell, from the round it appears. See <see cref="RoundAttitudeGiven"/>.
        /// </summary>
        private readonly Dictionary<int, int> _attitudeRounds = new Dictionary<int, int>();

        public void PonerActitud(int hechizo, int grado = 1, int givenInRound = -1)
        {
            if (!Actitudes.Contains(hechizo)) Actitudes.Add(hechizo);
            if (grado > 1) _gradosDeActitud[hechizo] = grado;
            if (givenInRound >= 0) _attitudeRounds[hechizo] = givenInRound;
        }

        /// <summary>An attitude taken away: the item that gave it is no longer worn.</summary>
        public void QuitarActitud(int hechizo)
        {
            Actitudes.Remove(hechizo);
            _gradosDeActitud.Remove(hechizo);
            _attitudeRounds.Remove(hechizo);
        }

        /// <summary>
        /// The round the attitude was given in, or -1 when it was there from the start. A row of
        /// it that waits on a trigger with a delay does not go off before that round plus its
        /// delay: the Aniripsa's fairies and fires "mueren ... al final de su segundo turno de
        /// juego" (the class sheet), and their own spells wait on TE with a delay of one.
        /// </summary>
        public int RoundAttitudeGiven(int spell)
            => _attitudeRounds.TryGetValue(spell, out int round) ? round : -1;

        public int GradoDeActitud(int hechizo)
            => _gradosDeActitud.TryGetValue(hechizo, out int grado) ? grado : 1;

        /// <summary>
        /// The grades this fighter has cast in the fight -- marked once the cast is over -- since
        /// a 406 last took that spell's effects away. An attitude's chained grade only answers its
        /// own triggers once it has been cast, as the hook it would leave on him: Prismausente's
        /// grade 2, cast at the start of his first turn, makes him invisible and holds the "on a
        /// blow, it goes" (D). Read before it was ever cast, the first blow he took before his
        /// first turn took the whole item away, and he never went invisible.
        /// </summary>
        public HashSet<(int Spell, int Grade)> GradosLanzados { get; } = new HashSet<(int Spell, int Grade)>();

        /// <summary>
        /// The spells one has on that STILL HAVE SOMETHING TO DO later.
        ///
        /// A spell does not end on being cast: its effects with a trigger other than "I" stay
        /// waiting for their thing to happen. The Cra's Centinela is the clear case: on casting it, it gives
        /// ten range and twenty per cent ranged damage, and then, FOR EACH STEP
        /// walked, it eats one range and two per cent. That "for each step" is the
        /// CCMPARR trigger, and to be able to fire it one has to remember the spell is still
        /// on.
        ///
        /// It is the same as the items' attitudes, but with an expiry date.
        /// </summary>
        public List<ActiveSpell> ActiveSpells { get; } = new List<ActiveSpell>();

        /// <summary>A spell still on and at what grade, until it drops.</summary>
        public sealed class ActiveSpell
        {
            public int Hechizo { get; set; }
            public int Grado { get; set; }
            public int CaducaEnRonda { get; set; }

            /// <summary>
            /// Who cast it, and therefore who its later effects come from: Polvo's "explode if
            /// destroyed" is the Tymador's doing on his bomb, not the bomb's on itself. Zero
            /// means the bearer.
            /// </summary>
            public long Lanzador { get; set; }

            /// <summary>
            /// The round the hook was put in. A hooked row with a delay does not go off before
            /// this round plus its delay: Furor's decay is a "1160 under TE" with a delay of
            /// one, and it fires at the end of a turn of the round AFTER the cast.
            /// </summary>
            public int PuestoEnRonda { get; set; }

            /// <summary>
            /// Whether the cast that put it was critical: the hook fires with the critical
            /// lists. Pugilato's turn-end 406 goes out flagged, from the critical list's own
            /// entry (uid 371557), when the cast was.
            /// </summary>
            public bool Critico { get; set; }

            /// <summary>
            /// Whether the cast that put it went through portals: its rows go off as that cast's,
            /// to the masks' R and r. Extinción's poison is "99 under TE on a,A,R", and it burns
            /// at the end of the target's turn when the Extinción that put it was projected.
            /// </summary>
            public bool ThroughPortal { get; set; }

            public bool Vivo(int ronda) => CaducaEnRonda < 0 || ronda < CaducaEnRonda
                                           || (FallsAtItsCastersTurn && ronda == CaducaEnRonda);

            /// <summary>
            /// Whether it lasts as a row of its duration does: through the round it falls in, up to its
            /// caster's turn there, where the turn start's sweep takes it (FightHandler.TurnStartSweep)
            /// -- not from that round's first turn. Tejossus's Baikal, "+10% final damage under DM,
            /// duration 1", cast as the round's last turn, is his until his next turn: the players who
            /// play before it hit him with it on.
            /// </summary>
            public bool FallsAtItsCastersTurn { get; set; }

            /// <summary>
            /// Armed after its caster's turn in this round, outside it -- a sub-cast at somebody
            /// else's turn start --, it lives through his turn of its last round as the rows of the
            /// same cast do (Buff.CaeAlAcabarSuTurno) and falls at the turn start after it
            /// (<see cref="FallsAtTheNextStart"/>). The Yenaparda's Mort Sûre grade 2, cast at its
            /// target's turn start after the dog had played, puts 449 on him until the dog's next
            /// turn is over, and the hook on 859 that makes that turn's bite kill fell at its start.
            /// </summary>
            public bool HeldThroughItsCastersTurn { get; set; }

            /// <summary>Held through its caster's turn, which has come: it falls at the next turn start.</summary>
            public bool FallsAtTheNextStart { get; set; }

            /// <summary>
            /// How many times it goes off when its trigger comes: once per occurrence of the
            /// trigger that hooked it in its round. Remanencia's "por cada PM que utilice" hooks
            /// its turn-end return once per step, and five steps are five returns.
            /// </summary>
            public int Veces { get; set; } = 1;

            /// <summary>
            /// The cell the cast that hooked it was aimed at, minus one when unknown. What its
            /// rows cast "at the parent's cell" (2794, 2960) lands there: Reloj de Bolsillo's
            /// turn-end blow on the glyph it laid, not on wherever the Xelor ends his turn.
            /// </summary>
            public int Celda { get; set; } = -1;

            /// <summary>
            /// The rows of the spell this hook holds for its bearer, by effect uid -- a monster
            /// spell's triggered rows are armed one by one on the fighters their mask and zone
            /// named, and only those go off, on him. Null: every row of the spell, re-aimed each
            /// time, the class spells' way.
            /// </summary>
            public HashSet<int> Filas { get; set; }

            /// <summary>
            /// Whether a monster's behaviour armed it -- its starting spell or what that spell's
            /// hooks cast --, even for a few rounds only, as a row counting its own trigger rounds
            /// is: Zuhul V's 33184 arms 33185 «TE, trigger duration 1» at each of his turn starts.
            /// What it casts when it goes off leaves its waits to the behaviour
            /// (FightInstance.BehaviourWaitsOf).
            /// </summary>
            public bool OfTheBehaviour { get; set; }
        }

        /// <summary>
        /// Arms rows of a spell on this fighter, in their caster's name: added to the hook that
        /// caster already has here with that spell at that grade, or a new one. Lasts the longest
        /// of the two.
        /// </summary>
        /// <remarks>
        /// One hook per grade: its rows are read off its own grade. Dazahk's behaviour 10346 arms
        /// its grade-1 "TE" and "TB" rows, then its "TB" casts grade 3, whose "M" and "PMD" rows
        /// were folded into the same hook and turned it to grade 3 -- the "TE" row that counts his
        /// Nimpatience was no longer found, and he never got it.
        /// </remarks>
        /// <param name="fallsAtItsCastersTurn">See <see cref="ActiveSpell.FallsAtItsCastersTurn"/>.</param>
        /// <param name="ofTheBehaviour">See <see cref="ActiveSpell.OfTheBehaviour"/>.</param>
        public void ArmarFilas(int hechizo, int grado, int caducaEnRonda, long lanzador, int puestoEnRonda,
                               IEnumerable<int> filas, bool critico = false, bool fallsAtItsCastersTurn = false,
                               bool heldThroughItsCastersTurn = false, bool ofTheBehaviour = false)
        {
            heldThroughItsCastersTurn &= fallsAtItsCastersTurn && caducaEnRonda >= 0;
            var ya = ActiveSpells.FirstOrDefault(e => e.Filas != null && e.Hechizo == hechizo && e.Grado == grado
                                                     && e.Lanzador == lanzador);
            if (ya != null)
            {
                foreach (int fila in filas) ya.Filas.Add(fila);
                ya.OfTheBehaviour |= ofTheBehaviour;
                if (ya.CaducaEnRonda >= 0)
                {
                    if (caducaEnRonda < 0) ya.CaducaEnRonda = -1;
                    else if (caducaEnRonda > ya.CaducaEnRonda)
                    {
                        ya.CaducaEnRonda = caducaEnRonda;
                        ya.FallsAtItsCastersTurn = fallsAtItsCastersTurn;
                        ya.HeldThroughItsCastersTurn = heldThroughItsCastersTurn;
                        ya.FallsAtTheNextStart = false;
                    }
                    else if (caducaEnRonda == ya.CaducaEnRonda)
                    {
                        ya.FallsAtItsCastersTurn |= fallsAtItsCastersTurn;
                        ya.HeldThroughItsCastersTurn |= heldThroughItsCastersTurn;
                    }
                }
                ya.PuestoEnRonda = puestoEnRonda;
                return;
            }
            ActiveSpells.Add(new ActiveSpell
            {
                Hechizo = hechizo, Grado = grado, CaducaEnRonda = caducaEnRonda, Lanzador = lanzador,
                PuestoEnRonda = puestoEnRonda, Critico = critico, Filas = new HashSet<int>(filas),
                FallsAtItsCastersTurn = fallsAtItsCastersTurn && caducaEnRonda >= 0,
                HeldThroughItsCastersTurn = heldThroughItsCastersTurn,
                OfTheBehaviour = ofTheBehaviour,
            });
        }

        /// <summary>
        /// Everything a fighter put on this one goes: his rows, the states only they held, the
        /// rows he armed here. For a monster's death -- a Pépite's mark on Crunchidor, an Éclat's
        /// invulnerability on its escort did not outlive them, and here they did.
        /// </summary>
        /// <param name="outlivesHim">
        /// The rows that stay all the same: the ones written to outlive their caster's death (see
        /// <see cref="OutlivesItsCaster"/>). Without it, every row of his goes.
        /// </param>
        /// <param name="waitingToo">
        /// The rows still waiting on their delay go as well. A summon's death takes what it had
        /// armed with it: the Tofu Noroshi's «Chispa» kills every enemy around it two turns on,
        /// and killing the fire first is how that is stopped.
        /// </param>
        public List<Buff> QuitarLoDe(long quien, Func<Buff, bool> outlivesHim = null, bool waitingToo = false)
        {
            bool goes(Buff e) => e.Quien == quien && (waitingToo || !e.Pendiente) && (outlivesHim == null || !outlivesHim(e));
            var quitados = _puestos.FindAll(goes);
            _puestos.RemoveAll(goes);
            SeVan(quitados);
            // A hook goes with him as its rows would: on a death, the hooks whose every row outlives
            // its caster stay (HookOutlivesItsCaster), or a state that stays would lose its switch.
            ActiveSpells.RemoveAll(e => e.Lanzador == quien && (outlivesHim == null || !HookOutlivesItsCaster(e)));
            foreach (var quitado in quitados)
            {
                if (quitado.Estado == 0 || quitado.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState) continue;
                if (!SigueHabiendo(quitado.Estado)) _estados.Remove(quitado.Estado);
            }
            return quitados;
        }

        /// <summary>Records that this spell is still on, or extends the one already there.</summary>
        /// <param name="fallsAtItsCastersTurn">See <see cref="ActiveSpell.FallsAtItsCastersTurn"/>: for a
        /// hook lasting as the rows its cast left, which fall at their caster's turn start.</param>
        public void Enganchar(int hechizo, int grado, int caducaEnRonda, long lanzador = 0, int puestoEnRonda = 0,
                              bool critico = false, bool throughPortal = false, int apilarHasta = 0,
                              int celda = -1, bool fallsAtItsCastersTurn = false)
        {
            fallsAtItsCastersTurn &= caducaEnRonda >= 0;
            var ya = _enganchesPorHechizo(hechizo);
            if (ya != null)
            {
                // Hooked again off another occurrence of its trigger, in the same round and at the
                // same grade, it piles on top up to the cap (negative: no cap). Anything else
                // refreshes it, and a hook spent or from another round starts over at one.
                bool deEstaRonda = ya.Grado == grado && ya.Vivo(puestoEnRonda) && ya.PuestoEnRonda == puestoEnRonda;
                bool seApila = apilarHasta != 0 && deEstaRonda && (apilarHasta < 0 || ya.Veces < apilarHasta);
                ya.Veces = !deEstaRonda ? 1 : seApila ? ya.Veces + 1 : ya.Veces;
                ya.Grado = grado;
                ya.CaducaEnRonda = caducaEnRonda;
                ya.FallsAtItsCastersTurn = fallsAtItsCastersTurn;
                ya.Lanzador = lanzador;
                ya.PuestoEnRonda = puestoEnRonda;
                ya.Critico = critico;
                ya.ThroughPortal = throughPortal;
                if (celda >= 0) ya.Celda = celda;
                return;
            }
            ActiveSpells.Add(new ActiveSpell
            {
                Hechizo = hechizo, Grado = grado, CaducaEnRonda = caducaEnRonda, Lanzador = lanzador,
                PuestoEnRonda = puestoEnRonda, Critico = critico, ThroughPortal = throughPortal, Celda = celda,
                FallsAtItsCastersTurn = fallsAtItsCastersTurn,
            });
        }

        private ActiveSpell _enganchesPorHechizo(int hechizo)
            => ActiveSpells.FirstOrDefault(e => e.Hechizo == hechizo && e.Filas == null);

        /// <summary>Removes the hooks already fulfilled.</summary>
        public void BarrerEnganches(int ronda) => ActiveSpells.RemoveAll(e => !e.Vivo(ronda));

        /// <summary>A spell's hooks go, and nothing else of it: for a hook that lives for one cast.</summary>
        public int Desenganchar(int hechizo) => ActiveSpells.RemoveAll(e => e.Hechizo == hechizo);

        public IReadOnlyList<Buff> Puestos => _puestos;
        /// <summary>
        /// The states that count: the ones put, less the ones a live 952 has switched off. The
        /// set itself when nothing is switched off, which is nearly always.
        /// </summary>
        public IReadOnlyCollection<int> Estados
        {
            get
            {
                if (!_puestos.Exists(e => e.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState)) return _estados;
                var activos = new HashSet<int>(_estados);
                activos.RemoveWhere(Desactivado);
                return activos;
            }
        }

        public bool TieneEstado(int estado) => _estados.Contains(estado) && !Desactivado(estado);

        /// <summary>Whether a row puts this state, switched off by a 952 or not.</summary>
        public bool EstaPuesto(int estado) => _estados.Contains(estado);

        /// <summary>Whether a 952 row holds this state switched off right now.</summary>
        public bool Desactivado(int estado)
            => _puestos.Exists(e => e.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState
                                 && e.Estado == estado && !e.Pendiente);

        public void PonerEstado(int estado) { if (estado != 0) _estados.Add(estado); }
        public void QuitarEstado(int estado) => _estados.Remove(estado);

        /// <summary>
        /// Trims rounds off all the buffs and returns how many have dropped entirely.
        /// </summary>
        /// <remarks>
        /// It is effect 1075, «Duración de los efectos: -N», which 167 spells carry —the Ouginak's
        /// Grito Terrorífico with four rounds, for example—.
        ///
        /// Those that do NOT expire by round stay as they are: a permanent buff is not shortened,
        /// because it has nothing to shorten, and subtracting rounds from a zero would leave it expired in the
        /// past round and it would drop entirely.
        ///
        /// Nor are the rows still waiting on their delay (<see cref="Buff.Pendiente"/>): the real
        /// server keeps them hidden from the panel the 1075 is applied to, and they have not
        /// begun. The age-old minogolem's Sustitución carries "-1" for the state that named the
        /// one it swapped with; shortening the waiting ones as well dropped the next round's state
        /// before it was put, and it stopped swapping one round in two.
        ///
        /// Only the rows a dispel would take (<see cref="TakenByADispel"/>): the client shortens no
        /// other off its jwe 1075, and the 2s, 3s and 4s are written so they stay. Regulador cast on
        /// a Xelor in telefrag took off its own "+1 cast per turn" (a 3) and his "+2 AP once a
        /// turn" locks (2s), and he gained AP again and again in the same turn.
        ///
        /// A spell whose last row falls takes its hooks with it, as a 406 does: Aguja's poison
        /// still went off on a telefrag after its 2328 had fallen.
        /// </remarks>
        public List<Buff> Acortar(int rondas, int ahora)
        {
            var caidos = new List<Buff>();
            if (rondas <= 0) return caidos;

            foreach (var embrujo in _puestos)
            {
                if (embrujo.CaducaEnRonda <= 0 || !TakenByADispel(embrujo)) continue;

                embrujo.CaducaEnRonda -= rondas;
                if (embrujo.CaducaEnRonda <= ahora) caidos.Add(embrujo);
            }

            foreach (var muerto in caidos) _puestos.Remove(muerto);
            SeVan(caidos);
            // And the states only they held go with them, as when a fighter's rows go.
            foreach (var muerto in caidos)
            {
                if (muerto.Estado == 0 || muerto.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState) continue;
                if (!SigueHabiendo(muerto.Estado)) _estados.Remove(muerto.Estado);
            }
            foreach (int hechizo in caidos.Select(c => c.HechizoOrigen).Where(h => h != 0).Distinct())
            {
                if (!_puestos.Exists(e => e.HechizoOrigen == hechizo)) Desenganchar(hechizo);
            }
            return caidos;
        }

        /// <summary>
        /// Removes a state and the buffs that represented it in the panel. Returning them lets
        /// the network layer send a <c>jya</c> for each one.
        /// </summary>
        public List<Buff> QuitarEstadoConEmbrujos(int estado)
        {
            _estados.Remove(estado);
            var quitados = _puestos.FindAll(e => e.Estado == estado);
            _puestos.RemoveAll(e => e.Estado == estado);
            SeVan(quitados);
            return quitados;
        }

        /// <summary>
        /// The catalogue's "dispellable" of a spell row, which the client receives minus one as its
        /// EffectDissipationState (Dissipated, DissipatedByDeath, DissipatedByStrongDispel,
        /// ReallyNotDissipated). A dispel (132) takes the 1s alone; its caster's death takes the 1s
        /// and the 2s; a 3 waits for a strong dispel, which no effect of the 3.6 catalogue is; a 4
        /// stays for good. The effects that name a spell or a row -- 406, 1406, 2406 -- take its
        /// rows whatever their number.
        /// </summary>
        /// <remarks>
        /// A 2 is NOT dispellable, the client's own texts say so. The catalogue writes the Xelor's
        /// Telefrag (Momificación's 950 of 3622) and the Huppermage's elemental states
        /// (Lanzallamas' 950 of 290) as 2s, and their class guides say they cannot be removed "mediante
        /// el desembrujo"; Rayo Alfa, every lasting row of it a 2, says "NO PUEDE DESEMBRUJARSE". The
        /// Zobal's shields, which his guide calls dispellable, are all 1s.
        /// </remarks>
        public const int DispellableByADispel = 1;
        public const int DispellableByDeath = 2;
        public const int DispellableByStrongDispelOnly = 3;
        public const int NeverDispellable = 4;

        /// <summary>Whether a dispel (132) takes this row: a 1, and not one still waiting on its delay.</summary>
        public static bool TakenByADispel(Buff row) => row.Dispellable == DispellableByADispel && !row.Pendiente;

        /// <summary>
        /// Whether a row stays when whoever put it dies: a 3 or a 4, and a death takes the rest.
        /// The Super-güino (2609) a dying ally of Morsagüino Real casts on him is all 3s, his for
        /// the rest of the fight.
        /// </summary>
        public static bool OutlivesItsCaster(Buff row) => row.Dispellable >= DispellableByStrongDispelOnly;

        /// <summary>
        /// The "dispellable" of the spell row a row was put from, by its spell, grade and effect uid
        /// (the uids are unique across the whole catalogue), or zero for one of no spell row. Set by
        /// the server's spell catalogue; <see cref="Poner"/> asks it for every row put without one.
        /// </summary>
        public static Func<Buff, int> DispellableOfItsRow { get; set; } = _ => 0;

        /// <summary>
        /// Whether an armed hook stays when its caster dies: every row it holds is a 3 or a 4, as
        /// <see cref="OutlivesItsCaster"/> keeps a row. Mizz Frizz's opening spell (3517) puts her
        /// allies' Invulnerabilidad Glacial (935) and arms on everybody the push hook (793 11943)
        /// that switches it off, both 3s: kill her first, and the state without its hook would hold
        /// for good. Set by the server's spell catalogue; a hook of no listed rows goes.
        /// </summary>
        public static Func<ActiveSpell, bool> HookOutlivesItsCaster { get; set; } = _ => false;

        /// <summary>
        /// Takes off every row that can be dispelled (<see cref="TakenByADispel"/>) and the states
        /// only those rows held. For effect 132.
        /// </summary>
        public List<Buff> QuitarLosDesembrujables()
        {
            var quitados = _puestos.FindAll(TakenByADispel);
            _puestos.RemoveAll(TakenByADispel);
            SeVan(quitados);
            foreach (var quitado in quitados)
            {
                if (quitado.Estado == 0 || quitado.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState) continue;
                if (!SigueHabiendo(quitado.Estado)) _estados.Remove(quitado.Estado);
            }
            return quitados;
        }

        /// <summary>Takes one row off, and the state only it held. False when it was not here.</summary>
        /// <summary>
        /// Told of each row that leaves the list, whichever way it goes -- run out, dispelled,
        /// taken off with its spell or its state, replaced by a recast. A shield's points are
        /// kept on the fighter and not in its row (1040), so the fighter takes them off by this:
        /// a dispelled shield kept its points, untouchable, for the rest of the fight.
        /// </summary>
        public Action<Buff>? AlIrse { get; set; }

        /// <summary>
        /// Told of each row that comes onto the list, put or put back: a row of vitality moves
        /// the fighter's life with it (Fighter), as <see cref="AlIrse"/> moves it back.
        /// </summary>
        public Action<Buff>? AlPonerse { get; set; }

        private void SeVan(IEnumerable<Buff> filas)
        {
            var aviso = AlIrse;
            if (aviso == null) return;
            foreach (var fila in filas) aviso(fila);
        }

        /// <summary>
        /// A row put back as it was, its number and its state with it -- for the test harness,
        /// whose clean board gives each fighter back the rows he started the fight with.
        /// </summary>
        public void Restaurar(Buff fila)
        {
            if (_puestos.Contains(fila)) return;
            _puestos.Add(fila);
            AlPonerse?.Invoke(fila);
            if (fila.Estado != 0 && fila.EffectId != Jondo.Unity.World.Combat.EffectSupport.DisableState) _estados.Add(fila.Estado);
        }

        public bool QuitarFila(Buff fila)
        {
            if (!_puestos.Remove(fila)) return false;
            SeVan(new[] { fila });
            if (fila.Estado != 0 && fila.EffectId != Jondo.Unity.World.Combat.EffectSupport.DisableState
                && !SigueHabiendo(fila.Estado)) _estados.Remove(fila.Estado);
            return true;
        }

        /// <summary>
        /// Whether a row is what a spell left, for whoever takes that off. What has been added to a counter is the
        /// counter's, whichever spell moved it: it goes with the spell that opened it and stays while that is there.
        /// Zuhul's shell (33090) opens at five, 33091 grade 1 takes one off at each blow and its grade 2 begins by
        /// taking off what 33091 left, to put the next number's state: the blows counted went too, and the counter
        /// never went below four.
        /// </summary>
        private bool LeftBy(Buff row, int spell)
        {
            if (row.EffectId is not (Counters.Add or Counters.Take)) return row.HechizoOrigen == spell;
            return row.Dado == spell || row.HechizoOrigen == spell && !_puestos.Exists(e => e.EffectId == Counters.Open && e.HechizoOrigen == row.Dado);
        }

        /// <summary>
        /// What a spell left before the given row number -- its earlier casts' rows, not the ones
        /// the cast under way has just put.
        /// </summary>
        public List<Buff> QuitarDelHechizoAntesDe(int hechizo, int numero)
        {
            bool antes(Buff e) => LeftBy(e, hechizo) && e.Numero <= numero;
            var quitados = _puestos.FindAll(antes);
            _puestos.RemoveAll(antes);
            SeVan(quitados);
            // Its hooks all go: the cast under way arms its own once it is resolved.
            ActiveSpells.RemoveAll(e => e.Hechizo == hechizo);
            foreach (var quitado in quitados)
            {
                if (quitado.Estado == 0 || quitado.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState) continue;
                if (!SigueHabiendo(quitado.Estado)) _estados.Remove(quitado.Estado);
            }
            return quitados;
        }

        /// <summary>Removes everything a spell left, including its states and its hooks.</summary>
        /// <remarks>
        /// The hooks go with the rows: Furor's 406 on 28604 takes the hooked "1160 under TE"
        /// away with the state and the +N -- jya 36, 37 AND 38 in the capture -- and a hook
        /// left behind would fire the decay on the rows the recast has just put.
        /// </remarks>
        /// <summary>Whether any row this spell put is still on the fighter.</summary>
        public bool LlevaDelHechizo(int hechizo) => _puestos.Exists(e => e.HechizoOrigen == hechizo);

        public List<Buff> QuitarDelHechizo(int hechizo)
        {
            var quitados = _puestos.FindAll(e => LeftBy(e, hechizo));
            foreach (var quitado in quitados) _puestos.Remove(quitado);
            SeVan(quitados);
            ActiveSpells.RemoveAll(e => e.Hechizo == hechizo);

            foreach (var quitado in quitados)
            {
                if (quitado.Estado == 0 || quitado.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState) continue;
                if (!SigueHabiendo(quitado.Estado))
                    _estados.Remove(quitado.Estado);
            }
            return quitados;
        }

        /// <summary>
        /// The rows one effect of a spell left, by the effect's uid: effect 2406, "Retira el efecto
        /// #2". Presencia Inquietante takes its own -20 % and +20 % of size off a round later so.
        /// </summary>
        public List<Buff> QuitarDelEfecto(int effectUid)
        {
            var quitados = _puestos.FindAll(e => e.EffectUid == effectUid);
            if (effectUid == 0 || quitados.Count == 0) return new List<Buff>();
            _puestos.RemoveAll(e => e.EffectUid == effectUid);
            SeVan(quitados);
            foreach (var quitado in quitados)
            {
                if (quitado.Estado == 0 || quitado.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState) continue;
                if (!SigueHabiendo(quitado.Estado)) _estados.Remove(quitado.Estado);
            }
            return quitados;
        }

        /// <summary>
        /// The rows of one grade of a spell, its states and its hooks at that grade: effect 1406.
        /// Aguja takes its own poison's grade 6 off so, and leaves every other grade alone.
        /// </summary>
        public List<Buff> QuitarDelHechizo(int hechizo, int grado)
        {
            bool delGrado(Buff e) => e.HechizoOrigen == hechizo && e.NivelOrigen == grado;
            var quitados = _puestos.FindAll(delGrado);
            _puestos.RemoveAll(delGrado);
            SeVan(quitados);
            ActiveSpells.RemoveAll(e => e.Hechizo == hechizo && e.Grado == grado);

            foreach (var quitado in quitados)
            {
                if (quitado.Estado == 0 || quitado.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState) continue;
                if (!SigueHabiendo(quitado.Estado)) _estados.Remove(quitado.Estado);
            }
            return quitados;
        }

        /// <summary>
        /// The states a spell put with no end, whatever their grade. A monster aura's own grade goes
        /// when its holder leaves it (<see cref="QuitarDelHechizo(int, int)"/>), but a state it cast on
        /// with no end -- the small Llamas' «on its glyph» 890, put by grade 3 of a grade 2 glyph -- would
        /// stay on a fighter pulled off the glyph for good.
        /// </summary>
        public List<Buff> QuitarEstadosSinFinDelHechizo(int hechizo)
        {
            bool sinFin(Buff e) => e.HechizoOrigen == hechizo && e.CaducaEnRonda < 0
                                   && e.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState;
            var quitados = _puestos.FindAll(sinFin);
            _puestos.RemoveAll(sinFin);
            SeVan(quitados);
            foreach (var quitado in quitados)
            {
                if (quitado.Estado != 0 && !SigueHabiendo(quitado.Estado)) _estados.Remove(quitado.Estado);
            }
            return quitados;
        }

        /// <summary>
        /// The rows the last <see cref="Poner"/> took off to make room for the new one: the
        /// refreshed row of a spell that does not stack, the oldest of one that stacks up to a
        /// cap. The real server announces each as gone -- jya and jwe 514 -- before the new
        /// row; the caller reads them right after the put.
        /// </summary>
        public List<Buff> Relevados { get; } = new List<Buff>();

        /// <summary>
        /// Adds a buff with the number it gets. The number is NOT each fighter's: it is
        /// consecutive for the whole fight, and the one used later to remove it with the jya. In the
        /// capture the player's go from 19 to 25 and the monster's follow from 26 to 32, same
        /// series.
        /// </summary>
        /// <remarks>
        /// How many equivalent rows may live together is the spell level's <c>maxStack</c>, in
        /// <see cref="Buff.MaxStacks"/>: the new row replaces the old at zero and one, joins it
        /// without limit at minus one, and pushes the oldest out at a cap. Two rows are
        /// equivalent when they are the same catalogue entry of the same spell by the same
        /// caster -- the entry, not just the effect: Flecha Castigadora carries two 293 that
        /// only differ by their effectUid, and both stay. A replaced row is never refreshed in
        /// place: the real server never reuses a number (in "tymador-explobomba resiliente"
        /// the same bomb carries state 2484 as buff 19 and again as buff 23), it takes the old
        /// one off and puts a new one, and the ones taken off are left in
        /// <see cref="Relevados"/> for the caller to announce.
        ///
        /// <see cref="Buff.Apila"/> is the old "stack without limit" of the rows a spell puts
        /// each time something happens -- a combo rung, a hooked "-N de daños recibidos", a
        /// per-step malus -- and stays so unless the level writes a cap above one.
        /// </remarks>
        /// <summary>
        /// The uid a row piles up under, set by the server's spell catalogue: a critical
        /// effect's is its normal twin's, so a critical cast does not escape its spell's cap.
        /// </summary>
        public static Func<int, int> UidDeLaPila { get; set; } = uid => uid;

        /// <summary>
        /// Whether every grade of a spell caps its rows of an effect at one and the grades are steps
        /// of one ladder, so that the cap holds across them (see <see cref="Poner"/>). By the spell
        /// and the effect. Set by the spell catalogue; nothing does by default.
        /// </summary>
        public static Func<int, int, bool> CapOfOneOnEveryGrade { get; set; } = (_, _) => false;

        public Buff Poner(Buff embrujo, Func<int> siguienteNumero)
        {
            Relevados.Clear();

            // Every row of a spell carries its row's "dispellable", whoever made it: twelve of the
            // engine's fifteen ways of putting a spell's row left it out, and a dispel, which takes
            // the 1s alone, took almost nothing a spell had put.
            if (embrujo.Dispellable == 0) embrujo.Dispellable = DispellableOfItsRow(embrujo);

            int tope = embrujo.MaxStacks;
            if (embrujo.Apila && tope <= 1) tope = -1;

            if (tope >= 0)
            {
                int cabe = Math.Max(1, tope);
                int pila = UidDeLaPila(embrujo.EffectUid);
                // A cap of exactly one on EVERY grade of a spell holds across its grades: the bearer
                // keeps one row of that spell, whichever grade put it. Julith's tokens are 11971's
                // grades 2 to 5 (all five grades maxStack 1), one state each; a chronomorph handed
                // the next token loses the one it held, and that is what leaves the four
                // chronomorphs one Slayer state each. A spell whose grades differ keeps the cap per
                // grade: the Piojoporojo's 6326 (grade 1 uncapped, grades 2 to 4 capped at one)
                // gives the boss one state per flea, and 6327 reads two and three of them together.
                // Nor does it hold where a grade puts several rows side by side: War's opening spell
                // (15247) gives him 56, 97 and 1568 for good at grade 1, and the 1566 its grade 2 lays
                // on him for a turn must not take them off.
                bool unoPorHechizo = tope == 1 && embrujo.NivelOrigen > 0
                                     && CapOfOneOnEveryGrade(embrujo.HechizoOrigen, embrujo.EffectId);
                var equivalentes = _puestos.FindAll(e => e.EffectId == embrujo.EffectId
                                                      && (UidDeLaPila(e.EffectUid) == pila
                                                          || unoPorHechizo && e.NivelOrigen > 0
                                                             && e.NivelOrigen != embrujo.NivelOrigen)
                                                      && e.HechizoOrigen == embrujo.HechizoOrigen
                                                      && e.HechizoAfectado == embrujo.HechizoAfectado
                                                      && e.Quien == embrujo.Quien
                                                      && e.Pendiente == embrujo.Pendiente);
                while (equivalentes.Count >= cabe)
                {
                    var relevado = equivalentes[0];
                    equivalentes.RemoveAt(0);
                    _puestos.Remove(relevado);
                    Relevados.Add(relevado);
                    SeVan(new[] { relevado });

                    // A relieved state row takes its state with it, unless the new row puts the
                    // same state back or another row still holds it.
                    if (relevado.Estado != 0 && relevado.Estado != embrujo.Estado
                        && relevado.EffectId != Jondo.Unity.World.Combat.EffectSupport.DisableState
                        && !SigueHabiendo(relevado.Estado)) _estados.Remove(relevado.Estado);
                }
            }

            embrujo.Numero = siguienteNumero();
            _puestos.Add(embrujo);
            AlPonerse?.Invoke(embrujo);
            return embrujo;
        }

        /// <summary>What the buffs add to a characteristic.</summary>
        public int De(int caracteristica, int ronda)
        {
            int total = 0;
            foreach (var e in _puestos)
            {
                if (e.Caracteristica == caracteristica && e.Vivo(ronda)) total += e.Cuanto;
            }
            return total;
        }

        /// <summary>
        /// The flat "-N de daños recibidos" (105, 265) the bearer holds against a blow of the
        /// given kinds: the rows put with no trigger at all, and the rows whose trigger names
        /// one of the kinds. Those letters are not triggers that fire but CONDITIONS on the
        /// blow -- "DR" ranged, "DM"/"DCAC" melee, "D" any, "DTB"/"DTE" the poisons of a turn
        /// -- and Remisión's on a bomb is "DR": a bomb shot from afar takes 20 less at grade 3,
        /// one hit from next door takes it all.
        /// </summary>
        public int ReduccionDeDanoRecibido(int ronda, IReadOnlyCollection<string> clasesDelGolpe)
        {
            int total = 0;
            foreach (var e in _puestos)
            {
                if (e.EffectId != DanoRecibidoMenos && e.EffectId != DanoRecibidoMenosFijo) continue;
                if (!e.Vivo(ronda) || e.Cuanto <= 0) continue;
                bool aplica = string.IsNullOrEmpty(e.Disparador) || e.Disparador == "I";
                if (!aplica)
                {
                    foreach (var d in e.Disparador.Split('|'))
                    {
                        if (clasesDelGolpe.Contains(d.Trim())) { aplica = true; break; }
                    }
                }
                if (aplica) total += e.Cuanto;
            }
            return total;
        }

        /// <summary>The two "-N de daños recibidos" of the catalogue.</summary>
        public const int DanoRecibidoMenos = 265;
        public const int DanoRecibidoMenosFijo = 105;

        /// <summary>"Daños sufridos x#1%", the multiplier of Represalias, Tiro Penetrante and Salto.</summary>
        public const int DanoSufridoPorCiento = 1163;

        /// <summary>
        /// What the buffs of an effect number MULTIPLY, as a percentage.
        ///
        /// There is a family that does not add but multiplies: 1163 is "daños sufridos x#1%" and
        /// 1159 "curas recibidas x#1%". They have no characteristic in the catalogue —the client
        /// resolves them by their number—, so the same paths as the rest do not work.
        ///
        /// Returns a hundred when there are none, that is "times one". Several chain: two of
        /// a hundred and ten give a hundred and twenty-one.
        /// </summary>
        /// <param name="clasesDelGolpe">
        /// The kinds of the blow being read, for the rows registered under a damage kind
        /// (Salto's "1163 under D"): a row with a kind counts only for a blow of that kind.
        /// Without the list every live row counts.
        /// </param>
        public int Multiplicador(int efecto, int ronda, IReadOnlyCollection<string> clasesDelGolpe = null)
        {
            double total = 1.0;
            bool alguno = false;
            foreach (var e in _puestos)
            {
                if (e.EffectId != efecto || !e.Vivo(ronda)) continue;
                if (e.Cuanto == 0) continue;
                if (clasesDelGolpe != null && !string.IsNullOrEmpty(e.Disparador) && e.Disparador != "I")
                {
                    bool aplica = false;
                    foreach (var d in e.Disparador.Split('|'))
                    {
                        if (clasesDelGolpe.Contains(d.Trim())) { aplica = true; break; }
                    }
                    if (!aplica) continue;
                }
                total *= e.Cuanto / 100.0;
                alguno = true;
            }
            return alguno ? (int)Math.Round(total * 100) : 100;
        }

        /// <summary>
        /// The live rows of an effect that a blow of these kinds reads: registered under a damage
        /// trigger ("D", "DM"...), one of whose triggers is among the blow's kinds.
        /// </summary>
        public List<Buff> LeidasPorElGolpe(int efecto, int ronda, IReadOnlyCollection<string> clasesDelGolpe)
        {
            var fuera = new List<Buff>();
            foreach (var e in _puestos)
            {
                if (e.EffectId != efecto || e.Pendiente || !e.Vivo(ronda)) continue;
                if (string.IsNullOrEmpty(e.Disparador)) continue;
                foreach (var d in e.Disparador.Split('|'))
                {
                    if (clasesDelGolpe.Contains(d.Trim())) { fuera.Add(e); break; }
                }
            }
            return fuera;
        }

        /// <summary>What the buffs add to a specific spell: base damage or range.</summary>
        public int DelHechizo(int hechizo, SpellAspect que, int ronda)
        {
            int total = 0;
            foreach (var e in _puestos)
            {
                if (e.Sobre == que && e.HechizoAfectado == hechizo && e.Vivo(ronda)) total += e.Cuanto;
            }
            return total;
        }

        /// <summary>
        /// What a "set" modifier pins a spell's number to -- 2905, 2906 -- or null when no live
        /// row pins it. The latest row wins: a pin is not a sum.
        /// </summary>
        public int? FijadoDelHechizo(int hechizo, SpellAspect que, int ronda)
        {
            for (int i = _puestos.Count - 1; i >= 0; i--)
            {
                var e = _puestos[i];
                if (e.Sobre == que && e.HechizoAfectado == hechizo && e.Vivo(ronda)) return e.Cuanto;
            }
            return null;
        }

        /// <summary>Whether a live row of a switch modifier (289, 297, 299, 314, 798) holds for a spell.</summary>
        public bool TieneDelHechizo(int hechizo, SpellAspect que, int ronda)
            => FijadoDelHechizo(hechizo, que, ronda).HasValue;

        /// <summary>The last temporary appearance still active, or zero.</summary>
        public int AparienciaEn(int ronda)
        {
            for (int i = _puestos.Count - 1; i >= 0; i--)
            {
                var e = _puestos[i];
                if (e.Apariencia != 0 && e.Vivo(ronda)) return e.Apariencia;
            }
            return 0;
        }

        /// <summary>Takes away the ones that have already expired and returns which they were.</summary>
        /// <param name="leTocaCaer">
        /// Which of the expired rows fall NOW. Without it, all of them. The turn start passes
        /// the rule the captures show: a row falls at the start of its caster's turn, not at
        /// the first turn of its round. Measured over the class captures on the rounds a
        /// monster opens -- the only ones that tell the two apart -- thirteen rows put by the
        /// player fall at his own turn and one at the monster's; and fifty-seven rows put by a
        /// summon fall at the summon's own turn.
        /// </param>
        public List<Buff> Barrer(int ronda, Func<Buff, bool> leTocaCaer = null)
        {
            // What has EXPIRED is swept away, not what «is not alive».
            //
            // It is not the same since delayed buffs exist: one that has not yet
            // started is not alive either, and with the earlier condition the broom swept it the first time
            // it went by, that is the turn after casting it.
            //
            // That is exactly what was seen with the Flecha Castigadora: its two bonuses appeared with
            // their countdown -the 3 and the 2- and on the next turn they disappeared leaving the chain
            // empty, without ever getting applied. They were born and the broom took them before it was
            // their turn to start.
            bool cae(Buff e) => Caducado(e, ronda) && (leTocaCaer == null || leTocaCaer(e));
            var caidos = _puestos.FindAll(cae);
            _puestos.RemoveAll(cae);
            SeVan(caidos);

            // A temporary state cannot outlive the buff that set it. It is kept if
            // there is still another live buff representing the same state.
            // A 952 falling puts nothing back and takes nothing away: the state it switched off
            // simply counts again.
            foreach (var caido in caidos)
            {
                if (caido.Estado == 0 || caido.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState) continue;
                if (!SigueHabiendo(caido.Estado)) _estados.Remove(caido.Estado);
            }
            return caidos;
        }

        /// <summary>Whether a row still puts this state -- a 952 switching it off does not count.</summary>
        private bool SigueHabiendo(int estado)
        {
            return _puestos.Any(e => e.Estado == estado
                                  && e.EffectId != Jondo.Unity.World.Combat.EffectSupport.DisableState);
        }

        /// <summary>
        /// Removes and returns delayed one-shot heals whose start round has arrived. They must be
        /// taken before the regular expiry sweep because a zero-duration effect expires one round
        /// after it starts.
        /// </summary>
        public List<Buff> TakeDueHealing(int round)
        {
            var due = _puestos.FindAll(e => e.PendingHealPoints > 0 && round >= e.EmpiezaEnRonda);
            _puestos.RemoveAll(e => e.PendingHealPoints > 0 && round >= e.EmpiezaEnRonda);
            return due;
        }

        /// <summary>
        /// Removes and returns the first pending row whose round has come, in the order they were
        /// put, or null. Like the delayed heals, before the expiry sweep: a pending row's expiry is
        /// its activation round, and the sweep would take it as merely expired. One at a time, so
        /// that what one of them does can still reach the ones behind it. <paramref name="atThisTurn"/>,
        /// when given, says which of the due rows go off at the turn starting now.
        /// </summary>
        public Buff TakeFirstDuePending(int round, Func<Buff, bool> atThisTurn = null)
        {
            int i = _puestos.FindIndex(e => e.Pendiente && round >= e.EmpiezaEnRonda && (atThisTurn == null || atThisTurn(e)));
            if (i < 0) return null;
            var due = _puestos[i];
            _puestos.RemoveAt(i);
            return due;
        }

        /// <summary>Whether a buff's time is up. One that has not started yet, is NOT.</summary>
        /// <remarks>A pending row never expires on its own: it goes when it goes off.</remarks>
        private static bool Caducado(Buff embrujo, int ronda)
            => !embrujo.Pendiente && embrujo.CaducaEnRonda >= 0 && ronda >= embrujo.CaducaEnRonda;

        public void Vaciar()
        {
            _puestos.Clear();
            _estados.Clear();
            Actitudes.Clear();
            _gradosDeActitud.Clear();
        }
    }
}
