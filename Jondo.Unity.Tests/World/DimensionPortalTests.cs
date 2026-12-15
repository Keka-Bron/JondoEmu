using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The divine dimensions' old portals, kept in the Amakna village square, as the 3.6.10.11
    /// client reads them: map actor kind 3, the ioc that names the portal's type, its NPC's
    /// sentence, the hhu that crosses it.
    /// </summary>
    [Collection("MapManager")]
    public class DimensionPortalTests
    {
        [Fact]
        public async Task Portal_talk_opens_its_dialog_and_reply_closes_it_before_crossing()
        {
            var portal = DimensionPortals.OfType(1)!;
            if (MapManager.GetMapInfo(portal.Dimension.EntryMap) == null) MapManager.Initialize();
            var npc = Npcs.EnsureTemplate(portal.Dimension.PortalNpc)!;
            await using var pipe = await ClientPipe.OpenAsync(8_920_101_839, 8_920_101_839, portal.MapId);
            var state = pipe.Session.State;
            var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
            var earliestClose = DateTimeOffset.UtcNow.AddYears(100).ToUnixTimeSeconds();
            await pipe.DispatchAsync(new NpcGenericActionRequest(Npcs.Talk, portal.MapId, checked((int)portal.ContextId)), entry);
            Assert.Equal(new NpcDialogCreationEvent(portal.MapId, checked((int)portal.ContextId), NpcDialogPortalType.Enutrosor),
                await pipe.NextEvent<NpcDialogCreationEvent>());
            var question = await pipe.NextEvent<NpcDialogQuestionEvent>();
            Assert.Equal(npc.DialogMessageId, question.MessageId);
            var reply = Assert.Single(question.VisibleReplies);
            Assert.Equal(Assert.Single(npc.Replies), reply.ReplyId);
            Assert.Empty(reply.Actions);
            Assert.Collection(question.DialogParams, uses => Assert.Equal("∞", uses), closes =>
                Assert.InRange(long.Parse(closes, CultureInfo.InvariantCulture), earliestClose, DateTimeOffset.UtcNow.AddYears(100).ToUnixTimeSeconds()));
            Assert.Equal(npc.DialogMessageId, state.LastNpcQuestion);
            Assert.Equal(npc.Replies, state.LastNpcReplies);
            await pipe.DispatchAsync(new NpcDialogReplyRequest(reply.ReplyId), entry);
            Assert.Equal(new DialogLeaveEvent(DialogType.DialogDialog), await pipe.NextEvent<DialogLeaveEvent>());
            await pipe.NextEvent<MapChangeOrientationEvent>();
            Assert.Equal(new MapCurrentEvent(portal.Dimension.EntryMap), await pipe.NextEvent<MapCurrentEvent>());
            Assert.Equal(0, state.OpenActorDialogue);
            Assert.Equal(0, state.OpenDialogueNpcId);
        }

        [Fact]
        public void Four_portals_stand_in_the_village()
        {
            Assert.Equal(new[] { (1, 2374, 297), (2, 2594, 299), (3, 2667, 301), (4, 3136, 303) },
                DimensionPortals.All.Select(p => (p.Type, p.Dimension.PortalNpc, p.Cell)));
            Assert.All(DimensionPortals.All, p => Assert.Equal(DimensionPortals.VillageMap, p.MapId));
            Assert.DoesNotContain(DimensionPortals.All, p => p.Dimension.Name == "Osavora");
            Assert.Equal(4, DimensionPortals.OnMap(DimensionPortals.VillageMap).Count());
            Assert.Empty(DimensionPortals.OnMap(TravelersTower.PortalRoom));
            Assert.Equal("Xelorium", DimensionPortals.OfType(3)!.Dimension.Name);
            Assert.Equal(3, DimensionPortals.ByContext(DimensionPortals.ContextBase - 3)!.Type);
        }

        /// <summary>Their cells walkable, and none where a vendor or something clickable stands.</summary>
        [Fact]
        public void The_portals_stand_where_nothing_else_does()
        {
            if (!MapManager.WalkableCells.ContainsKey(DimensionPortals.VillageMap)) MapManager.Initialize();
            if (!MapManager.WalkableCells.ContainsKey(DimensionPortals.VillageMap)) return;   // no world data
            Interactives.Initialize();
            var clickable = Interactives.ElementsOf(DimensionPortals.VillageMap).Select(e => e.Cell).ToHashSet();
            foreach (var portal in DimensionPortals.All)
            {
                Assert.True(MapManager.IsCellWalkable(portal.MapId, portal.Cell));
                Assert.DoesNotContain(portal.Cell, clickable);
                Assert.DoesNotContain(Npcs.Of(portal.MapId), n => n.Cell == portal.Cell);
            }
        }

        /// <summary>
        /// The actor as gja reads it: kind 3, with the portal's id and its NPC's look.
        /// </summary>
        [Fact]
        public void The_actor_identifies_the_portal()
        {
            var portal = DimensionPortals.OfType(1)!;
            var actor = MapActorMessages.Portal(portal);
            Assert.NotNull(actor);
            Assert.Equal(DimensionPortals.ContextBase - 1, actor.ActorId);
            Assert.Equal(297, actor.Disposition.CellId);
            Assert.Equal(MapActorMessages.Facing(DimensionPortals.Facing), actor.Disposition.Direction);
            Assert.Equal(2720, actor.ActorInformation!.Look.Bones);
            var kind = Assert.IsType<ActorInformationCaseRolePlayActor>(actor.ActorInformation.ActorCase).Value;
            Assert.Equal(1, Assert.IsType<RolePlayActorCasePortalActor>(kind.ActorCase).Value.PortalId);
        }

        /// <summary>The portals' NPCs as the client's data has them: their look, sentence and reply.</summary>
        [Fact]
        public void The_portals_are_their_npcs()
        {
            var expected = new Dictionary<int, (long Bones, long Message, long Reply)>
            {
                [2374] = (2720, 17474, 21290),
                [2594] = (2893, 18120, 21726),
                [2667] = (3031, 19086, 22756),
                [3136] = (3489, 22467, 27064),
            };
            foreach (var (npc, (bones, message, reply)) in expected)
            {
                var template = Npcs.EnsureTemplate(npc);
                if (template == null) return;   // no world data
                Assert.Equal(bones, Npcs.Variantes(template.Look)[0].Bones);
                Assert.Equal(message, template.DialogMessageId);
                Assert.Equal(new[] { reply }, template.Replies);
            }
        }
    }
}
