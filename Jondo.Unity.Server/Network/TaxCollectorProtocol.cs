using System;
using System.Collections.Generic;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network
{
    /// <summary>Shared collector constants and the legacy alliance defence list. Collector events use TaxCollectorMessages.</summary>
    public static class TaxCollectorProtocol
    {
        /// <summary>The monster a tax collector is fought as: 3859, «Recaudador», the f3 of its identity.</summary>
        public const int Monster = 3859;

        /// <summary>Its bones on a map and in a fight: 7312 in the jss, 7313 in the jxg of the attack.</summary>
        public const int MapBones = 7312;
        public const int FightBones = 7313;

        /// <summary>Its scale, the "s" (115) of both looks.</summary>
        public const int Scale = 115;

        /// <summary>
        /// What it can carry and its prospecting, the ion's f2 and f5: 1000 and 200 for the tax
        /// collector talked to in the capture, which is all a tax collector has before any equipment.
        /// </summary>
        public const int MaxPods = 1000;
        public const int Prospecting = 200;

        /// <summary>
        /// The breed a tax collector carries as a fighter of the alliance fights' list (lpc f7): -5,
        /// whose name is then read as its two name ids (ffc.bdjn) and whose slot shows the tax
        /// collector's icon (AllianceFightUi.BindCharacterSlot). It went as the level, which no one
        /// reads for that.
        /// </summary>
        public const int FighterListMarker = -5;

        /// <summary>
        /// A prism's breed in the same list: -2, the other one the slot treats as no player. Its
        /// name is its monster, «3451», which AllianceFightUi.GetFighterName writes as «Prisma».
        /// </summary>
        public const int PrismListMarker = -2;

        /// <summary>Legacy refusal shared by the prism windows.</summary>
        public const int ErrorNoRights = 3;

        /// <summary>The kind of an alliance fight (lci.f1, lcg): a tax collector's, a prism's.</summary>
        public const int FightOfTaxCollector = 0;
        public const int FightOfPrism = 1;

        /// <summary>
        /// The side of an alliance fight's fighter (mdx.f3, lbl): ffc.bdjs puts 0 among the
        /// attackers and 1 among the defenders, where the first one is the tax collector itself.
        /// </summary>
        public const int SideAttackers = 0;
        public const int SideDefenders = 1;

        /// <summary>
        /// An alliance fight's phase (lgp.f2): the UI runs a countdown to the lgp's f1 for phase 1
        /// (AllianceFightUi.PrepareOneFightData), and for no other.
        /// </summary>
        public const int PhaseWaiting = 1;
        public const int PhaseFighting = 2;

        // ─── The look ───────────────────────────────────────────────────────────

        /// <summary>
        /// A tax collector's look as a look string: its bones, its alliance's symbol as a skin, and
        /// two colours of the emblem -- 8 the emblem's f5, 7 its f3 --, at its scale.
        /// </summary>
        /// <remarks>
        /// Both looks of the captures: «Alliance2» (symbol 104, f5 11862276, no f3) dresses its tax
        /// collector with skin 1647 and colours 0x08b50104 and 0x07000000; «Alliance-3» (136,
        /// f3 1002575, f5 16630094) with 1762 and 0x08fdc14e, 0x070f4c4f. 1647 and 1762 are the
        /// skins of those two symbols in the client's EmblemSymbols.
        /// </remarks>
        public static string LookString(AllianceStore.Alliance alliance, int bones)
        {
            int skin = alliance == null ? 0 : AllianceData.SkinOfSymbol(alliance.EmblemSymbol);
            int symbolColour = alliance?.EmblemSymbolRgb ?? 0;
            int background = alliance?.EmblemBackground ?? 0;
            return $"{{{bones}|{(skin > 0 ? skin.ToString() : "")}|8={symbolColour},7={background}|{Scale}}}";
        }

        /// <summary>The look block (lhg) of a tax collector, never grown by Hardcore.</summary>
        public static Pb Look(AllianceStore.Alliance alliance, int bones)
            => ConnectionProtocol.MonsterLook(LookString(alliance, bones), hardcore: false);

        /// <summary>
        /// The seven kinds of item a tax collector wears, by the slot they go in (lec.f1): the
        /// item types of superType 69 -- tunic, plate, banner, daggers, saddlebags, chests and
        /// horseshoes. The hks measures two of them: chests (279) in 5 and saddlebags (280) in 4.
        /// </summary>
        public static readonly IReadOnlyDictionary<int, int> SlotOfType = new Dictionary<int, int>
        {
            [277] = 0, [274] = 1, [275] = 2, [276] = 3, [280] = 4, [279] = 5, [273] = 6,
        };

        /// <summary>A refusal (hla): { f1 why }.</summary>
        public static byte[] BuildError(int reason) => Pb.New().VarIfNotZero(1, reason).Build();

        // ─── The alliance fights' list ──────────────────────────────────────────

        /// <summary>
        /// Which alliance fight (lci): f1 its kind, f2 the map it is about, f4 the fight. The
        /// client keys the fight by f2 and draws f4 as a short (ffc.bdjo).
        /// </summary>
        public static Pb FightKey(int kind, long mapId, long fightId)
            => Pb.New().VarIfNotZero(1, kind).Var(2, mapId).Var(4, fightId);

        /// <summary>Its phase (lgp): f1 when it ends, in milliseconds, f2 which.</summary>
        public static Pb Phase(int phase, long endsMs)
            => Pb.New().VarIfNotZero(1, endsMs).VarIfNotZero(2, phase);

        /// <summary>
        /// A person in the list (lpg): { f1 { f2 name, f3 level, f4 { f6 look, f7 breed } }, f2 id },
        /// read off gk.mwi, which takes the name from f2, the level from f3 and the look and breed
        /// from the f4.
        /// </summary>
        /// <remarks>
        /// The f4 is one of the person's oneof (lpe: f4 lpc a fighter, f5 lon a member's details,
        /// f6 ldt a rank). It went as f6, a rank: gk.mwi read the absent fighter without a null
        /// check, threw, and the alliance window's «Attacks» tab stayed empty. The breed draws the
        /// slot's class head and names the class in its tooltip; without it the slot was blank.
        /// </remarks>
        public static Pb Fighter(long id, string name, int level, byte[] look, int breed)
            => Pb.New()
                .Msg(1, Pb.New()
                    .Str(2, name ?? "")
                    .Var(3, level)
                    .Msg(4, Pb.New().Bytes(6, look ?? Array.Empty<byte>()).VarIfNotZero(7, breed)))
                .Var(2, id);

        /// <summary>
        /// The tax collector in the list: its two name ids as its name, "z,31" for 35 and 109, its
        /// fight's level and the breed -5, which is how the client tells it from a person.
        /// </summary>
        /// <remarks>
        /// The client reads that name as two ids in base 36 split by a comma: ffc.bdjh is
        /// pu.pgp(name.Split(a.bb())[i]), with a.bb() "," and pu.pgp a base-36 reader, both seen in
        /// the running client («35,220» gave 113 and 2664). It went as "35 109", then "35,220": the
        /// first split gave one piece and threw IndexOutOfRangeException, the second looked up
        /// names 113 and 2664 that do not exist and threw NullReferenceException. Either way ffc
        /// dropped every mdx and mdu, and the attacks tab counted the fight but drew no line, so
        /// no defender could join.
        /// </remarks>
        public static Pb TaxCollectorFighter(TaxCollectorStore.TaxCollector tc, AllianceStore.Alliance alliance)
            => Fighter(tc.ContextId, NameIds(tc.FirstNameId, tc.LastNameId), LevelOf(Monster),
                       Look(alliance, MapBones).Build(), FighterListMarker);

        /// <summary>A tax collector's two name ids as the alliance fights' list names it: "z,31" for 35 and 109.</summary>
        public static string NameIds(int firstNameId, int lastNameId) => Base36(firstNameId) + "," + Base36(lastNameId);

        private static string Base36(long value)
        {
            if (value == 0) return "0";
            const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
            bool negative = value < 0;
            ulong rest = negative ? (ulong)(-value) : (ulong)value;
            var text = new System.Text.StringBuilder();
            while (rest > 0) { text.Insert(0, digits[(int)(rest % 36)]); rest /= 36; }
            return negative ? "-" + text : text.ToString();
        }

        /// <summary>A monster's first grade's level, as its fight has it; 1 when it is not loaded.</summary>
        internal static int LevelOf(int monster)
        {
            var data = MobSpawnManager.GetMonsterData(monster);
            return data == null || data.Grades.Count == 0 ? 1 : data.Grades[0].Level;
        }

        /// <summary>
        /// One fight of the list (lgz): f1 the defenders, the tax collector first, f2 the attackers,
        /// f3 the phase, f4 which. bi.moj puts f1 where ffc.bdjn reads the tax collector from.
        /// </summary>
        public static Pb FightLine(Pb key, Pb phase, IEnumerable<Pb> defenders, IEnumerable<Pb> attackers)
        {
            var line = Pb.New();
            foreach (var defender in defenders) line.Msg(1, defender);
            foreach (var attacker in attackers) line.Msg(2, attacker);
            return line.Msg(3, phase).Msg(4, key);
        }

        /// <summary>The whole list (mdu), what the fights' tab gets on opening: { f1 each fight }.</summary>
        public static byte[] BuildFights(IEnumerable<Pb> lines)
        {
            var mdu = Pb.New();
            foreach (var line in lines) mdu.Msg(1, line);
            return mdu.Build();
        }

        /// <summary>A fight added to the list (meh): { f1 which, f2 its phase }.</summary>
        public static byte[] BuildFightAdded(Pb key, Pb phase) => Pb.New().Msg(1, key).Msg(2, phase).Build();

        /// <summary>A fight gone from the list (mdv): { f1 which }.</summary>
        public static byte[] BuildFightRemoved(Pb key) => Pb.New().Msg(1, key).Build();

        /// <summary>A fighter in (mdx): { f1 the fighter, f2 which fight, f3 his side }.</summary>
        public static byte[] BuildFighterAdded(Pb fighter, Pb key, int side)
            => Pb.New().Msg(1, fighter).Msg(2, key).VarIfNotZero(3, side).Build();

        /// <summary>A fighter out (meu): { f1 his id, f3 which fight } -- fgv.bewh reads the f3.</summary>
        public static byte[] BuildFighterRemoved(long fighter, Pb key) => Pb.New().Var(1, fighter).Msg(3, key).Build();

        /// <summary>A fight's phase changed (met): { f1 which, f3 the phase }.</summary>
        public static byte[] BuildPhase(Pb key, Pb phase) => Pb.New().Msg(1, key).Msg(3, phase).Build();

        /// <summary>
        /// The fight a request names (mer, mea, med): their f1 is the lci. Returns its map and its
        /// fight; zero for what is not there.
        /// </summary>
        public static (long MapId, long FightId) ReadFightKey(byte[] request)
        {
            long map = 0, fight = 0;
            if (request == null) return (0, 0);
            var lci = ProtoMessage.Parse(request).Fields.Find(f => f.FieldNumber == 1 && f.WireType == 2);
            if (lci == null) return (0, 0);
            foreach (var field in ProtoMessage.Parse(lci.BytesValue).Fields)
            {
                if (field.WireType != 0) continue;
                if (field.FieldNumber == 2) map = field.VarIntValue;
                else if (field.FieldNumber == 4) fight = field.VarIntValue;
            }
            return (map, fight);
        }
    }
}
