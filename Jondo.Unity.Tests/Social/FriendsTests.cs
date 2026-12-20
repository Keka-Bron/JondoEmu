using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>
    /// The friends window's in-game lists between two players who are playing: a contact is
    /// one-way until both have added each other, a mutual friend is seen playing, and the blocked
    /// and ignored are kept away from whispers and the map's chat.
    /// </summary>
    [Collection("friends")]
    public sealed class FriendsTests
    {
        private const long AccountA = 8_870_000_001, AccountB = 8_870_000_002, AccountC = 8_870_000_003;
        private const long Map = 8_870_555_001;

        private static void Forget()
        {
            long[] all = { AccountA, AccountB, AccountC };
            foreach (long a in all)
            {
                Contacts.ForgetSession(a);
                foreach (long b in all)
                {
                    Contacts.Remove(a, b, Contacts.Contact);
                    Contacts.Remove(a, b, Contacts.Blocked);
                }
            }
        }

        private static PlayerSearch ByName(string name) => new(new PlayerSearchCaseSearchByCharacterName(new(name)));

        [Fact]
        public async Task Live_lists_use_the_explicit_account_and_framed_codec_on_repeated_and_empty_refreshes()
        {
            Forget();
            var codec = new RecordingCodec();
            await using var a = await ClientPipe.OpenAsync(AccountA, 8_870_100_031, Map, "Typed-Uno", codec: codec);
            await using var b = await ClientPipe.OpenAsync(AccountB, 8_870_100_032, Map, "Typed-Dos");
            try
            {
                Contacts.Add(AccountA, AccountB, Contacts.Contact);
                Contacts.Add(AccountB, AccountA, Contacts.Contact);
                Contacts.Add(AccountA, AccountC, Contacts.Contact);
                b.Session.State.CharacterLevel = 57;
                b.Session.State.Breed = 8;
                using var context = SessionContext.Push(b.Session);
                using var turn = await a.Session.EnterTurnAsync();
                await FriendsHandler.SendMutualAsync(a.Session);
                await FriendsHandler.SendContactsAsync(a.Session);
                Assert.Equal(new byte[] { 0x7b, 1 }, await Packet(a));
                Assert.Equal(new byte[] { 0x7b, 2 }, await Packet(a));
                var mutual = Assert.IsType<FriendListEvent>(codec.Frames[0].Content);
                Assert.Equal(AccountB, Assert.Single(mutual.Friends).AccountId);
                Assert.Equal("Typed-Dos", mutual.Friends[0].OnlineInformation!.CharacterName);
                Assert.Equal(AccountC, Assert.Single(Assert.IsType<AcquaintanceListEvent>(codec.Frames[1].Content).Acquaintances).AccountId);
                Contacts.Remove(AccountA, AccountB, Contacts.Contact);
                Contacts.Remove(AccountA, AccountC, Contacts.Contact);
                await FriendsHandler.SendMutualAsync(a.Session);
                await FriendsHandler.SendContactsAsync(a.Session);
                Assert.Equal(new byte[] { 0x7b, 3 }, await Packet(a));
                Assert.Equal(new byte[] { 0x7b, 4 }, await Packet(a));
                Assert.Empty(Assert.IsType<FriendListEvent>(codec.Frames[2].Content).Friends);
                Assert.Empty(Assert.IsType<AcquaintanceListEvent>(codec.Frames[3].Content).Acquaintances);
                Assert.Equal("Typed-Dos", mutual.Friends[0].OnlineInformation!.CharacterName);
                Assert.Same(b.Session, SessionContext.Actual);
                Assert.False(b.FromServer.DataAvailable);
            }
            finally { Forget(); }
        }

        [Fact]
        public async Task Adding_a_mutual_contact_persists_before_failed_owner_list_delivery_and_stops_remote_refresh()
        {
            Forget();
            var codec = new RecordingCodec { Fail = true };
            await using var a = await ClientPipe.OpenAsync(AccountA, 8_870_100_041, Map, "Failed-Uno", codec: codec);
            await using var b = await ClientPipe.OpenAsync(AccountB, 8_870_100_042, Map, "Failed-Dos");
            try
            {
                Contacts.Add(AccountB, AccountA, Contacts.Contact);
                using var context = SessionContext.Push(b.Session);
                using var turn = await a.Session.EnterTurnAsync();
                await Assert.ThrowsAsync<System.IO.IOException>(() => FriendsHandler.AddContactAsync(a.Session, new(ByName("Failed-Dos"))));
                Assert.True(Contacts.AreMutual(AccountA, AccountB));
                Assert.IsType<FriendListEvent>(Assert.Single(codec.Frames).Content);
                Assert.False(a.FromServer.DataAvailable);
                Assert.False(b.FromServer.DataAvailable);
                Assert.Same(b.Session, SessionContext.Actual);
            }
            finally { Forget(); }
        }

        private static Task<byte[]> Packet(ClientPipe pipe) => Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(System.TimeSpan.FromSeconds(5));
        private sealed class RecordingCodec : Jondo.Unity.Protocol.Game.IGameCodec
        {
            internal readonly System.Collections.Generic.List<Jondo.Unity.Protocol.Game.GameFrame> Frames = new();
            internal bool Fail;
            public byte[] Encode(Jondo.Unity.Protocol.Game.GameFrame frame)
            {
                Frames.Add(frame);
                if (Fail) throw new System.IO.IOException("friend owner encoding");
                return new byte[] { 0x7b, checked((byte)Frames.Count) };
            }
            public Jondo.Unity.Protocol.Game.GameFrame Decode(System.ReadOnlySpan<byte> frame) => throw new System.InvalidOperationException("No friend list projection expected.");
        }

        /// <summary>
        /// «Avertir quand mes amis se connectent» (koe { f1 enable }): kept per account, and a
        /// character entering the world is announced -- info 143, «Pseudo (Personnage) est en
        /// ligne» -- to his mutual friends playing who asked for it; not to one who did not, nor to
        /// one who listed him without being listed back. koe went unanswered, and nobody heard.
        /// </summary>
        [Fact]
        public async Task A_friend_coming_in_is_announced_to_who_asked()
        {
            Forget();
            try
            {
                await using var b = await ClientPipe.OpenAsync(AccountB, 8_870_100_002, Map, "Amigo-Dos", enterWorld: false);
                await using var c = await ClientPipe.OpenAsync(AccountC, 8_870_100_003, Map, "Amigo-Tres");
                Contacts.Add(AccountA, AccountB, Contacts.Contact);
                Contacts.Add(AccountB, AccountA, Contacts.Contact);
                Contacts.Add(AccountC, AccountA, Contacts.Contact);   // A never listed C: one-way

                await b.DispatchAsync(new FriendSetWarnOnConnectionRequest(true));
                b.Session.EnterWorld();
                await c.DispatchAsync(new FriendSetWarnOnConnectionRequest(true));
                Assert.True(Contacts.WarnsOnConnection(AccountB));

                await using var a = await ClientPipe.OpenAsync(AccountA, 8_870_100_001, Map, "Amigo-Uno");
                await FriendsHandler.OnWorldEntryAsync(a.Session);
                var warning = await b.NextEvent<TextInformationEvent>();
                Assert.Equal(FriendsHandler.FriendOnline, warning.MessageId);
                Assert.Equal(new[] { HouseHandler.AccountTagOf(AccountA).Name, "Amigo-Uno", "8870100001" }, warning.Parameters);
                await c.Quiet();

                // Switched off, B hears nothing the next time.
                await b.DispatchAsync(new FriendSetWarnOnConnectionRequest(false));
                Assert.False(Contacts.WarnsOnConnection(AccountB));
                await FriendsHandler.OnWorldEntryAsync(a.Session);
                await b.Quiet();
            }
            finally
            {
                Forget();
                Contacts.SetWarnsOnConnection(AccountB, false);
                Contacts.SetWarnsOnConnection(AccountC, false);
            }
        }

        /// <summary>
        /// The two contact warnings of Options' game category, kpb { 1 enable } and koc { 2 enable }: kept
        /// per account, as koe is, and nothing goes back -- the real server answers neither. The
        /// login capture's frames carry both empty, that is off; koc's f1 is not the switch.
        /// </summary>
        [Fact]
        public async Task The_options_contact_warnings_are_kept_per_account()
        {
            // «desde eleccion servidor a eleccion personaje y carga en world»: kpb and koc, empty, id -1.
            static byte[] Captured(string op) => Convert.FromHexString(
                "12220a150a13" + Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes("type.ankama.com/" + op)) + "10ffffffffffffffffff01");
            static byte[] Typed(GameRequest request) => new GameCodec().Encode(new(request, -1));
            static async Task Dispatch(GameSession owner, byte[] frame)
                => Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(owner, frame,
                    new(owner, new GameEntryBackend()), () => throw new System.InvalidOperationException("reached legacy dispatch")));
            try
            {
                await using var b = await ClientPipe.OpenAsync(AccountB, 8_870_100_002, Map, "Amigo-Dos");
                await Dispatch(b.Session, Typed(new ContactWarnOnAchievementCompleteSetRequest(true)));
                await Dispatch(b.Session, Typed(new ContactWarnOnPermanentDeathSetRequest(true)));
                Assert.True(Contacts.WarnsOnAchievement(AccountB));
                Assert.True(Contacts.WarnsOnPermanentDeath(AccountB));
                Assert.False(Contacts.WarnsOnAchievement(AccountC));
                Assert.False(Contacts.WarnsOnConnection(AccountB));   // three settings, apart
                await b.Quiet();

                await Dispatch(b.Session, Captured("kpb"));
                await Dispatch(b.Session, Captured("koc"));
                Assert.False(Contacts.WarnsOnAchievement(AccountB));
                Assert.False(Contacts.WarnsOnPermanentDeath(AccountB));
                await b.Quiet();
            }
            finally
            {
                Contacts.SetWarnsOnAchievement(AccountB, false);
                Contacts.SetWarnsOnPermanentDeath(AccountB, false);
            }
        }

        [Fact]
        public async Task A_contact_is_one_way_until_both_add_each_other()
        {
            Forget();
            await using var a = await ClientPipe.OpenAsync(AccountA, 8_870_100_001, Map, "Amigo-Uno");
            await using var b = await ClientPipe.OpenAsync(AccountB, 8_870_100_002, Map, "Amigo-Dos");
            b.Session.State.CharacterLevel = 57;
            b.Session.State.Breed = 8;

            using var ambient = SessionContext.Push(b.Session);
            await a.DispatchAsync(new FriendAddRequest(ByName("amigo-dos")));
            var contact = (await a.NextEvent<AcquaintanceAddedEvent>()).Acquaintance!;
            Assert.Equal((AccountB, CharacterState.UnknownState), (contact.AccountId, contact.State));
            await a.DispatchAsync(new FriendListRequest());
            Assert.Empty((await a.NextEvent<FriendListEvent>()).Friends);
            await a.DispatchAsync(new AcquaintanceListRequest());
            Assert.Equal(contact, Assert.Single((await a.NextEvent<AcquaintanceListEvent>()).Acquaintances));
            await a.DispatchAsync(new FriendAddRequest(ByName("Amigo-Dos")));
            Assert.Equal(AddFailureReason.IsDouble, (await a.NextEvent<FriendAddFailureEvent>()).Reason);

            await b.DispatchAsync(new FriendAddRequest(ByName("Amigo-Uno")));
            Assert.Equal(AccountA, Assert.Single((await b.NextEvent<FriendListEvent>()).Friends).AccountId);
            Assert.Empty((await b.NextEvent<AcquaintanceListEvent>()).Acquaintances);
            var friend = Assert.Single((await a.NextEvent<FriendListEvent>()).Friends);
            Assert.Equal((AccountB, CharacterState.InRolePlay), (friend.AccountId, friend.State));
            var playing = friend.OnlineInformation!;
            Assert.Equal((57, 8, 8_870_100_002L), (playing.CharacterLevel, playing.BreedId, playing.CharacterId));
            Assert.Empty((await a.NextEvent<AcquaintanceListEvent>()).Acquaintances);

            await a.DispatchAsync(new FriendDeleteRequest(AccountB));
            Assert.Equal(new FriendDeletionResultEvent(true, contact.AccountTag), await a.NextEvent<FriendDeletionResultEvent>());
            Assert.Empty((await b.NextEvent<FriendListEvent>()).Friends);
            Assert.Equal(AccountA, Assert.Single((await b.NextEvent<AcquaintanceListEvent>()).Acquaintances).AccountId);
            Forget();
        }

        [Fact]
        public async Task Blocking_is_refused_twice_on_oneself_and_on_nobody()
        {
            Forget();
            await using var a = await ClientPipe.OpenAsync(AccountA, 8_870_100_011, Map, "Bloquea-Uno");
            await using var c = await ClientPipe.OpenAsync(AccountC, 8_870_100_013, Map, "Bloquea-Tres");

            await a.DispatchAsync(new BlockRequest(ByName("Bloquea-Tres")));
            var blocked = Assert.IsType<BlockEventCaseSuccess>((await a.NextEvent<BlockEvent>()).ResultCase).Value.Blocked!;
            Assert.Equal(AccountC, blocked.AccountId);
            foreach (var (name, reason) in new[]
            {
                ("Bloquea-Tres", AddFailureReason.IsDouble), ("Bloquea-Uno", AddFailureReason.Egocentric),
                ("Nadie-Se-Llama-Asi", AddFailureReason.NotFound),
            })
            {
                await a.DispatchAsync(new BlockRequest(ByName(name)));
                Assert.Equal(reason, Assert.IsType<BlockEventCaseError>((await a.NextEvent<BlockEvent>()).ResultCase).Value.Reason);
            }
            await a.DispatchAsync(new FriendAddRequest(ByName("Bloquea-Tres")));
            Assert.Equal(AddFailureReason.IsConflictingDouble, (await a.NextEvent<FriendAddFailureEvent>()).Reason);
            await a.DispatchAsync(new BlockListRequest());
            Assert.Equal(blocked, Assert.Single((await a.NextEvent<BlockListEvent>()).Blocked));
            await a.DispatchAsync(new UnBlockRequest(AccountC));
            Assert.Equal(blocked.AccountTag, Assert.IsType<UnBlockEventCaseSuccess>((await a.NextEvent<UnBlockEvent>()).ResultCase).Value.Tag);
            await a.DispatchAsync(new BlockListRequest());
            Assert.Empty((await a.NextEvent<BlockListEvent>()).Blocked);
            Forget();
        }

        [Fact]
        public async Task The_ignored_and_the_blocked_are_not_heard()
        {
            Forget();
            await using var a = await ClientPipe.OpenAsync(AccountA, 8_870_100_021, Map, "Oye-Uno");
            await using var b = await ClientPipe.OpenAsync(AccountB, 8_870_100_022, Map, "Oye-Dos");

            await b.DispatchAsync(new IgnoreRequest(ByName("Oye-Uno")));
            var ignored = Assert.IsType<IgnoreEventCaseSuccess>((await b.NextEvent<IgnoreEvent>()).ResultCase).Value.Ignored!;
            Assert.Equal(AccountA, ignored.AccountId);
            var whisper = new ChatPrivateMessageRequest("hola", null, new ChatPrivateMessageRequestCaseName("Oye-Dos"));
            await a.DispatchAsync(whisper);
            Assert.Equal(ChatErrorReason.ReceiverNotFound, (await a.NextEvent<ChatErrorEvent>()).Error);
            await b.DispatchAsync(new UnIgnoreRequest(AccountA));
            Assert.Equal(ignored.AccountTag, Assert.IsType<UnIgnoreEventCaseSuccess>((await b.NextEvent<UnIgnoreEvent>()).ResultCase).Value.IgnoredTag);
            Assert.False(Contacts.IsIgnored(AccountB, AccountA));
            await b.DispatchAsync(new BlockRequest(ByName("Oye-Uno")));
            await b.NextEvent<BlockEvent>();
            await a.DispatchAsync(whisper);
            Assert.Equal(ChatErrorReason.ReceiverNotFound, (await a.NextEvent<ChatErrorEvent>()).Error);
            await a.DispatchAsync(new ChatChannelMessageRequest("hola", ChatChannel.General, null));
            await a.NextEvent<ChatChannelMessageEvent>();
            await b.Quiet();
            Forget();
        }
    }
}
