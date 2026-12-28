using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class GuildDirectoryMessages
{
    internal static GuildRecruitmentInformation Profile(GuildStore.Guild guild, GuildStore.Profile? profile, string leaderName)
    {
        int id = checked((int)guild.Id);
        if (profile == null || profile.WhenMs == 0)
            return new(0, "", 1, [], SocialRecruitmentType.Manual, [1], false, "", 0, id, false, false, "", false);

        var recruitment = profile.F5 switch
        {
            1 => SocialRecruitmentType.Automatic,
            2 => SocialRecruitmentType.Manual,
            _ => SocialRecruitmentType.Blocked,
        };
        return new(profile.WhenMs, profile.Description ?? "", profile.MinLevel, GuildRankRights.Decode(profile.Tags),
            recruitment, GuildRankRights.Decode(profile.F6), false, leaderName, profile.MaxLevel, id,
            false, false, profile.Title ?? "", false);
    }

    internal static GuildInformation Entry(GuildStore.Guild guild, long leaderId, GuildRecruitmentInformation profile, int members)
    {
        var info = GuildStateMessages.Information(guild);
        return info with { SocialInformation = new(info.SocialInformation!.Emblem, new(leaderId, 0, 0, profile, members)) };
    }

    // The card reads Rank.OrderAndGfx unconditionally, even for an unknown rank.
    internal static Character CardMember(long id, string name, int level, GuildStore.Rank? rank)
    {
        var value = rank == null ? new RankInformation("", null, new(0, 0), 0) : GuildRankMessages.Information(rank);
        return new(id, new CharacterComplementCaseCharacterBasicInformation(
            new(name, level, new CharacterBasicInformationComplementCaseRank(value))));
    }

    internal static GuildSummaryEvent Summary(IReadOnlyList<GuildInformation> guilds)
        => new(guilds, guilds.Count, 0, guilds.Count);

    internal static SocialApplicationInformation? Application(GuildStore.Application application)
    {
        var character = DatabaseManager.GetCharacterById(application.CharacterId);
        if (character == null) return null;
        var session = SessionRegistry.FindByCharacter(application.CharacterId);
        return new(application.WhenMs, application.Message, new(character.Breed, SocialStatusMessages.Gender(character.Sex),
            character.AccountId, character.Name, "", application.CharacterId, character.Name,
            SocialStatusMessages.Status(session?.State, session != null), character.Level));
    }
}
