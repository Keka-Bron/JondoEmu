using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using ChatChannel = Jondo.Unity.Protocol.Game.ChatChannel;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The chat: its channels, the whispers and the items linked in a line; smileys, away and who-is.</summary>
internal sealed partial class Dofus2Social
{
    private const int General = 0, Team = 1, Guild = 2, Alignment = 3, Party = Dofus2Parties.PartyChannel, Sales = 5, Seek = 6, Novices = 7, Staff = 8,
        Whisper = 9, Arena = 13;

    private const int LongestLine = 512;

    /// <summary>Incarnam: the novices' channel is heard there only, and friends can be joined there.</summary>
    private const int NovicesSuperArea = 3;

    /// <summary>The channels ChatChannels.d2o lets objects be linked on.</summary>
    private static readonly HashSet<int> WithObjects = [Team, Guild, Party, Sales, Staff, Whisper, Arena];

    /// <summary>
    /// The line everybody on a channel gets, with the objects of the speaker's bag it links; null when there is
    /// nothing to say.
    /// </summary>
    internal static ChatServerMessage? LineOf(Dofus2Player speaker, uint channel, string content, List<ObjectItem>? linked)
    {
        var text = Dofus2Speech.Spoken(speaker, content.Trim());
        if (text.Length == 0) return null;
        var line = linked is { Count: > 0 } ? new ChatServerWithObjectMessage { Objects = Shown(speaker, linked) } : new ChatServerMessage();
        line.Channel = channel;
        line.Content = text.Length > LongestLine ? text[..LongestLine] : text;
        line.Timestamp = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        line.Fingerprint = "";
        line.SenderId = speaker.ActorId;
        line.SenderName = speaker.Character.Name;
        line.SenderAccountId = (int)speaker.Connection.AccountId;
        return line;
    }

    /// <summary>
    /// The linked objects as the server knows them. One that is not in the bag is shown without effects, so that
    /// nobody can boast of an item he made up; the client needs as many objects as the text has places for.
    /// </summary>
    private static List<ObjectItem> Shown(Dofus2Player speaker, List<ObjectItem> linked)
    {
        var bag = speaker.Inventory.ToList();
        return linked.Select(o => bag.FirstOrDefault(i => i.Uid == o.ObjectUID && i.Gid == o.ObjectGID)?.ToObjectItem()
                                  ?? new ObjectItem { Position = Dofus2Items.Bag, ObjectGID = o.ObjectGID, ObjectUID = 0, Quantity = 1 }).ToList();
    }

    /// <summary>A line on a channel, in or out of a fight: who hears it depends on the channel.</summary>
    internal static async Task SayAsync(Dofus2Player player, ChatClientMultiMessage chat)
    {
        int channel = (int)chat.Channel;
        var linked = (chat as ChatClientMultiWithObjectMessage)?.Objects;
        if (LineOf(player, chat.Channel, chat.Content, linked) is not { } line) return;
        if (await SilencedAsync(player, channel)) return;
        if (linked is { Count: > 0 } && !WithObjects.Contains(channel))
        {
            await InformAsync(player, Notice, NotOnThisChannel);
            return;
        }
        var fight = player.Fight is { } current ? await current.ListenersAsync() : [];
        int side = Dofus2Alignment.SideOf(player);
        int area = Dofus2Interactives.AreaOf(player.MapId);
        IEnumerable<Dofus2Player>? hear = null;
        uint refusal = ChatErrorEnum.CHAT_ERROR_UNKNOWN;
        switch (channel)
        {
            case General when player.Fight is null:
                await Dofus2World.BroadcastAsync(player.MapId, line);
                return;
            case General:
                hear = fight.Select(f => f.Player);
                break;
            case Team:
                hear = player.Fight is null ? null : TeamOf(player, fight);
                refusal = ChatErrorEnum.CHAT_ERROR_NO_TEAM;
                break;
            case Guild:
                hear = Dofus2GuildStore.GuildOf(player.Character.Id) is { } guild ? Dofus2Guilds.OnlineMembers(guild.Id) : null;
                refusal = ChatErrorEnum.CHAT_ERROR_NO_GUILD;
                break;
            case Alignment:
                hear = side == 0 ? null : Everybody.Where(p => Dofus2Alignment.SideOf(p) == side);
                refusal = ChatErrorEnum.CHAT_ERROR_ALIGN;
                break;
            case Party:
                var members = Dofus2Parties.MembersOf(player);
                hear = members.Count > 1 ? members : null;
                refusal = ChatErrorEnum.CHAT_ERROR_NO_PARTY;
                break;
            case Sales or Seek:
                int wait = ChatChannels.WaitLeft(player.Character.Id, (ChatChannel)channel, RoleOf(player), DateTime.UtcNow);
                if (wait > 0)
                {
                    await InformAsync(player, Notice, WaitBeforeWriting, wait.ToString());
                    return;
                }
                hear = channel == Seek ? Everybody : Everybody.Where(p => Dofus2Interactives.AreaOf(p.MapId) == area);
                break;
            case Novices when !AmongNovices(player):
                await InformAsync(player, Notice, NovicesOnly);
                return;
            case Novices:
                hear = Everybody.Where(AmongNovices);
                break;
            case Staff:
                hear = IsStaff(player) ? Everybody.Where(IsStaff) : null;
                break;
            case Arena:
                hear = player.Fight is { IsArena: true } ? TeamOf(player, fight) : null;
                refusal = ChatErrorEnum.CHAT_ERROR_NO_PARTY_ARENA;
                break;
        }
        if (hear is null) await player.Connection.SendAsync(new ChatErrorMessage { Reason = refusal });
        else await Task.WhenAll(hear.ToList().Select(p => p.Connection.SendAsync(line)));
    }

    private static IEnumerable<Dofus2Player> TeamOf(Dofus2Player player, List<(Dofus2Player Player, int Team)> fight)
    {
        int team = fight.FirstOrDefault(f => f.Player == player).Team;
        return fight.Where(f => f.Team == team).Select(f => f.Player);
    }

    private static IEnumerable<Dofus2Player> Everybody => Dofus2World.Online.Where(p => Of(p).Entered);

    private static int RoleOf(Dofus2Player player) => DatabaseManager.GetAccountRole(player.Connection.AccountId);

    private static bool IsStaff(Dofus2Player player) => Roles.AlMenos(RoleOf(player), Roles.Moderador);

    private static bool AmongNovices(Dofus2Player player) =>
        _superAreas.GetValueOrDefault(Dofus2Interactives.AreaOf(player.MapId), -1) == NovicesSuperArea;

    /// <summary>Whether a sanction keeps the character from speaking there; it is told why.</summary>
    private static async Task<bool> SilencedAsync(Dofus2Player player, int channel)
    {
        long me = player.Character.Id;
        var language = Dofus2Commands.LanguageOf(player);
        if (Dofus2StaffDesk.Mutes.IsMuted(me)) await TellAsync(player, CommandTexts.Get(language, "sanction.muted_now", (object)Dofus2StaffDesk.Mutes.MinutesLeft(me)));
        else if (channel != Whisper && !Jail.MaySpeakOn(me, channel)) await TellAsync(player, CommandTexts.Get(language, "jail.channel"));
        else return false;
        return true;
    }

    private static async Task WhisperAsync(Dofus2Player player, ChatClientPrivateMessage whisper)
    {
        var linked = (whisper as ChatClientPrivateWithObjectMessage)?.Objects;
        if (LineOf(player, Whisper, whisper.Content, linked) is not { } line) return;
        if (await SilencedAsync(player, Whisper)) return;
        long mine = player.Connection.AccountId;
        var name = whisper.Receiver.Trim();
        var receiver = name.StartsWith('*') ? Playing(AccountOf(name)) : Dofus2World.Named(name) ?? Playing(DatabaseManager.AccountIdOfNickname(name));
        if (receiver == player)
        {
            await player.Connection.SendAsync(new ChatErrorMessage { Reason = ChatErrorEnum.CHAT_ERROR_INTERIOR_MONOLOGUE });
            return;
        }
        // Somebody who ignores the sender, or hides from him, is not given away: he is just not there.
        if (receiver is null || !Of(receiver).Entered || Friends.Shuts(receiver.Connection.AccountId, mine) || !Visible(receiver, mine))
        {
            await player.Connection.SendAsync(new ChatErrorMessage { Reason = ChatErrorEnum.CHAT_ERROR_RECEIVER_NOT_FOUND });
            return;
        }
        if (Of(receiver).Away)
        {
            await InformAsync(player, Error, WasAway, receiver.Character.Name);
            return;
        }
        await receiver.Connection.SendAsync(line);
        var copy = line is ChatServerWithObjectMessage shown ? new ChatServerCopyWithObjectMessage { Objects = shown.Objects } : new ChatServerCopyMessage();
        copy.Channel = line.Channel;
        copy.Content = line.Content;
        copy.Timestamp = line.Timestamp;
        copy.Fingerprint = "";
        copy.ReceiverId = (uint)receiver.ActorId;
        copy.ReceiverName = receiver.Character.Name;
        await player.Connection.SendAsync(copy);
        // An answer cannot reach whoever writes while away.
        if (Of(player).Away) await InformAsync(player, Notice, YouAreAway);
    }

    private static async Task SmileAsync(Dofus2Player player, uint smiley)
    {
        if (!_smileys.Contains((int)smiley)) return;
        var shown = new ChatSmileyMessage { EntityId = player.ActorId, SmileyId = smiley, AccountId = (uint)player.Connection.AccountId };
        if (player.Fight is not { } fight) await Dofus2World.BroadcastAsync(player.MapId, shown);
        else await Task.WhenAll((await fight.ListenersAsync()).Select(f => f.Player.Connection.SendAsync(shown)));
    }

    /// <summary>The mood shown beside the name in the friends' lists; -1 takes it off.</summary>
    private static async Task SetMoodAsync(Dofus2Player player, int smiley)
    {
        bool known = smiley == -1 || _smileys.Contains(smiley);
        if (known) Of(player).Mood = smiley;
        await player.Connection.SendAsync(new MoodSmileyResultMessage { ResultCode = known ? 0u : 1u, SmileyId = smiley });
        if (known) await RefreshListsAsync(player.Connection.AccountId);
    }

    /// <summary>The console's /away and /invisible, which only ask for the other state.</summary>
    internal static Task ToggleAwayAsync(Dofus2Player player, bool invisible) =>
        SetAwayAsync(player, !(invisible ? Of(player).Invisible : Of(player).Away), invisible);

    /// <summary>The two modes of the status button; <paramref name="invisible"/> says which one is switched.</summary>
    private static async Task SetAwayAsync(Dofus2Player player, bool enable, bool invisible)
    {
        var presence = Of(player);
        if (!invisible)
        {
            presence.Away = enable;
            await InformAsync(player, Notice, enable ? AwayOn : AwayOff);
            return;
        }
        bool changes = presence.Invisible != enable;
        presence.Invisible = enable;
        await InformAsync(player, Notice, enable ? InvisibleOn : InvisibleOff);
        if (changes) await RefreshListsAsync(player.Connection.AccountId);
    }

    private static BasicWhoIsMessage CardOf(Dofus2Player player, bool self) => new()
    {
        Self = self,
        Position = RoleOf(player) switch
        {
            >= Roles.Administrador => GameHierarchyEnum.ADMIN,
            Roles.GameMaster => GameHierarchyEnum.GAMEMASTER,
            Roles.GameMasterPadawan => GameHierarchyEnum.GAMEMASTER_PADAWAN,
            Roles.Moderador => GameHierarchyEnum.MODERATOR,
            _ => GameHierarchyEnum.PLAYER,
        },
        AccountNickname = player.Connection.AccountNickname,
        CharacterName = player.Character.Name,
        AreaId = Dofus2Interactives.AreaOf(player.MapId),
    };

    private static Task WhoIsAsync(Dofus2Player player, string search)
    {
        var found = Dofus2World.Named(search) ?? Playing(AccountOf(search));
        return player.Connection.SendAsync(found is not null && Of(found).Entered && Visible(found, player.Connection.AccountId)
            ? CardOf(found, self: found == player)
            : new BasicWhoIsNoMatchMessage { Search = search });
    }

    private static async Task NumericWhoIsAsync(Dofus2Player player, uint playerId)
    {
        long account = Dofus2Roster.AccountOf(Dofus2Ids.CharacterOf(playerId));
        if (account > 0) await player.Connection.SendAsync(new NumericWhoIsMessage { PlayerId = playerId, AccountId = (uint)account });
    }
}
