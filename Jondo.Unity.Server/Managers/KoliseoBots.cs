using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The Koliseo's JondoBots: characters of a random class, level 200 and geared far beyond any
    /// set, played by the server's tactics, for the Koliseo's own "1v1 against a JondoBot" card.
    /// </summary>
    /// <remarks>
    /// Asked for as such (2026-09-27): a random class, always level 200, 12 AP, 6 MP, 1500 in
    /// every element and 6666 life. The rest of an "optimised level 200 set" is INFERRED and in
    /// the constants below: +6 range, 30 % critical, 20 % resistance in every element, and the
    /// initiative of four 1500s.
    ///
    /// A JondoBot is a fighter like a character -- shown with the character identity and the look
    /// of its class, one variant of each spell pair picked at random, every spell at its level-200
    /// grade, its class's passive and initial spells -- with no session and no row in
    /// Characters; <see cref="Fighter.IsBot"/> is what tells the fight to play it with the
    /// monsters' tactics (<see cref="MonsterTactics"/>), which weigh every spell it can pay for
    /// against every target and cell. Its ids sit far above any character's so nothing mistakes
    /// one for the other.
    /// </remarks>
    public static class KoliseoBots
    {
        public const int Level = 200;
        public const int ActionPoints = 12;
        public const int MovementPoints = 6;
        public const int Elements = 1500;
        public const int Life = 6666;
        public const int Range = 6;
        public const int Critical = 30;
        public const int Resistance = 20;

        /// <summary>
        /// Summons on top of the one every character has: what a summoner's optimized set of
        /// level 200 gives. Without them an Osamodas JondoBot had one creature out at a time.
        /// </summary>
        public const int Summons = 3;

        /// <summary>The first id a JondoBot gets; characters are nowhere near it.</summary>
        public const long FirstId = 900_000_000_000_000;

        /// <summary>The classes' names as the Spanish client writes them, for the bot's own.</summary>
        private static readonly Dictionary<int, string> ClassNames = new()
        {
            [1] = "Feca", [2] = "Osamodas", [3] = "Anutrof", [4] = "Sram", [5] = "Xelor", [6] = "Zurcarák",
            [7] = "Aniripsa", [8] = "Yopuka", [9] = "Ocra", [10] = "Sadida", [11] = "Sacrógrito",
            [12] = "Pandawa", [13] = "Tymador", [14] = "Zobal", [15] = "Steamer", [16] = "Selatrop",
            [17] = "Hipermago", [18] = "Uginak", [20] = "Forjalanza",
        };

        /// <summary>
        /// The looks a JondoBot of each class can wear: the notable NPCs of that class -- placed in
        /// the world, with something to say, and dressed (three skins or more), the class read off
        /// the body skin every humanoid look starts with. Built once, when first asked for.
        /// </summary>
        private static Dictionary<int, List<Npcs.Spawn>>? _npcLooks;
        private static readonly object _looksGate = new();

        /// <summary>The notable NPCs a JondoBot of this class can look like; empty when there are none.</summary>
        public static IReadOnlyList<Npcs.Spawn> NpcLooksOf(int breed)
        {
            lock (_looksGate)
            {
                // Not kept empty: asked before the NPCs are read, it is built again once they are.
                if (_npcLooks == null || (_npcLooks.Count == 0 && Npcs.Count > 0))
                {
                    var bodies = new Dictionary<long, int>();
                    foreach (int b in SpellTable.ClassBreeds)
                        for (int sex = 0; sex < 2; sex++)
                        {
                            var look = BreedLookCatalog.Get(b, sex);
                            if (look != null && look.Skins.Count > 0) bodies[look.Skins[0]] = b;
                        }
                    _npcLooks = new Dictionary<int, List<Npcs.Spawn>>();
                    var seen = new HashSet<int>();
                    foreach (var spawn in Npcs.AllSpawns)
                    {
                        if (spawn.Bones != 1 || spawn.Skins.Length < 3 || !seen.Add(spawn.NpcId)) continue;
                        if (!bodies.TryGetValue(spawn.Skins[0], out int of)) continue;
                        if ((Npcs.TemplateOf(spawn.NpcId)?.DialogMessageId ?? 0) == 0) continue;
                        if (!_npcLooks.TryGetValue(of, out var list)) _npcLooks[of] = list = new List<Npcs.Spawn>();
                        list.Add(spawn);
                    }
                }
                return _npcLooks.TryGetValue(breed, out var found) ? found : new List<Npcs.Spawn>();
            }
        }

        /// <summary>One JondoBot: who it is before it fights.</summary>
        public sealed class Spec
        {
            public long Id { get; init; }
            public int Breed { get; init; }
            public int Sex { get; init; }
            public string Name { get; init; } = "";
            /// <summary>The level it fights at: its own, or that of whom it fills a place for.</summary>
            public int Level { get; init; } = KoliseoBots.Level;
            public IReadOnlyDictionary<int, int> Choices { get; init; } = new Dictionary<int, int>();

            /// <summary>The NPC it looks like, if its class has a notable one; else its class's look.</summary>
            public Npcs.Spawn? LooksLike { get; init; }

            /// <summary>What it wears that shows: the hat, cape and shield of one set (see <see cref="Outfits"/>).</summary>
            public Outfit? Wears { get; init; }

            /// <summary>What it rides: a mount of mounts.json, or an appearance one.</summary>
            public Mounts.Look? Rides { get; init; }
            public Cosmetics.PieceLook? RidesAppearance { get; init; }
        }

        // ─── What it wears and rides ────────────────────────────────────────────────────

        /// <summary>A JondoBot's size, in percent of a character's: half again as big.</summary>
        public const int Size = 150;

        /// <summary>The item types that show on a character: hat, cape and shield.</summary>
        public static readonly int[] VisibleTypes = { 16, 17, 82 };

        /// <summary>The least level of a set a JondoBot wears: the epic ones, not a beginner's.</summary>
        public const int OutfitLevel = 100;

        /// <summary>The visible pieces of one set, each with the skin it puts on.</summary>
        public sealed record Outfit(int SetId, int Level, IReadOnlyList<(int Type, int Item, int Skin)> Pieces);

        private static List<Outfit>? _outfits;
        private static readonly object _outfitsGate = new();

        /// <summary>
        /// The outfits a JondoBot can wear: the sets of level 100 or more with two visible pieces
        /// or more whose skin is known (equipment_skins.json, its doubtful rows left out) -- a whole
        /// set's hat, cape and shield rather than three pieces of three sets.
        /// </summary>
        public static IReadOnlyList<Outfit> Outfits
        {
            get
            {
                lock (_outfitsGate)
                {
                    if (_outfits != null) return _outfits;
                    var found = new List<Outfit>();
                    foreach (int setId in ItemSets.Ids)
                    {
                        if (!ItemSets.TryGetItems(setId, out var items)) continue;
                        var pieces = new List<(int Type, int Item, int Skin)>();
                        int level = 0;
                        foreach (int item in items)
                        {
                            var template = Forgemagic.TemplateOf(item);
                            if (template == null) continue;
                            level = Math.Max(level, template.Level);
                            int skin = EquipmentSkins.SkinOf(item);
                            if (skin > 0 && VisibleTypes.Contains(template.Type) && pieces.All(p => p.Type != template.Type))
                                pieces.Add((template.Type, item, skin));
                        }
                        if (pieces.Count >= 2 && level >= OutfitLevel) found.Add(new Outfit(setId, level, pieces));
                    }
                    return _outfits = found;
                }
            }
        }

        /// <summary>A set to wear and a mount to ride, drawn for a new JondoBot.</summary>
        private static (Outfit? Wears, Mounts.Look? Rides, Cosmetics.PieceLook? RidesAppearance) Dress()
        {
            var outfits = Outfits;
            var mounts = Mounts.AllLooks;
            // Appearance mounts that paint themselves in their rider's colours are left out: the
            // look has no rider's colours to give them.
            var appearance = Cosmetics.MountLooks.Where(m => m.Bones != 0 && !m.ColorsFromWearer).ToList();
            lock (_dice)
            {
                var wears = outfits.Count > 0 ? outfits[_dice.Next(outfits.Count)] : null;
                int pool = mounts.Count + appearance.Count;
                if (pool == 0) return (wears, null, null);
                int pick = _dice.Next(pool);
                return pick < mounts.Count ? (wears, mounts[pick], null) : (wears, null, appearance[pick - mounts.Count]);
            }
        }

        /// <summary>
        /// A JondoBot's look: its NPC's body (or its class's), the set it wears over it -- each
        /// piece in place of whatever the NPC had on that slot, not on top of it --, half again as
        /// big, and on its mount, as big too.
        /// </summary>
        public static byte[] LookOf(Spec spec, bool onFoot = false)
            => CharacterLookBuilder.WriteLook(SemanticLookOf(spec, onFoot)).Build();

        private static Jondo.Unity.Protocol.Game.EntityLook SemanticLookOf(Spec spec, bool onFoot = false)
        {
            long bones;
            List<long> skins, colors, scales;
            if (spec.LooksLike != null)
            {
                bones = spec.LooksLike.Bones;
                skins = spec.LooksLike.Skins.ToList();
                colors = spec.LooksLike.Colors.ToList();
                scales = spec.LooksLike.Scales.ToList();
            }
            else
            {
                var breed = BreedLookCatalog.Get(spec.Breed, spec.Sex);
                bones = breed?.Bones ?? 1;
                skins = breed?.Skins.ToList() ?? new List<long>();
                int head = HeadTable.SkinFor(HeadTable.DefaultHeadId(spec.Breed, spec.Sex), spec.Breed, spec.Sex);
                if (head > 0) skins.Add(head);
                colors = CharacterLookBuilder.IndexedColors(spec.Breed, spec.Sex);
                scales = breed?.Scales.ToList() ?? new List<long>();
            }

            if (spec.Wears != null)
            {
                var covered = new HashSet<int>(spec.Wears.Pieces.Select(p => p.Type));
                // The body keeps its first skin whatever: it is the body, which picks the rig.
                for (int i = skins.Count - 1; i >= 1; i--)
                {
                    int skin = (int)skins[i];
                    int type = EquipmentSkins.TypeOfSkin(skin);
                    if (type == 0) type = Cosmetics.ItemTypeOfSkin(skin);
                    if (covered.Contains(type)) skins.RemoveAt(i);
                }
                skins.AddRange(spec.Wears.Pieces.Select(p => (long)p.Skin));
            }

            if (scales.Count == 0) scales.Add(100);
            scales = scales.Select(s => s * Size / 100).ToList();

            Mounts.Look? rides = spec.Rides == null || onFoot ? null : new Mounts.Look
            {
                MountId = spec.Rides.MountId,
                Bones = spec.Rides.Bones,
                Scale = (spec.Rides.Scale > 0 ? spec.Rides.Scale : 100) * Size / 100,
                Colors = spec.Rides.Colors,
            };
            Cosmetics.PieceLook? appearance = spec.RidesAppearance == null || onFoot ? null : new Cosmetics.PieceLook
            {
                Bones = spec.RidesAppearance.Bones,
                Scale = (spec.RidesAppearance.Scale > 0 ? spec.RidesAppearance.Scale : 100) * Size / 100,
                Skin = spec.RidesAppearance.Skin,
                Colors = spec.RidesAppearance.Colors,
            };
            return CharacterLookBuilder.Compose(bones, skins, colors, scales, rides, appearance);
        }

        private static readonly ConcurrentDictionary<long, Spec> _alive = new();
        private static long _lastId = FirstId;
        private static readonly Random _dice = new();

        /// <summary>Whether an id is a JondoBot's.</summary>
        public static bool IsBot(long id) => id >= FirstId;

        /// <summary>A JondoBot waiting for, or in, a fight.</summary>
        public static Spec? Of(long id) => _alive.TryGetValue(id, out var spec) ? spec : null;

        /// <summary>How many of the classes a player last faced are left out of his next draw.</summary>
        public const int RecentClasses = 8;

        /// <summary>The classes each player has faced last, newest last.</summary>
        private static readonly ConcurrentDictionary<long, List<int>> _faced = new();

        /// <summary>
        /// A new JondoBot, of a class drawn at random (or the one given). Drawn for a player, it is
        /// none of the last <see cref="RecentClasses"/> he faced: a fair draw among nineteen gave
        /// the same player four Forjalanzas in nine fights, twice two in a row.
        /// </summary>
        public static Spec Create(int breed = 0, long against = 0, int level = Level)
        {
            var classes = SpellTable.ClassBreeds;
            if (breed == 0 || !classes.Contains(breed))
            {
                lock (_dice)
                {
                    var recent = against != 0 && _faced.TryGetValue(against, out var faced) ? faced : new List<int>();
                    var fresh = classes.Where(c => !recent.Contains(c)).ToList();
                    if (fresh.Count == 0) fresh = classes.ToList();
                    breed = fresh.Count > 0 ? fresh[_dice.Next(fresh.Count)] : 8;
                }
            }
            if (against != 0)
            {
                var faced = _faced.GetOrAdd(against, _ => new List<int>());
                lock (faced)
                {
                    faced.Remove(breed);
                    faced.Add(breed);
                    if (faced.Count > RecentClasses) faced.RemoveAt(0);
                }
            }
            var choices = new Dictionary<int, int>();
            int sex;
            lock (_dice)
            {
                foreach (var pair in SpellTable.PairsOf(breed))
                    choices[pair.Id] = _dice.Next(2) == 0 ? pair.Base : pair.Variant;
                sex = _dice.Next(2);
            }
            var looks = NpcLooksOf(breed);
            Npcs.Spawn? npc = null;
            if (looks.Count > 0) lock (_dice) npc = looks[_dice.Next(looks.Count)];
            var (wears, rides, ridesAppearance) = Dress();
            var spec = new Spec
            {
                Id = System.Threading.Interlocked.Increment(ref _lastId),
                Breed = breed,
                Level = Math.Clamp(level, 1, Level),
                Sex = npc != null ? (BreedLookCatalog.Get(breed, 1)?.Skins.FirstOrDefault() == npc.Skins[0] ? 1 : 0) : sex,
                Name = "JondoBot " + (ClassNames.TryGetValue(breed, out var name) ? name : breed.ToString()),
                Choices = choices,
                LooksLike = npc,
                Wears = wears,
                Rides = rides,
                RidesAppearance = ridesAppearance,
            };
            _alive[spec.Id] = spec;
            return spec;
        }

        /// <summary>A JondoBot gone: its fight is over, or never was.</summary>
        public static void Forget(long id) => _alive.TryRemove(id, out _);

        /// <summary>The spells a JondoBot knows: a level-200 character's of its class, with its picks.</summary>
        public static List<(int Spell, int Grade)> SpellsOf(Spec spec)
            => SpellTable.KnownFor(spec.Breed, spec.Level, spec.Choices).Select(k => (k.SpellId, k.Grade)).ToList();

        // The queued spec can be forgotten before this fight stops showing its fighter.
        private sealed record Looks(Jondo.Unity.Protocol.Game.EntityLook Normal, Jondo.Unity.Protocol.Game.EntityLook OnFoot);
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Fighter, Looks> FighterLooks = new();
        internal static Jondo.Unity.Protocol.Game.EntityLook? PlacementLook(Fighter fighter, bool onFoot = false)
            => FighterLooks.TryGetValue(fighter, out var look) ? (onFoot ? look.OnFoot : look.Normal) : null;

        /// <summary>The JondoBot as a fighter, full of life and points, ready from the start.</summary>
        public static Fighter BuildFighter(Spec spec)
        {
            var look = SemanticLookOf(spec);
            var onFoot = SemanticLookOf(spec, onFoot: true);
            // Below 200 its sheet shrinks as a character's does: life and elements with level and gear alike, the
            // points and the percentages slower. The curve is INFERRED.
            double part = spec.Level / (double)Level;
            int life = (int)Math.Round(Life * Math.Pow(part, 1.5)), elements = (int)Math.Round(Elements * Math.Pow(part, 1.5));
            int actionPoints = 6 + (int)Math.Round((ActionPoints - 6) * part), movementPoints = 3 + (int)Math.Round((MovementPoints - 3) * part);
            int resistance = (int)Math.Round(Resistance * part);
            var fighter = new Fighter
            {
                Id = spec.Id,
                Name = spec.Name,
                Breed = spec.Breed,
                Sex = spec.Sex,
                Level = spec.Level,
                MaxHP = life,
                CurrentHP = life,
                MaxAP = actionPoints,
                CurrentAP = actionPoints,
                MaxMP = movementPoints,
                CurrentMP = movementPoints,
                Strength = elements,
                Intelligence = elements,
                Chance = elements,
                Agility = elements,
                Initiative = elements * 4,
                Range = (int)Math.Round(Range * part),
                CriticalBonus = (int)Math.Round(Critical * part),
                EarthResPct = resistance,
                FireResPct = resistance,
                WaterResPct = resistance,
                AirResPct = resistance,
                NeutralResPct = resistance,
                LookBoneId = 744,
                IsMonster = false,
                IsBot = true,
                IsReady = true,
                BotLook = CharacterLookBuilder.WriteLook(look).Build(),
                BotLookOnFoot = CharacterLookBuilder.WriteLook(onFoot).Build(),
            };
            FighterLooks.Add(fighter, new(look, onFoot));

            // The rest of the sheet as a character's is filled: flee and tackle a tenth of agility,
            // and the erosion every fighter starts with.
            fighter.Otras[78] = elements / 10;
            fighter.Otras[79] = elements / 10;
            fighter.Otras[75] = Fighter.ErosionBase;
            fighter.Otras[26] = Summons;

            var spells = SpellsOf(spec);
            foreach (var (spell, grade) in spells)
            {
                fighter.SpellIds.Add(spell);
                fighter.SpellGrades[spell] = grade;
            }

            // Its class's own, as a character's: the initial spells of its picks, the passive last.
            int passive = ClassPassives.PassiveOf(spec.Breed);
            foreach (var (spell, grade) in ClassPassives.ForFight(spec.Breed, spells, fighter.Level))
                if (spell != passive) fighter.Buffs.PonerActitud(spell, grade);
            // At the grade its level gives it, as a character's (SpellTable.PassiveGrade): put at
            // grade 1, a level-200 Pandawa carried for +10 power instead of his +50.
            if (passive != 0) fighter.Buffs.PonerActitud(passive, SpellTable.PassiveGrade(passive, fighter.Level));

            // A Beliade bot follows a lineage of its own, at its last level: its belaura and its spell.
            var lineages = Lineages.OfBreed(spec.Breed);
            if (lineages.Count > 0)
            {
                var lineage = lineages[Random.Shared.Next(lineages.Count)];
                foreach (var (spell, grade) in Lineages.StartingAt(lineage, lineage.MaxLevel)) fighter.Buffs.PonerActitud(spell, grade);
                foreach (var (spell, grade) in Lineages.CastableAt(lineage, lineage.MaxLevel))
                {
                    fighter.SpellIds.Add(spell);
                    fighter.SpellGrades[spell] = grade;
                }
            }
            return fighter;
        }
    }
}
