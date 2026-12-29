using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("lobbies")]
public sealed class LobbyFlowTests : IDisposable
{
    private readonly List<GameSession> _sessions = [];

    public LobbyFlowTests() => Lobbies.Clear();

    public void Dispose()
    {
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
        Lobbies.Clear();
    }

    private sealed class Client : IGameCodec
    {
        public GameSession Session { get; }
        public long Id => Session.CharacterId;
        private readonly Queue<GameFrame> _sent = new();

        public Client() => Session = new GameSession(this, _ => Task.CompletedTask);

        public byte[] Encode(GameFrame frame)
        {
            _sent.Enqueue(frame);
            return [];
        }

        public GameFrame Decode(ReadOnlySpan<byte> payload) => throw new NotSupportedException();

        public async Task Send(GameRequest request, int uid = -9)
        {
            var result = await GameNodeProxy.DispatchTypedAsync(Session, new(request, uid), new(Session, new GameEntryBackend()));
            Assert.Equal(GameEntryResult.Handled, result);
        }

        public T Next<T>(int? uid = null) where T : GamePayload
        {
            var frame = _sent.Dequeue();
            Assert.Equal(uid, frame.Uid);
            return Assert.IsType<T>(frame.Content);
        }

        public void Quiet() => Assert.Empty(_sent);

        public async Task<LobbyBoard> Board()
        {
            await Send(new LobbyBoardRequest(), 0);
            return Assert.IsType<LobbyBoardResponseCaseBoard>(Next<LobbyBoardResponse>(0).Result).Value;
        }

        public async Task<string> Post(bool autoJoin = false)
        {
            await Send(Form(autoJoin), int.MinValue);
            var response = Next<LobbyCreateResponse>(int.MinValue);
            Assert.Equal(LobbyWriteResult.Success, response.Result);
#if JONDO_MODERN_PROTOCOL
            Assert.Empty(response.ExcludedMemberIds);
            Assert.Equal(Id, response.Announcement!.Owner.CharacterId);
            return response.Announcement.LobbyUid;
#else
            return response.LobbyUid;
#endif
        }
    }

    private Client Player(int level = 354)
    {
        var client = new Client();
        var session = client.Session;
        // Ids of their own, not the captures' 300000000001: the sessions are registered, and the
        // board's notifications go to the first session found with the character's id. Tests of
        // other collections register that one too (ProgressionFlowTests, TradeTests...), and when one
        // ran beside, the owner's notification went to its socket and the owner's queue was empty.
        long id = 8_907_400_001 + _sessions.Count;
        session.BindAccount(id, 1);
        session.State.CharacterId = id;
        session.State.CharacterName = _sessions.Count == 0 ? "Hero-Example" : $"Applicant-{id}";
        session.State.Breed = 11;
        session.State.Sex = _sessions.Count % 2;
        session.State.CharacterLevel = level;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        _sessions.Add(session);
        return client;
    }

    private static LobbyCreateRequest Form(bool autoJoin = false) => new([2], false, 1, "¿vamos?", 2, [704], 92, autoJoin, 20
#if JONDO_MODERN_PROTOCOL
        , AddGroupMembers: false
#endif
    );

    [Fact]
    public async Task Owner_disconnect_removes_the_listing_and_notifies_board_watchers()
    {
        if (!Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal)) return;
        var owner = Player();
        var watcher = Player();
        string uid = await owner.Post();
        Assert.Single((await watcher.Board()).Announcements);
        await PartyHandler.DisconnectedAsync(watcher.Id);
        Assert.NotNull(Lobbies.ByUid(uid));
        await PartyHandler.DisconnectedAsync(owner.Id);
        Assert.Null(Lobbies.ByUid(uid));
        Assert.Equal(new LobbyRemovedEvent(uid), watcher.Next<LobbyRemovedEvent>());
        await PartyHandler.DisconnectedAsync(owner.Id);
        watcher.Quiet();
        Assert.Empty((await watcher.Board()).Announcements);
        Assert.Null(Lobbies.OwnedBy(owner.Id));
    }

    [Fact]
    public async Task Board_requires_world_entry_and_distinguishes_empty_board_from_missing_announcement()
    {
        var guest = new Client();
        await guest.Send(new LobbyBoardRequest());
        guest.Session.BindAccount(1, 1);
        guest.Session.State.CharacterId = 1;
        await guest.Send(Form());
        guest.Quiet();
        var owner = Player();
        Assert.Empty((await owner.Board()).Announcements);
        await owner.Send(new LobbyOwnAnnouncementRequest());
        Assert.Null(owner.Next<LobbyOwnAnnouncementResponse>(-9).OwnedLobby);
        await owner.Send(new LobbyClearRejectedApplicantsRequest([]));
        var error = Assert.IsType<LobbyClearRejectedApplicantsResponseCaseError>(owner.Next<LobbyClearRejectedApplicantsResponse>(-9).Result);
        Assert.Equal(LobbyClearRejectedApplicantsError.NotOwned, error.Value);
    }

    [Fact]
    public async Task Private_application_acceptance_and_departure_keep_their_order_and_audience()
    {
        var owner = Player();
        var applicant = Player();
        var watcher = Player();
        var uid = await owner.Post();
        var listing = Assert.Single((await watcher.Board()).Announcements);
        Assert.Equal((1, 92, 2, false, 20, "¿vamos?"), (listing.ActivityType, listing.ActivityId, listing.GroupSize,
            listing.AutoJoin, listing.MinimumLevel, listing.Description));
        Assert.Equal(new[] { 704 }, listing.AchievementIds);
        Assert.Equal(new[] { 2 }, listing.TagIds);
        Assert.Equal(uid, listing.LobbyUid);
        Assert.EndsWith("Z", listing.CreationDate);
        Assert.EndsWith("Z", listing.Owner.ApplicationDate);
        Assert.Equal(new LobbyPlayerInfo(owner.Id, listing.Owner.ApplicationDate, 11, 354, Lobbies.UidOf(owner.Id),
            Gender.Male, "Hero-Example"), listing.Owner);
        Assert.Equal(listing.Owner, Assert.Single(listing.Members));

        await applicant.Send(new LobbyApplyRequest(uid), 0);
        Assert.Equal(LobbyApplyResult.Pending, applicant.Next<LobbyApplyResponse>(0).Result);
        var candidate = owner.Next<LobbyApplicationReceivedEvent>().Applicant;
        Assert.Equal(Lobbies.UidOf(applicant.Id), candidate.PlayerUid);
        Assert.Equal(Gender.Female, candidate.Gender);
        Assert.Equal(new LobbyApplication(LobbyApplicationState.Pending, uid), Assert.Single((await applicant.Board()).Applications));
        await owner.Send(new LobbyOwnAnnouncementRequest());
        var mine = owner.Next<LobbyOwnAnnouncementResponse>(-9).OwnedLobby!;
        Assert.Equal(candidate, Assert.Single(mine.Applicants));
        watcher.Quiet();

        await owner.Send(new LobbyAnswerApplicationRequest(candidate.PlayerUid, true), 17);
        Assert.Equal(LobbyAnswerApplicationResult.Accepted, owner.Next<LobbyAnswerApplicationResponse>(17).Result);
        Assert.Equal(new LobbyApplicationAnsweredEvent(uid, true), applicant.Next<LobbyApplicationAnsweredEvent>());
        var joined = owner.Next<LobbyMemberJoinedEvent>();
        Assert.Equal(applicant.Id, joined.Member.CharacterId);
        Assert.Equal(uid, joined.LobbyUid);
        Assert.Equal(joined, applicant.Next<LobbyMemberJoinedEvent>());
        Assert.Equal(joined, watcher.Next<LobbyMemberJoinedEvent>());
        applicant.Quiet();
        Assert.Single(mine.Announcement.Members);
        Assert.Equal(new[] { owner.Id, applicant.Id }, Lobbies.ByUid(uid).Members.Select(p => p.CharacterId));

        await applicant.Send(new LobbyLeaveRequest(uid));
        var left = new LobbyMemberLeftEvent(uid, candidate.PlayerUid);
        Assert.Equal(left, applicant.Next<LobbyMemberLeftEvent>());
        Assert.Equal(LobbyLeaveResult.Success, applicant.Next<LobbyLeaveResponse>(-9).Result);
        Assert.Equal(left, owner.Next<LobbyMemberLeftEvent>());
        Assert.Equal(left, watcher.Next<LobbyMemberLeftEvent>());
        await watcher.Send(new LobbyCloseBoardRequest());
        await owner.Send(new LobbyDeleteRequest(uid), 0);
        Assert.Equal(new LobbyRemovedEvent(uid), owner.Next<LobbyRemovedEvent>());
        Assert.Equal(LobbyDeleteResult.Success, owner.Next<LobbyDeleteResponse>(0).Result);
        Assert.Equal(new LobbyRemovedEvent(uid), applicant.Next<LobbyRemovedEvent>());
        watcher.Quiet();
        Assert.Null(Lobbies.ByUid(uid));
    }

    [Fact]
    public async Task Auto_join_confirms_only_to_the_joiner_and_edit_replies_before_broadcast()
    {
        var owner = Player();
        var member = Player();
        var outsider = Player();
        var uid = await owner.Post(autoJoin: true);
        await member.Send(new LobbyApplyRequest(uid));
        Assert.Equal(owner.Next<LobbyMemberJoinedEvent>(), member.Next<LobbyMemberJoinedEvent>());
        member.Next<LobbyJoinConfirmedEvent>();
        Assert.Equal(LobbyApplyResult.Joined, member.Next<LobbyApplyResponse>(-9).Result);
        await owner.Send(new LobbyEditRequest([3, 5], "edited"));
        Assert.Equal(LobbyWriteResult.Success, owner.Next<LobbyEditResponse>(-9).Result);
        var edit = owner.Next<LobbyEditedEvent>();
        Assert.Equal((uid, "edited"), (edit.LobbyUid, edit.Description));
        Assert.Equal(new[] { 3, 5 }, edit.TagIds);
        Assert.Equal(edit, member.Next<LobbyEditedEvent>());
        await member.Send(new LobbyLeaveRequest(uid));
        Assert.Equal(owner.Next<LobbyMemberLeftEvent>(), member.Next<LobbyMemberLeftEvent>());
        Assert.Equal(LobbyLeaveResult.Success, member.Next<LobbyLeaveResponse>(-9).Result);
        outsider.Quiet();
    }

    [Fact]
    public async Task Rejection_blocks_reapplication_until_cleared_and_withdrawal_only_notifies_the_owner()
    {
        var owner = Player();
        var applicant = Player();
        var watcher = Player();
        var uid = await owner.Post();
        await watcher.Board();
        await applicant.Send(new LobbyApplyRequest(uid));
        Assert.Equal(LobbyApplyResult.Pending, applicant.Next<LobbyApplyResponse>(-9).Result);
        string playerUid = owner.Next<LobbyApplicationReceivedEvent>().Applicant.PlayerUid;
        await owner.Send(new LobbyAnswerApplicationRequest(playerUid, false));
        Assert.Equal(LobbyAnswerApplicationResult.Rejected, owner.Next<LobbyAnswerApplicationResponse>(-9).Result);
        Assert.Equal(new LobbyApplicationAnsweredEvent(uid, false), applicant.Next<LobbyApplicationAnsweredEvent>());
        await owner.Send(new LobbyOwnAnnouncementRequest());
        var mine = owner.Next<LobbyOwnAnnouncementResponse>(-9).OwnedLobby!;
        Assert.Equal(playerUid, Assert.Single(mine.RejectedPlayers).PlayerUid);
        await applicant.Send(new LobbyApplyRequest(uid));
        Assert.Equal(LobbyApplyResult.Blacklisted, applicant.Next<LobbyApplyResponse>(-9).Result);

        async Task<IReadOnlyList<LobbyClearApplicantResult>> Clear()
        {
            await owner.Send(new LobbyClearRejectedApplicantsRequest([playerUid]), 0);
            var response = owner.Next<LobbyClearRejectedApplicantsResponse>(0);
            return Assert.IsType<LobbyClearRejectedApplicantsResponseCaseCleared>(response.Result).Value.Results;
        }
        Assert.Equal(new LobbyClearApplicantResult(true, playerUid), Assert.Single(await Clear()));
        Assert.Empty(await Clear());
        await applicant.Send(new LobbyApplyRequest(uid));
        Assert.Equal(LobbyApplyResult.Pending, applicant.Next<LobbyApplyResponse>(-9).Result);
        var reapplied = owner.Next<LobbyApplicationReceivedEvent>().Applicant;
        await applicant.Send(new LobbyLeaveRequest(uid));
        Assert.Equal(reapplied, owner.Next<LobbyApplicationWithdrawnEvent>().Applicant);
        Assert.Equal(LobbyLeaveResult.Success, applicant.Next<LobbyLeaveResponse>(-9).Result);
        watcher.Quiet();
    }

    [Fact]
    public async Task Posting_requires_consent_to_clear_pending_applications()
    {
        var owner = Player();
        var applicant = Player();
        var uid = await owner.Post();
        await applicant.Send(new LobbyApplyRequest(uid));
        Assert.Equal(LobbyApplyResult.Pending, applicant.Next<LobbyApplyResponse>(-9).Result);
        await applicant.Send(Form());
        Assert.Equal(LobbyWriteResult.AlreadyApplying, applicant.Next<LobbyCreateResponse>(-9).Result);
        Assert.Single(Lobbies.AppliedBy(applicant.Id));
        await applicant.Send(Form() with { ClearApplications = true });
        Assert.Equal(LobbyWriteResult.Success, applicant.Next<LobbyCreateResponse>(-9).Result);
        Assert.Empty(Lobbies.AppliedBy(applicant.Id));
    }

    [Fact]
    public async Task Generated_members_use_the_same_board_notifications()
    {
        var owner = Player();
        var companion = Player();
        var uid = await owner.Post(autoJoin: true);
        var player = LobbyHandler.Player(companion.Session);
        var (_, lobby) = Lobbies.Apply(player, uid);
        await LobbyHandler.MemberJoinedAsync(lobby!, player);
        Assert.Equal(companion.Id, owner.Next<LobbyMemberJoinedEvent>().Member.CharacterId);
        Lobbies.Leave(companion.Id, uid);
        await LobbyHandler.MemberLeftAsync(lobby!, player);
        Assert.Equal(new LobbyMemberLeftEvent(uid, player.Uid), owner.Next<LobbyMemberLeftEvent>());
    }

#if JONDO_MODERN_PROTOCOL
    [Fact]
    public async Task Party_creation_keeps_a_free_seat_and_reports_ineligible_members()
    {
        var owner = Player();
        var member = Player();
        var low = Player(10);
        var party = Parties.Create(owner.Id);
        try
        {
            foreach (var guest in new[] { member, low })
            {
                Assert.True(Parties.Invite(party, guest.Id, owner.Id));
                Assert.True(Parties.Accept(party, guest.Id));
            }
            var form = Form() with { AddGroupMembers = true };
            await member.Send(form);
            Assert.Equal(LobbyWriteResult.InvalidAuthor, member.Next<LobbyCreateResponse>(-9).Result);
            await owner.Send(form);
            var full = owner.Next<LobbyCreateResponse>(-9);
            Assert.Equal(LobbyWriteResult.FullWithPartyMembers, full.Result);
            Assert.Null(full.Announcement);
            Assert.Null(Lobbies.OwnedBy(owner.Id));

            await owner.Send(form with { GroupSize = 3 });
            var created = owner.Next<LobbyCreateResponse>(-9);
            Assert.Equal(LobbyWriteResult.Success, created.Result);
            Assert.Equal(new[] { owner.Id, member.Id }, created.Announcement!.Members.Select(p => p.CharacterId));
            Assert.Equal(low.Id, Assert.Single(created.ExcludedMemberIds));
            Assert.Equal(created.Announcement.LobbyUid, Lobbies.JoinedBy(member.Id).Uid);
            Assert.Null(Lobbies.JoinedBy(low.Id));
        }
        finally { Parties.Dissolve(party); }
    }
#endif
}
