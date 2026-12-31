using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>
    /// The chat status: what kus reads, what ktx says and to whom, and what «private» and «solo»
    /// keep away.
    /// </summary>
    [Collection("friends")]
    public sealed class ChatStatusTests
    {
        private const long AccountA = 8_871_000_001, AccountB = 8_871_000_002, AccountC = 8_871_000_003;
        private const long CharacterA = 8_871_100_001, CharacterB = 8_871_100_002, CharacterC = 8_871_100_003;
        private const long Map = 8_871_555_001;

        private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

        private static void Forget()
        {
            long[] all = { AccountA, AccountB, AccountC };
            foreach (long a in all)
            {
                Contacts.ForgetSession(a);
                foreach (long b in all) Contacts.Remove(a, b, Contacts.Contact);
            }
        }

        private static Task SetAsync(ClientPipe actor, Game.CharacterStatusStatus status, string text = "") =>
            actor.DispatchAsync(new Game.PlayerStatusUpdateRequest(new(status, text)), new GameEntryService(actor.Session, new GameEntryBackend()));

        [Fact]
        public void Ktx_is_the_lcf_and_the_character()
        {
            Assert.Equal("0a0708021203627262102a", Hex(ChatStatusHandler.BuildUpdate(42, ChatStatusHandler.Away, "brb")));
            Assert.Equal("0a020804102a", Hex(ChatStatusHandler.BuildUpdate(42, ChatStatusHandler.Private, "")));
            Assert.Empty(ChatStatusHandler.Lcf(ChatStatusHandler.Offline).Build());
        }

        [Fact]
        public async Task The_change_goes_to_the_player_and_to_who_keeps_him_as_a_friend()
        {
            Forget();
            await using var a = await ClientPipe.OpenAsync(AccountA, CharacterA, Map, "Estado-Uno");
            await using var b = await ClientPipe.OpenAsync(AccountB, CharacterB, Map, "Estado-Dos");
            await using var c = await ClientPipe.OpenAsync(AccountC, CharacterC, Map, "Estado-Tres");
            Contacts.Add(AccountB, AccountA, Contacts.Contact);

            using (SessionContext.Push(c.Session)) await SetAsync(a, Game.CharacterStatusStatus.Idle, " brb ");
            var expected = new Game.PlayerStatusUpdatedEvent(CharacterA, new(Game.CharacterStatusStatus.Idle, "brb"));
            Assert.Equal(expected, await a.NextEvent<Game.PlayerStatusUpdatedEvent>());
            Assert.Equal(expected, await b.NextEvent<Game.PlayerStatusUpdatedEvent>());
            await c.Quiet();

            Assert.Equal(ChatStatusHandler.Lcf(ChatStatusHandler.Away, "brb").Build(),
                         ChatStatusHandler.Of(CharacterA).Build());

            // Back to available: the message goes with «away».
            await SetAsync(a, Game.CharacterStatusStatus.Available);
            Assert.Equal(new Game.CharacterStatus(Game.CharacterStatusStatus.Available, ""), (await a.NextEvent<Game.PlayerStatusUpdatedEvent>()).Status);
            Assert.Equal("", a.Session.State.ChatStatusMessage);
            Forget();
        }

        [Fact]
        public async Task Offline_and_unknown_statuses_are_not_taken_and_a_long_message_is_refused()
        {
            Forget();
            await using var a = await ClientPipe.OpenAsync(AccountA, CharacterA, Map, "Estado-Uno");

            using (SessionContext.Push(a.Session))
            {
                await SetAsync(a, Game.CharacterStatusStatus.Offline);
                await SetAsync(a, Game.CharacterStatusStatus.Unknown);
                Assert.Equal(ChatStatusHandler.Available, a.Session.State.ChatStatus);

                // Neither was answered: the first frame that comes is the refusal below.

                await SetAsync(a, Game.CharacterStatusStatus.Idle, new string('x', ChatStatusHandler.MaxMessageLength + 1));
                await a.NextEvent<Game.PlayerStatusUpdateErrorEvent>();
                Assert.Equal(ChatStatusHandler.Available, a.Session.State.ChatStatus);
            }
            Forget();
        }

        [Fact]
        public async Task In_private_only_his_contacts_whisper_to_him()
        {
            Forget();
            await using var a = await ClientPipe.OpenAsync(AccountA, CharacterA, Map, "Estado-Uno");
            await using var b = await ClientPipe.OpenAsync(AccountB, CharacterB, Map, "Estado-Dos");
            await using var c = await ClientPipe.OpenAsync(AccountC, CharacterC, Map, "Estado-Tres");
            Contacts.Add(AccountA, AccountB, Contacts.Contact);

            await SetAsync(a, Game.CharacterStatusStatus.Private);
            await a.NextEvent<Game.PlayerStatusUpdatedEvent>();

            var whisper = new Game.ChatPrivateMessageRequest("hola", null, new Game.ChatPrivateMessageRequestCaseName("Estado-Uno"));
            await c.DispatchAsync(whisper);
            Assert.Equal(Game.ChatErrorReason.ReceiverNotFound, (await c.NextEvent<Game.ChatErrorEvent>()).Error);

            await b.DispatchAsync(whisper);
            var received = await a.NextEvent<Game.ChatChannelMessageEvent>();
            var sent = await b.NextEvent<Game.ChatPrivateCopyMessageEvent>();
            Assert.Equal((Game.ChatChannel.Private, CharacterB, "Estado-Dos"), (received.Channel, received.SenderCharacterId, received.SenderName));
            Assert.Equal((CharacterA, "Estado-Uno"), (sent.TargetCharacterId, sent.TargetName));
            Assert.Equal(received.Date, sent.Date);
            Assert.Null(sent.Links);
            Forget();
        }

        [Fact]
        public async Task In_solo_a_party_invitation_does_not_reach_him()
        {
            Forget();
            await using var a = await ClientPipe.OpenAsync(AccountA, CharacterA, Map, "Estado-Uno");
            await using var b = await ClientPipe.OpenAsync(AccountB, CharacterB, Map, "Estado-Dos");

            await SetAsync(a, Game.CharacterStatusStatus.Solo);
            await a.NextEvent<Game.PlayerStatusUpdatedEvent>();

            await b.DispatchAsync(new Game.PartyInvitationRequest(
                new(new Game.PlayerSearchCaseSearchByCharacterName(new("Estado-Uno"))), Game.PartyType.Classical),
                new(b.Session, new GameEntryBackend()));
            Assert.Null(Parties.Of(CharacterB));
            Assert.False(Parties.IsInParty(CharacterA));
            await a.Quiet();
            Forget();
        }
    }
}
