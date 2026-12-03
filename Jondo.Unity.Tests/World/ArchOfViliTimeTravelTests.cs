using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;
using Xunit;
using Xunit.Abstractions;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// «Sueños translúcidos» (2120): the Arch of Vili's zaap in the Astrub Depths offers, besides its
    /// own window, «Viajar en el tiempo» (SkillNamesDataRoot 85) to the Sanctuary of Last Hope
    /// (content/interactives/ways.json). The zaap stays a zaap; the way is a second action of the
    /// same element, offered while its condition holds, and it is what «Atraviesa el arco de Vili»
    /// (15941) listens for (content/quests/objectives.json).
    /// </summary>
    [Collection("MapManager")]
    public sealed class ArchOfViliTimeTravelTests
    {
        private const long Arch = 202899464, Sanctuary = 203685888;
        private const int Zaap = 538790, TimeTravel = 85, Quest = 2120, Objective = 15941;

        private readonly ITestOutputHelper _out;
        public ArchOfViliTimeTravelTests(ITestOutputHelper output) => _out = output;

        private static void Build()
        {
            Interactives.Initialize();
            TeleportManager.Initialize();
            Resources.Initialize();
            InteractiveWays.Forget();
            InteractiveRegistry.Initialize();
        }

        /// <summary>A session at the arch, with quest 2120 at the step of 15941 or with no quest at all.</summary>
        private GameSession? SessionAtArch(bool withQuest)
        {
            if (MapManager.GetMapInfo(Arch) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(Arch) == null) { _out.WriteLine("no world data"); return null; }
            QuestEngine.Load();
            var book = QuestEngine.Book!;
            var step = book.Of(Quest)?.Steps.FirstOrDefault(s => s.Objectives.Any(o => o.Id == Objective));
            if (step == null) { _out.WriteLine("no quest data"); return null; }

            var session = GameSession.SinSocket();
            session.State.CharacterLevel = 200;
            var log = new QuestLog(book, () => 200, () => Arch);
            session.State.Quests = log;
            if (withQuest) log.Restore(Quest, step.Id, null, false);
            return session;
        }

        [Fact]
        public void The_zaap_keeps_its_window_and_offers_the_time_travel_with_the_quest()
        {
            var session = SessionAtArch(withQuest: true);
            if (session == null) return;
            using var context = SessionContext.Push(session);
            Build();

            var (elements, _) = MapInteractiveMessages.Snapshot(Arch, 0);
            var arch = Assert.Single(elements, e => e.ElementId == Zaap);
            _out.WriteLine($"declared type {arch.ElementTypeId} enabled "
                           + string.Join(", ", arch.EnabledSkills.Select(s => $"{s.SkillId}/{s.SkillInstanceUid}/{s.NameId}")));
            Assert.Equal(Interactives.ZaapType, arch.ElementTypeId);
            Assert.Equal(2, arch.EnabledSkills.Count);

            // The first action is still the zaap: a plain click opens its window.
            var first = arch.EnabledSkills[0];
            Assert.Equal(Interactives.SkillInstanceOf(Zaap), first.SkillInstanceUid);
            Assert.True(InteractiveRegistry.TryResolveUse(Arch, Zaap, first.SkillInstanceUid, out _, out var zaap));
            Assert.Equal(InteractiveActionKind.Zaap, zaap.Kind);

            // The second is «Viajar en el tiempo», a way to the sanctuary.
            var travel = Assert.Single(arch.EnabledSkills, s => s.NameId == TimeTravel);
            Assert.True(InteractiveRegistry.TryResolveUse(Arch, Zaap, travel.SkillInstanceUid, out _, out var action));
            Assert.Equal(InteractiveActionKind.Way, action.Kind);
            var way = InteractiveWays.WayOf(InteractiveWays.Of(Arch, Zaap)!, action.SkillId, action.SkillNameId);
            Assert.Equal(Sanctuary, way!.ToMap);
        }

        [Fact]
        public void Without_the_quest_the_arch_is_only_a_zaap()
        {
            var session = SessionAtArch(withQuest: false);
            if (session == null) return;
            using var context = SessionContext.Push(session);
            Build();

            var (elements, _) = MapInteractiveMessages.Snapshot(Arch, 0);
            var arch = Assert.Single(elements, e => e.ElementId == Zaap);
            var only = Assert.Single(arch.EnabledSkills);
            Assert.Equal(Interactives.SkillInstanceOf(Zaap), only.SkillInstanceUid);
            Assert.True(only.NameId is null or 0);
        }

        [Fact]
        public void Crossing_the_arch_is_the_named_way_of_the_zaap()
        {
            QuestEngine.Load();
            var binding = Assert.Single(QuestEngine.Bindings.At(Arch, Zaap), b => b.ObjectiveId == Objective);
            Assert.Equal(QuestBindingKind.Click, binding.Kind);
            Assert.Equal(TimeTravel, binding.SkillName);
            Assert.Equal(Quest, binding.QuestId);
        }
    }
}
