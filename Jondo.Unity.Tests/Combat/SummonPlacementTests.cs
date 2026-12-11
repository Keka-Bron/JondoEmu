using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public sealed class SummonPlacementTests
{
    private const long KwakwaMap = 64749568;
    private const int Kwakwa = 2995, Kwarmada = 29789, Bwak = 3282;

    private static Fighter Monster(long id, int template, int cell) => new()
    {
        Id = id, MonsterId = template, IsMonster = true, CellId = cell, Level = 50,
        MaxHP = 5000, CurrentHP = 5000, MaxAP = 12, CurrentAP = 12, MaxMP = 5, CurrentMP = 5,
    };

    private static (FightInstance Fight, Fighter Boss) Board(int bossCell = 400)
    {
        MapManager.Initialize();
        Assert.NotNull(MapManager.GetFightWalkable(KwakwaMap));
        Assert.NotNull(Summons.De(Bwak, 1));
        var boss = Monster(-1, Kwakwa, bossCell);
        var fight = new FightInstance(2995, KwakwaMap);
        fight.AddPlayer(new Fighter
        {
            Id = 9_935_2995, CellId = 411, Level = 50, MaxHP = 5000, CurrentHP = 5000,
            MaxAP = 12, CurrentAP = 12, MaxMP = 5, CurrentMP = 5,
        });
        fight.AddMonster(boss);
        fight.StartFight();
        return (fight, boss);
    }

    [Theory]
    [InlineData(289)]
    [InlineData(348)]
    [InlineData(432)]
    [InlineData(487)]
    [InlineData(554)]
    public async Task Kwakwas_four_bwaks_stay_on_the_floor_when_he_is_at_the_edge(int bossCell)
    {
        var (fight, boss) = Board(bossCell);
        var floor = MapManager.GetFightWalkable(fight.ArenaMapId);
        Assert.Contains(bossCell, floor);
        Assert.Equal(4, SpellEffects.De(Kwarmada, 1).Count(row => row.EffectId == 181));

        // These four outcomes are selected before any Bwak is born. Their initially shared
        // cell becomes occupied and the later births must find other legal floor cells.
        await FightHandler.AplicarEfectosAsync(null, fight, boss, Kwarmada, 1, boss,
            EffectEngine.AlLanzar, boss.CellId, armar: false);

        var summons = fight.Todos.Where(f => f.EsInvocado && f.Invocador == boss.Id).ToArray();
        Assert.Equal(new[] { 3281, 3282, 3283, 3284 }, summons.Select(f => f.MonsterId).OrderBy(id => id));
        Assert.All(summons, summon => Assert.Contains(summon.CellId, floor));
        Assert.Equal(summons.Length, summons.Select(f => f.CellId).Distinct().Count());
        Assert.DoesNotContain(summons, summon => summon.CellId == boss.CellId || summon.CellId == 411);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_empty_or_dying_occupied_cell_outside_the_floor_cannot_receive_a_summon(bool dying)
    {
        const int outside = 362;
        var (fight, boss) = Board();
        var floor = MapManager.GetFightWalkable(fight.ArenaMapId);
        Assert.DoesNotContain(outside, floor);
        if (dying)
        {
            var fallen = Monster(-2, Bwak, outside);
            fallen.Muriendo = true;
            fight.AddMonster(fallen);
        }

        var summon = await FightHandler.SummonAsync(null, fight, boss, Bwak, 1, outside);

        Assert.NotNull(summon);
        Assert.Contains(summon.CellId, floor);
        Assert.NotEqual(outside, summon.CellId);
    }

    [Fact]
    public async Task A_dying_fighter_can_still_be_replaced_on_its_walkable_cell()
    {
        const int cell = 348;
        var (fight, boss) = Board();
        var fallen = Monster(-2, Bwak, cell);
        fallen.Muriendo = true;
        fight.AddMonster(fallen);

        var summon = await FightHandler.SummonAsync(null, fight, boss, Bwak, 1, cell);

        Assert.NotNull(summon);
        Assert.Equal(cell, summon.CellId);
    }

    [Fact]
    public async Task An_occupied_edge_cell_uses_a_walkable_neighbor()
    {
        const int cell = 348;
        var (fight, boss) = Board(cell);
        var floor = MapManager.GetFightWalkable(fight.ArenaMapId);
        Assert.DoesNotContain(MapGeometry.GetNeighbors(cell).First(), floor);

        var summon = await FightHandler.SummonAsync(null, fight, boss, Bwak, 1, cell);

        Assert.NotNull(summon);
        Assert.Contains(summon.CellId, floor);
        Assert.NotEqual(cell, summon.CellId);
    }

    [Fact]
    public async Task No_free_floor_nearby_means_no_summon()
    {
        const int cell = 348;
        var (fight, boss) = Board(cell);
        var floor = MapManager.GetFightWalkable(fight.ArenaMapId);
        long id = -2;
        foreach (int neighbor in floor.Where(c => c != cell && MapGeometry.Distance(cell, c) <= 2))
            fight.AddMonster(Monster(id--, Bwak, neighbor));

        var summon = await FightHandler.SummonAsync(null, fight, boss, Bwak, 1, cell);

        Assert.Null(summon);
        Assert.DoesNotContain(fight.Todos, f => f.EsInvocado);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(560)]
    public async Task A_cell_without_any_nearby_floor_cannot_receive_a_summon(int cell)
    {
        var (fight, boss) = Board();

        var summon = await FightHandler.SummonAsync(null, fight, boss, Bwak, 1, cell);

        Assert.Null(summon);
    }
}
