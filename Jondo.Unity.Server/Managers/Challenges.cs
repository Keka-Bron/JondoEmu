using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Fight challenges: what is chosen in placement and gives a bonus on winning.
    ///
    /// ─── Where they come from ───────────────────────────────────────────────────────────────
    ///
    /// From the client's table -- 842 entries in 3.6.10.10, 864 in 3.8.2.5 --, with their names and
    /// descriptions already translated: AssetImport/catalogue.py writes it out. Each challenge carries
    /// two criteria in a very short language of its own: <c>activacion</c> says when it can be offered
    /// and <c>cumplimiento</c> what has to be done to achieve it.
    ///
    /// ─── The percentage is NOT in the client ────────────────────────────────────────────────
    ///
    /// The table carries no bonus: the percentage is set by the server and travels on the wire inside
    /// the ldd. So here there are only those of the FIFTEEN challenges seen going by, and it is their
    /// base value: the same challenge sometimes comes out with sixty more points -- in the anomaly they
    /// all carry them --, and that modifier has not been possible to reconstruct.
    ///
    /// That is why the emulator offers ONLY those fifteen. Offering the eight hundred with a made-up
    /// number would be worse: the player would see a challenge promising a bonus nobody has measured.
    ///
    /// ─── When a challenge can be offered ────────────────────────────────────────────────────
    ///
    /// The activation criterion explains why poutchs give no challenges: nearly all require
    /// <c>GL&gt;4,0</c>, that is a group level above four, and against a level 1 poutch it is not
    /// reached. There are some requiring a specific monster (<c>GM&gt;0,1185,1</c>); those are not
    /// offered here, because the real server IMPOSES them, it does not propose them, and that is
    /// another story. The 3.8 dungeons' challenges name their room instead of a monster
    /// (<c>Gm=id,246415360&amp;Gm=d</c>, the Pozo de las Sombralmas' normal-mode boss room): those
    /// are imposed on that map.
    /// </summary>
    public static class Challenges
    {
        /// <summary>A challenge from the client's table.</summary>
        public sealed class Challenge
        {
            public int Id { get; init; }
            public string Name { get; init; } = "";
            public string Description { get; init; } = "";
            public int Category { get; init; }

            /// <summary>Which ones it cannot live with. It rules among the ones locked in, not among those offered.</summary>
            public IReadOnlyList<int> Incompatible { get; init; } = Array.Empty<int>();

            /// <summary>When it can be offered, in the table's short language.</summary>
            public string Activation { get; init; } = "";

            /// <summary>What has to be done to meet it. Nobody checks it yet.</summary>
            public string Completion { get; init; } = "";

            /// <summary>The bonus it promises, as a percentage. Zero if it has not been measured.</summary>
            public int Percent { get; set; }

            /// <summary>Does the percentage come from the wire, or did we set it?</summary>
            public bool PercentMeasured { get; set; }

            /// <summary>Group level above which it can be offered. Zero if not needed.</summary>
            public int MinGroupLevel { get; init; }

            /// <summary>Only valid inside a dungeon.</summary>
            public bool DungeonOnly { get; init; }

            /// <summary>Requires a specific monster to be in the group.</summary>
            public bool NeedsMonster => Monsters.Count > 0;

            /// <summary>Which monsters have to be in front for this challenge to exist.</summary>
            public IReadOnlyList<int> Monsters { get; init; } = Array.Empty<int>();

            /// <summary>
            /// The maps its activation names (<c>Gm=id,&lt;map&gt;</c>): the 3.8 dungeons' challenges
            /// name their normal-mode boss room instead of a monster, and are imposed there.
            /// </summary>
            public IReadOnlyList<long> Maps { get; init; } = Array.Empty<long>();

            /// <summary>Imposed by the content -- a monster in front, or the map it is fought on --, never proposed.</summary>
            public bool ImposedByContent => NeedsMonster || Maps.Count > 0;
            public bool CarriesAchievement => ImposedByContent && Category != 4;

            /// <summary>
            /// Can it be proposed? Its percentage must have been seen, it must not depend on a dungeon or a
            /// monster -- those are IMPOSED by the content, not proposed -- and it must carry a level threshold,
            /// which is the only thing that can be read from the criterion here.
            /// </summary>
            public bool Offerable => Percent > 0 && MinGroupLevel > 0 && !DungeonOnly && !ImposedByContent;

            // ─── How one the place imposes is judged ─────────────────────────────
            //
            // A boss's challenges are the usual ones under another number: the Jalató Real's
            // "Prudente" (121) carries the same criterion, letter for letter, as the generic
            // Prudente (40). So the 773 need no watcher each: each is matched to the watched one
            // it is equivalent to, and that one judges it. OnlyOffer fills this in.

            /// <summary>
            /// The watched challenge this one is equivalent to: itself for a generic one, its twin
            /// for a boss's, and zero when nobody can judge it.
            /// </summary>
            public int Kind { get; set; }

            /// <summary>"CK#monster": that monster -- or one of those -- has to fall first.</summary>
            public IReadOnlyList<int> KillFirst { get; set; } = Array.Empty<int>();

            /// <summary>"Ck#monster": that monster has to fall last.</summary>
            public IReadOnlyList<int> KillLast { get; set; } = Array.Empty<int>();

            /// <summary>"ST&lt;N": the fight has to be won before round N. Zero when there is no limit.</summary>
            public int TurnLimit { get; set; }

            /// <summary>
            /// The ones that ask for nothing but having come in few: "Solo", which is winning with
            /// one character and whose criterion says only "Ma=1". What there is to check, the
            /// activation already checks.
            /// </summary>
            public bool PartySizeOnly { get; set; }

            /// <summary>The rule wired by hand, for the ones that only state it in their description.</summary>
            public BossRule Rule { get; set; }

            /// <summary>
            /// Whether anybody judges it. One nobody does is not imposed: it would always come out won.
            /// A "Ma=1" one holds unless it is failed: by its rule here when it has one, otherwise by
            /// the client's own script whose 2877 (FightInvalidateChallenge) names it --
            /// <see cref="Handlers.ChallengeWatcher.FailAsync"/>.
            /// A script alone judges nothing when nothing casts it: the "[!] Validation / Invalidation
            /// Challenge" spells that fail the 3.8 dungeons' specials (33455, 33456, 33467, 33737) are
            /// cast by no spell, monster or class of the client's data.
            /// </summary>
            public bool Judged => Kind != 0 || KillFirst.Count > 0 || KillLast.Count > 0
                                  || TurnLimit > 0 || PartySizeOnly || Rule != BossRule.None;
        }

        /// <summary>
        /// The rules of the boss challenges whose criterion is "Ma=1", that is "a script handles
        /// it": what they ask is only in the description, read one by one. Here are the ones the
        /// fight can judge with what it already knows -- where each one ends, who hits whom and
        /// from where, who heals, who falls. Those that hang on a spell or a state of the boss's
        /// own are left out.
        /// </summary>
        public enum BossRule
        {
            None = 0,

            // Where the turn ends.
            EndInLineWithEnemy,
            PirateBarrelMark,
            ChouqueSwapDeadline,
            HellMinaElement,
            KimboGlyphFirst,
            VortexHour,
            OnlyLinkedShell,
            SeparatedNowel,
            OnlyHuntBoss,
            EndDiagonalToEnemy,
            NeverInLineWithEnemy,
            NeverLineOrDiagonalEnemy,
            NeverInLineWithAlly,
            NeverLineEnemyOrAlly,
            NeverDiagonalEnemyOrAlly,
            EndOnStartCell,
            RoninNoLivingCopies,
            AtMostTwoWeaknesses,
            OneBudHitPerAlly,
            NoBonbombHealing,
            EndNearEnemy5,
            EndFarFromAllies3,
            EndFarFromAllies4,
            OnlySpellDamageAndHealing,
            OneElementPerAlly,
            BeginOrEndInLineWithEnemy,
            KardorimSpecial,
            NoEnemyMpAttempt,
            NoEnemyMpOrRangeAttempt,
            NoEnemyApLoss,
            TakeRoot,
            FairBrawl,
            GloursonRestraint,
            EnemiesStartAdjacentFromRound2,
            EnemiesStartInAllySightFromRound2,
            StartAdjacentToBossFromRound2AndKillBossLast,
            RataCortadaDamageBetweenTurns,
            MalaSemillaSummonSecondTurn,
            LasoberanaEggKilledBeforeNextTurn,
            LesserRasgabolasMaxTwoAtBossTurn,
            EnemySwapsWithAllyBetweenTurns,
            EveryEnemyUsesNoMpTurnBeforeDeath,
            MalamebaMustDieBeforeItsTurn,
            PikabetoAtMostOneKepikaAtTurnEnd,

            // Who falls, and when.
            NoEnemyKilledBeforeRound6,
            NobodyKilledBeforeRound6,
            NoEnemySummonKilledByAlly,
            NoAllySummonKilledByEnemy,
            IncurableFightersOnlyKill,
            AtMostTwoEnemyResurrections,
            BossLastAndBelowHalfForOtherKills,
            ReturnDisplacement,
            FleaOncePerRound,
            SameDieFace,
            InkRegency,
            PaperRegency,
            KeepAshiMagariAlive,
            KeepSummonedScythesAlive,
            KeepCelestialSummonsAlive,
            ClearWaveBeforeNextArrival,
            DefeatIlyzaelleBeforeThirdReinforcement,
            VulnerableAtSecondWave,

            // Heals.
            NoHealEnemies,
            NoHealAllies,

            // Damage.
            NoRangedDamageToEnemies,
            NoMeleeDamageToEnemies,
            NoRangedDamageToBoss,
            NoPushDamageToEnemies,
            NoPushDamageToAllies,
            NoDamageToEnemySummons,
            NoDamageWhileEnemySummons,
            BossUntouchedUntilAlone,
            MinotauroroUntouchedWhileTofuAlive,
            DamageInLine,
            RequireIntrepidEnemy,
            WindSchoolDistance,
            KeepFiresOut,
            EachAllyGhouled,
            MoonPhaseKills,
            MiseryFirstAndCollect,
            DemonicArmFinish,
            DamageInLineOrDiagonal,
            DamageOnlyToAdjacentFighters,
            DamageFarFromAllies,
            DamageFarFromEnemies,
            SkeunkDolls,
            RoyalHeal,
            BelladonnaSight,
            NoEnemyFriendlyFire,
            MaxiluboThreeHitsPerEnemy,
            UshOneHitPerEnemyPerRound,
            OnlyDamageBossUntilItDies,
            OnlyDamageBossWhileRoyalCarrotIsAlive,
            NoDamageToCucurbiturrets,

            // Displacement.
            NoEnemyPushOrPull,
            PandalaField,
            NoAllyDisplacement,
            PushOrPullLasponjaEachRound,
            NoPacifistAllies,
            EggshellsBeforeThirdTurnAndNoExplosionDamage,
            NoDamageAfterDisplacingSameTurn,
            EnemiesDisplacedBeforeDamage,
            EnemyDisplacedAtMostOncePerTurn,
            NoHamrackDamageToAllies,
            NoZombieDisplacementByAllies,
            NoNearbyZombieKills,
            NoKaoRocksWhenEnemyDies,
            NoKawabungaOnAllies,
            NoDestinosOnAllies,
            SpiritLanternOnlyOnShogun,
            NoSpiritLanternCast,
            NoGuerrilleroDamageToAllies,
            NoNanoimpatienceV,
            NoEarlyNecronyx,
            NoDiseasedAllyDamage,
            DownfallDamageOnlyToShinLarva,
            PapaNoesPuppetBeforeBoss,
            NoLifeLossForDarkliMoonTotems,
            EachAllyEntersChocomatosis,
            NoAllyTransformedByTrankitronko,
            PuppetsKilledInSummonOrder,
            OnlyKillNanoimpatienceIII,
            DoNotKillOrDisplaceWarfareWeapons,
        }

        /// <summary>Challenge → its rule. The numbers are those of the 3.6.10.10 client's table.</summary>
        private static readonly Dictionary<int, BossRule> _byHand = new()
        {
            [1006] = BossRule.RequireIntrepidEnemy,
            [1041] = BossRule.WindSchoolDistance,
            [1042] = BossRule.KeepFiresOut,
            [1084] = BossRule.EachAllyGhouled,
            [1089] = BossRule.MoonPhaseKills,
            [1092] = BossRule.MiseryFirstAndCollect,
            [1096] = BossRule.DemonicArmFinish,
            [1037] = BossRule.EndInLineWithEnemy,          // Roblenlace
            [1004] = BossRule.PirateBarrelMark,
            [1009] = BossRule.ChouqueSwapDeadline,
            [1046] = BossRule.HellMinaElement,
            [1047] = BossRule.KimboGlyphFirst,
            [1078] = BossRule.VortexHour,
            [1082] = BossRule.OnlyLinkedShell,
            [1279] = BossRule.SeparatedNowel,
            [2086] = BossRule.OnlyHuntBoss,
            [1056] = BossRule.EndDiagonalToEnemy,          // Untouched
            [1054] = BossRule.NeverInLineWithEnemy,        // Maternal emancipation
            [1059] = BossRule.NeverLineOrDiagonalEnemy,    // Mycology
            [1060] = BossRule.NeverInLineWithAlly,         // Un proyecto tentacular
            [985] = BossRule.NeverLineEnemyOrAlly,         // The forbidden line
            [1045] = BossRule.NeverDiagonalEnemyOrAlly,    // Diagonal of the void
            [1033] = BossRule.EndOnStartCell,              // Out of the ring
            [983] = BossRule.RoninNoLivingCopies,
            [992] = BossRule.AtMostTwoWeaknesses,
            [1024] = BossRule.OneBudHitPerAlly,
            [1076] = BossRule.NoBonbombHealing,
            [1023] = BossRule.EndNearEnemy5,               // Maestro Cuerbok
            [1061] = BossRule.EndFarFromAllies3,           // Mind my paws
            [1053] = BossRule.EndFarFromAllies4,           // Frozen autonomy
            [1074] = BossRule.BeginOrEndInLineWithEnemy,   // There are people around here
            [213] = BossRule.NoEnemyMpAttempt,
            [219] = BossRule.NoEnemyMpAttempt,
            [312] = BossRule.NoEnemyMpAttempt,
            [324] = BossRule.NoEnemyMpAttempt,
            [405] = BossRule.NoEnemyMpAttempt,
            [417] = BossRule.NoEnemyMpAttempt,
            [207] = BossRule.NoEnemyMpOrRangeAttempt,
            [310] = BossRule.NoEnemyMpOrRangeAttempt,
            [356] = BossRule.NoEnemyMpOrRangeAttempt,
            [380] = BossRule.NoEnemyMpOrRangeAttempt,
            [389] = BossRule.NoEnemyMpOrRangeAttempt,
            [399] = BossRule.NoEnemyMpOrRangeAttempt,
            [408] = BossRule.NoEnemyMpOrRangeAttempt,
            [434] = BossRule.NoEnemyMpOrRangeAttempt,
            [182] = BossRule.NoEnemyApLoss,
            [1039] = BossRule.TakeRoot,
            [1058] = BossRule.FairBrawl,
            [1064] = BossRule.GloursonRestraint,
            [977] = BossRule.KardorimSpecial,
            [225] = BossRule.OnlySpellDamageAndHealing,
            [296] = BossRule.OnlySpellDamageAndHealing,
            [395] = BossRule.OnlySpellDamageAndHealing,
            [763] = BossRule.OneElementPerAlly,
            [986] = BossRule.EnemiesStartAdjacentFromRound2,
            [1016] = BossRule.EnemiesStartInAllySightFromRound2,
            [1011] = BossRule.ReturnDisplacement,
            [1025] = BossRule.FleaOncePerRound,
            [1079] = BossRule.SameDieFace,
            [1094] = BossRule.InkRegency,
            [1095] = BossRule.PaperRegency,
            [989] = BossRule.StartAdjacentToBossFromRound2AndKillBossLast,
            [1021] = BossRule.RataCortadaDamageBetweenTurns,
            [978] = BossRule.MalaSemillaSummonSecondTurn,
            [1012] = BossRule.LasoberanaEggKilledBeforeNextTurn,
            [1020] = BossRule.LesserRasgabolasMaxTwoAtBossTurn,
            [1081] = BossRule.EnemySwapsWithAllyBetweenTurns,
            [1026] = BossRule.EveryEnemyUsesNoMpTurnBeforeDeath,
            [1077] = BossRule.MalamebaMustDieBeforeItsTurn,
            [1278] = BossRule.PikabetoAtMostOneKepikaAtTurnEnd,

            [525] = BossRule.NoEnemyKilledBeforeRound6,    // Domakuroptimisation
            [528] = BossRule.NobodyKilledBeforeRound6,     // Dorigamisericordia
            [1100] = BossRule.NoEnemySummonKilledByAlly,   // Cascasaur protection
            [1101] = BossRule.NoEnemySummonKilledByAlly,
            [1102] = BossRule.NoEnemySummonKilledByAlly,
            [1067] = BossRule.NoAllySummonKilledByEnemy,
            [987] = BossRule.IncurableFightersOnlyKill,
            [1083] = BossRule.AtMostTwoEnemyResurrections,
            [988] = BossRule.BossLastAndBelowHalfForOtherKills,
            [981] = BossRule.KeepAshiMagariAlive,
            [1091] = BossRule.KeepSummonedScythesAlive,
            [1097] = BossRule.KeepCelestialSummonsAlive,
            [1055] = BossRule.ClearWaveBeforeNextArrival,
            [1085] = BossRule.DefeatIlyzaelleBeforeThirdReinforcement,
            [2090] = BossRule.VulnerableAtSecondWave,

            [980] = BossRule.NoHealEnemies,                // Un milubo en el corral
            [1063] = BossRule.NoHealAllies,                // Allies sent to the future

            [485] = BossRule.NoRangedDamageToEnemies,      // Combate cercano
            [1050] = BossRule.NoRangedDamageToEnemies,     // Colmillo a colmillo
            [1066] = BossRule.NoRangedDamageToEnemies,     // Shadow play
            [1404] = BossRule.NoRangedDamageToEnemies,     // Crunchy and ringing
            [1073] = BossRule.NoMeleeDamageToEnemies,      // Failure is not an option
            [1007] = BossRule.NoRangedDamageToBoss,        // Within dart range
            [990] = BossRule.NoPushDamageToEnemies,        // Kwoknan? Kwokpujeee!
            [1008] = BossRule.NoPushDamageToAllies,        // Full steam ahead
            [1013] = BossRule.NoPushDamageToAllies,        // Do not give the pig too much honey
            [1071] = BossRule.NoPushDamageToAllies,        // Cuidado, suelo resbaladizo
            [982] = BossRule.NoDamageToEnemySummons,       // Dorado, mi fa sol
            [993] = BossRule.NoDamageToEnemySummons,       // No toques a mi blop, all four
            [994] = BossRule.NoDamageToEnemySummons,
            [995] = BossRule.NoDamageToEnemySummons,
            [996] = BossRule.NoDamageToEnemySummons,
            [998] = BossRule.NoDamageToEnemySummons,       // No desert, all four
            [999] = BossRule.NoDamageToEnemySummons,
            [1000] = BossRule.NoDamageToEnemySummons,
            [1001] = BossRule.NoDamageToEnemySummons,
            [1103] = BossRule.NoDamageToEnemySummons,      // Cascasaur protection, Grozilla's
            [1003] = BossRule.NoDamageWhileEnemySummons,   // Real cracks
            [1022] = BossRule.BossUntouchedUntilAlone,     // Ratcovery
            [1028] = BossRule.MinotauroroUntouchedWhileTofuAlive,
            [984] = BossRule.DamageInLine,
            [1075] = BossRule.DamageInLineOrDiagonal,
            [997] = BossRule.DamageOnlyToAdjacentFighters,
            [1005] = BossRule.DamageFarFromAllies,
            [1010] = BossRule.DamageFarFromEnemies,
            [1027] = BossRule.SkeunkDolls,
            [1040] = BossRule.RoyalHeal,
            [1098] = BossRule.BelladonnaSight,
            [1029] = BossRule.NoEnemyFriendlyFire,
            [1015] = BossRule.MaxiluboThreeHitsPerEnemy,
            [1051] = BossRule.UshOneHitPerEnemyPerRound,
            [1030] = BossRule.OnlyDamageBossUntilItDies,
            [1002] = BossRule.OnlyDamageBossWhileRoyalCarrotIsAlive,
            [1036] = BossRule.NoDamageToCucurbiturrets,
            [1049] = BossRule.NoEnemyPushOrPull,
            [451] = BossRule.PandalaField,
            [452] = BossRule.PandalaField,
            [453] = BossRule.PandalaField,
            [457] = BossRule.PandalaField,
            [458] = BossRule.PandalaField,
            [459] = BossRule.PandalaField,
            [460] = BossRule.PandalaField,
            [461] = BossRule.PandalaField,
            [474] = BossRule.PandalaField,
            [480] = BossRule.PandalaField,
            [475] = BossRule.PandalaField,
            [482] = BossRule.PandalaField,
            [487] = BossRule.PandalaField,
            [497] = BossRule.PandalaField,
            [498] = BossRule.PandalaField,
            [499] = BossRule.PandalaField,
            [500] = BossRule.PandalaField,
            [502] = BossRule.PandalaField,
            [503] = BossRule.PandalaField,
            [504] = BossRule.PandalaField,
            [506] = BossRule.PandalaField,
            [507] = BossRule.PandalaField,
            [511] = BossRule.PandalaField,
            [513] = BossRule.PandalaField,
            [515] = BossRule.PandalaField,
            [534] = BossRule.PandalaField,
            [470] = BossRule.PandalaField,
            [473] = BossRule.PandalaField,
            [476] = BossRule.PandalaField,
            [477] = BossRule.PandalaField,
            [479] = BossRule.PandalaField,
            [488] = BossRule.PandalaField,
            [501] = BossRule.PandalaField,
            [505] = BossRule.PandalaField,
            [522] = BossRule.PandalaField,
            [523] = BossRule.PandalaField,
            [524] = BossRule.PandalaField,
            [529] = BossRule.PandalaField,
            [537] = BossRule.PandalaField,
            [467] = BossRule.PandalaField,
            [468] = BossRule.PandalaField,
            [469] = BossRule.PandalaField,
            [471] = BossRule.PandalaField,
            [472] = BossRule.PandalaField,
            [478] = BossRule.PandalaField,
            [481] = BossRule.PandalaField,
            [483] = BossRule.PandalaField,
            [484] = BossRule.PandalaField,
            [486] = BossRule.NoAllyDisplacement,
            [512] = BossRule.PandalaField,
            [514] = BossRule.PandalaField,
            [1267] = BossRule.NoAllyDisplacement,
            [979] = BossRule.PushOrPullLasponjaEachRound,
            [1070] = BossRule.NoPacifistAllies,
            [1072] = BossRule.NoPacifistAllies,
            [1031] = BossRule.EggshellsBeforeThirdTurnAndNoExplosionDamage,
            [1032] = BossRule.NoDamageAfterDisplacingSameTurn,
            [1035] = BossRule.EnemiesDisplacedBeforeDamage,
            [1038] = BossRule.EnemyDisplacedAtMostOncePerTurn,
            [1044] = BossRule.NoHamrackDamageToAllies,
            [1065] = BossRule.NoZombieDisplacementByAllies,
            [1069] = BossRule.NoNearbyZombieKills,
            [1406] = BossRule.NoKaoRocksWhenEnemyDies,
            [1043] = BossRule.NoKawabungaOnAllies,
            [1048] = BossRule.NoDestinosOnAllies,
            [1052] = BossRule.SpiritLanternOnlyOnShogun,
            [1057] = BossRule.NoSpiritLanternCast,
            [1034] = BossRule.NoGuerrilleroDamageToAllies,
            [1068] = BossRule.NoNanoimpatienceV,
            [1086] = BossRule.NoEarlyNecronyx,
            [1087] = BossRule.NoEarlyNecronyx,
            [1090] = BossRule.NoDiseasedAllyDamage,
            [991] = BossRule.DownfallDamageOnlyToShinLarva,
            [1280] = BossRule.PapaNoesPuppetBeforeBoss,
            [1018] = BossRule.NoLifeLossForDarkliMoonTotems,
            [1405] = BossRule.EachAllyEntersChocomatosis,
            [1014] = BossRule.NoAllyTransformedByTrankitronko,
            [1019] = BossRule.PuppetsKilledInSummonOrder,
            [1088] = BossRule.OnlyKillNanoimpatienceIII,
            [1093] = BossRule.DoNotKillOrDisplaceWarfareWeapons,
        };

        /// <summary>"Matar a {0} en último lugar", said only in the description: its own boss, last.</summary>
        private static readonly int[] _killBossLast = { 1017, 1062, 2093 };

        /// <summary>"Los enemigos deben ser eliminados antes del inicio del turno 6."</summary>
        private static readonly int[] _beforeRound6 = { 526, 527 };

        /// <summary>"Huele a motín": ending in line with an ally, which is Del mismo linaje.</summary>
        private const int InLineWithAlly = 1080;
        private const int SameLineage = 964;

        /// <summary>Every challenge with a rule wired by hand, one way or another.</summary>
        internal static IEnumerable<int> HandWired
        {
            get
            {
                foreach (int id in _byHand.Keys) yield return id;
                foreach (int id in _killBossLast) yield return id;
                foreach (int id in _beforeRound6) yield return id;
                yield return InLineWithAlly;
            }
        }

        /// <summary>The criterion that says nothing: "a server script handles it".</summary>
        private const string Scripted = "Ma=1";

        private static readonly System.Text.RegularExpressions.Regex _killOrder =
            new System.Text.RegularExpressions.Regex(@"^C([Kk])#(\d+),1$");

        private static readonly System.Text.RegularExpressions.Regex _turnLimit =
            new System.Text.RegularExpressions.Regex(@"^ST<(\d+)$");

        /// <summary>"GN&lt;3,0": how many fighters, compared with what, and of which side.</summary>
        private static readonly System.Text.RegularExpressions.Regex _fighterCount =
            new System.Text.RegularExpressions.Regex(@"GN([<>=])(\d+),([01])");

        // A criterion's leaf, and a bracket with no other inside: what FitsParty reduces.
        private static readonly System.Text.RegularExpressions.Regex _leaf = new(@"[^&|()]+");
        private static readonly System.Text.RegularExpressions.Regex _innermost = new(@"\(([^()]*)\)");

        /// <summary>
        /// Finds who judges each boss challenge, by its completion criterion.
        ///
        /// What is left without a judge -- "Manos limpias", the ones about not taking AP or MP,
        /// "Místico" and the seventy-odd that are a boss's own mechanics -- is not imposed.
        /// </summary>
        private static void FindJudges(IReadOnlyDictionary<int, int> watched)
        {
            // Criterion → the generic challenge that judges it. "Ma=1" is left out: the Bárbaro
            // and half the catalogue share it, and it tells nobody apart.
            var byCriterion = new Dictionary<string, int>();
            var byName = new Dictionary<string, int>();
            foreach (int id in watched.Keys)
            {
                var generic = Get(id);
                if (generic == null || generic.NeedsMonster) continue;
                generic.Kind = id;
                if (generic.Completion == Scripted) byName[generic.Name] = id;
                else if (generic.Completion.Length > 0) byCriterion[generic.Completion] = id;
            }

            foreach (var challenge in _byId.Values)
            {
                if (!challenge.ImposedByContent) continue;

                var first = new List<int>();
                var last = new List<int>();
                bool killOrder = true;
                foreach (string part in challenge.Completion.Split('|'))
                {
                    var match = _killOrder.Match(part);
                    if (!match.Success) { killOrder = false; break; }
                    (match.Groups[1].Value == "K" ? first : last).Add(int.Parse(match.Groups[2].Value));
                }

                var limit = _turnLimit.Match(challenge.Completion);

                if (killOrder && (first.Count == 0 || last.Count == 0))
                {
                    challenge.KillFirst = first;
                    challenge.KillLast = last;
                }
                else if (limit.Success) challenge.TurnLimit = int.Parse(limit.Groups[1].Value);
                else if (byCriterion.TryGetValue(challenge.Completion, out int twin)) challenge.Kind = twin;
                else if (_byHand.TryGetValue(challenge.Id, out var rule)) challenge.Rule = rule;
                else if (challenge.Completion == Scripted)
                {
                    if (Array.IndexOf(_killBossLast, challenge.Id) >= 0) challenge.KillLast = challenge.Monsters;
                    else if (Array.IndexOf(_beforeRound6, challenge.Id) >= 0) challenge.TurnLimit = 6;
                    else if (challenge.Id == InLineWithAlly && watched.ContainsKey(SameLineage)) challenge.Kind = SameLineage;
                    else if (byName.TryGetValue(challenge.Name, out int namesake)) challenge.Kind = namesake;
                    else challenge.PartySizeOnly = _fighterCount.IsMatch(challenge.Activation)
                                                   && challenge.Activation.Contains("GN<");
                }
            }

            int judged = 0, total = 0;
            foreach (var challenge in _byId.Values)
            {
                if (!challenge.ImposedByContent) continue;
                total++;
                if (challenge.Judged) judged++;
            }
            Console.WriteLine($"[Challenges] Of the {total} the content imposes, {judged} have someone " +
                              $"to judge them; the other {total - judged} will not be imposed.");
        }

        /// <summary>
        /// Where a fight is fought, for the activation's "Gm" leaves: its roleplay map, whether that
        /// map is a dungeon's room ("Gm=d") and whether it is its dungeon's last room, the one where
        /// a monster's own challenges are imposed.
        /// </summary>
        public readonly record struct Place(long Map, bool Dungeon, bool BossRoom);

        /// <summary>"Gm=id,246415360": the fight is fought on that map.</summary>
        private static readonly System.Text.RegularExpressions.Regex _onMap = new(@"^Gm=id,(\d+)$");

        /// <summary>
        /// Whether the fighters there are fit: what the activation's "GN" says -- "Dúo" asks for
        /// fewer than three on the players' side, "Pegajoso" for more than one, "El dos por uno" for
        /// two, four, six or eight monsters. Summons do not count. With the place known, "Gm=d" asks
        /// for a dungeon's room and "Gm=id,&lt;map&gt;" for that map; any other leaf lets it through.
        /// </summary>
        public static bool FitsParty(Challenge challenge, (int Players, int Monsters) sides, Place? place = null)
            => FitsParty(challenge, sides, place, null, null, null);

        private static readonly System.Text.RegularExpressions.Regex _templateCount =
            new(@"^GM([<>=!])(\d+),(\d+),[01]$");

        private static bool FitsParty(Challenge challenge, (int Players, int Monsters) sides, Place? place,
                                      IReadOnlyCollection<int>? templates, IReadOnlyCollection<int>? skills, int? distance)
        {
            // Each leaf becomes 1 or 0, then each bracket, the innermost first.
            string formula = _leaf.Replace(challenge.Activation, leaf => Holds(leaf.Value) ? "1" : "0");
            while (formula.Contains('('))
                formula = _innermost.Replace(formula, group => Solve(group.Groups[1].Value));
            return Solve(formula) == "1";

            // «&» binds tighter than «|»: one run of «&» without a 0 is enough.
            static string Solve(string run) => run.Split('|').Any(all => !all.Contains('0')) ? "1" : "0";

            bool Holds(string leaf)
            {
                if (leaf == "Gm=d") return place == null || place.Value.Dungeon;
                var onMap = _onMap.Match(leaf);
                if (onMap.Success)
                    return place == null || long.TryParse(onMap.Groups[1].Value, out long map) && place.Value.Map == map;

                if (templates != null)
                {
                    var gm = _templateCount.Match(leaf);
                    if (gm.Success)
                    {
                        int template = int.Parse(gm.Groups[3].Value);
                        int actual = templates.Count(id => id == template);
                        int threshold = int.Parse(gm.Groups[2].Value);
                        return gm.Groups[1].Value switch
                        {
                            ">" => actual > threshold, "<" => actual < threshold,
                            "!" => actual != threshold, _ => actual == threshold
                        };
                    }
                    // GD is not documented in the catalogue. Interpret GD<9,1
                    // as the distance to the nearest opponent at placement.
                    if (leaf == "GD<9,1") return distance is >= 0 and < 9;
                    if (leaf.StartsWith("GS>0,", StringComparison.Ordinal) && leaf.EndsWith(",0", StringComparison.Ordinal))
                        return skills != null && int.TryParse(leaf.Split(',')[1], out int spell) && skills.Contains(spell);
                    if (!leaf.StartsWith("GN", StringComparison.Ordinal)) return false;
                }

                var gn = _fighterCount.Match(leaf);
                if (!gn.Success) return true;
                int count = gn.Groups[3].Value == "0" ? sides.Players : sides.Monsters, wanted = int.Parse(gn.Groups[2].Value);
                return gn.Groups[1].Value switch { "<" => count < wanted, ">" => count > wanted, _ => count == wanted };
            }
        }

        private static readonly Dictionary<int, Challenge> _byId = new();
        private static readonly List<Challenge> _offerable = new();

        /// <summary>The challenges each monster carries: monster → its own.</summary>
        private static readonly Dictionary<int, List<Challenge>> _byMonster = new();

        /// <summary>The challenges each map's activation names: map → those imposed there.</summary>
        private static readonly Dictionary<long, List<Challenge>> _byMap = new();

        /// <summary>
        /// Leaves in the offer ONLY what can be watched, and gives a percentage to whatever lacks one.
        ///
        /// What rules is the watching, not the percentage. A challenge nobody checks never breaks, so on
        /// winning it would come out met and pay the bonus: offering it would be giving away experience and
        /// loot in every fight.
        ///
        /// The other way round it can be done: a challenge that is watched, if its percentage has never come
        /// over the wire, is given one. It is not a measurement and is marked as such.
        /// </summary>
        public static void OnlyOffer(IReadOnlyDictionary<int, int> vigilados)
        {
            _offerable.Clear();
            FindJudges(vigilados);

            foreach (var reto in _byId.Values)
            {
                if (reto.Category == 4 && reto.Judged && reto.Percent <= 0)
                {
                    // Unmeasured. Dofus pour les Noobs, Les challenges, reports ~80%
                    // on average after 2.68. Captured percentages take precedence.
                    reto.Percent = 80;
                    reto.PercentMeasured = false;
                }
                if (!vigilados.TryGetValue(reto.Id, out int puesto)) continue;
                if (reto.DungeonOnly || reto.ImposedByContent || reto.MinGroupLevel <= 0) continue;

                reto.PercentMeasured = reto.Percent > 0;
                if (reto.Percent <= 0) reto.Percent = puesto;
                if (reto.Percent > 0) _offerable.Add(reto);
            }

            int medidos = _offerable.FindAll(r => r.PercentMeasured).Count;
            Console.WriteLine($"[Challenges] {_offerable.Count} will be offered: {medidos} with the measured " +
                              $"percentage and {_offerable.Count - medidos} with one set by us.");
        }

        public static Challenge? Get(int id) => _byId.TryGetValue(id, out var reto) ? reto : null;

        /// <summary>The challenges this monster imposes where it fights: a dungeon boss's «Duo», «Zombie»...</summary>
        public static IReadOnlyList<Challenge> CarriedBy(int monster)
            => _byMonster.TryGetValue(monster, out var suyos) ? suyos : Array.Empty<Challenge>();

        /// <summary>
        /// The watched challenge this one is equivalent to. A generic one is its own judge; a
        /// boss's is judged by the twin <see cref="FindJudges"/> found it, or by nobody.
        /// </summary>
        public static int KindOf(int id)
        {
            var reto = Get(id);
            if (reto == null) return id;
            if (reto.Kind != 0) return reto.Kind;
            return reto.ImposedByContent ? 0 : id;
        }

        public static void Initialize() => Initialize(Paths.Resolve("retos_3.6.10.10.json"));

        /// <summary>The table at <paramref name="path"/>: the tests' own small ones.</summary>
        internal static void Initialize(string path)
        {
            _byId.Clear();
            _offerable.Clear();
            _byMonster.Clear();
            _byMap.Clear();

            if (!File.Exists(path))
            {
                Console.WriteLine($"[Challenges] {Path.GetFileName(path)} is missing; none will be offered. " +
                                  "Generate it with AssetImport/catalogue.py.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("retos", out var retos)) return;

                foreach (var entry in retos.EnumerateObject())
                {
                    if (!int.TryParse(entry.Name, out int id)) continue;
                    var d = entry.Value;

                    var incompatible = new List<int>();
                    if (d.TryGetProperty("incompatibles", out var lista))
                    {
                        foreach (var uno in lista.EnumerateArray()) incompatible.Add(uno.GetInt32());
                    }

                    var reto = new Challenge
                    {
                        Id = id,
                        Name = Text(d, "nombre"),
                        Description = Text(d, "descripcion"),
                        Category = d.TryGetProperty("categoria", out var c) ? c.GetInt32() : 0,
                        Incompatible = incompatible,
                        Activation = Text(d, "activacion"),
                        Completion = Text(d, "cumplimiento"),
                        Percent = LowestSeen(d),
                        MinGroupLevel = d.TryGetProperty("nivel_umbral", out var u)
                                        && u.ValueKind == JsonValueKind.Number ? u.GetInt32() : 0,
                        DungeonOnly = d.TryGetProperty("solo_mazmorra", out var m)
                                      && m.ValueKind == JsonValueKind.True,
                        Monsters = Monsters(d),
                        Maps = MapsNamed(Text(d, "activacion")),
                    };

                    _byId[id] = reto;
                    foreach (long map in reto.Maps)
                    {
                        if (!_byMap.TryGetValue(map, out var there))
                        {
                            there = new List<Challenge>();
                            _byMap[map] = there;
                        }
                        there.Add(reto);
                    }
                    if (reto.Offerable) _offerable.Add(reto);
                    if (reto.NeedsMonster)
                    {
                        foreach (int bicho in reto.Monsters)
                        {
                            if (!_byMonster.TryGetValue(bicho, out var suyos))
                            {
                                suyos = new List<Challenge>();
                                _byMonster[bicho] = suyos;
                            }
                            suyos.Add(reto);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Challenges] Could not be read: {ex.Message}");
                return;
            }

            Console.WriteLine($"[Challenges] {_byId.Count} challenges, {_offerable.Count} offerable " +
                              "(the ones with a measured percentage).");
        }

        /// <summary>
        /// The challenges the content IMPOSES: the ones requiring a monster that is in front.
        ///
        /// These are not proposed, they are set, and they arrive with the bonus at zero. It is measured in
        /// the anomaly: the player chose one of the two normal ones, the server filled in the missing one,
        /// and after it sent three more kww -- 772 Duel, 773 Prudent and 774 Survivor -- that had never been
        /// offered and go without a percentage. All three require monster 5781, which was exactly that
        /// anomaly's.
        ///
        /// They are the ones with an achievement behind them, so they are taken away from a character who
        /// already has them done: an achievement is done once.
        /// </summary>
        public static IReadOnlyList<Challenge> Imposed(IEnumerable<int> monsters,
                                                       IReadOnlyCollection<int> alreadyDone,
                                                       int players, int monsterCount)
            => Imposed(monsters, null, alreadyDone, players, monsterCount);

        /// <summary>
        /// The same, on a known <paramref name="place"/>: a monster's own challenges in its dungeon's
        /// last room, as before, and the ones whose activation names the map -- "Gm=id,&lt;map&gt;&amp;Gm=d",
        /// the 3.8 dungeons' normal-mode boss rooms --, wherever their activation holds. Without a
        /// place, the monsters' alone, with their "Gm" leaves let through.
        /// </summary>
        public static IReadOnlyList<Challenge> Imposed(IEnumerable<int> monsters, Place? place,
                                                       IReadOnlyCollection<int> alreadyDone,
                                                       int players, int monsterCount)
        {
            var salida = new List<Challenge>();
            var puestos = new HashSet<int>();

            void Impose(Challenge reto)
            {
                if (!reto.CarriesAchievement || alreadyDone.Contains(reto.Id)) return;

                // One nobody judges would come out won just by winning, and one that asks for
                // few is not for a whole party.
                if (!reto.Judged || !FitsParty(reto, (players, monsterCount), place)) return;
                if (!puestos.Add(reto.Id)) return;
                salida.Add(reto);
            }

            if (place is not { BossRoom: false })
            {
                foreach (int bicho in monsters)
                {
                    if (!_byMonster.TryGetValue(bicho, out var suyos)) continue;
                    foreach (var reto in suyos) Impose(reto);
                }
            }
            if (place is { } here && _byMap.TryGetValue(here.Map, out var named))
            {
                foreach (var reto in named) Impose(reto);
            }
            return salida;
        }

        /// <summary>Whether some challenge's activation names this map.</summary>
        public static bool NamesTheMap(long map) => _byMap.ContainsKey(map);

        /// <summary>The maps an activation names, "Gm=id,&lt;map&gt;" (the 3.8 dungeons' boss rooms).</summary>
        private static List<long> MapsNamed(string activation)
        {
            var salida = new List<long>();
            foreach (System.Text.RegularExpressions.Match leaf in _leaf.Matches(activation))
            {
                var onMap = _onMap.Match(leaf.Value);
                if (onMap.Success && long.TryParse(onMap.Groups[1].Value, out long map) && !salida.Contains(map))
                    salida.Add(map);
            }
            return salida;
        }

        private static List<int> Monsters(JsonElement d)
        {
            var salida = new List<int>();
            if (d.TryGetProperty("monstruos_requeridos", out var lista)
                && lista.ValueKind == JsonValueKind.Array)
            {
                foreach (var uno in lista.EnumerateArray())
                {
                    if (uno.ValueKind == JsonValueKind.Number) salida.Add(uno.GetInt32());
                }
            }
            return salida;
        }

        private static string Text(JsonElement d, string campo)
            => d.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String
               ? (v.GetString() ?? "") : "";

        /// <summary>
        /// A challenge's base percentage: the LOWEST of those seen for it.
        ///
        /// The lowest is taken because the same challenge sometimes comes out with sixty points more -- 6 at
        /// 90 and at 150, 40 at 65 and at 125, 971 at 80 and at 140 --, so the high one carries inside a
        /// fight modifier that has not been possible to reconstruct.
        ///
        /// Two of the sixteen stay high by necessity: of 9 and of 969 there is only one reading, and both
        /// are from fights where the other challenges were raised too. Most likely their base is sixty less,
        /// but that would already be deducing, so what was measured goes.
        /// </summary>
        private static int LowestSeen(JsonElement d)
        {
            if (!d.TryGetProperty("porcentajes_vistos", out var vistos)) return 0;

            int menor = 0;
            foreach (var uno in vistos.EnumerateArray())
            {
                if (!uno.TryGetProperty("exp", out var e)) continue;
                int valor = e.GetInt32();
                if (valor > 0 && (menor == 0 || valor < menor)) menor = valor;
            }
            return menor;
        }

        /// <summary>What <see cref="Pair"/> draws from: above its group level, fit for both sides, not against what is fixed.</summary>
        internal static List<Challenge> Candidates(int groupLevel, (int Players, int Monsters) sides,
                                                   IReadOnlyCollection<int> alreadyFixed, IReadOnlyCollection<int>? templates = null,
                                                   IReadOnlyCollection<int>? skills = null, int? distance = null)
        {
            var pool = _offerable.Where(reto => groupLevel > reto.MinGroupLevel && FitsParty(reto, sides)
                                        && !alreadyFixed.Contains(reto.Id) && !ClashesWithFixed(reto, alreadyFixed))
                         .ToList();
            if (templates == null) return pool;

            // Area challenges compete for ordinary slots. A mixed pack can
            // mention a challenge several times but must not bias the draw.
            var seen = new HashSet<int>();
            foreach (int monster in templates)
            {
                if (!_byMonster.TryGetValue(monster, out var options)) continue;
                foreach (var option in options)
                {
                    if (option.Category != 4 || !option.Judged || !seen.Add(option.Id)
                        || option.Percent <= 0 || alreadyFixed.Contains(option.Id)
                        || ClashesWithFixed(option, alreadyFixed)) continue;
                    if (FitsParty(option, sides, null, templates, skills, distance)) pool.Add(option);
                }
            }
            return pool;
        }

        /// <summary>
        /// Two candidates to propose, or none if there is nowhere to take them from.
        ///
        /// They are ALTERNATIVES to each other, so they do not need to be compatible with one another -- in
        /// the captures two that the table marks as incompatible were offered together --. What is respected
        /// is what is already LOCKED IN: against that the list does rule.
        /// </summary>
        public static IReadOnlyList<Challenge> Pair(int groupLevel, (int Players, int Monsters) sides,
                                                    IReadOnlyCollection<int> alreadyFixed, Random dado,
                                                    IReadOnlyCollection<int>? templates = null, IReadOnlyCollection<int>? skills = null, int? distance = null)
        {
            var pool = Candidates(groupLevel, sides, alreadyFixed, templates, skills, distance);
            if (pool.Count < 2) return pool;

            int uno = dado.Next(pool.Count);
            int otro = dado.Next(pool.Count - 1);
            if (otro >= uno) otro++;
            return new[] { pool[uno], pool[otro] };
        }

        /// <summary>Does it clash with any of those already locked in? Incompatibility goes both ways.</summary>
        private static bool ClashesWithFixed(Challenge reto, IReadOnlyCollection<int> alreadyFixed)
        {
            foreach (int fijado in alreadyFixed)
            {
                if (reto.Incompatible.Contains(fijado)) return true;
                var otro = Get(fijado);
                if (otro != null && otro.Incompatible.Contains(reto.Id)) return true;
            }
            return false;
        }
    }
}
