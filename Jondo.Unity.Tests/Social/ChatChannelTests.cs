using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>
    /// Run alone because server-wide lines also reach sessions registered by other tests.
    /// </summary>
    [CollectionDefinition("server-wide chat", DisableParallelization = true)]
    public sealed class ServerWideChatCollection { }

    /// <summary>
    /// A chat line reaches whoever hears its channel: trade, recruitment and community the whole
    /// server, the party its members. They went back to whoever wrote them alone.
    /// </summary>
    [Collection("server-wide chat")]
    public class ChatChannelTests
    {
        private static readonly GameCodec Codec = new();
        private static long _nextId = 93_000_000_000;

        private sealed class Peer : System.IDisposable
        {
            internal ConcurrentQueue<byte[]> Packets { get; } = new();
            internal GameSession Session { get; }
            internal Peer(long mapId)
            {
                Session = new GameSession(Codec, bytes => { Packets.Enqueue(bytes); return Task.CompletedTask; });
                long id = Interlocked.Increment(ref _nextId);
                Session.BindAccount(id + 100_000, 1);
                Session.State.CharacterId = id;
                Session.State.CharacterName = $"Speaker{id}";
                Session.State.MapId = mapId;
                Session.EnterWorld();
                Assert.True(SessionRegistry.Register(Session));
            }
            internal async Task SayAsync(ChatChannel channel, string text, ChatLinks? links = null)
            {
                var packet = Codec.Encode(new GameFrame(new ChatChannelMessageRequest(text, channel, links), -1));
                Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(Session, packet,
                    new GameEntryService(Session, new GameEntryBackend()), () => throw new InvalidOperationException("Chat reached raw dispatch")));
            }
            internal T ReadOnlyEvent<T>() where T : GameEvent
            {
                var frame = Codec.Decode(Assert.Single(Packets));
                Packets.Clear();
                Assert.Null(frame.Uid);
                return Assert.IsType<T>(frame.Content);
            }
            public void Dispose() => SessionRegistry.Unregister(Session);
        }

        [Theory]
        [InlineData(ChatChannel.Trade)]
        [InlineData(ChatChannel.Recruitment)]
        [InlineData(ChatChannel.Community)]
        public async Task The_server_wide_channels_reach_another_map(ChatChannel channel)
        {
            using var speaker = new Peer(1001);
            using var elsewhere = new Peer(2002);

            await speaker.SayAsync(channel, "hello");
            var line = speaker.ReadOnlyEvent<ChatChannelMessageEvent>();
            Assert.Null(line.Links);
            Assert.Equal(line, elsewhere.ReadOnlyEvent<ChatChannelMessageEvent>());
            Assert.Equal(("hello", channel, speaker.Session.State.CharacterName, speaker.Session.CharacterId, speaker.Session.AccountId),
                (line.Content, line.Channel, line.SenderName, line.SenderCharacterId, line.SenderAccountId));
        }

        [Fact]
        public async Task Item_effects_reach_both_readers_without_trusting_supplied_monster_groups()
        {
            using var speaker = new Peer(1002);
            using var listener = new Peer(1002);
            var item = new ObjectItem(123, [new ObjectEffect(45, new ObjectEffectCaseValueInt(17))], 1, 567, []);
            await speaker.SayAsync(ChatChannel.General, "{item,123}", new([item], [new(1, -3, 0, 1, null, 0, "unverified")]));
            foreach (var peer in new[] { speaker, listener })
            {
                var links = peer.ReadOnlyEvent<ChatChannelMessageEvent>().Links!;
                var shown = Assert.Single(links.Object);
                Assert.Equal((123, 567), (shown.Gid, shown.Uid));
                Assert.Equal(Assert.Single(item.Effects), Assert.Single(shown.Effects));
                Assert.Empty(links.MonsterGroups);
            }
        }

        [Fact]
        public async Task The_general_channel_stays_on_the_map()
        {
            using var speaker = new Peer(1003);
            using var beside = new Peer(1003);
            using var elsewhere = new Peer(2004);

            using var ambient = SessionContext.Push(elsewhere.Session);
            await speaker.SayAsync(ChatChannel.General, "hello");
            Assert.Equal(speaker.ReadOnlyEvent<ChatChannelMessageEvent>(), beside.ReadOnlyEvent<ChatChannelMessageEvent>());
            Assert.Empty(elsewhere.Packets);
        }

        /// <summary>Trade and recruitment take a line every two minutes, each its own; the others none.</summary>
        [Fact]
        public void Trade_and_recruitment_wait_two_minutes_between_lines()
        {
            long who = Interlocked.Increment(ref _nextId);
            var t0 = new System.DateTime(2026, 11, 14, 2, 0, 0, System.DateTimeKind.Utc);
            const int player = Jondo.Unity.Launcher.Roles.Jugador;

            Assert.Equal(0, ChatChannels.WaitLeft(who, ChatChannel.Trade, player, t0));
            Assert.Equal(120, ChatChannels.WaitLeft(who, ChatChannel.Trade, player, t0));
            Assert.Equal(90, ChatChannels.WaitLeft(who, ChatChannel.Trade, player, t0.AddSeconds(30)));
            Assert.Equal(1, ChatChannels.WaitLeft(who, ChatChannel.Trade, player, t0.AddSeconds(119.5)));
            // A refused line does not start the wait again.
            Assert.Equal(0, ChatChannels.WaitLeft(who, ChatChannel.Trade, player, t0.AddMinutes(2)));

            // Recruitment counts on its own; the general channel and the community wait for nothing.
            Assert.Equal(0, ChatChannels.WaitLeft(who, ChatChannel.Recruitment, player, t0.AddMinutes(2)));
            Assert.Equal(0, ChatChannels.WaitLeft(who, ChatChannel.General, player, t0));
            Assert.Equal(0, ChatChannels.WaitLeft(who, ChatChannel.General, player, t0));
            Assert.Equal(0, ChatChannels.WaitLeft(who, ChatChannel.Community, player, t0));
            Assert.Equal(0, ChatChannels.WaitLeft(who, ChatChannel.Community, player, t0));

            // A moderator, not at all.
            long staff = Interlocked.Increment(ref _nextId);
            Assert.Equal(0, ChatChannels.WaitLeft(staff, ChatChannel.Trade, Jondo.Unity.Launcher.Roles.Moderador, t0));
            Assert.Equal(0, ChatChannels.WaitLeft(staff, ChatChannel.Trade, Jondo.Unity.Launcher.Roles.Moderador, t0));
        }

        [Fact]
        public async Task The_party_channel_reaches_the_members_alone()
        {
            using var leader = new Peer(1005);
            using var member = new Peer(2006);
            using var stranger = new Peer(1005);
            var party = Parties.Create(leader.Session.CharacterId);
            try
            {
                Assert.True(Parties.Invite(party, member.Session.CharacterId, leader.Session.CharacterId));
                Assert.True(Parties.Accept(party, member.Session.CharacterId));

                await leader.SayAsync(ChatChannel.Group, "party");
                Assert.Equal(leader.ReadOnlyEvent<ChatChannelMessageEvent>(), member.ReadOnlyEvent<ChatChannelMessageEvent>());
                Assert.Empty(stranger.Packets);

                // Nobody in a party: nobody hears.
                await stranger.SayAsync(ChatChannel.Group, "alone");
                Assert.Equal("alone", stranger.ReadOnlyEvent<ChatChannelMessageEvent>().Content);
                Assert.Empty(leader.Packets);
                Assert.Empty(member.Packets);
            }
            finally { Parties.Dissolve(party); }
        }

        [Fact]
        public async Task Denied_command_is_private_and_unknown_command_is_still_chat()
        {
            using var speaker = new Peer(1007);
            using var beside = new Peer(1007);
            using var ambient = SessionContext.Push(beside.Session);
            await speaker.SayAsync(ChatChannel.Trade, ".kamas 1000");
            var refusal = speaker.ReadOnlyEvent<TextInformationEvent>();
            Assert.Equal(InfoMessages.FreeText, refusal.MessageId);
            Assert.Contains(".kamas", Assert.Single(refusal.Parameters));
            Assert.Empty(beside.Packets);
            Assert.Equal(0, speaker.Session.State.Kamas);

            await speaker.SayAsync(ChatChannel.General, ".notacommand");
            Assert.True(speaker.Packets.TryDequeue(out var first));
            Assert.IsType<TextInformationEvent>(Codec.Decode(first).Content);
            var echo = speaker.ReadOnlyEvent<ChatChannelMessageEvent>();
            Assert.Equal(".notacommand", echo.Content);
            Assert.Equal(echo, beside.ReadOnlyEvent<ChatChannelMessageEvent>());
        }

        [Fact]
        public async Task Muted_and_rate_limited_lines_only_notify_the_speaker()
        {
            using var speaker = new Peer(1008);
            using var beside = new Peer(1008);
            Sanctions.Mute(speaker.Session.CharacterId, TimeSpan.FromMinutes(1));
            try
            {
                await speaker.SayAsync(ChatChannel.Trade, "muted");
                Assert.Equal(InfoMessages.FreeText, speaker.ReadOnlyEvent<TextInformationEvent>().MessageId);
                Assert.Empty(beside.Packets);
            }
            finally { Sanctions.Unmute(speaker.Session.CharacterId); }
            await speaker.SayAsync(ChatChannel.Trade, "first");
            Assert.Equal(speaker.ReadOnlyEvent<ChatChannelMessageEvent>(), beside.ReadOnlyEvent<ChatChannelMessageEvent>());
            await speaker.SayAsync(ChatChannel.Trade, "too soon");
            Assert.Equal(InfoMessages.ChannelRestricted, speaker.ReadOnlyEvent<TextInformationEvent>().MessageId);
            Assert.Empty(beside.Packets);
        }

        [Fact]
        public async Task Empty_text_and_out_of_world_senders_do_not_deliver()
        {
            using var speaker = new Peer(1009);
            using var beside = new Peer(1009);
            await speaker.SayAsync(ChatChannel.General, "");
            speaker.Session.LeaveWorld();
            await speaker.SayAsync(ChatChannel.Community, "outside");
            await speaker.SayAsync(ChatChannel.General, ".kamas 1000");
            Assert.Empty(speaker.Packets);
            Assert.Empty(beside.Packets);
        }
    }
}
