using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// Fight objectives that advance on either win or defeat (Kroketh's ordeal in quest 2517,
    /// objective 19375), recording which outcome occurred so subsequent dialogues branch on it.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class FightOutcomeTests
    {
        private const long TestAccount = 8_900_251_801;
        private const int Quest2517 = 2517;
        private const int Step3198 = 3198;
        private const int OrdealObjective = 19375;
        private const int PreOrdealObjective = 19374;
        private const int PlainBeatObjective = 19369;
        private const int PrePlainBeatObjective = 19368;
        private const long ClearingMap = 236453888;
        private const long GoblinMap = 194776064;
        private const long PriestessMap = 234750978;
        private const int OrdealWinMark = -2517001;
        private const int OrdealLoseMark = -2517002;

        /// <summary>The step done up to that objective: a fight waits for the whole of what comes before it.</summary>
        private static string Through(int last)
            => string.Join(",", QuestEngine.Book!.Step(Step3198)!.Objectives.Select(o => o.Id).TakeWhile(id => id != last).Append(last));

        [Fact]
        public async Task Losing_Kroketh_ordeal_advances_19375_and_records_defeat_mark()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();

            await using var pipe = await ClientPipe.OpenAsync(TestAccount, characterId: 0, ClearingMap, enterWorld: false);
            using var context = SessionContext.Push(pipe.Session);
            var log = new QuestLog(QuestEngine.Book!, () => 200, () => ClearingMap);
            pipe.Session.State.Quests = log;
            log.Restore(Quest2517, Step3198, packed: Through(PreOrdealObjective), finished: false);
            var run = log.Run(Quest2517)!;

            await QuestWatcher.FightEndedAsync(pipe.Session, OrdealFight(won: false), won: false);

            Assert.Contains(OrdealObjective, run.Done);
            Assert.Contains(OrdealLoseMark, pipe.Session.State.ElementsUsed);
            Assert.DoesNotContain(OrdealWinMark, pipe.Session.State.ElementsUsed);
        }

        [Fact]
        public async Task Winning_Kroketh_ordeal_advances_19375_and_records_win_mark()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();

            await using var pipe = await ClientPipe.OpenAsync(TestAccount + 1, characterId: 0, ClearingMap, enterWorld: false);
            using var context = SessionContext.Push(pipe.Session);
            var log = new QuestLog(QuestEngine.Book!, () => 200, () => ClearingMap);
            pipe.Session.State.Quests = log;
            log.Restore(Quest2517, Step3198, packed: Through(PreOrdealObjective), finished: false);
            var run = log.Run(Quest2517)!;

            await QuestWatcher.FightEndedAsync(pipe.Session, OrdealFight(won: true), won: true);

            Assert.Contains(OrdealObjective, run.Done);
            Assert.Contains(OrdealWinMark, pipe.Session.State.ElementsUsed);
            Assert.DoesNotContain(OrdealLoseMark, pipe.Session.State.ElementsUsed);
        }

        [Fact]
        public async Task Plain_beat_objective_does_not_advance_on_defeat()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();

            await using var pipe = await ClientPipe.OpenAsync(TestAccount + 2, characterId: 0, GoblinMap, enterWorld: false);
            using var context = SessionContext.Push(pipe.Session);
            var log = new QuestLog(QuestEngine.Book!, () => 200, () => GoblinMap);
            pipe.Session.State.Quests = log;
            log.Restore(Quest2517, Step3198, packed: PrePlainBeatObjective.ToString(), finished: false);
            var run = log.Run(Quest2517)!;

            var fight = new FightInstance(9_251_803, GoblinMap);
            fight.AddPlayer(new Fighter { Id = 1, TeamId = 0, MaxHP = 500, CurrentHP = 0 });
            fight.AddMonster(new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = 8147, MaxHP = 500, CurrentHP = 500 });

            await QuestWatcher.FightEndedAsync(pipe.Session, fight, won: false);

            Assert.DoesNotContain(PlainBeatObjective, run.Done);
        }

        [Fact]
        public void Ordeal_outcome_branches_Priestess_Ocra_and_Kroketh_dialogues()
        {
            string dialoguesPath = Paths.ContentFile(NpcDialogueContent.AuthoredFile);
            if (!File.Exists(dialoguesPath)) return;

            var store = NpcDialogueContent.Load(dialoguesPath);

            // Priestess (7641): line 58601 offers 80167 on defeat and 80172 on win.
            var priestess = NpcDialogueContent.For(store, 7641, PriestessMap);
            Assert.NotNull(priestess);
            var reportLine = priestess!.Line(58601);
            Assert.NotNull(reportLine);

            long[] defeatedReplies = reportLine!.RepliesFor(
                active: q => q == Quest2517,
                finished: _ => false,
                onStep: (q, s) => q == Quest2517 && s == Step3198,
                objectiveDone: (_, o) => o == 19377,
                elementUsed: e => e == OrdealLoseMark);
            Assert.Contains(80167L, defeatedReplies);
            Assert.DoesNotContain(80172L, defeatedReplies);

            long[] wonReplies = reportLine.RepliesFor(
                active: q => q == Quest2517,
                finished: _ => false,
                onStep: (q, s) => q == Quest2517 && s == Step3198,
                objectiveDone: (_, o) => o == 19377,
                elementUsed: e => e == OrdealWinMark);
            Assert.Contains(80172L, wonReplies);
            Assert.DoesNotContain(80167L, wonReplies);

            // Defeated branch leads 58601 -> 58602 -> 58603 -> 58604/58606 -> 58605/58607,
            // with 58605 (quest 2518's declared step dialog) handing over 2518.
            Assert.Equal(58602, reportLine.Choice(80167)!.Next);
            Assert.Equal(58603, priestess.Line(58602)!.Choice(80179)!.Next);
            Assert.Equal(19378, priestess.Line(58602)!.Choice(80179)!.Completes);
            Assert.Equal(58604, priestess.Line(58603)!.Choice(80175)!.Next);
            Assert.Equal(58606, priestess.Line(58603)!.Choice(80178)!.Next);
            Assert.Equal(58605, priestess.Line(58604)!.Choice(80174)!.Next);
            Assert.Equal(58607, priestess.Line(58606)!.Choice(80177)!.Next);
            Assert.Equal(2518, priestess.Line(58605)!.Choice(80173)!.StartsQuest);
            Assert.Equal(2518, priestess.Line(58607)!.Choice(80176)!.StartsQuest);

            // Re-opening after finishing 2517 before taking 2518 lands on 58603 (lost) or 58609 (won).
            var reopenLost = priestess.OpeningFor(8, _ => false, q => q == Quest2517, (_, _) => false, (_, _) => false,
                meets: c => c == "PL>179&Qf=2517&Qa!2518&Qf!2518",
                used: e => e == OrdealLoseMark);
            Assert.Equal(58603, reopenLost!.Message);

            var reopenWon = priestess.OpeningFor(8, _ => false, q => q == Quest2517, (_, _) => false, (_, _) => false,
                meets: c => c == "PL>179&Qf=2517&Qa!2518&Qf!2518",
                used: e => e == OrdealWinMark);
            Assert.Equal(58609, reopenWon!.Message);

            // Goddess Ocra (6743): opens on 58511 when defeated and 58510 when won.
            var ocra = NpcDialogueContent.For(store, 6743, ClearingMap);
            Assert.NotNull(ocra);
            var ocraLost = ocra!.OpeningFor(8, q => q == Quest2517, _ => false, (_, _) => false, (_, _) => false,
                meets: c => c == "Qa=2517&Qo>19375&Qo<19377",
                used: e => e == OrdealLoseMark);
            Assert.Equal(58511, ocraLost!.Message);
            Assert.Equal(58508, ocra.Line(58511)!.Choice(80018)!.Next);
            Assert.Equal(58509, ocra.Line(58508)!.Choice(80020)!.Next);
            Assert.Equal(234752517, ocra.Line(58509)!.Choice(80021)!.TeleportsTo);

            var ocraWon = ocra.OpeningFor(8, q => q == Quest2517, _ => false, (_, _) => false, (_, _) => false,
                meets: c => c == "Qa=2517&Qo>19375&Qo<19377",
                used: e => e == OrdealWinMark);
            Assert.Equal(58510, ocraWon!.Message);

            // Kroketh (7718): opens on 58578 when defeated and 58577 when won.
            var kroketh = NpcDialogueContent.For(store, 7718, ClearingMap);
            Assert.NotNull(kroketh);
            var krokethLost = kroketh!.OpeningFor(8, q => q == Quest2517, _ => false, (_, _) => false, (_, _) => false,
                meets: c => c == "Qa=2517&Qo>19375",
                used: e => e == OrdealLoseMark);
            Assert.Equal(58578, krokethLost!.Message);

            var krokethWon = kroketh.OpeningFor(8, q => q == Quest2517, _ => false, (_, _) => false, (_, _) => false,
                meets: c => c == "Qa=2517&Qo>19375",
                used: e => e == OrdealWinMark);
            Assert.Equal(58577, krokethWon!.Message);

            // Kroketh's fight keeps the character in the clearing on defeat so Ocra can be talked to.
            NpcFights.Forget();
            var ordealFight = NpcFights.For(7718, ClearingMap, 80135);
            Assert.NotNull(ordealFight);
            Assert.True(ordealFight!.DefeatFree);
        }

        [Fact]
        public void Binding_loader_reads_orDefeat_winMarks_and_loseMarks()
        {
            string path = Path.Combine(Path.GetTempPath(), $"fight_outcome_{System.Guid.NewGuid():N}.json");
            File.WriteAllText(path, """
            {
              "bindings": [
                { "objective": 1, "quest": 100, "kind": "beat", "monster": 31 },
                { "objective": 2, "quest": 100, "kind": "beat", "monster": 31, "lost": true, "loseMarks": -100002 },
                { "objective": 3, "quest": 100, "kind": "beat", "monster": 31, "orDefeat": true, "winMarks": -100001, "loseMarks": -100002 }
              ]
            }
            """);
            try
            {
                var book = QuestBindingContent.Load(path);

                var plain = book.Of(1)!;
                Assert.True(plain.ClosesOnWin);
                Assert.False(plain.ClosesOnDefeat);
                Assert.Equal(0, plain.WinMarks);
                Assert.Equal(0, plain.LoseMarks);

                var defeatOnly = book.Of(2)!;
                Assert.False(defeatOnly.ClosesOnWin);
                Assert.True(defeatOnly.ClosesOnDefeat);
                Assert.Equal(-100002, defeatOnly.LoseMarks);

                var either = book.Of(3)!;
                Assert.True(either.OrDefeat);
                Assert.True(either.ClosesOnWin);
                Assert.True(either.ClosesOnDefeat);
                Assert.Equal(-100001, either.WinMarks);
                Assert.Equal(-100002, either.LoseMarks);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static FightInstance OrdealFight(bool won)
        {
            var fight = new FightInstance(won ? 9_251_802 : 9_251_801, ClearingMap);
            fight.AddPlayer(new Fighter { Id = 1, TeamId = 0, MaxHP = 500, CurrentHP = won ? 500 : 0 });
            int[] hounds = { 8148, 8149, 8150, 8151 };
            long id = -1;
            foreach (int hound in hounds)
            {
                fight.AddMonster(new Fighter
                {
                    Id = id--,
                    TeamId = 1,
                    IsMonster = true,
                    MonsterId = hound,
                    MaxHP = 100,
                    CurrentHP = won ? 0 : 100,
                });
            }
            return fight;
        }
    }
}
