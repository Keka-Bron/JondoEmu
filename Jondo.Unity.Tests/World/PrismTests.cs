using System;
using System.IO;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The alliances' prisms: the map actor against «Alliance2»'s prism in «Chats/hablar por canal
    /// Comunidad», the rules of their fight, and the store, one per subarea.
    /// </summary>
    [Collection("alliances")]
    public class PrismTests : IDisposable
    {
        private readonly string _file;

        [Fact]
        public void Prism_travel_rechecks_membership_and_active_crystals()
        {
            var alliance = AllianceStore.Create(51, "Travel", "TRV", 1, 1, 1, 1, 1);
            var prism = PrismStore.Place(alliance.Id, 839, 144445704, 300, 1)!;
            Assert.True(PrismHandler.IsDestination(51, prism.MapId));
            Assert.False(PrismHandler.IsDestination(52, prism.MapId));
            Assert.Empty(PrismHandler.Destinations(52, 191105026));
            prism.State = PrismStore.Pacified;
            PrismStore.SetCrystal(prism, 1, 1);
            Assert.False(PrismHandler.IsDestination(51, prism.MapId));
        }

        public PrismTests()
        {
            _file = Path.Combine(Path.GetTempPath(), $"jondo-prisma-{Guid.NewGuid():N}.db");
            AllianceStore.ConnectionStringOverride = $"Data Source={_file}";
            PrismStore.ConnectionStringOverride = $"Data Source={_file}";
        }

        public void Dispose()
        {
            PrismStore.ConnectionStringOverride = null;
            AllianceStore.ConnectionStringOverride = null;
            TestDatabases.ReleasePool(_file);
            try { File.Delete(_file); } catch (IOException) { }
        }

        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

        private static readonly AllianceStore.Alliance Alliance2 = new()
        {
            Uuid = "00000000-0000-4000-8000-000000000005",
            Name = "Alliance2",
            Tag = "ALLY2",
            EmblemSymbol = 104,
            EmblemSymbolColor = 8,
            EmblemSymbolRgb = 11862276,
        };

        /// <summary>The prism monster's look, MonsterTemplates 3451.</summary>
        private const string PrismMonsterLook = "{2211||1=12772846,2=16752644,3=14301485,4=12148110,5=3994880}";

        /// <summary>
        /// The map actor: when it was placed and its alliance, at its cell. The
        /// independent captured wire fixture lives in MapActorContractTests.
        /// </summary>
        [Fact]
        public void The_map_actor_uses_its_captured_position_state_and_alliance()
        {
            var prism = new PrismStore.Prism
            {
                Id = PrismStore.ContextBase + 20000,
                CellId = 524,
                Direction = 1,
                PlacedUtcMs = 1784886505835,
            };
            Assert.Equal(-20000, prism.ContextId);
            var actor = Assert.Single(MapActorMessages.PrismShown(prism, Alliance2).Actors);
            Assert.Equal(-20000, actor.ActorId);
            Assert.Equal(new EntityDisposition(524, Direction.SouthEast, null, null), actor.Disposition);
            var state = Assert.IsType<RolePlayActorCasePrismActor>(Assert.IsType<ActorInformationCaseRolePlayActor>(
                actor.ActorInformation!.ActorCase).Value.ActorCase).Value;
            Assert.Equal(PrismState.Normal, state.State);
            Assert.Equal(1784886505835, state.NextEvolutionDate);
            Assert.Equal(1784886505, state.PlacementDate);
            Assert.Equal("Alliance2", state.AllianceInformation!.Name);
            Assert.Equal("ALLY2", state.AllianceInformation.Tag);
            Assert.Null(state.CristalNumberLeft);
            Assert.Null(state.Cristal);
        }

        /// <summary>
        /// Its own alliance's prism stands on the map without the alliance and with its crystal slot: that is how the
        /// client tells it from somebody else's, and offers to put a crystal in it instead of attacking it.
        /// </summary>
        [Fact]
        public void One_s_own_prism_on_the_map_says_no_alliance()
        {
            var prism = new PrismStore.Prism { Id = PrismStore.ContextBase + 20001, CellId = 300, Direction = 1, PlacedUtcMs = 1784886505835, CrystalsUsed = 1 };
            var actor = Assert.Single(MapActorMessages.PrismShown(prism, Alliance2, own: true).Actors);
            var state = Assert.IsType<RolePlayActorCasePrismActor>(Assert.IsType<ActorInformationCaseRolePlayActor>(
                actor.ActorInformation!.ActorCase).Value.ActorCase).Value;
            Assert.Null(state.AllianceInformation);
            Assert.Equal(PrismProtocol.MaxCrystals - 1, state.CristalNumberLeft);
            Assert.Equal(PrismCristalType.NoCristal, state.Cristal!.Type);
        }

        /// <summary>
        /// Its look: the prism monster's bones and first colour, the symbol's prism skin (2673 for
        /// symbol 104, matched by texture), and the emblem's colours as 9 and 10 -- the capture's.
        /// </summary>
        [Fact]
        public void Its_look_is_the_capture_s()
        {
            if (AllianceData.PrismSkinOfSymbol(104) == 0) return;   // no alliance data

            Assert.Equal("{2211|2673|1=12772846,9=0,10=11862276}", PrismProtocol.LookString(Alliance2, PrismMonsterLook));
            Assert.Equal(4793, AllianceData.PrismSkinOfSymbol(434));
            Assert.Equal(Hex("0a0ceecb8b0e808080488482d455100318a3113202f114"),
                         ConnectionProtocol.MonsterLook(PrismProtocol.LookString(Alliance2, PrismMonsterLook), hardcore: false).Build());
        }

        /// <summary>Its fight: the kam's 9, the usual clock, no challenges and no loot.</summary>
        [Fact]
        public void Its_fight_rules()
        {
            var rules = FightRules.ContraPrisma;
            Assert.Equal(9, rules.TipoDelKam);
            Assert.Equal(450, rules.RelojDeColocacion);
            Assert.False(rules.HayRetos);
            Assert.False(rules.ReparteBotin);
            Assert.True(rules.EnfrenteHayMonstruos);
        }

        /// <summary>One per subarea, found by its subarea, its map and its actor.</summary>
        [Fact]
        public void One_holds_a_subarea()
        {
            var prism = PrismStore.Place(3, 838, 144445702, 300, 1);
            Assert.NotNull(prism);
            Assert.Null(PrismStore.Place(4, 838, 144445703, 300, 1));

            Assert.Same(prism, PrismStore.InSubArea(838));
            Assert.Same(prism, PrismStore.OnMap(144445702));
            Assert.Same(prism, PrismStore.ByContextId(prism.ContextId));
            Assert.Single(PrismStore.OfAlliance(3));

            PrismStore.Remove(prism);
            Assert.Null(PrismStore.InSubArea(838));
            Assert.NotNull(PrismStore.Place(4, 838, 144445703, 300, 1));
        }

        /// <summary>
        /// «Speak» on a prism (iov 3 on its actor): the dialogue opens (ioc) with the prism's
        /// question (iot, empty), and its «Leave» then closes it.
        /// </summary>
        [Fact]
        public async System.Threading.Tasks.Task Speaking_to_it_opens_its_dialogue()
        {
            var alliance = AllianceStore.Create(5, "Habladores", "HAB", 1, 1, 1, 1, 1);
            var prism = PrismStore.Place(alliance.Id, 839, 144445704, 300, 1);
            try
            {
                await using var pipe = await Economy.ClientPipe.OpenAsync(990000022, 990000023, 144445704);
                using (SessionContext.Push(pipe.Session))
                {
                    int actor = checked((int)prism.ContextId);
                    Assert.False(await PrismHandler.TalkAsync(pipe.Session, 144445704, actor - 1));
                    await pipe.DispatchAsync(new NpcGenericActionRequest(Npcs.Talk, 144445704, actor));
                    Assert.Equal(new NpcDialogCreationEvent(144445704, actor), await pipe.NextEvent<NpcDialogCreationEvent>());
                    await pipe.NextEvent<PrismDialogQuestionEvent>();
                    Assert.Equal(prism.ContextId, pipe.Session.State.OpenActorDialogue);

                    await pipe.DispatchAsync(new DialogLeaveRequest());
                    Assert.Equal(DialogType.DialogDialog, (await pipe.NextEvent<DialogLeaveEvent>()).DialogType);
                }
            }
            finally { PrismStore.Remove(prism); }
        }

        /// <summary>The prism item's criterion: the right to place a prism and the subarea's level.</summary>
        [Fact]
        public void The_prism_asks_for_the_right()
        {
            var alliance = AllianceStore.Create(1, "Prismas", "PRI", 1, 1, 1, 1, 1);
            AllianceStore.Join(2, alliance.Id, AllianceStore.RankNewcomer);

            Assert.True(PrismHandler.CriterionHolds("Ox=4", 1, 1));
            Assert.False(PrismHandler.CriterionHolds("Ox=4", 2, 1));
        }
    }
}
