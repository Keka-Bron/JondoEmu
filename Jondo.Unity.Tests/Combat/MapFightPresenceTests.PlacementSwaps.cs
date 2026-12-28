using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public sealed partial class MapFightPresenceTests
{
    private sealed class SwapBoard : IDisposable
    {
        private readonly FightFixture _fixture = new();
        internal FightInstance Fight => _fixture.Fight;
        internal Recipient Requester { get; } = new(Person, Arena, Id);
        internal Recipient Target { get; } = new(Person + 1, Arena, Id);
        internal Recipient Other { get; } = new(Person + 2, Arena, Id);

        internal SwapBoard()
        {
            Fight.BluePlacementCells.AddRange([300, 314]);
            Fight.Buscar(Person).CellId = 300;
            Fight.Azul.Add(new() { Id = Person + 1, CurrentHP = 100, CellId = 314 });
            Fight.Rojo.Add(new() { Id = Person + 2, CurrentHP = 100, CellId = 100, TeamId = 1 });
            foreach (var peer in new[] { Requester, Target, Other }) peer.Session.State.IsInFight = true;
        }

        internal async Task<int> Offer(long entity = Person + 1)
        {
            await Send(Requester, new FightPlacementPositionRequest(entity, 314));
            var offer = Assert.IsType<FightPlacementSwapPositionsOfferEvent>(Assert.Single(Requester.Sequence));
            Assert.Equal(new FightPlacementSwapPositionsOfferEvent(Person + 1, offer.RequestId, Person), Assert.Single(Target.Sequence));
            Assert.Empty(Other.Sequence);
            return offer.RequestId;
        }

        internal (int, int) Cells => (Fight.Buscar(Person).CellId, Fight.Buscar(Person + 1).CellId);

        public void Dispose()
        {
            Other.Dispose();
            Target.Dispose();
            Requester.Dispose();
            _fixture.Dispose();
        }
    }

    private static async Task Send(Recipient from, GameRequest request)
        => Assert.Equal(GameEntryResult.Handled, await DispatchPlacement(from.Session, request));

    [Fact]
    public async Task Placement_swap_survives_a_third_fighters_answers_and_is_accepted_once()
    {
        using var board = new SwapBoard();
        int id = await board.Offer();
        await Send(board.Other, new FightPlacementSwapPositionsCancelRequest(id));
        await Send(board.Other, new FightPlacementSwapPositionsAcceptRequest(id));
        Assert.IsType<FightPlacementSwapPositionsErrorEvent>(Assert.Single(board.Other.Sequence));
        Assert.Single(board.Requester.Sequence);
        Assert.Single(board.Target.Sequence);
        Assert.Equal((300, 314), board.Cells);

        await Send(board.Target, new FightPlacementSwapPositionsAcceptRequest(id));
        Assert.Equal((314, 300), board.Cells);
        foreach (var peer in new[] { board.Requester, board.Target, board.Other })
        {
            var update = Assert.IsType<EntitiesDispositionEvent>(Assert.Single(peer.Sequence.Skip(1)));
            Assert.Contains(update.Added, p => p.EntityId == Person && p.CellId == 314);
            Assert.Contains(update.Added, p => p.EntityId == Person + 1 && p.CellId == 300);
        }
        await Send(board.Target, new FightPlacementSwapPositionsAcceptRequest(id));
        Assert.IsType<FightPlacementSwapPositionsErrorEvent>(Assert.Single(board.Target.Sequence.Skip(2)));
        Assert.Equal((314, 300), board.Cells);
    }

    [Theory]
    [InlineData(328, 300, 328)] // A free cell: he goes, the player stays.
    [InlineData(300, 314, 300)] // The player's own: they change places.
    [InlineData(100, 300, 314)] // Not a cell of the side's.
    public async Task The_leader_places_an_ally_nobody_plays(int cell, int player, int ally)
    {
        using var board = new SwapBoard();
        board.Fight.BluePlacementCells.Add(328);
        board.Fight.Buscar(Person + 1).IsMonster = true;
        await Send(board.Requester, new FightPlacementPositionRequest(Person + 1, cell));
        Assert.Equal((player, ally), board.Cells);
    }

    [Fact]
    public async Task An_ally_somebody_plays_is_not_placed_by_the_leader()
    {
        using var board = new SwapBoard();
        board.Fight.BluePlacementCells.Add(328);
        await Send(board.Requester, new FightPlacementPositionRequest(Person + 1, 328));
        Assert.Equal((300, 314), board.Cells);
        Assert.Empty(board.Requester.Sequence);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Placement_swap_withdrawal_or_refusal_only_notifies_the_pair(bool withdraw)
    {
        using var board = new SwapBoard();
        int id = await board.Offer(Person); // Picking the occupied cell asks the same ally.
        var caller = withdraw ? board.Requester : board.Target;
        await Send(caller, new FightPlacementSwapPositionsCancelRequest(id));
        await Send(caller, new FightPlacementSwapPositionsCancelRequest(id));
        var cancelled = new FightPlacementSwapPositionsCancelledEvent(caller.Session.CharacterId, id);
        Assert.Equal(cancelled, Assert.Single(board.Requester.Sequence.Skip(1)));
        Assert.Equal(cancelled, Assert.Single(board.Target.Sequence.Skip(1)));
        await Send(board.Target, new FightPlacementSwapPositionsAcceptRequest(id));
        Assert.IsType<FightPlacementSwapPositionsErrorEvent>(Assert.Single(board.Target.Sequence.Skip(2)));
        Assert.Empty(board.Other.Sequence);
        Assert.Equal((300, 314), board.Cells);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Queued_placement_swap_answer_cannot_move_fighters_or_flush_an_end(bool accept, bool pendingEnd)
    {
        using var board = new SwapBoard();
        int id = await board.Offer();
        await board.Fight.Turno.WaitAsync();
        Task queued;
        try
        {
            queued = Send(board.Target, accept ? new FightPlacementSwapPositionsAcceptRequest(id) : new FightPlacementSwapPositionsCancelRequest(id));
            Assert.False(queued.IsCompleted);
            if (pendingEnd) board.Fight.FinPendiente = 1;
            else board.Fight.StartFight();
        }
        finally { board.Fight.Turno.Release(); }
        await queued.WaitAsync(TimeSpan.FromSeconds(5));
        if (accept) Assert.IsType<FightPlacementSwapPositionsErrorEvent>(Assert.Single(board.Target.Sequence.Skip(1)));
        else Assert.Single(board.Target.Sequence);
        Assert.Single(board.Requester.Sequence);
        Assert.Empty(board.Other.Sequence);
        Assert.Equal((300, 314), board.Cells);
        Assert.Equal(pendingEnd ? 1 : 0, board.Fight.FinPendiente);
    }

    [Fact]
    public async Task Placement_swap_with_a_bot_moves_both_immediately()
    {
        using var board = new SwapBoard();
        board.Fight.Buscar(Person + 1).IsBot = true;
        await Send(board.Requester, new FightPlacementPositionRequest(Person, 314));
        Assert.IsType<EntitiesDispositionEvent>(Assert.Single(board.Requester.Sequence));
        Assert.Equal((314, 300), board.Cells);
    }

    /// <summary>
    /// A click on one's own hero names him with the cell he stands on, before the client marks him:
    /// nobody moves. Then a free cell, another hero's cell or the player's own is where he goes.
    /// </summary>
    [Fact]
    public async Task Picking_up_a_hero_moves_nobody_until_a_cell_is_chosen()
    {
        using var board = new SwapBoard();
        var (hero, second) = (Person + 11, Person + 12);
        board.Fight.BluePlacementCells.AddRange([328, 342, 356]);
        board.Fight.Azul.Add(new() { Id = hero, CurrentHP = 100, CellId = 328, DrivenBy = Person });
        board.Fight.Azul.Add(new() { Id = second, CurrentHP = 100, CellId = 342, DrivenBy = Person });
        (int, int, int) Cells() => (board.Fight.Buscar(Person).CellId, board.Fight.Buscar(hero).CellId, board.Fight.Buscar(second).CellId);

        await Send(board.Requester, new FightPlacementPositionRequest(hero, 328));
        Assert.Equal((300, 328, 342), Cells());
        Assert.Empty(board.Requester.Sequence);

        await Send(board.Requester, new FightPlacementPositionRequest(hero, 356));
        Assert.Equal((300, 356, 342), Cells());
        await Send(board.Requester, new FightPlacementPositionRequest(hero, 342));
        Assert.Equal((300, 342, 356), Cells());
        await Send(board.Requester, new FightPlacementPositionRequest(hero, 300));
        Assert.Equal((342, 300, 356), Cells());
        await Send(board.Requester, new FightPlacementPositionRequest(Person, 356));   // himself, onto his hero
        Assert.Equal((356, 300, 342), Cells());
    }
}
