using System.Threading.Channels;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>Records semantic sends, including those from the asynchronous formation worker.</summary>
internal sealed class MatchmakingClient : IGameCodec, IDisposable
{
    private readonly Channel<GameFrame> _sent = Channel.CreateUnbounded<GameFrame>();
    private long _keyUid;
    internal GameSession Session { get; }
    internal long Id => Session.CharacterId;

    internal MatchmakingClient(int number, bool inWorld = true)
    {
        Session = new GameSession(this, _ => Task.CompletedTask);
        if (!inWorld) return;
        long id = 9_200_000_000L + number;
        Session.BindAccount(id, 1);
        Session.State.CharacterId = id;
        Session.State.CharacterLevel = 200;
        Session.State.Sex = number % 2;
        Session.State.Breed = number + 1;
        Session.EnterWorld();
        Assert.True(SessionRegistry.Register(Session));
    }

    internal void GiveKey()
    {
        _keyUid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(_keyUid, Id, 8143, 1, Equipment.Bag, null));
        using var actor = SessionContext.Push(Session);
        Equipment.Add(_keyUid, 8143, 1, Equipment.Bag, null);
    }

    internal void AssertKeyKept()
    {
        Assert.Equal(1, Session.State.EquipmentItems[_keyUid].Quantity);
        Assert.Contains(DatabaseManager.LoadInventory(Id), item => item.Uid == _keyUid && item.Quantity == 1);
    }

    internal void AssertAdmitted(long room)
    {
        Assert.Equal(_keyUid, Next<ObjectDeletedEvent>().ObjectUid);
        Next<InventoryWeightEvent>();
        Next<MapChangeOrientationEvent>();
        Assert.Equal(room, Next<MapCurrentEvent>().MapId);
        Assert.False(Session.State.EquipmentItems.ContainsKey(_keyUid));
        Assert.DoesNotContain(DatabaseManager.LoadInventory(Id), item => item.Uid == _keyUid);
        Assert.Equal(room, Session.MapId);
        Assert.Equal(room, DungeonProgress.SavedRoom(Id, DungeonManager.Get(8)!));
    }

    internal Parties.Party PartyWith(params MatchmakingClient[] others)
    {
        var party = Parties.Create(Id);
        foreach (var member in others)
        {
            Assert.True(Parties.Invite(party, member.Id, Id));
            Assert.True(Parties.Accept(party, member.Id));
        }
        return party;
    }

    internal async Task Send(GameRequest request, int uid = -9)
    {
        using var turn = await Session.EnterTurnAsync();
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchTypedAsync(Session,
            new(request, uid), new(Session, new GameEntryBackend())));
    }

    internal T Next<T>(int? uid = null) where T : GamePayload
    {
        Assert.True(_sent.Reader.TryRead(out var frame), $"Expected {typeof(T).Name}");
        Assert.Equal(uid, frame!.Uid);
        return Assert.IsType<T>(frame.Content);
    }

    internal async Task<DungeonMatchmakingResultEvent> Formation()
    {
        var frame = await _sent.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(frame.Uid);
        return Assert.IsType<DungeonMatchmakingResultEvent>(frame.Content);
    }

    internal void Quiet() => Assert.False(_sent.Reader.TryPeek(out _));

    public byte[] Encode(GameFrame frame)
    {
        _sent.Writer.TryWrite(frame);
        return [];
    }

    public GameFrame Decode(ReadOnlySpan<byte> payload) => throw new NotSupportedException();

    public void Dispose()
    {
        if (_keyUid != 0)
        {
            DatabaseManager.DestroyCharacterItem(Id, _keyUid, 0);
            DungeonProgress.SetRoom(Id, DungeonManager.Get(8)!, 0);
        }
        if (!Session.IsInWorld) return;
        if (Parties.Of(Id) is { } party) Parties.Dissolve(party);
        SessionRegistry.Unregister(Session);
    }
}
