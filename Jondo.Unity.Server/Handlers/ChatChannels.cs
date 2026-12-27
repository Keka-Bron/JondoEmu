using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Channel chat policy and delivery. The speaker gets one echo before fan-out to the channel's audience.
    /// </summary>
    public static class ChatChannels
    {
        /// <summary>
        /// One line on trade or recruitment every two minutes, as on Dofus Retro's: the official
        /// one varies -- players quote «Podrás enviar un nuevo mensaje dentro de 334 segundos» --
        /// and is the client's information 115 when one writes too soon.
        /// </summary>
        public static readonly TimeSpan RestrictedDelay = TimeSpan.FromMinutes(2);

        /// <summary>The channels held to <see cref="RestrictedDelay"/>.</summary>
        private static bool IsRestricted(ChatChannel channel) => channel is ChatChannel.Trade or ChatChannel.Recruitment;

        private static readonly ConcurrentDictionary<(long Character, ChatChannel Channel), DateTime> _lastSaid = new();

        /// <summary>
        /// The seconds he has still to wait before saying something on this channel, rounded up; zero
        /// when he may, and then the line counts from <paramref name="now"/>. The staff, from
        /// moderator up, are not held.
        /// </summary>
        public static int WaitLeft(long characterId, ChatChannel channel, int role, DateTime now)
        {
            if (!IsRestricted(channel) || Roles.AlMenos(role, Roles.Moderador)) return 0;
            var key = (characterId, channel);
            if (_lastSaid.TryGetValue(key, out var last) && now - last < RestrictedDelay)
                return (int)Math.Ceiling((RestrictedDelay - (now - last)).TotalSeconds);
            _lastSaid[key] = now;
            return 0;
        }

        internal static async Task HandleAsync(GameSession speaker, ChatChannelMessageRequest request)
        {
            var (text, channel, links) = request;
            if (string.IsNullOrWhiteSpace(text) || !Enum.IsDefined(channel) ||
                await Managers.OsatopiaDeck.Command(speaker, text) ||
                await CommandHandler.TryHandleAsync(speaker, text)) return;

            long me = speaker.CharacterId;
            var state = speaker.State;
            bool muted = Sanctions.IsMuted(me);
            if (muted || !Jail.MaySpeakOn(me, (int)channel))
            {
                string notice = muted ? CommandTexts.Get(state.Language, "sanction.muted_now", Sanctions.MinutesLeft(me))
                                      : CommandTexts.Get(state.Language, "jail.channel");
                await speaker.SendAsync(InfoMessages.Notice(notice));
                return;
            }
            int wait = IsRestricted(channel) ? WaitLeft(me, channel, DatabaseManager.GetAccountRole(speaker.AccountId), DateTime.UtcNow) : 0;
            if (wait > 0)
            {
                await speaker.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage,
                    InfoMessages.ChannelRestricted, [wait.ToString(CultureInfo.InvariantCulture)]));
                return;
            }

            var line = new ChatChannelMessageEvent(null, "", DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
                state.CharacterName ?? "", me, speaker.AccountId, text, channel, false, ChatLinkResolver.Resolve(text, speaker.MapId, links));
            await speaker.SendAsync(line);
            int heard = await SessionRegistry.SendToAsync(Audience(speaker, channel), line);
            Console.WriteLine($"[Chat] channel {channel}: {text}" + (heard > 0 ? $"   (heard by {heard} more)" : ""));
        }

        private static GameSession[] Audience(GameSession speaker, ChatChannel channel)
        {
            long me = speaker.CharacterId;
            GameSession[] Members(IEnumerable<long> ids) => ids.Where(id => id != me).Distinct()
                .Select(SessionRegistry.FindByCharacter).OfType<GameSession>().ToArray();
            switch (channel)
            {
                case ChatChannel.General:
                    // The map's, not the server's.
                    return speaker.Map.Recipients(speaker.Id, speaker.State.FightId)
                        .Where(target => !Contacts.Shuts(target.AccountId, speaker.AccountId)).ToArray();
                case ChatChannel.Guild:
                    return GuildStore.GuildOf(me) is { } guild ? Members(GuildStore.Members(guild.Id).Select(m => m.CharacterId)) : [];
                case ChatChannel.Alliance:
                    return AllianceStore.AllianceOf(me) is { } alliance ? Members(AllianceStore.Members(alliance.Id).Select(m => m.CharacterId)) : [];
                case ChatChannel.Trade:
                case ChatChannel.Recruitment:
                case ChatChannel.Community:
                    // The whole server's.
                    return SessionRegistry.InWorld().Where(s => s.CharacterId != me).ToArray();
                case ChatChannel.Group:
                {
                    var party = Parties.Of(me);
                    return party == null ? [] : Members(Parties.MembersOf(party));
                }
                case ChatChannel.Team:
                {
                    // His side of the fight he is in.
                    var fight = FightHandler.FightOf(me);
                    if (fight == null) return [];
                    var side = fight.Azul.Any(f => f.Id == me) ? fight.Azul : fight.Rojo;
                    return Members(side.Where(f => !f.IsMonster).Select(f => f.Id));
                }
                default:
                    return [];
            }
        }

    }
}
