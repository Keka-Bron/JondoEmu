using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("Heroes gameplay")]
public sealed class HeroMatchmakingTests : IDisposable
{
    public HeroMatchmakingTests()
    {
        Matchmaking.Clear();
        if (!DungeonManager.IsLoaded) DungeonManager.Initialize();
    }

    public void Dispose() => Matchmaking.Clear();

    [Fact]
    public async Task A_party_with_one_hero_enters_together_after_three_ready_checks()
    {
        await using var world = await HeroesAiTestWorld.Open(2);
        var master = world.Pipe.Session;
        var hero = Assert.IsType<GameSession>(world.Groups.Find(world.Heroes[0])!.Session);
        using var first = new MatchmakingClient(1);
        using var second = new MatchmakingClient(2);
        first.GiveKey();
        second.GiveKey();
        foreach (var member in new[] { master, hero })
        {
            using var context = SessionContext.Push(member);
            var uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, member.CharacterId, 8143, 1, Equipment.Bag, null));
            Equipment.Add(member, uid, 8143, 1, Equipment.Bag, null);
        }

        DungeonMatchmakingSearchRequest search = new(new DungeonMatchmakingSearchRequestCaseClassic(new([8])));
        using (SessionContext.Push(master))
            await MatchmakingHandler.TryHandleAsync(master, search, -1);
        var seeker = Matchmaking.SeekerOf(hero.CharacterId);
        Assert.NotNull(seeker);
        Assert.Equal(master.CharacterId, seeker.HeroControllers[hero.CharacterId]);
        await first.Send(search);
        await second.Send(search);
        Assert.NotNull(Matchmaking.MatchOf(master.CharacterId));
        await first.Send(new DungeonMatchmakingAcceptRequest());
        await second.Send(new DungeonMatchmakingAcceptRequest());
        using (SessionContext.Push(master))
            await MatchmakingHandler.TryHandleAsync(master, new DungeonMatchmakingAcceptRequest(), -2);

        var room = DungeonManager.Get(8)!.FirstRoom;
        var players = new[] { master, hero, first.Session, second.Session };
        for (int i = 0; i < 100 && players.Any(s => s.MapId != room); i++)
            await Task.Delay(100);
        Assert.All(players, s => Assert.Equal(room, s.MapId));
        Assert.Equal(4, Parties.MembersOf(Parties.Of(master.CharacterId)!).Count);
    }
}
