using System;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Server.Tests;

[CollectionDefinition("Announcement companion rules", DisableParallelization = true)]
public sealed class AnnouncementCompanionCollection { }

[Collection("Announcement companion rules")]
public sealed class LobbyBotPolicyTests : IDisposable
{
    private readonly ServerSettings _previous = ServerSettings.Current;

    public LobbyBotPolicyTests()
    {
        Lobbies.Clear();
        Matchmaking.Clear();
        ServerSettings.UseForTests(new ServerSettings());
    }

    public void Dispose()
    {
        Lobbies.Clear();
        Matchmaking.Clear();
        ServerSettings.UseForTests(_previous);
    }

    [Theory]
    [InlineData(2, 1, 0, 1)]
    [InlineData(4, 1, 0, 3)]
    [InlineData(8, 1, 0, 7)]
    [InlineData(8, 3, 2, 3)]
    [InlineData(8, 7, 1, 0)]
    [InlineData(2, 2, 0, 0)]
    public void Pending_connected_companions_fill_only_missing_room_seats(
        int size, int present, int pending, int expected)
        => Assert.Equal(expected, SimulatedPlayers.LobbyBotPolicy.Needed(size, present, pending));

    [Theory]
    [InlineData(150, 100, 1, 150)]
    [InlineData(200, 150, 1, 200)]
    [InlineData(0, 20, 1, 18)]
    [InlineData(0, 80, 40, 72)]
    [InlineData(0, 200, 100, 180)]
    [InlineData(120, 200, 100, 180)]
    [InlineData(100, 60, 170, 170)]
    [InlineData(200, 200, 200, 200)]
    [InlineData(999, 200, 200, 200)]
    [InlineData(0, 1, 1, 1)]
    public void Level_respects_minimum_dungeon_access_and_legal_level_cap(
        int minimum, int owner, int dungeon, int expected)
        => Assert.Equal(expected, SimulatedPlayers.LobbyBotPolicy.Level(minimum, owner, dungeon));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void Standard_room_sizes_accept_only_players_passing_the_minimum(int groupSize)
    {
        var owner = new Lobbies.Player(1000 + groupSize, "owner-" + groupSize,
            "Hero", 1, 200, 0, DateTime.UtcNow);
        var spec = new Lobbies.Spec(1, 35, groupSize, true, [], [], 150, "");
        var (created, lobby) = Lobbies.Create(owner, spec);
        Assert.Equal(LobbyWriteResult.Success, created);
        Assert.NotNull(lobby);

        var low = new Lobbies.Player(99_000 + groupSize, "low-" + groupSize,
            "TooLow", 1, 149, 0, DateTime.UtcNow);
        Assert.Equal(LobbyApplyResult.CriteriaNotMet, Lobbies.Apply(low, lobby!.Uid).Code);

        for (int i = 1; i < groupSize; i++)
        {
            var player = new Lobbies.Player(100_000 + groupSize * 10 + i,
                "bot-" + groupSize + "-" + i, "Companion", 2, i % 2 == 0 ? 200 : 150,
                1, DateTime.UtcNow);
            Assert.Equal(LobbyApplyResult.Joined, Lobbies.Apply(player, lobby.Uid).Code);
        }
        Assert.Equal(groupSize, lobby.Members.Count);
        Assert.True(lobby.IsFull);
        Assert.Equal(LobbyApplyResult.MembersFull,
            Lobbies.Apply(new Lobbies.Player(200_000 + groupSize, "extra", "Extra", 1, 200, 0,
                DateTime.UtcNow), lobby.Uid).Code);
    }

    [Fact]
    public void A_candidature_only_announcement_can_admit_eligible_companion_through_owner_approval()
    {
        var owner = new Lobbies.Player(401, "uid-owner", "Owner", 1, 200, 0, DateTime.UtcNow);
        var bot = new Lobbies.Player(402, "uid-bot", "Bot", 2, 200, 0, DateTime.UtcNow);
        var (_, room) = Lobbies.Create(owner, new Lobbies.Spec(1, 1, 2, false, [], [], 200, ""));
        Assert.Equal(LobbyApplyResult.Pending, Lobbies.Apply(bot, room!.Uid).Code);
        Assert.Equal(LobbyAnswerApplicationResult.Accepted, Lobbies.Answer(owner.CharacterId, bot.Uid, true).Code);
        Assert.Equal(2, room.Members.Count);
        Assert.Equal(LobbyLeaveResult.Success, Lobbies.Leave(bot.CharacterId, room.Uid).Code);
        Assert.Single(room.Members);
        Assert.Equal(LobbyDeleteResult.Success, Lobbies.Delete(owner.CharacterId, room.Uid).Code);
    }

    [Fact]
    public void Private_server_can_disable_even_existing_hour_long_matchmaking_cooldowns()
    {
        var now = DateTime.UtcNow;
        Matchmaking.Ban(7788, now.AddSeconds(Matchmaking.BanSeconds));
        Assert.True(Matchmaking.BanLeft(7788, now).TotalMinutes > 59);
        ServerSettings.UseForTests(new ServerSettings { DisableDungeonSearchPenalties = true });
        Assert.Equal(TimeSpan.Zero, Matchmaking.BanLeft(7788, now));
        Matchmaking.Ban(7789, now.AddHours(1));
        Assert.Equal(TimeSpan.Zero, Matchmaking.BanLeft(7789, now));
    }
}
