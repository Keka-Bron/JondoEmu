using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The priest's ceremony, the spouse's window and the divorce, between two clients on real sockets.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2LifeMarriageTests
{
    private const long Church = 3933696, Outside = 88083220;
    private const int Priest = 163, Before = 343, Beside = 344, RingSlot = 2;
    private const uint WeMarry = 518, About = 559, Yes = 7580, No = 7581, Divorce = 2582, NoReason = 2583, Pay = 2591;

    private static async Task<(EstateSeat One, EstateSeat Other)> CoupleAsync(bool rings = true)
    {
        Assert.True(Dofus2Maps.IsWalkable(Church, Before) && Dofus2Maps.IsWalkable(Church, Beside));
        var (one, _) = await EstateSeat.SitAsync(Church, Before, 60_000);
        var (other, _) = await EstateSeat.SitAsync(Church, Beside);
        foreach (var seat in new[] { one, other })
        {
            Dofus2MarriageStore.End(seat.Id);
            Dofus2MarriageStore.Notice(seat.Id);
            if (rings) seat.Give(Dofus2Marriage.Ring).Position = RingSlot;
            await seat.ReadAsync();
        }
        return (one, other);
    }

    private static Task<List<NetworkMessage>> TalkAsync(EstateSeat seat) => seat.AskAsync(new NpcGenericActionRequestMessage
    {
        NpcId = Dofus2Npcs.On(Church).Single(n => n.NpcId == Priest).ActorId, NpcActionId = 3, NpcMapId = (int)Church,
    });

    private static Task<List<NetworkMessage>> SayAsync(EstateSeat seat, uint reply) => seat.AskAsync(new NpcDialogReplyMessage { ReplyId = reply });

    private static async Task MarryAsync(EstateSeat one, EstateSeat other)
    {
        await TalkAsync(one);
        await SayAsync(one, WeMarry);
        await SayAsync(one, Yes);
        await other.ReadAsync();
        await SayAsync(other, Yes);
        await one.ReadAsync();
    }

    private static void End(EstateSeat one, EstateSeat other)
    {
        Dofus2MarriageStore.End(one.Id);
        Dofus2MarriageStore.Notice(one.Id);
        Dofus2MarriageStore.Notice(other.Id);
        one.Dispose();
        other.Dispose();
    }

    [Fact]
    public async Task Both_must_say_yes_and_then_each_has_the_other_as_spouse()
    {
        if (!EstateSeat.OpenData()) return;
        var (one, other) = await CoupleAsync();
        try
        {
            Assert.Contains(WeMarry, (await TalkAsync(one)).One<NpcDialogQuestionMessage>().VisibleReplies);
            var asked = await SayAsync(one, WeMarry);
            Assert.Equal((uint)Dofus2Marriage.Question, asked.One<NpcDialogQuestionMessage>().MessageIdValue);
            Assert.Equal(3u, asked.One<EntityTalkMessage>().TextId);
            Assert.DoesNotContain(await other.ReadAsync(), m => m is NpcDialogQuestionMessage);

            Assert.DoesNotContain(await SayAsync(one, Yes), m => m is SpouseStatusMessage);
            Assert.Equal([Yes, No], (await other.ReadAsync()).One<NpcDialogQuestionMessage>().VisibleReplies);
            var married = await SayAsync(other, Yes);
            Assert.Equal(1u, married.OfType<EntityTalkMessage>().Last().TextId);
            Assert.True(married.One<SpouseStatusMessage>().HasSpouse);
            var spouse = Assert.IsType<FriendSpouseOnlineInformations>(married.One<FriendsListWithSpouseMessage>().Spouse);
            Assert.Equal((uint)Dofus2Ids.Of(one.Id), spouse.SpouseId);
            Assert.Equal((uint)Church, spouse.MapId);
            Assert.Equal((uint)Dofus2Ids.Of(other.Id), (await one.ReadAsync()).One<FriendsListWithSpouseMessage>().Spouse.SpouseId);

            // A married character is offered the divorce and no other wedding.
            var replies = (await TalkAsync(one)).One<NpcDialogQuestionMessage>().VisibleReplies;
            Assert.Contains(Divorce, replies);
            Assert.DoesNotContain(WeMarry, replies);
        }
        finally { End(one, other); }
    }

    [Fact]
    public async Task Two_who_ask_at_the_same_moment_begin_one_wedding()
    {
        if (!EstateSeat.OpenData()) return;
        var (one, other) = await CoupleAsync();
        try
        {
            var priest = Dofus2Npcs.On(Church).Single(n => n.NpcId == Priest);
            for (int turn = 0; turn < 20; turn++)
            {
                await Task.WhenAll(Task.Run(() => Dofus2Marriage.BeginAsync(one.Player, priest)), Task.Run(() => Dofus2Marriage.BeginAsync(other.Player, priest)));
                var asked = new[] { one, other }.Where(s => s.Player.DialogMessage == Dofus2Marriage.Question).ToList();
                await Dofus2Marriage.AnswerAsync(Assert.Single(asked).Player, yes: false);
                Assert.Equal(0u, asked[0].Player.Dialog);
            }
            Assert.False(Dofus2Marriage.IsMarried(one.Player) || Dofus2Marriage.IsMarried(other.Player));
        }
        finally { End(one, other); }
    }

    [Fact]
    public async Task A_no_or_a_departure_calls_the_wedding_off()
    {
        if (!EstateSeat.OpenData()) return;
        var (one, other) = await CoupleAsync();
        try
        {
            await TalkAsync(one);
            await SayAsync(one, WeMarry);
            await SayAsync(one, Yes);
            Assert.Equal(2u, (await SayAsync(other, No)).OfType<EntityTalkMessage>().Last().TextId);
            Assert.False(Dofus2Marriage.IsMarried(one.Player) || Dofus2Marriage.IsMarried(other.Player));

            await one.ReadAsync();
            await TalkAsync(one);
            await SayAsync(one, WeMarry);
            await other.GoAsync(Outside, 425);
            var left = await one.ReadAsync();
            Assert.Equal(2u, left.OfType<EntityTalkMessage>().Last().TextId);
            left.One<LeaveDialogMessage>();
            Assert.Equal(0u, one.Player.Dialog);
        }
        finally { End(one, other); }
    }

    [Fact]
    public async Task Without_rings_or_apart_the_priest_only_explains()
    {
        if (!EstateSeat.OpenData()) return;
        var (one, other) = await CoupleAsync(rings: false);
        try
        {
            var greeting = (await TalkAsync(one)).One<NpcDialogQuestionMessage>().VisibleReplies;
            Assert.Contains(About, greeting);
            Assert.DoesNotContain(WeMarry, greeting);
            one.Give(Dofus2Marriage.Ring).Position = RingSlot;
            Assert.False(Dofus2Marriage.MayMarry(one.Player));
            other.Give(Dofus2Marriage.Ring).Position = RingSlot;
            Assert.True(Dofus2Marriage.MayMarry(one.Player));
            other.Player.CellId = 509;
            Assert.False(Dofus2Marriage.MayMarry(one.Player));
        }
        finally { End(one, other); }
    }

    [Fact]
    public async Task The_divorce_costs_fifty_thousand_kamas_and_both_hear_of_it()
    {
        if (!EstateSeat.OpenData()) return;
        var (one, other) = await CoupleAsync();
        try
        {
            await MarryAsync(one, other);
            await TalkAsync(one);
            await SayAsync(one, Divorce);
            await SayAsync(one, NoReason);
            var over = await SayAsync(one, Pay);
            Assert.True(over.Says(0, 47));
            Assert.False(over.One<SpouseStatusMessage>().HasSpouse);
            Assert.Equal(10_000, one.Player.Progress.Kamas);
            var told = await other.ReadAsync();
            Assert.True(told.Says(0, 47));
            Assert.False(told.One<SpouseStatusMessage>().HasSpouse);
            Assert.False(Dofus2Marriage.IsMarried(other.Player));
        }
        finally { End(one, other); }
    }

    [Fact]
    public async Task The_spouse_is_followed_and_joined_unless_it_is_too_far_or_gone()
    {
        if (!EstateSeat.OpenData()) return;
        var (one, other) = await CoupleAsync();
        try
        {
            Assert.True((await one.AskAsync(new FriendSpouseJoinRequestMessage())).Says(1, 38));
            await MarryAsync(one, other);
            var following = await one.AskAsync(new FriendSpouseFollowWithCompassRequestMessage { Enable = true });
            Assert.Equal((uint)CompassTypeEnum.COMPASS_TYPE_SPOUSE, following.One<CompassUpdateMessage>().Type);
            Assert.True(((FriendSpouseOnlineInformations)following.One<FriendsListWithSpouseMessage>().Spouse).FollowSpouse);
            await other.GoAsync(Outside, 425);
            var flag = (await one.ReadAsync()).One<CompassUpdateMessage>();
            Assert.Equal((6, 3), (flag.WorldX, flag.WorldY));

            await one.AskAsync(new FriendSpouseJoinRequestMessage());
            Assert.Equal(Outside, one.Player.MapId);
            Assert.Equal(1, Dofus2Maps.Distance(one.Player.CellId, other.Player.CellId));

            long far = Dofus2World.StartPosition.MapId;
            Assert.True(Dofus2Marriage.Away(Outside, far) > Dofus2Marriage.Reach);
            other.Player.MapId = far;
            Assert.True((await one.AskAsync(new FriendSpouseJoinRequestMessage())).Says(1, other.Player.Character.Sex == 1 ? 81u : 80u));
            (await one.AskAsync(new FriendSpouseFollowWithCompassRequestMessage { Enable = false })).One<CompassResetMessage>();

            Dofus2World.Leave(other.Connection);
            var gone = await one.ReadAsync();
            Assert.IsType<FriendSpouseInformations>(gone.One<FriendsListWithSpouseMessage>().Spouse);
            Assert.True((await one.AskAsync(new FriendSpouseJoinRequestMessage())).Says(1, other.Player.Character.Sex == 1 ? 36u : 37u));
        }
        finally { End(one, other); }
    }

    /// <summary>The jeweller of Amakna sells the rings: 25 pieces of gold and 1,000 kamas.</summary>
    [Fact]
    public async Task The_jeweller_makes_the_ring_out_of_gold()
    {
        if (!EstateSeat.OpenData()) return;
        const int jeweller = 52, gold = 313;
        const long shop = 91490306;
        var npc = Dofus2Npcs.On(shop).Single(n => n.NpcId == jeweller);
        var (one, _) = await EstateSeat.SitAsync(shop, npc.Cell, 1_000);
        using var __ = one;
        var talk = new NpcGenericActionRequestMessage { NpcId = npc.ActorId, NpcActionId = 3, NpcMapId = (int)shop };
        await one.AskAsync(talk);
        Assert.Empty((await SayAsync(one, 561)).One<NpcDialogQuestionMessage>().VisibleReplies);
        one.Give(gold, 25);
        await one.AskAsync(talk);
        await SayAsync(one, 561);
        await SayAsync(one, 562);
        Assert.Equal(0, one.Player.Progress.Kamas);
        Assert.Equal(1, one.Player.Inventory.Where(i => i.Gid == Dofus2Marriage.Ring).Sum(i => i.Quantity));
        Assert.DoesNotContain(one.Player.Inventory, i => i.Gid == gold);
    }

    [Fact]
    public async Task Six_months_away_end_the_marriage_and_the_absent_one_is_told_on_coming_back()
    {
        if (!EstateSeat.OpenData()) return;
        var (one, other) = await CoupleAsync();
        try
        {
            await MarryAsync(one, other);
            Dofus2World.Leave(other.Connection);
            Dofus2MarriageStore.Seen(other.Player, System.DateTime.UtcNow - Dofus2Marriage.Patience - System.TimeSpan.FromDays(1));
            await new Dofus2Marriage().EnterAsync(one.Player);
            Assert.True((await one.ReadAsync()).Says(1, 223));
            Assert.False(Dofus2Marriage.IsMarried(one.Player));
            Assert.Equal(one.Player.Character.Name, Dofus2MarriageStore.Notice(other.Id));
            Assert.Null(Dofus2MarriageStore.Notice(other.Id));
        }
        finally { End(one, other); }
    }
}
