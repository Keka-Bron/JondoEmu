using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("alliances")]
public sealed class AllianceRequestTests : IDisposable
{
    private const long Leader = 9_975_201_001, Member = Leader + 1, Account = Leader + 2;
    private readonly string file = Path.Combine(Path.GetTempPath(), $"alliance-requests-{Guid.NewGuid():N}.db");

    public AllianceRequestTests()
    {
        AllianceStore.ConnectionStringOverride = PrismStore.ConnectionStringOverride =
            TaxCollectorStore.ConnectionStringOverride = $"Data Source={file}";
    }

    public void Dispose()
    {
        AllianceStore.ConnectionStringOverride = PrismStore.ConnectionStringOverride = TaxCollectorStore.ConnectionStringOverride = null;
        TestDatabases.ReleasePool(file);
        File.Delete(file);
    }

    private static AllianceStore.Alliance Create(long leader = Leader)
        => AllianceStore.Create(leader, "Night Owls", "OWL", 101, 202, 0x123456, 0, 0xabcdef);

    private static long Character() => DatabaseManager.CreateCharacter(Account, 1, "Owl-Scout", 4, 0, 1,
        [-1, -1, -1, -1, -1], 191105026, 200, 0, 0, []);

    [Fact]
    public async Task Applicants_retrieve_their_own_text_and_only_managers_get_list_changes()
    {
        var alliance = Create();
        AllianceStore.Join(Member, alliance.Id);
        long who = Character();
        Assert.True(who > 0);
        try
        {
            await using var manager = await ClientPipe.OpenAsync(Leader, Leader, 1);
            await using var other = await ClientPipe.OpenAsync(Member, Member, 2);
            await using var applicant = await ClientPipe.OpenAsync(Account, who, 3);
            applicant.Session.State.CharacterLevel = 200;
            await applicant.DispatchAsync(new AllianceApplicationRequest());
            await applicant.NextEvent<AllianceApplicationNoInformationEvent>();
            await other.DispatchAsync(new AllianceApplicationListenRequest(true));
            await applicant.DispatchAsync(new AllianceApplicationSubmitRequest(alliance.Uuid, "Hello"), uid: -8);
            Assert.Equal("Hello", (await applicant.NextEvent<AllianceApplicationInformationEvent>()).ApplicationInformation!.Content);
            Assert.Equal(AllianceHandler.ApplicationSent, (await applicant.NextEvent<TextInformationEvent>()).MessageId);
            Assert.Equal(who, (await manager.NextEvent<AllianceApplicationReceivedEvent>()).PlayerId);
            Assert.Equal(SocialApplicationState.ApplicationAdded, (await manager.NextEvent<AllianceApplicationModifiedEvent>()).State);

            await applicant.DispatchAsync(new AllianceApplicationUpdateRequest(alliance.Uuid, "Revised"));
            await applicant.NextEvent<AllianceApplicationInformationEvent>();
            Assert.Equal(SocialApplicationState.ApplicationUpdated, (await manager.NextEvent<AllianceApplicationModifiedEvent>()).State);
            await applicant.DispatchAsync(new AllianceApplicationRequest());
            var own = await applicant.NextEvent<AllianceApplicationInformationEvent>();
            Assert.Equal(alliance.Uuid, own.Alliance!.Uid);
            Assert.Equal("Revised", own.ApplicationInformation!.Content);
            await manager.DispatchAsync(new AllianceApplicationListRequest(0, 0));
            var page = await manager.NextEvent<AllianceApplicationListEvent>();
            Assert.Equal((1L, 0L, 8L), (page.Total, page.Offset, page.Count));
            Assert.Equal(who, Assert.Single(page.Applies).PlayerInformation!.CharacterId);
            await manager.DispatchAsync(new AllianceApplicationListRequest(own.ApplicationInformation.CreationDate, 1));
            Assert.Empty((await manager.NextEvent<AllianceApplicationListEvent>()).Applies);
            await other.DispatchAsync(new AllianceApplicationListRequest(0, 8));
            Assert.Empty((await other.NextEvent<AllianceApplicationListEvent>()).Applies);

            await applicant.DispatchAsync(new AllianceApplicationDeletionRequest());
            Assert.True((await applicant.NextEvent<AllianceApplicationDeletedEvent>()).Success);
            Assert.Equal(AllianceHandler.ApplicationCancelled, (await applicant.NextEvent<TextInformationEvent>()).MessageId);
            var deleted = await manager.NextEvent<AllianceApplicationModifiedEvent>();
            Assert.Equal(SocialApplicationState.ApplicationDeleted, deleted.State);
            Assert.Equal(who, deleted.PlayerId);
            await applicant.DispatchAsync(new AllianceApplicationRequest());
            await applicant.NextEvent<AllianceApplicationNoInformationEvent>();
            await other.DispatchAsync(new AllianceApplicationListenRequest(false));
            await other.Quiet();
        }
        finally { DatabaseManager.DeleteCharacter(who, Account); }
    }

    [Fact]
    public async Task Recruitment_changes_feed_the_directory_and_facts_keep_the_rank_case()
    {
        long who = Character();
        Assert.True(who > 0);
        try
        {
            var alliance = Create(who);
            await using var leader = await ClientPipe.OpenAsync(Account, who, 1);
            await using var visitor = await ClientPipe.OpenAsync(Member, Member, 2);
            await leader.DispatchAsync(new AllianceRecruitmentUpdateRequest(new("Ignored", SocialRecruitmentType.Manual,
                1, "Welcome", [3, 5], false, false, "Scouts", 1, false, "Ignored", [0, 2])));
            var card = (await leader.NextEvent<AllianceRecruitmentInformationEvent>()).Recruitment!;
            Assert.Equal(AllianceStore.MinimumLevel, card.MinLevel);
            Assert.Equal("Owl-Scout", card.LastEditPlayerName);
            Assert.Equal(alliance.Uuid, card.SocialUid);
            Assert.Equal(new[] { 0, 2 }, card.SelectedLanguages);
            await leader.DispatchAsync(new AllianceRecruitmentInformationRequest());
            Assert.Equal("Welcome", (await leader.NextEvent<AllianceRecruitmentInformationEvent>()).Recruitment!.Text);
            var search = new AllianceSummaryRequest(0, 1, default, false, default, " owl ", false, false, 0, 0, [], [], []);
            await visitor.DispatchAsync(search);
            var page = await visitor.NextEvent<AllianceSummaryEvent>();
            Assert.Equal(1, page.Total);
            var listing = Assert.Single(page.Alliances).CardInformation!;
            Assert.Equal(SocialRecruitmentType.Manual, listing.Recruitment!.RecruitmentType);
            Assert.Equal(new[] { 3, 5 }, listing.Recruitment.SelectedCriterion);
            await visitor.DispatchAsync(search with { Offset = 1 });
            var empty = await visitor.NextEvent<AllianceSummaryEvent>();
            Assert.Empty(empty.Alliances);
            Assert.Equal((1L, 1L, 1L), (empty.Total, empty.Offset, empty.Count));
            await visitor.DispatchAsync(new AllianceFactsRequest(alliance.Uuid));
            var facts = await visitor.NextEvent<AllianceFactsEvent>();
            Assert.Equal(who, facts.LeaderId);
            var basic = Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(Assert.Single(facts.Members).ComplementCase).Value;
            Assert.NotNull(Assert.IsType<CharacterBasicInformationComplementCaseRank>(basic.ComplementCase).Value.OrderAndGfx);
            await leader.DispatchAsync(new AllianceInsiderInformationRequest());
            var insider = Assert.Single((await leader.NextEvent<AllianceInsiderInformationEvent>()).Members);
            basic = Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(insider.Information!.ComplementCase).Value;
            Assert.IsType<CharacterBasicInformationComplementCaseSocialMember>(basic.ComplementCase);
        }
        finally { DatabaseManager.DeleteCharacter(who, Account); }
    }

    [Fact]
    public async Task Automatic_join_rank_change_and_expulsion_deliver_in_recipient_order()
    {
        var alliance = Create();
        await using var leader = await ClientPipe.OpenAsync(Leader, Leader, 1);
        await using var member = await ClientPipe.OpenAsync(Member, Member, 2);
        using var ambient = SessionContext.Push(leader.Session);
        await member.DispatchAsync(new AllianceRecruitmentAutomaticJoinRequest(alliance.Uuid));
        Assert.Equal(AllianceHandler.JoinTooLow, (await member.NextEvent<TextInformationEvent>()).MessageId);
        member.Session.State.CharacterLevel = 200;
        await member.DispatchAsync(new AllianceRecruitmentAutomaticJoinRequest(alliance.Uuid));
        await member.NextEvent<AllianceRanksEvent>();
        Assert.Equal(AllianceStore.RankNewcomer, (await member.NextEvent<AllianceMembershipEvent>()).RankId);
        await member.NextEvent<AllianceInsiderInformationEvent>();
        await member.NextEvent<AllianceJoinedEvent>();
        Assert.Equal(98, (await member.NextEvent<EmoteAddedEvent>()).EmoteId);
        await member.NextEvent<AllianceMotdEvent>();
        await member.NextEvent<AllianceBulletinEvent>();
        await leader.DispatchAsync(new AllianceRankChangeRequest(Member, 3));
        Assert.Equal(3, (await member.NextEvent<AllianceMembershipEvent>()).RankId);
        await member.DispatchAsync(new AllianceKickRequest(Leader));
        Assert.Equal(AllianceHandler.MissingRight, (await member.NextEvent<TextInformationEvent>()).MessageId);
        await leader.DispatchAsync(new AllianceKickRequest(Member));
        Assert.Equal(98, (await member.NextEvent<EmoteRemovedEvent>()).EmoteId);
        Assert.Equal(AllianceHandler.NoLongerMember, (await member.NextEvent<TextInformationEvent>()).MessageId);
        await member.NextEvent<AllianceLeftEvent>();
        Assert.Equal(AllianceHandler.YouExpelled, (await leader.NextEvent<TextInformationEvent>()).MessageId);
        Assert.Equal(Member, (await leader.NextEvent<AllianceMemberLeavingEvent>()).MemberId);
        Assert.Null(AllianceStore.AllianceOf(Member));
        Assert.Same(leader.Session, SessionContext.Actual);
    }

    [Fact]
    public async Task Rename_potion_refuses_a_combined_edit_and_is_spent_only_on_the_valid_name_change()
    {
        long who = Character();
        Assert.True(who > 0);
        try
        {
            var alliance = Create(who);
            await using var leader = await ClientPipe.OpenAsync(Account, who, 1);
            using var context = SessionContext.Push(leader.Session);
            Assert.True(await Equipment.GiveAsync(leader.Session, AllianceHandler.RenamePotionTemplate, 1));
            var item = Equipment.All(leader.Session).Single(i => i.Template == AllianceHandler.RenamePotionTemplate);
            Assert.True(await AllianceHandler.TryUsePotionAsync(leader.Session, item));
            Assert.Equal(new AllianceModificationStartedEvent(false, true), await leader.Until<AllianceModificationStartedEvent>());
            await leader.DispatchAsync(new AllianceModificationValidRequest(new(1, 2, 3, 4), "Day Owls", "DAY"));
            Assert.Equal(SocialGroupOperationResult.SocialGroupErrorRequirementUnmet,
                (await leader.NextEvent<AllianceModificationResultEvent>()).Result);
            Assert.Equal("Night Owls", AllianceStore.ById(alliance.Id).Name);
            Assert.Equal(1, Equipment.HowMany(leader.Session, AllianceHandler.RenamePotionTemplate));
            await leader.DispatchAsync(new AllianceNameAndTagModificationValidRequest("Day Owls", "DAY"));
            Assert.Equal(SocialGroupOperationResult.SocialGroupOperationOk,
                (await leader.Until<AllianceModificationResultEvent>()).Result);
            var identity = (await leader.NextEvent<AllianceMembershipEvent>()).AllianceInformation!;
            Assert.Equal(("Day Owls", "DAY", alliance.Uuid), (identity.Name, identity.Tag, identity.Uid));
            Assert.Equal(0, Equipment.HowMany(leader.Session, AllianceHandler.RenamePotionTemplate));
        }
        finally { DatabaseManager.DeleteCharacter(who, Account); }
    }

    [Fact]
    public async Task Managers_cannot_reorder_above_themselves_and_leader_departure_refreshes_the_successor()
    {
        var alliance = Create();
        AllianceStore.Join(Member, alliance.Id, 2);
        var manager = AllianceStore.Ranks(alliance.Id).Single(r => r.Id == 2);
        manager.Rights.Add(AllianceData.ManageRanks);
        AllianceStore.SaveRank(manager);
        await using var leader = await ClientPipe.OpenAsync(Leader, Leader, 1, "Owl-Leader");
        await using var member = await ClientPipe.OpenAsync(Member, Member, 2);
        await member.DispatchAsync(new AllianceRankUpdateAllRequest([
            new("Forbidden", null, new(1, 5), 2), new("Scouts", null, new(3, -1), 3)]));
        var ranks = (await member.NextEvent<AllianceRanksEvent>()).Ranks;
        Assert.Equal(new[] { 1, 2, 3, 4 }, ranks.Select(r => r.Id));
        Assert.Equal(manager.Name, ranks[1].Name);
        Assert.Equal("Scouts", ranks[2].Name);
        await leader.NextEvent<AllianceRanksEvent>();
        await leader.DispatchAsync(new AllianceKickRequest(Leader));
        await leader.NextEvent<EmoteRemovedEvent>();
        await leader.NextEvent<TextInformationEvent>();
        await leader.NextEvent<AllianceLeftEvent>();
        Assert.Equal(Leader, (await member.NextEvent<AllianceMemberLeavingEvent>()).MemberId);
        Assert.Equal(AllianceHandler.HasLeft, (await member.NextEvent<TextInformationEvent>()).MessageId);
        Assert.Equal(AllianceStore.RankLeader, (await member.NextEvent<AllianceMembershipEvent>()).RankId);
        Assert.Equal(Member, AllianceStore.LeaderOf(alliance.Id).CharacterId);
    }

    [Fact]
    public async Task Preferences_are_per_character_and_a_vulnerable_prism_prevents_switching()
    {
        const long map = 144441344;
        if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
        int zone = MapManager.GetMapInfo(map)!.SubAreaId;
        var alliance = Create();
        await using var leader = await ClientPipe.OpenAsync(Leader, Leader, map);
        await leader.DispatchAsync(new AllianceMemberStartWarningOnConnectionRequest());
        Assert.True(AllianceStore.WarnsOnConnection(Leader));
        Assert.False(AllianceStore.WarnsOnConnection(Member));
        await leader.DispatchAsync(new AllianceMemberStopWarningOnConnectionRequest());
        Assert.False(AllianceStore.WarnsOnConnection(Leader));
        await leader.DispatchAsync(new AVAStateUpdateRequest(true));
        Assert.Equal(AttackableStatus.AvaEnabledNonAttackable, (await leader.NextEvent<SelfAttackableStatusUpdateEvent>()).Status);
        await leader.DispatchAsync(new AVAStateUpdateRequest(false));
        Assert.Equal(AttackableStatus.NonAttackable, (await leader.NextEvent<SelfAttackableStatusUpdateEvent>()).Status);
        PrismStore.Place(alliance.Id, zone, map, 300, 1, PrismStore.Vulnerable);
        await leader.DispatchAsync(new AVAStateUpdateRequest(true));
        Assert.Equal(ConquestHandler.NoSwitchInAWar, (await leader.NextEvent<TextInformationEvent>()).MessageId);
        Assert.Equal(AttackableStatus.NonAttackable, (await leader.NextEvent<SelfAttackableStatusUpdateEvent>()).Status);
        Assert.False(AllianceStore.TakesPartInAva(Leader));
    }
}
