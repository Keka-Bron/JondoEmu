using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// A dream in a group: the owner's «Invitar al grupo» (iwt) brings each party member the
    /// invitation (iyd { f1 his name, f2 -300 }, «recibir invitacion a sueños»), the yes (ixk) takes
    /// him into the owner's room with the owner's state, only the owner starts the fights, and the
    /// owner leaving takes his guests out.
    /// </summary>
    [Collection("MapManager")]
    public class GroupDreamTests
    {
        public enum Exit { Owner, OwnerSendFails, GuestMapChange, GuestRequest }

        [Fact]
        public async Task Starting_and_resuming_acknowledge_the_same_run_after_the_map_change()
        {
            const long owner = 900_000_000_031;
            if (!MapManager.WalkableCells.ContainsKey(Jail.MapId)) MapManager.Initialize();
            Interactives.Initialize();
            await using var player = await ClientPipe.OpenAsync(990_000_321, owner, DreamHandler.PlanoAstral, "Dreamer");
            player.Session.State.CharacterLevel = 200;
            var entry = new GameEntryService(player.Session, new GameEntryBackend());
            var wire = new Jondo.Unity.Protocol.Game.Wire.GameCodec();

            async Task Enter(InfiniteDreamEnterCase action, int uid)
            {
                await player.DispatchAsync(new InfiniteDreamEnterRequest(action), entry, uid);
                var state = await player.NextEvent<InfiniteDreamStateEvent>();
                Assert.Equal(2, state.Intensity);
                Assert.Equal(owner, state.Dreamer!.CharacterId);
                await player.NextEvent<MapChangeOrientationEvent>();
                var map = await player.NextEvent<MapCurrentEvent>();
                Assert.Equal(Dreams.De(owner)!.SalaActual!.MapaDeLaSala, map.MapId);
                // Time and discovery events can precede the reply.
                for (int i = 0; i < 10; i++)
                {
                    var frame = wire.Decode(await Read(player));
                    if (frame.Content is GameEvent) continue;
                    Assert.Equal(new GameFrame(new InfiniteDreamEnterResponse(), uid), frame);
                    return;
                }
                Assert.Fail("Missing dream entry reply.");
            }

            try
            {
                await Enter(new InfiniteDreamEnterCaseNewDream(new(" ABCD1234 ", true, 2)), -8);
                var run = Dreams.De(owner)!;
                Assert.Equal("ABCD1234", run.Seed);
                Assert.True(run.Training);
                await Enter(new InfiniteDreamEnterCaseResumeDream(new()), 0);
                Assert.Same(run, Dreams.De(owner));
            }
            finally
            {
                DreamHandler.MarkLeft(owner);
                Dreams.OlvidarTodo();
                DatabaseManager.DeleteDream(owner);
            }
        }

        [Theory]
        [InlineData(Exit.Owner)]
        [InlineData(Exit.OwnerSendFails)]
        [InlineData(Exit.GuestMapChange)]
        [InlineData(Exit.GuestRequest)]
        public async Task A_dream_exit_clears_the_interface_in_order_without_replaying_it_on_later_loads(Exit exit)
        {
            // A street of its own: 191105026 is where most tests stand, and the arrivals of those
            // running alongside reached the owner once he was back on it. [5,-19] would not do
            // either: the readable tests open a board there.
            const long owner = 900_000_000_011, guest = 900_000_000_012, street = 191106050;
            if (!MapManager.WalkableCells.ContainsKey(Jail.MapId)) MapManager.Initialize();
            Interactives.Initialize();
            Dreams.OlvidarTodo();
            DreamHandler.ForgetGroups();
            var dream = Dreams.Crear(owner, "Dueno", 200, 2, street, 300);
            Dreams.Enter(dream, 0, out _);
            var room = dream.SalaActual;
            Assert.NotNull(room);
            Assert.NotEqual(0, room.MapaDeLaSala);
            Assert.NotNull(MapManager.GetMapInfo(room.MapaDeLaSala));

            var party = Parties.Create(owner);
            Parties.Invite(party, guest, owner);
            Parties.Accept(party, guest);
            bool fail = exit == Exit.OwnerSendFails;
            var codec = new MarkCodec(fail);
            await using var host = await ClientPipe.OpenAsync(990_000_301, owner, room.MapaDeLaSala, "Dueno", codec);
            await using var visitor = await ClientPipe.OpenAsync(990_000_302, guest, street, "Invitado");
            try
            {
                await DreamHandler.InviteGroupAsync(host.Session);
                var wire = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
                Assert.Equal(new GameFrame(new InfiniteDreamInvitationEvent("Dueno", -300)), wire.Decode(await Read(visitor)));
                Assert.DoesNotContain(codec.Frames, f => f.Content is InfiniteDreamInvitationEvent);

                int hostCell = host.Session.State.CellId;
                using (SessionContext.Push(host.Session))
                    await DreamHandler.AnswerInvitationAsync(visitor.Session, true);
                Assert.Equal(owner, DreamHandler.HostOf(guest));
                var received = wire.Decode(await Read(visitor));
                var snapshot = Assert.IsType<InfiniteDreamStateEvent>(received.Content);
                Assert.Null(received.Uid);
                Assert.Equal(owner, snapshot.Dreamer!.CharacterId);
                Assert.Equal(dream.Arena, snapshot.Life);
                Assert.Equal(room.MapaDeLaSala, visitor.Session.State.MapId);
                Assert.Equal(hostCell, host.Session.State.CellId);

                // A guest-triggered refresh is encoded by the owner's session.
                using (SessionContext.Push(visitor.Session)) await DreamHandler.SendStateToOwnerAsync(dream);
                var refresh = Assert.Single(codec.Frames, f => f.Content is InfiniteDreamStateEvent);
                Assert.Null(refresh.Uid);
                // The guest's arrival in the room reaches the owner too, encoded on its own; it may
                // land before the refresh.
                await ReadToken(host, MarkCodec.Token(codec.Frames.IndexOf(refresh) + 1), "Dream-state refresh did not arrive.");

                Assert.True(await DreamHandler.GuestMayNotFightAsync(visitor.Session));
                Assert.False(await DreamHandler.GuestMayNotFightAsync(host.Session));

                if (exit is Exit.GuestMapChange or Exit.GuestRequest)
                {
                    // The earlier GuestMayNotFight warning is unrelated to the map transition.
                    Assert.NotNull(await RecyclingTests.Until(visitor, Op.Lqn));
                    if (exit == Exit.GuestRequest)
                    {
                        // Restore the guest's view of the host's dream without binding either session.
                        Assert.Null(SessionContext.Actual);
                        await DreamHandler.OnWorldEntryAsync(visitor.Session);
                        var restored = wire.Decode(await Read(visitor));
                        Assert.Equal(owner, Assert.IsType<InfiniteDreamStateEvent>(restored.Content).Dreamer!.CharacterId);
                        using (SessionContext.Push(host.Session))
                            await DreamHandler.LeaveAsync(visitor.Session, -17);
                        Assert.Empty(await RecyclingTests.Until(visitor, Op.Ixg));
                        Assert.Equal(new GameFrame(new InfiniteDreamExitResponse(), -17), wire.Decode(await Read(visitor)));
                    }
                    else visitor.Session.State.MapId = street;
                    using (SessionContext.Push(host.Session))
                    {
                        await DreamHandler.OnMapLoadedAsync(visitor.Session);
                        await DreamHandler.OnMapLoadedAsync(visitor.Session);
                    }
                    if (exit == Exit.GuestMapChange) Assert.Empty(await visitor.Next(Op.Ixg));
                    Assert.False(DreamHandler.IsGuest(guest));
                    Assert.Equal(street, visitor.Session.MapId);
                    Assert.Equal(room.MapaDeLaSala, host.Session.MapId);
                    Assert.Equal(hostCell, host.Session.State.CellId);
                    Assert.DoesNotContain(codec.Frames, frame => frame.Content is InfiniteDreamClearEvent);
                    await visitor.Quiet();
                    return;
                }

                using (SessionContext.Push(visitor.Session))
                using (await host.Session.EnterTurnAsync())
                {
                    if (fail) Assert.Same(codec.Failure, await Assert.ThrowsAsync<System.IO.IOException>(() =>
                        DreamHandler.LeaveAsync(host.Session, 0)));
                    else await DreamHandler.LeaveAsync(host.Session, 0);
                    Assert.Same(visitor.Session, SessionContext.Actual);
                    Assert.Equal(0, host.Session.UnoCadaVez.CurrentCount);
                }
                var clear = Assert.Single(codec.Frames, frame => frame.Content is NpcsMapQuestStatusUpdateEvent);
                Assert.Empty(Assert.IsType<NpcsMapQuestStatusUpdateEvent>(clear.Content).MapInformation);
                Assert.Null(clear.Uid);
                // The opaque codec emits a token for the typed clear, before the marks and answer.
                var dreamClear = Assert.Single(codec.Frames, frame => frame.Content is InfiniteDreamClearEvent);
                Assert.Null(dreamClear.Uid);
                int clearIndex = codec.Frames.IndexOf(dreamClear);
                Assert.Equal(clearIndex + 1, codec.Frames.IndexOf(clear));
                await ReadToken(host, MarkCodec.Token(clearIndex + 1), "Dream-state clear did not arrive.");
                if (!fail)
                {
                    Assert.Equal(MarkCodec.Token(codec.Frames.IndexOf(clear) + 1), await Read(host));
                    var response = Assert.Single(codec.Frames, f => f.Content is InfiniteDreamExitResponse);
                    Assert.Equal(0, response.Uid);
                    Assert.Equal(clearIndex + 2, codec.Frames.IndexOf(response));
                    Assert.Equal(MarkCodec.Token(clearIndex + 3), await Read(host));
                }
                else Assert.DoesNotContain(codec.Frames, f => f.Content is InfiniteDreamExitResponse);
                if (host.FromServer.DataAvailable)
                    Assert.Fail($"the owner heard {(await host.NextAny()).Opcode} after his dream exit");
                Assert.Equal(fail, DreamHandler.IsGuest(guest));
                Assert.Equal(fail ? room.MapaDeLaSala : street, visitor.Session.State.MapId);
                Assert.Equal(0, codec.Decodes);
            }
            finally
            {
                Parties.Dissolve(party);
                Dreams.OlvidarTodo();
                DreamHandler.ForgetGroups();
            }
        }

        [Fact]
        public async Task A_no_leaves_the_member_where_he_is()
        {
            const long owner = 900_000_000_021, guest = 900_000_000_022, street = 191106050;
            Interactives.Initialize();
            Dreams.OlvidarTodo();
            DreamHandler.ForgetGroups();
            var dream = Dreams.Crear(owner, "Dueno", 200, 2, street, 300);
            Dreams.Enter(dream, 0, out _);
            var room = dream.SalaActual;
            if (room == null || room.MapaDeLaSala == 0) return;

            var party = Parties.Create(owner);
            Parties.Invite(party, guest, owner);
            Parties.Accept(party, guest);
            await using var host = await ClientPipe.OpenAsync(990_000_311, owner, room.MapaDeLaSala, "Dueno");
            await using var visitor = await ClientPipe.OpenAsync(990_000_312, guest, street, "Invitado");
            try
            {
                await DreamHandler.InviteGroupAsync(host.Session);
                await visitor.NextEvent<InfiniteDreamInvitationEvent>();
                await DreamHandler.AnswerInvitationAsync(visitor.Session, false);
                await DreamHandler.AnswerInvitationAsync(visitor.Session, true); // Declining consumes the invitation.
                Assert.False(DreamHandler.IsGuest(guest));
                Assert.Equal(street, visitor.Session.State.MapId);
            }
            finally
            {
                Parties.Dissolve(party);
                Dreams.OlvidarTodo();
                DreamHandler.ForgetGroups();
            }
        }

        /// <summary>Reads the owner's packets until the codec's token, past what reached him encoded elsewhere.</summary>
        private static async Task ReadToken(ClientPipe pipe, byte[] token, string missing)
        {
            for (int i = 0; i < 64; i++)
            {
                if ((await Read(pipe)).SequenceEqual(token)) return;
            }
            Assert.Fail(missing);
        }

        private static Task<byte[]> Read(ClientPipe pipe)
            => Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(System.TimeSpan.FromSeconds(5));

        private sealed class MarkCodec(bool fail) : IGameCodec
        {
            internal readonly System.Collections.Generic.List<GameFrame> Frames = [];
            internal readonly System.IO.IOException Failure = new("dream mark encoding failed");
            internal int Decodes;
            internal static byte[] Token(int index) => [0xC7, 0x67, checked((byte)index)];
            public byte[] Encode(GameFrame frame)
            {
                Frames.Add(frame);
                if (fail && frame.Content is NpcsMapQuestStatusUpdateEvent) throw Failure;
                return Token(Frames.Count);
            }
            public GameFrame Decode(System.ReadOnlySpan<byte> packet)
            {
                Decodes++;
                throw new System.InvalidOperationException("Dream mark clearing must not decode a packet.");
            }
        }
    }
}
