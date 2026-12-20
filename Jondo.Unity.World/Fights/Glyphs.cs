using System;
using System.Collections.Generic;

namespace Jondo.Unity.World.Fights
{
    /// <summary>When what is laid on the ground fires.</summary>
    public enum Disparo
    {
        /// <summary>On stepping on it. The trap, which is also spent.</summary>
        AlPisar,

        /// <summary>On starting the turn on top of it.</summary>
        AlEmpezarElTurno,

        /// <summary>Both things: the aura glyph and the rune.</summary>
        AlPisarYAlEmpezar,

        /// <summary>At the end of the turn of whoever stands on it: the turn-end glyph (402).</summary>
        AlAcabarElTurno,

        /// <summary>
        /// Only as it is laid: a class spell's aura (1091). In the 429 aura glyphs of the captures
        /// not one 306 or 307 names one; what they do arrives right behind the 1091 itself.
        /// </summary>
        AlPonerse,

        /// <summary>
        /// Only when a spell sets it off (2023), and spent by it: a monster's rune. Capitan Meno's
        /// summoning runes (6804) are laid and set off in the same cast; fired again at the turn
        /// start of each monster they had brought, they brought five more every time.
        /// </summary>
        AlActivarse,
    }

    /// <summary>
    /// Something laid on the ground that casts a spell when someone touches it.
    /// </summary>
    /// <remarks>
    /// A single type for the catalogue's four families —the aura glyph (1091, 316 spells),
    /// the turn-start one (401, 142), the trap (400, 100) and the rune (2022, 65)— because
    /// measured, all four have EXACTLY the same shape:
    ///
    ///   diceNum   the spell it casts on firing
    ///   diceSide  that spell's grade
    ///   value     the colour, in RGB. The Avispero carries 16777215, which is pure white
    ///   duration  the rounds it lasts. -1 means it does not drop on its own
    ///   zoneDescr the footprint: the shape and the radius around the targeted cell
    ///   targetMask whom it affects
    ///
    /// The only thing telling them apart is WHEN they fire, and that fits in an enum. Making four
    /// classes with the same body would have been copying the hard part three times —the footprint, the
    /// expiry, the mask— to vary the easy one.
    /// </remarks>
    public sealed class Glifo
    {
        public Glifo(long dueno, IReadOnlyCollection<int> casillas, int hechizo, int grado,
                     int color, int caducaEnRonda, string mascara, Disparo cuando)
        {
            Dueno = dueno;
            Casillas = new HashSet<int>(casillas);
            Hechizo = hechizo;
            Grado = grado;
            Color = color;
            CaducaEnRonda = caducaEnRonda;
            Mascara = mascara ?? "";
            Cuando = cuando;
        }

        /// <summary>The cell it was aimed at: the f10 of its jwe 401. Minus one when unknown.</summary>
        public int Centro { get; set; } = -1;

        /// <summary>Who placed it. The damage it does is his.</summary>
        public long Dueno { get; }

        /// <summary>The identifier the client sees. The fight hands it out.</summary>
        public int Id { get; set; }

        public HashSet<int> Casillas { get; }
        public int Hechizo { get; }
        public int Grado { get; }
        public int Color { get; }

        /// <summary>The round in which it drops. Zero: it does not drop on its own.</summary>
        public int CaducaEnRonda { get; set; }

        public string Mascara { get; }
        public Disparo Cuando { get; }

        /// <summary>Whether it has already been spent. Traps are spent on the first step.</summary>
        public bool Gastado { get; set; }

        /// <summary>
        /// Whether the client has been told it is gone. A trap is taken off the board as it goes
        /// off, before its blows; the sweep after the walk finds it spent and must not say so twice.
        /// </summary>
        public bool QuitadaAvisada { get; set; }

        /// <summary>Does it fire with this?</summary>
        public bool SeDisparaAlPisar
            => !Gastado && (Cuando == Disparo.AlPisar || Cuando == Disparo.AlPisarYAlEmpezar);

        public bool SeDisparaAlEmpezarElTurno
            => !Gastado && (Cuando == Disparo.AlEmpezarElTurno || Cuando == Disparo.AlPisarYAlEmpezar);

        public bool SeDisparaAlAcabarElTurno => !Gastado && Cuando == Disparo.AlAcabarElTurno;

        /// <summary>The effect that laid it -- 400 trap, 401/402 glyph, 1091 aura, 1165 glyph, 2022 rune -- for 1026 and 2023.</summary>
        public int Tipo { get; set; }

        /// <summary>The fighters inside a monster's aura glyph: what it gave them goes when they leave.</summary>
        public HashSet<long> Dentro { get; } = new HashSet<long>();

        /// <summary>The spell that laid it, which a 2018 "Disipa los glifos" names in its die.</summary>
        public int HechizoQueLoPuso { get; set; }

        /// <summary>The grade of the spell that laid it, as its jwe 400 names it.</summary>
        public int GradoQueLoPuso { get; set; }

        /// <summary>
        /// Known to its owner's side alone: a trap, until it goes off -- «los adversarios podrán
        /// ver… casillas donde se active una trampa», the Sram's sheet. Its going off, and its
        /// going, are told only to whoever knows it.
        /// </summary>
        public bool SoloParaSuBando { get; set; }

        /// <summary>The sequence it was laid in (<see cref="FightInstance.LaidInThisSequence"/>), 0 for none.</summary>
        public int LaidInSequence { get; set; }

        /// <summary>
        /// The side that knows a mark of <see cref="SoloParaSuBando"/>, kept since it was laid: a
        /// dead summon leaves the fight, and its trap was then told gone to foes who never saw it.
        /// </summary>
        public int OwnerSide { get; set; } = -1;

        /// <summary>The laying row's zone, shape (its letter) and size: how a trap's jwe 400 draws it.</summary>
        public int ZoneShape { get; set; } = 'P';
        public int ZoneSize { get; set; }

        /// <summary>
        /// A prison glyph's (4040) rules, read only when <see cref="Tipo"/> is one: the laying row's
        /// dice. The 3.8.2.5 client keeps a prison mark's param1 as its walking rule and param2 as
        /// its spell rule (FightMark's constructor), and fills each cell's CellMarkData from them:
        /// 0 bars both ways (m_forbiddenEntryPrisonIds and m_forbiddenExitPrisonIds for walking,
        /// m_forbiddenSpellCastIntoPrisonIds and ...OutOfPrisonIds for spells), 1 and 2 one way
        /// each (walking: 1 no way out, 2 no way in; spells: 1 none cast in, 2 none cast out --
        /// gbc.bjct..bjcy). INFERRED: the server hands the row's dice as the mark's params, as it
        /// does a portal's (only 0, 1 and 2 occur in the data's 4040 rows).
        /// </summary>
        public int PrisonWalking { get; set; }
        public int PrisonSpells { get; set; }

        /// <summary>The trap is spent; the glyph stays until it expires.</summary>
        public bool SeGastaAlDispararse => Cuando is Disparo.AlPisar or Disparo.AlActivarse;

        public bool Cubre(int casilla) => Casillas.Contains(casilla);

        public override string ToString()
            => $"glyph {Id} of {Dueno}: spell {Hechizo} grade {Grado} on {Casillas.Count} cell(s)";
    }
}
