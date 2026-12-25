using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The members of a guild and the tabs of its window: inviting, ranks and rights, leaving, what the guild buys.</summary>
internal sealed partial class Dofus2Guilds
{
    // ----- invitations ----------------------------------------------------------------------------------------

    private const uint Sent = 1, Refused = 2, Accepted = 3;

    /// <summary>Who is asked to join, and by whom.</summary>
    private static readonly ConcurrentDictionary<Dofus2Player, Dofus2Player> Invitations = new();

    private static bool Asks(Dofus2Player player) => Invitations.ContainsKey(player) || Invitations.Values.Contains(player);

    private static async Task InviteAsync(Dofus2Player host, Dofus2Player? guest)
    {
        var guild = Dofus2GuildStore.GuildOf(host.Character.Id);
        if (guild is null) { await SayAsync(host, 1, 135); return; }
        if (!Dofus2GuildStore.Member(host.Character.Id)!.May(Dofus2GuildRules.Invite)) { await SayAsync(host, 1, 207); return; }
        if (guest is null) { await SayAsync(host, 1, 208); return; }
        if (Dofus2GuildStore.GuildOf(guest.Character.Id) is not null) { await SayAsync(host, 1, 206); return; }
        if (IsFull(guild)) { await SayAsync(host, 1, 55, $"{Dofus2GuildRules.MaxMembers(guild.Level)}"); return; }
        if (Asks(host) || Asks(guest) || IsBusy(guest) || !Invitations.TryAdd(guest, host)) { await SayAsync(host, 1, 209); return; }
        await host.Connection.SendAsync(new GuildInvitationStateRecruterMessage { RecrutedName = guest.Character.Name, InvitationState = Sent });
        await guest.Connection.SendAsync(
            new GuildInvitationStateRecrutedMessage { InvitationState = Sent },
            new GuildInvitedMessage { RecruterId = (uint)host.ActorId, RecruterName = host.Character.Name, GuildInfo = guild.Basic });
    }

    private static bool IsFull(Dofus2Guild guild) => Dofus2GuildStore.Members(guild.Id).Count >= Dofus2GuildRules.MaxMembers(guild.Level);

    /// <summary>The guest's yes or no, or the host's "cancel" (the same message, with a no).</summary>
    private static async Task AnswerAsync(Dofus2Player player, bool accept)
    {
        var guest = Invitations.ContainsKey(player) ? player : Invitations.FirstOrDefault(i => i.Value == player).Key;
        if (guest is null || !Invitations.TryRemove(guest, out var host)) return;
        var guild = Dofus2GuildStore.GuildOf(host.Character.Id);
        Dofus2GuildMember? member = null;
        if (accept && player == guest && guild is not null)
        {
            int most = Dofus2GuildRules.MaxMembers(guild.Level);
            member = Dofus2GuildStore.Join(guild.Id, guest.Character.Id, Dofus2GuildRules.NoviceRank, 0, most);
            if (member is null && IsFull(guild)) await SayAsync(host, 1, 55, $"{most}");
        }
        uint state = member is null ? Refused : Accepted;
        await host.Connection.SendAsync(new GuildInvitationStateRecruterMessage { RecrutedName = guest.Character.Name, InvitationState = state });
        await guest.Connection.SendAsync(new GuildInvitationStateRecrutedMessage { InvitationState = state });
        if (member is null) return;
        await guest.Connection.SendAsync(new GuildJoinedMessage { GuildInfo = guild!.Informations, MemberRights = member.Rights, Enabled = true },
            new GuildMemberWarnOnConnectionStateMessage { Enable = member.Warned });
        await ToGuildAsync(guild.Id, MembersOf(guild.Id));
        await Dofus2World.ShowAgainAsync(guest);
    }

    private static Task ForgetInvitationsAsync(Dofus2Player player) => Asks(player) ? AnswerAsync(player, false) : Task.CompletedTask;

    // ----- the window's tabs ----------------------------------------------------------------------------------

    private const uint General = 1, MembersTab = 2, Boosts = 3, Paddocks = 4, Houses = 5, Collectors = 6;

    private static Task InformAsync(Dofus2Player player, uint type)
    {
        if (Dofus2GuildStore.GuildOf(player.Character.Id) is not { } guild) return SayAsync(player, 1, 205);
        NetworkMessage? answer = type switch
        {
            General => GeneralOf(guild),
            MembersTab => MembersOf(guild.Id),
            Boosts => BoostsOf(guild),
            Collectors => CollectorsListOf(guild),
            // 7 says that the collectors' tab was closed; the news of them goes to every member anyway.
            _ => null,
        };
        return answer is null ? Task.CompletedTask : player.Connection.SendAsync(answer);
    }

    /// <summary>A guild may have one paddock for each ten levels.</summary>
    public const int LevelsPerPaddock = 10;

    internal static GuildInformationsGeneralMessage GeneralOf(Dofus2Guild guild) => new()
    {
        Enabled = true, AbandonnedPaddock = false, Level = (uint)guild.Level, Experience = guild.Experience,
        ExpLevelFloor = Dofus2GuildRules.Floor(guild.Level), ExpNextLevelFloor = Dofus2GuildRules.NextFloor(guild.Level),
    };

    internal static GuildInformationsMembersMessage MembersOf(long guildId) =>
        new() { Members = Dofus2GuildStore.Members(guildId).Select(Card).OfType<GuildMember>().ToList() };

    private static GuildMember? Card(Dofus2GuildMember member)
    {
        var online = Dofus2World.Online.FirstOrDefault(p => p.Character.Id == member.CharacterId);
        var character = online?.Character ?? DatabaseManager.GetCharacterById(member.CharacterId);
        return character is null ? null : new GuildMember
        {
            Id = (uint)Dofus2Ids.Of(member.CharacterId), Name = character.Name, Level = (uint)Math.Max(1, character.Level),
            Breed = character.Breed, Sex = character.Sex == 1, Rank = (uint)member.Rank, Rights = member.Rights,
            GivenExperience = member.GivenExperience, ExperienceGivenPercent = (uint)member.ExperiencePercent,
            Connected = online is null ? 0u : 1u, AlignmentSide = Alignments.CriterionSide(member.CharacterId),
            HoursSinceLastConnection = online is not null ? 0 : (uint)Math.Max(0, (DateTime.UtcNow - member.LastSeen).TotalHours),
            MoodSmileyId = -1,
        };
    }

    internal static GuildInfosUpgradeMessage BoostsOf(Dofus2Guild guild) => new()
    {
        MaxTaxCollectorsCount = (uint)guild.MaxCollectors, TaxCollectorsCount = (uint)Dofus2GuildStore.CollectorsOf(guild.Id).Count,
        TaxCollectorLifePoints = (uint)Dofus2GuildRules.CollectorLife(guild.Level), TaxCollectorDamagesBonuses = (uint)guild.Level,
        TaxCollectorPods = (uint)guild.Pods, TaxCollectorProspecting = (uint)guild.Prospecting, TaxCollectorWisdom = (uint)guild.Wisdom,
        BoostPoints = (uint)guild.BoostPoints,
        SpellId = [.. CollectorSpells.Select(s => (uint)s)], SpellLevel = [.. CollectorSpells.Select(s => (uint)guild.Spells.GetValueOrDefault(s))],
    };

    private static IEnumerable<int> CollectorSpells =>
        Enumerable.Range(Dofus2GuildRules.FirstSpell, Dofus2GuildRules.LastSpell - Dofus2GuildRules.FirstSpell + 1);

    private static async Task UpgradeAsync(Dofus2Player player, Func<Dofus2Guild, bool> spend)
    {
        if (Dofus2GuildStore.GuildOf(player.Character.Id) is not { } guild) { await SayAsync(player, 1, 135); return; }
        if (!Dofus2GuildStore.Member(player.Character.Id)!.May(Dofus2GuildRules.ManageBoosts)) { await SayAsync(player, 1, 216); return; }
        bool spent;
        lock (guild) spent = spend(guild);
        if (spent)
        {
            Dofus2GuildStore.Save(guild);
            await ToGuildAsync(guild.Id, BoostsOf(guild));
        }
        else await player.Connection.SendAsync(BoostsOf(guild));
    }

    // ----- the members ----------------------------------------------------------------------------------------

    private static async Task SetWarnedAsync(Dofus2Player player, bool warned)
    {
        if (Dofus2GuildStore.Member(player.Character.Id) is not { } member) return;
        member.Warned = warned;
        Dofus2GuildStore.Save(member);
        await player.Connection.SendAsync(new GuildMemberWarnOnConnectionStateMessage { Enable = warned });
    }

    private static async Task ChangeAsync(Dofus2Player player, GuildChangeMemberParametersMessage change)
    {
        if (Dofus2GuildStore.Member(player.Character.Id) is not { } asker) { await SayAsync(player, 1, 135); return; }
        if (Dofus2GuildStore.Member(Dofus2Ids.CharacterOf(change.MemberId)) is not { } target || target.GuildId != asker.GuildId)
        {
            await SayAsync(player, 1, 210);
            return;
        }
        var (rank, rights, percent, handOver) = Dofus2GuildRules.Change(asker, target, (int)change.Rank, change.Rights, (int)change.ExperienceGivenPercent);
        bool asked = change.Rank != target.Rank || change.Rights != target.Rights || change.ExperienceGivenPercent != target.ExperiencePercent;
        bool changed = rank != target.Rank || rights != target.Rights || percent != target.ExperiencePercent;
        if (asked && !changed) { await SayAsync(player, 1, 101); return; }
        (target.Rank, target.Rights, target.ExperiencePercent) = (rank, rights, percent);
        Dofus2GuildStore.Save(target);
        if (handOver)
        {
            // The old leader stays as second in command, with every right but the leader's.
            asker.Rank = Dofus2GuildRules.SecondRank;
            asker.Rights = Dofus2GuildRules.AllButBoss;
            Dofus2GuildStore.Save(asker);
        }
        await ShowMemberAsync(target);
        if (!handOver) return;
        await ShowMemberAsync(asker);
        await SayLeaderAsync(asker.GuildId, target.CharacterId, player.Character.Name);
    }

    private static Task ShowMemberAsync(Dofus2GuildMember member) => Card(member) is { } card
        ? ToGuildAsync(member.GuildId, new GuildInformationsMemberUpdateMessage { Member = card }) : Task.CompletedTask;

    private static Task SayLeaderAsync(long guildId, long leader, string former) =>
        ToGuildAsync(guildId, Line(1, 199, NameOf(leader), former, Dofus2GuildStore.Guild(guildId)?.Name ?? ""));

    private static string NameOf(long characterId) => DatabaseManager.GetCharacterById(characterId)?.Name ?? "";

    private static async Task KickAsync(Dofus2Player player, long kickedId)
    {
        if (Dofus2GuildStore.Member(player.Character.Id) is not { } asker) { await SayAsync(player, 1, 135); return; }
        if (Dofus2GuildStore.Member(kickedId) is not { } kicked || kicked.GuildId != asker.GuildId) { await SayAsync(player, 1, 210); return; }
        bool self = kicked.CharacterId == asker.CharacterId;
        // The leader goes only when nobody else is left: before, it has to hand the guild over.
        bool leads = kicked.Rank == Dofus2GuildRules.LeaderRank && Dofus2GuildStore.Members(kicked.GuildId).Count > 1;
        if (leads || !self && !asker.May(Dofus2GuildRules.Ban)) { await SayAsync(player, 1, 101); return; }
        string name = NameOf(kickedId);
        await RemoveMemberAsync(kicked, kicked: !self);
        await (self ? SayAsync(player, 0, 176) : SayAsync(player, 0, 177, name));
    }

    private static async Task RemoveMemberAsync(Dofus2GuildMember member, bool kicked)
    {
        string name = NameOf(member.CharacterId);
        var collectors = Dofus2GuildStore.CollectorsOf(member.GuildId);
        var online = Dofus2World.Online.FirstOrDefault(p => p.Character.Id == member.CharacterId);
        if (online is not null)
        {
            await ForgetDefencesAsync(online);
            await EndCollectingAsync(online);
        }
        var heir = Dofus2GuildStore.Leave(member.CharacterId);
        await ToGuildAsync(member.GuildId, new GuildMemberLeavingMessage { Kicked = kicked, MemberId = Dofus2Ids.Of(member.CharacterId) });
        if (heir is not null)
        {
            await ShowMemberAsync(heir);
            await SayLeaderAsync(member.GuildId, heir.CharacterId, name);
        }
        if (online is not null)
        {
            await online.Connection.SendAsync(new GuildLeftMessage());
            await Dofus2World.ShowAgainAsync(online);
        }
        // The last member out takes the guild's collectors away.
        if (Dofus2GuildStore.Guild(member.GuildId) is null)
            foreach (var collector in collectors)
                await Dofus2World.BroadcastAsync(collector.MapId, new GameContextRemoveElementMessage { Id = ActorIdOf(collector) });
    }

    // ----- the experience given -------------------------------------------------------------------------------

    /// <summary>
    /// Takes the member's share out of what a fight gave it and hands it to the guild. Returns what the character
    /// keeps and what the guild gets.
    /// </summary>
    public static async Task<(long Kept, long Given)> ShareAsync(Dofus2Player player, long experience)
    {
        if (experience <= 0 || Dofus2GuildStore.Member(player.Character.Id) is not { ExperiencePercent: > 0 } member
            || Dofus2GuildStore.Guild(member.GuildId) is not { } guild) return (experience, 0);
        long share = experience * member.ExperiencePercent / 100;
        long given = Dofus2GuildRules.Reaches(share, player.Level, guild.Level);
        member.GivenExperience += given;
        Dofus2GuildStore.Save(member);
        await GainAsync(guild, given);
        return (experience - share, given);
    }

    internal static async Task GainAsync(Dofus2Guild guild, long experience)
    {
        int gained;
        lock (guild) gained = Dofus2GuildRules.Gain(guild, experience);
        Dofus2GuildStore.Save(guild);
        if (gained > 0)
            await ToGuildAsync(guild.Id, new GuildLevelUpMessage { NewLevel = (uint)guild.Level }, Line(0, 208, $"{guild.Level}"), GeneralOf(guild), BoostsOf(guild));
    }
}
