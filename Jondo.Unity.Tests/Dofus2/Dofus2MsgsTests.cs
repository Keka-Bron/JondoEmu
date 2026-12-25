using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The messages of the 2.07 world that belong to no single window. They check nothing without a 2.07 client.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2MsgsTests(ITestOutputHelper output)
{
    private const long OutOfIncarnam = 84674563, RecruiterMap = 84674566, WelcomeMap = 80216068;
    private const int Recruiter = 1088, WelcomeNpc = 868, WelcomeQuest = 183;

    private async Task<bool> ReadyAsync()
    {
        if (await Dofus2FrontendTests.StartAsync())
        {
            DatabaseManager.EnsureAuthDatabase();
            return true;
        }
        output.WriteLine("No 2.07 client found; nothing checked.");
        return false;
    }

    private static T One<T>(IEnumerable<NetworkMessage> heard) => Assert.Single(heard.OfType<T>());

    // --- Coming in ---

    [Fact]
    public async Task Coming_in_sends_the_phoenixes_and_what_the_character_may_not_do()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync(enter: false);
        await me.EnterAsync();
        var heard = await me.HeardAsync();
        var points = One<AtlasPointInformationsMessage>(heard).Type;
        Assert.Equal(3u, points.Type);
        Assert.NotEmpty(points.Coords);
        var limits = One<SetCharacterRestrictionsMessage>(heard).Restrictions;
        Assert.False(limits.CantMove || limits.CantAttack || limits.CantChallenge || limits.CantSpeakToNPC);
    }

    [Fact]
    public async Task The_dead_are_told_what_they_may_not_do_and_everybody_sees_it()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync();
        using var other = await MsgsSeat.ComeAsync();
        Dofus2Souls.Set(me.Player, 1);
        await Dofus2Souls.DefeatedAsync(me.Player, there: true);
        var tomb = One<SetCharacterRestrictionsMessage>(await me.HeardAsync()).Restrictions;
        Assert.True(tomb.CantMove && tomb.CantAttack && tomb.CantExchange && tomb.CantUseInteractive);

        // A challenge says why it cannot be: the dead do not fight.
        await other.HeardAsync();
        var refused = One<ChallengeFightJoinRefusedMessage>(await other.DoAsync(new GameRolePlayPlayerFightRequestMessage { TargetId = (uint)me.Id, Friendly = true }));
        Assert.Equal(FighterRefusedReasonEnum.GHOST_REFUSED, refused.Reason);

        await me.DoAsync(new GameRolePlayFreeSoulRequestMessage());
        await me.EnterAsync(); // The phoenix is on another map, which the client asks for.
        await me.HeardAsync();
        var soul = Dofus2Restrictions.Of(me.Player);
        Assert.True(soul.CantAttack && soul.CantChallenge);
        Assert.False(soul.CantMove || soul.CantSpeakToNPC || soul.CantUseInteractive);

        using (var late = await MsgsSeat.ComeAsync(me.Player.MapId))
        {
            var map = One<MapComplementaryInformationsDataMessage>(await late.DoAsync(new MapInformationsRequestMessage { MapId = (uint)me.Player.MapId }));
            var seen = Assert.IsAssignableFrom<GameRolePlayCharacterInformations>(map.Actors.Single(a => a.ContextualId == me.Id));
            Assert.True(seen.HumanoidInfo.Restrictions.CantAttack);
        }

        await Dofus2Souls.RiseAsync(me.Player);
        Assert.False(One<SetCharacterRestrictionsMessage>(await me.HeardAsync()).Restrictions.CantAttack);
    }

    // --- The client's own upkeep ---

    [Fact]
    public async Task The_consoles_away_and_invisible_switch_each_way()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync();
        foreach (int mode in new[] { 0, 1 })
        {
            var on = One<TextInformationMessage>(await me.DoAsync(new BasicSwitchModeRequestMessage { Mode = mode }));
            var off = One<TextInformationMessage>(await me.DoAsync(new BasicSwitchModeRequestMessage { Mode = mode }));
            Assert.NotEqual(on.MsgId, off.MsgId);
            Assert.Equal(on.MsgId, One<TextInformationMessage>(await me.DoAsync(new BasicSwitchModeRequestMessage { Mode = mode })).MsgId);
            await me.DoAsync(new BasicSwitchModeRequestMessage { Mode = mode });
        }
    }

    [Fact]
    public async Task A_client_without_the_map_goes_back_to_the_start()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync(OutOfIncarnam);
        // Some other map is not the one it stands on.
        Assert.Empty((await me.DoAsync(new ErrorMapNotFoundMessage { MapId = 1 })).OfType<CurrentMapMessage>());
        var map = One<CurrentMapMessage>(await me.DoAsync(new ErrorMapNotFoundMessage { MapId = (uint)OutOfIncarnam }));
        Assert.Equal((uint)Dofus2World.StartPosition.MapId, map.MapId);
        Assert.Empty((await me.DoAsync(new ErrorMapNotFoundMessage { MapId = map.MapId })).OfType<CurrentMapMessage>());
    }

    [Fact]
    public async Task Messages_that_expect_no_answer_are_known()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync();
        var house = new Dofus2Housekeeping();
        foreach (NetworkMessage message in new NetworkMessage[] { new ClientKeyMessage { Key = "k" }, new CheckFileMessage(), new SequenceNumberMessage() })
        {
            Assert.True(house.Handles(me.Player, message));
            Assert.Empty(await me.DoAsync(message));
        }
    }

    // --- Chat ---

    [Fact]
    public async Task A_channel_turned_off_is_still_off_the_next_time()
    {
        if (!await ReadyAsync()) return;
        const uint sales = 5, staff = 8;
        using var me = await MsgsSeat.ComeAsync();
        long id = me.Player.Character.Id;
        Assert.Contains(sales, Dofus2ChatChannels.Of(me.Player).Channels);
        Assert.False(One<ChannelEnablingChangeMessage>(await me.DoAsync(new ChannelEnablingMessage { Channel = sales, Enable = false })).Enable);
        Dofus2ChatChannels.Forget(id);
        Assert.DoesNotContain(sales, Dofus2ChatChannels.Of(me.Player).Channels);
        // The staff's is nobody else's to turn on.
        Assert.Empty((await me.DoAsync(new ChannelEnablingMessage { Channel = staff, Enable = true })).OfType<ChannelEnablingChangeMessage>());
        Assert.True(One<ChannelEnablingChangeMessage>(await me.DoAsync(new ChannelEnablingMessage { Channel = sales, Enable = true })).Enable);
        Dofus2ChatChannels.Forget(id);
        Assert.Contains(sales, Dofus2ChatChannels.Of(me.Player).Channels);
    }

    // --- NPCs and quests ---

    [Fact]
    public async Task An_npc_wears_the_mark_of_the_quest_it_gives_until_it_is_taken()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync(WelcomeMap);
        var npc = Dofus2Npcs.On(WelcomeMap).Single(n => n.NpcId == WelcomeNpc);
        var actor = Assert.IsType<GameRolePlayNpcWithQuestInformations>(Dofus2QuestMarks.Actor(me.Player, npc));
        Assert.Equal([(uint)WelcomeQuest], actor.QuestFlag.QuestsToStartId);
        Assert.Empty(actor.QuestFlag.QuestsToValidId);
        Assert.Equal((uint)WelcomeNpc, actor.NpcId);
        // The map shows it so.
        var shown = One<MapComplementaryInformationsDataMessage>(await me.DoAsync(new MapInformationsRequestMessage { MapId = (uint)WelcomeMap }));
        Assert.Contains(shown.Actors.OfType<GameRolePlayNpcWithQuestInformations>(), a => a.ContextualId == npc.ActorId);

        await Dofus2Quests.StartAsync(me.Player, WelcomeQuest);
        var marks = One<MapNpcsQuestStatusUpdateMessage>(await me.HeardAsync());
        int at = marks.NpcsIdsWithQuest.IndexOf(npc.ActorId);
        if (at >= 0) Assert.Empty(marks.QuestFlags[at].QuestsToStartId);
        else Assert.Contains(npc.ActorId, marks.NpcsIdsWithoutQuest);
        Assert.DoesNotContain(WelcomeQuest, Dofus2Npcs.QuestsOf(me.Player, npc).Start);
    }

    [Fact]
    public async Task A_mark_follows_replies_that_ask_for_the_one_before_and_the_conditions_of_the_talk()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync(RecruiterMap);
        var npc = Dofus2Npcs.On(RecruiterMap).Single(n => n.NpcId == Recruiter);
        Assert.True(Dofus2Npcs.HasQuests(npc));
        Assert.Empty(Dofus2Npcs.QuestsOf(me.Player, npc).Start); // Level 1: too young for a city.
        me.Player.DialogReply = 7;
        await Dofus2World.GainExperienceAsync(me.Player, 5_000_000);
        Assert.Equal([447, 448], Dofus2Npcs.QuestsOf(me.Player, npc).Start);
        Assert.Equal(7, me.Player.DialogReply);
    }

    [Fact]
    public async Task An_npc_that_cannot_be_talked_to_says_so()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync();
        One<NpcGenericActionFailureMessage>(await me.DoAsync(new NpcGenericActionRequestMessage { NpcId = -987654, NpcActionId = 3, NpcMapId = (int)me.Player.MapId }));
        Assert.Null(me.Player.DialogNpc == 0 ? null : me.Player.Dialog);
    }

    // --- Experience ---

    [Theory]
    [InlineData(10, new int[0], 1)]
    [InlineData(10, new[] { 10, 5 }, 1)]
    [InlineData(10, new[] { 11, 5 }, 2)]
    [InlineData(10, new[] { 50, 60, 70, 80, 90 }, 4)]
    public void Each_higher_character_of_the_account_raises_the_experience_up_to_four_times(int level, int[] others, int factor) =>
        Assert.Equal(factor, Dofus2Family.FactorOf(level, others));

    [Fact]
    public async Task A_level_gained_is_told_once_to_the_map_and_the_party()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync(OutOfIncarnam);
        using var near = await MsgsSeat.ComeAsync(OutOfIncarnam);
        using var away = await MsgsSeat.ComeAsync();
        await me.DoAsync(new PartyInvitationRequestMessage { Name = near.Name });
        uint party = One<PartyInvitationMessage>(await near.HeardAsync()).PartyId;
        await near.DoAsync(new PartyAcceptInvitationMessage { PartyId = party });
        await near.HeardAsync();
        await me.HeardAsync();
        await away.HeardAsync();
        await Dofus2World.ShowLevelUpAsync(me.Player, 1);
        var told = One<CharacterLevelUpInformationMessage>(await near.HeardAsync());
        Assert.Equal((me.Name, (uint)me.Id, (int)SocialContactCategoryEnum.SOCIAL_CONTACT_PARTY), (told.Name, told.Id, (int)told.RelationType));
        Assert.Empty((await away.HeardAsync()).OfType<CharacterLevelUpInformationMessage>());
        Assert.Empty((await me.HeardAsync()).OfType<CharacterLevelUpInformationMessage>());
    }

    // --- Lists ---

    [Fact]
    public async Task A_friends_list_holds_a_hundred()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync();
        using var first = await MsgsSeat.ComeAsync();
        using var last = await MsgsSeat.ComeAsync();
        One<FriendAddedMessage>(await me.DoAsync(new FriendAddRequestMessage { Name = first.Name }));
        for (int i = 1; i < Dofus2Social.MostListed; i++)
            Assert.True(Jondo.Unity.Server.Managers.Contacts.Add(me.Account, 7_700_000_000 + i, Jondo.Unity.Server.Managers.Contacts.Contact));
        Assert.Equal(ListAddFailureEnum.LIST_ADD_FAILURE_OVER_QUOTA,
            One<FriendAddFailureMessage>(await me.DoAsync(new FriendAddRequestMessage { Name = last.Name })).Reason);
        Assert.Equal(ListAddFailureEnum.LIST_ADD_FAILURE_IS_DOUBLE,
            One<FriendAddFailureMessage>(await me.DoAsync(new FriendAddRequestMessage { Name = first.Name })).Reason);
        // The enemies are another list.
        One<IgnoredAddedMessage>(await me.DoAsync(new IgnoredAddRequestMessage { Name = last.Name }));
    }

    // --- Challenges and fights ---

    [Fact]
    public async Task A_challenge_that_cannot_be_says_why_and_one_abandoned_is_cancelled()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync(OutOfIncarnam);
        using var second = await MsgsSeat.ComeAsync(OutOfIncarnam);
        using var elsewhere = await MsgsSeat.ComeAsync();
        var third = await MsgsSeat.ComeAsync(OutOfIncarnam);

        static GameRolePlayPlayerFightRequestMessage Challenge(MsgsSeat who) => new() { TargetId = (uint)who.Id, Friendly = true };
        async Task<int> Why(MsgsSeat from, MsgsSeat to) => One<ChallengeFightJoinRefusedMessage>(await from.DoAsync(Challenge(to))).Reason;

        Assert.Equal(FighterRefusedReasonEnum.WRONG_MAP, await Why(me, elsewhere));
        Assert.Equal(FighterRefusedReasonEnum.FIGHT_MYSELF, await Why(me, me));

        uint asked = One<GameRolePlayPlayerFightFriendlyRequestedMessage>(await third.DoAsync(Challenge(second))).FightId;
        Assert.Equal(FighterRefusedReasonEnum.OPPONENT_OCCUPIED, await Why(me, second));
        Assert.Equal(FighterRefusedReasonEnum.IM_OCCUPIED, await Why(second, me));

        await second.HeardAsync();
        await Dofus2Duels.Forget(third.Player);
        var cancelled = One<GameRolePlayFightRequestCanceledMessage>(await second.HeardAsync());
        Assert.Equal(((int)asked, (uint)third.Id, second.Id), (cancelled.FightId, cancelled.SourceId, cancelled.TargetId));
        third.Dispose();
        One<GameRolePlayPlayerFightFriendlyRequestedMessage>(await me.DoAsync(Challenge(second)));
    }

    [Fact]
    public async Task The_details_of_a_fight_that_has_ended_are_the_list_without_it()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync();
        var heard = await me.DoAsync(new MapRunningFightDetailsRequestMessage { FightId = 987654 });
        Assert.DoesNotContain(One<MapRunningFightListMessage>(heard).Fights, f => f.FightId == 987654);
        Assert.Empty(heard.OfType<MapRunningFightDetailsMessage>());
    }

    [Fact]
    public void The_arena_notice_says_what_was_won()
    {
        var notice = Dofus2Arena.WonNotice(0, 1);
        Assert.Equal((33u, "0,1"), ((uint)notice.Id, string.Join(',', notice.Parameters)));
    }
}
