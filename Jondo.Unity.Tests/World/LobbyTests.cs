using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("lobbies")]
public sealed class LobbyTests : IDisposable
{
    public LobbyTests() => Lobbies.Clear();
    public void Dispose() => Lobbies.Clear();

    private static Lobbies.Player Player(long id, int level = 100)
        => new(id, Lobbies.UidOf(id), "P" + id, 1, level, 0, DateTime.UtcNow);

    private static readonly Lobbies.Spec Open = new(1, 92, 2, true, [2], [704], 20, "");

    [Fact]
    public void Owners_cannot_join_another_listing_until_they_take_their_own_down()
    {
        var me = Player(1);
        var (code, mine) = Lobbies.Create(me, Open);
        Assert.Equal(LobbyWriteResult.Success, code);
        Assert.Equal(me, Assert.Single(mine!.Members));
        Assert.Equal(LobbyWriteResult.AlreadyOwned, Lobbies.Create(me, Open).Code);
        var (_, theirs) = Lobbies.Create(Player(2), Open with { ActivityId = 98, GroupSize = 4 });
        Assert.Equal(new[] { mine.Uid, theirs!.Uid }, Lobbies.Board(_ => true).Select(l => l.Uid));
        Assert.Empty(Lobbies.Board(_ => false));

        Assert.Equal(LobbyApplyResult.AlreadyOwner, Lobbies.Apply(me, theirs.Uid).Code);
        Assert.Equal(LobbyDeleteResult.NotAuthor, Lobbies.Delete(2, mine.Uid).Code);
        Assert.Equal(LobbyDeleteResult.Success, Lobbies.Delete(1, mine.Uid).Code);
        Assert.Equal(LobbyApplyResult.Joined, Lobbies.Apply(me, theirs.Uid).Code);
        Assert.Equal(theirs, Lobbies.JoinedBy(1));
        Assert.Equal(LobbyApplyResult.AlreadyMember, Lobbies.Apply(me, theirs.Uid).Code);
        Assert.Equal(LobbyWriteResult.AlreadyMember, Lobbies.Create(me, Open).Code);
        var left = Lobbies.Leave(1, theirs.Uid);
        Assert.Equal(LobbyLeaveResult.Success, left.Code);
        Assert.True(left.WasMember);
        Assert.Equal(LobbyLeaveResult.NotInLobby, Lobbies.Leave(1, theirs.Uid).Code);
        Assert.Equal(LobbyLeaveResult.NotInLobby, Lobbies.Leave(2, theirs.Uid).Code);
    }

    [Fact]
    public void A_full_listing_preserves_pending_applications_and_prior_snapshots()
    {
        var (_, lobby) = Lobbies.Create(Player(10), Open with { AutoJoin = false, MinLevel = 50 });
        var a = Player(12);
        var b = Player(13);
        Assert.Equal(LobbyApplyResult.CriteriaNotMet, Lobbies.Apply(Player(11, 30), lobby!.Uid).Code);
        Assert.Equal(LobbyApplyResult.Pending, Lobbies.Apply(a, lobby.Uid).Code);
        Assert.Equal(LobbyApplyResult.AlreadyApplying, Lobbies.Apply(a, lobby.Uid).Code);
        Assert.Equal(LobbyApplyResult.Pending, Lobbies.Apply(b, lobby.Uid).Code);
        Assert.Equal(lobby, Assert.Single(Lobbies.AppliedBy(12)));
        var before = LobbyMessages.Mine(10).OwnedLobby!;
        Assert.Equal(LobbyAnswerApplicationResult.NotOwned, Lobbies.Answer(12, b.Uid, true).Code);
        Assert.Equal(LobbyAnswerApplicationResult.Accepted, Lobbies.Answer(10, b.Uid, true).Code);
        Assert.True(lobby.IsFull);
        Assert.Equal(LobbyAnswerApplicationResult.ApplicantsFull, Lobbies.Answer(10, a.Uid, true).Code);
        Assert.Equal(LobbyAnswerApplicationResult.NoApplicant, Lobbies.Answer(10, "unknown", true).Code);
        var after = LobbyMessages.Mine(10).OwnedLobby!;
        Assert.Equal(new[] { a.Uid, b.Uid }, before.Applicants.Select(p => p.PlayerUid));
        Assert.Single(before.Announcement.Members);
        Assert.Equal(a.Uid, Assert.Single(after.Applicants).PlayerUid);
        Assert.Equal(new long[] { 10, 13 }, after.Announcement.Members.Select(p => p.CharacterId));
        Assert.False(Lobbies.Leave(12, lobby.Uid).WasMember);
        Assert.Empty(lobby.Applicants);
    }

    [Fact]
    public void The_form_limits_hold()
    {
        var p = Player(20);
        Assert.Equal(LobbyWriteResult.InvalidActivityType, Lobbies.Create(p, Open with { Type = 0 }).Code);
        Assert.Equal(LobbyWriteResult.InvalidActivityType, Lobbies.Create(p, Open with { Type = 8 }).Code);
        Assert.Equal(LobbyWriteResult.InvalidGroupSize, Lobbies.Create(p, Open with { GroupSize = 1 }).Code);
        Assert.Equal(LobbyWriteResult.InvalidGroupSize, Lobbies.Create(p, Open with { GroupSize = 9 }).Code);
        Assert.Equal(LobbyWriteResult.InvalidDescription, Lobbies.Create(p, Open with { Description = new string('x', 301) }).Code);
        Assert.Equal(LobbyWriteResult.NotOwned, Lobbies.Edit(20, [1], "x").Code);
        Assert.Equal(LobbyWriteResult.Success, Lobbies.Create(p, Open with { Type = 7, GroupSize = 8 }).Code);
        var (code, edited) = Lobbies.Edit(20, [3, 5], "nuevo");
        Assert.Equal(LobbyWriteResult.Success, code);
        Assert.Equal(new[] { 3, 5 }, edited!.Tags);
        Assert.Equal("nuevo", edited.Description);
    }
}
