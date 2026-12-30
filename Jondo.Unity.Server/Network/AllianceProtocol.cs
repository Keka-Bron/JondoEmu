using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

public static class AllianceProtocol
{
    public const int BannerEmote = 98;
    public const int NotAggressable = 0;
    public const int AvaAggressable = 3;
    public const int AvaNotAggressable = 4;
    public const int AvaPrequalified = 6;

    public static int AggressableStatus(long characterId)
    {
        if (!AllianceStore.TakesPartInAva(characterId)) return NotAggressable;
        return Handlers.ConquestHandler.FightsInAWar(characterId) ? AvaAggressable : AvaNotAggressable;
    }

    internal static AllianceRecruitmentInformation RecruitmentInformation(AllianceStore.Alliance alliance,
        AllianceStore.Profile profile, string leaderName)
        => new(leaderName, (SocialRecruitmentType)profile.Recruitment, profile.MinLevel, profile.Description,
            profile.Tags.ToArray(), false, false, profile.Title, profile.WhenMs, true, alliance.Uuid, profile.Languages.ToArray());

    internal static AllianceInformation CardInformation(AllianceStore.Alliance alliance, AllianceStore.Profile profile,
        string leaderName, int members, int territories, int collectors)
        => MapActorMessages.Alliance(alliance) with
        {
            CardInformation = new(RecruitmentInformation(alliance, profile, leaderName), alliance.CreatedUtcS,
                territories, members, collectors),
        };

    internal readonly record struct MemberRow(AllianceStore.Member Member, string Name, int Level, long AccountId,
        int Breed, int Sex, bool Online, int Role = KothRoles.None);

    // The directory reads the order/icon block unconditionally, even when the rank has gone.
    internal static Character CardMember(MemberRow row, AllianceStore.Rank rank)
        => CharacterOf(row, new CharacterBasicInformationComplementCaseRank(rank == null
            ? new RankInformation("", null, new(0, 0), 0) : AllianceRankMessages.Information(rank)));

    internal static AllianceMemberInformation MemberInformation(MemberRow row)
    {
        var social = new SocialMember(0, row.Member.Rank,
            row.Online ? CharacterState.InRolePlay : CharacterState.NotConnected, row.AccountId, row.Breed,
            null, SocialStatusMessages.Status(null, row.Online), SocialStatusMessages.Gender(row.Sex), row.Member.JoinedUtcMs);
        return new(row.Role, CharacterOf(row, new CharacterBasicInformationComplementCaseSocialMember(social)));
    }

    private static Character CharacterOf(MemberRow row, CharacterBasicInformationComplementCase details)
        => new(row.Member.CharacterId, new CharacterComplementCaseCharacterBasicInformation(new(row.Name, row.Level, details)));

    internal static AllianceMemberUpdateEvent MemberUpdate(MemberRow row) => new(MemberInformation(row));

    internal readonly record struct ApplicationRow(AllianceStore.Application Application, string Name, int Level,
        long AccountId, int Breed, int Sex, bool Online);

    internal static SocialApplicationInformation ApplicationInformation(ApplicationRow row, string nickname, string tag)
        => new(row.Application.WhenMs, row.Application.Message ?? "", new(row.Breed,
            SocialStatusMessages.Gender(row.Sex), row.AccountId, row.Name, tag, row.Application.CharacterId,
            nickname, SocialStatusMessages.Status(null, row.Online), row.Level));

    // Shared by the legacy conquest, prism and collector writers.
    public static Pb Block(AllianceStore.Alliance alliance)
        => Pb.New().Msg(2, Pb.New()
                .VarIfNotZero(1, alliance.EmblemSymbol)
                .VarIfNotZero(2, alliance.EmblemSymbolColor)
                .VarIfNotZero(3, alliance.EmblemBackground)
                .VarIfNotZero(4, alliance.EmblemBackgroundShape)
                .VarIfNotZero(5, alliance.EmblemSymbolRgb))
            .Str(3, alliance.Name).Str(4, alliance.Uuid).Str(5, alliance.Tag);

    public static Pb StatusOf(long characterId, int status, int role)
        => Pb.New().Var(1, role).VarIfNotZero(2, status).Var(3, characterId);

    // AllianceAvaUi.UpdateKothStatus reads the end of prequalification in milliseconds, not a character ID.
    public static byte[] BuildAggressableStatus(int status, int role = -1, long probationEndMs = 0)
    {
        var hon = Pb.New().VarIfNotZero(1, probationEndMs);
        if (status == AvaAggressable && role != -1) hon.Var(4, role);
        return hon.VarIfNotZero(5, status).Build();
    }
}
