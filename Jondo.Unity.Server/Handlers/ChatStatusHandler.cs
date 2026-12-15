using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The chat status: available, away (with a message), idle, private or solo.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No capture changes it, so all of this is read from the client. The status is the client's
    /// enum dyg, and the wire's lcf.f1 carries it as it is: eak::usm writes the dyg it is given
    /// straight into the lcf. PartyMember::SetPlayerStatus names the values -- 1 says nothing
    /// (available), 2 ui.chat.status.away, 3 idle, 4 private, 5 solo -- and 0 is the offline the
    /// member lists already send.
    /// </para>
    /// <para>
    /// The August request carries status and any away text in kus.f2 (lcf). The answer is ktx
    /// { f1 lcf, f2 character }: fft::behc posts it to the chat as a ckm (the line
    /// ui.chat.status.statuschange) and redraws the member whose id is f2, and the guild's and
    /// the party's frames listen to the same message. So it goes to the player and to whoever has
    /// him on a list: his party, his guild and the accounts that keep him among their friends.
    /// </para>
    /// <para>
    /// What the statuses do is the game's: «private» lets only the player's friends whisper to
    /// him, and «solo» turns away party invitations. Every list that shows a connected player
    /// shows his status through <see cref="Of(long)"/>.
    /// </para>
    /// </remarks>
    public static class ChatStatusHandler
    {
        /// <summary>The client's statuses (dyg), the same numbers lcf.f1 carries.</summary>
        public const int Offline = 0, Available = 1, Away = 2, Idle = 3, Private = 4, Solo = 5;

        /// <summary>
        /// The longest «away» message kept. The client sends whatever follows the command; past
        /// this the answer is kty, the client's ui.chat.status.awaymessageerror.
        /// </summary>
        public const int MaxMessageLength = 255;

        internal static async Task SetAsync(GameSession session, PlayerStatusUpdateRequest request)
        {
            if (request.Status is not { } requested) return;
            int status = requested.Status switch
            {
                CharacterStatusStatus.Available => Available,
                CharacterStatusStatus.Idle => Away,
                CharacterStatusStatus.Afk => Idle,
                CharacterStatusStatus.Private => Private,
                CharacterStatusStatus.Solo => Solo,
                _ => Offline
            };
            if (status == Offline) return;
            string message = requested.Message.Trim();

            if (message.Length > MaxMessageLength)
            {
                await session.SendAsync(new PlayerStatusUpdateErrorEvent());
                return;
            }

            var state = session.State;
            state.ChatStatus = status;
            state.ChatStatusMessage = status == Away ? message : "";

            var update = new PlayerStatusUpdatedEvent(session.CharacterId, SocialStatusMessages.Status(state));
            await session.SendAsync(update);
            await SessionRegistry.SendToAsync(AudienceOf(session), update);

            Console.WriteLine($"[ChatStatus] {state.CharacterName} → {status}" +
                              (state.ChatStatusMessage.Length > 0 ? $" «{state.ChatStatusMessage}»" : ""));
        }

        /// <summary>ktx { f1 lcf { f1 status, f2 message }, f2 the character }.</summary>
        public static byte[] BuildUpdate(long characterId, int status, string message)
            => Pb.New().Msg(1, Lcf(status, message)).Var(2, characterId).Build();

        /// <summary>An lcf: f1 the status, f2 the «away» message; offline is the empty block.</summary>
        public static Pb Lcf(int status, string message = "")
            => Pb.New().VarIfNotZero(1, status).StrIfNotEmpty(2, message);

        /// <summary>A character's lcf as the lists show it: his status while connected, offline if not.</summary>
        public static Pb Of(long characterId) => Of(SessionRegistry.FindByCharacter(characterId)?.State);

        /// <summary>
        /// The lcf of a character a list already counts as connected: his status, or available when
        /// his session is not at hand (a list built for someone else's screen, a test).
        /// </summary>
        public static Pb Online(long characterId)
        {
            var state = SessionRegistry.FindByCharacter(characterId)?.State;
            return state == null ? Lcf(Available) : Of(state);
        }

        /// <summary>The lcf of a session's character; offline without one.</summary>
        public static Pb Of(SessionState? state)
            => state == null ? Lcf(Offline) : Lcf(state.ChatStatus, state.ChatStatusMessage);

        /// <summary>
        /// Whether a whisper from this account reaches the player: in «private» only the accounts
        /// he keeps among his contacts do.
        /// </summary>
        public static bool HearsWhisperFrom(GameSession target, long fromAccountId)
            => target.State.ChatStatus != Private || Contacts.IsContact(target.AccountId, fromAccountId);

        /// <summary>Whether the player takes party invitations: not in «solo».</summary>
        public static bool TakesInvitations(GameSession target) => target.State.ChatStatus != Solo;

        /// <summary>Who has the player on a list: his party, his guild and those who keep him as a friend.</summary>
        public static IReadOnlyList<GameSession> AudienceOf(GameSession session)
        {
            long characterId = session.State.CharacterId;
            var characters = new HashSet<long>();

            var party = Parties.Of(characterId);
            if (party != null) characters.UnionWith(Parties.MembersOf(party));

            try
            {
                var guild = GuildStore.GuildOf(characterId);
                if (guild != null) characters.UnionWith(GuildStore.Members(guild.Id).Select(m => m.CharacterId));
            }
            catch (Exception) { /* no guild table yet */ }

            var accounts = new HashSet<long>(Contacts.ListedBy(session.AccountId));
            characters.Remove(characterId);

            return SessionRegistry.InWorld()
                .Where(other => other != session
                                && (characters.Contains(other.State.CharacterId) || accounts.Contains(other.AccountId)))
                .ToList();
        }
    }
}
