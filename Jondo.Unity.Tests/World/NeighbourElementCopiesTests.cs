using System.Collections.Generic;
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

/// <summary>
/// A map lists the interactive elements of its neighbours that hang over its border, and the client clamps their
/// cell onto it: a tenth of all elements stood on cell 559, the grid's corner, and could not be gathered from any
/// cell («Acción imposible»). The data adds the cell of its element on its own map, the one the official server
/// sends, and where that map lies (AssetImport/element_copies.py); the reach is measured there.
/// </summary>
[Collection("MapManager")]
public class NeighbourElementCopiesTests
{
    // An oak (drawing 652) growing on cell 221 of 188743683; 188744194, the map up and to the right of it, draws
    // its top over its lower left border.
    private const long OakMap = 188743683, OverTheBorder = 188744194;
    private const int Oak = 514613, OakCell = 221;

    private static void Load()
    {
        if (MapManager.GetMapInfo(OakMap) == null) MapManager.Initialize();
        SkillManager.Initialize();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
    }

    [Fact]
    public void A_copy_has_the_cell_of_its_element_on_its_own_map()
    {
        Load();
        var own = Interactives.ByElementId(OakMap, Oak);
        Assert.Equal((OakCell, OakCell, false), (own.Cell, own.HomeCell, own.IsCopy));

        var copy = Interactives.ByElementId(OverTheBorder, Oak);
        Assert.True(copy.IsCopy);
        // The client's own cell stays (559, the corner it clamps a copy of a map below to); its home cell is added.
        Assert.Equal((559, OakCell, OakMap, -1, 1), (copy.Cell, copy.HomeCell, copy.HomeMapId, copy.HomeDx, copy.HomeDy));
    }

    [Fact]
    public void The_oak_is_gathered_next_to_its_cell_and_not_from_the_map_it_hangs_over()
    {
        Load();
        Assert.True(Resources.TryGet(OakMap, Oak, out var oak));
        Assert.True(GatheringHandler.InReach(MapManager.GetNearestWalkableCell(OakMap, OakCell), oak));

        // Its trunk is in the middle of the map down and to the left: no cell of this one reaches it.
        Assert.True(Resources.TryGet(OverTheBorder, Oak, out var top));
        Assert.Equal((559, OakCell), (top.Cell, top.HomeCell));
        Assert.DoesNotContain(Enumerable.Range(0, 560), cell => GatheringHandler.InReach(cell, top));
    }

    [Fact]
    public void A_copy_and_its_element_are_one_plant()
    {
        Load();
        Assert.True(Resources.TryGet(OverTheBorder, Oak, out var top));
        var held = Resources.TryHold(top, 8_810_100_390);
        Assert.NotNull(held);
        try
        {
            Assert.Equal(ResourceState.Busy, Resources.StateOf(OakMap, Oak));
            Assert.Contains(Resources.SameOnMaps(top), r => r.MapId == OakMap);
        }
        finally { Resources.Release(held!); }
        Assert.Equal(ResourceState.Full, Resources.StateOf(OverTheBorder, Oak));
    }

    /// <summary>A tree on the first cell of a row of the map to the right is in reach from the last cell of that row.</summary>
    [Fact]
    public void A_copy_just_past_the_border_is_in_reach_from_the_edge()
    {
        SkillManager.Initialize();
        var copy = new Resources.Resource { MapId = 1, ElementId = 1, Cell = 293, SkillId = 40, HomeMapId = 2, HomeCell = 280, HomeDx = 1 };
        Assert.True(SkillManager.TryGet(40, out var woodcutting));
        Assert.Equal(1, woodcutting.Range);
        Assert.True(GatheringHandler.InReach(293, copy));    // row 20, last column
        Assert.False(GatheringHandler.InReach(280, copy));   // row 20, first column: a whole map away
        Assert.False(GatheringHandler.InReach(291, copy));
    }

    /// <summary>
    /// The official server sends a neighbour's resource as not of this map, with the cell it has on its own (974 of
    /// the 974 that the packet captures show): the client does not walk to the border for what cannot be gathered there.
    /// </summary>
    [Fact]
    public async Task A_resource_over_the_border_is_declared_as_not_of_this_map()
    {
        Load();
        InteractiveRegistry.Initialize();
        await using var player = await ClientPipe.OpenAsync(8_810_100_391, 8_810_100_391, OverTheBorder, "Map-Oak");
        using var scope = SessionContext.Push(player.Session);

        var (elements, states) = MapInteractiveMessages.Snapshot(OverTheBorder, player.Session.AccountId);
        Assert.False(Assert.Single(elements, e => e.ElementId == Oak).OnCurrentMap);
        Assert.Equal(new StatedElement(Oak, OakCell, 0, false), Assert.Single(states, s => s.ElementId == Oak) with { State = 0 });

        (elements, states) = MapInteractiveMessages.Snapshot(OakMap, player.Session.AccountId);
        Assert.True(Assert.Single(elements, e => e.ElementId == Oak).OnCurrentMap);
        Assert.Equal(new StatedElement(Oak, OakCell, 0, true), Assert.Single(states, s => s.ElementId == Oak) with { State = 0 });
    }

    /// <summary>
    /// Every resource of a map can be gathered from some cell of it, but for those the map itself walls off: on fight
    /// boards, and the scenery behind the rocks of a few closed maps.
    /// </summary>
    [Fact]
    public void Every_resource_of_a_map_is_in_reach_from_a_cell_of_it()
    {
        Load();
        var walledOff = Interactives.MapIds.Distinct().SelectMany(Resources.On)
            .Where(r => !r.IsCopy && !Cells(r.MapId).Any(cell => GatheringHandler.InReach(cell, r)))
            .Select(r => r.MapId).Distinct().Order().ToArray();
        Assert.Equal(WalledOff, walledOff);

        static IEnumerable<int> Cells(long map)
            => MapManager.GetStandable(map) ?? MapManager.WalkableCells.GetValueOrDefault(map) ?? (IEnumerable<int>)[];
    }

    private static readonly long[] WalledOff =
    [
        84414981, 99752449, 99752705, 99752707, 122683907, 122684931, 126225166, 168691712, 168691714,
        168691716, 197004288, 197004290, 197004292, 197004294, 197004296, 206965760, 206965762, 206965764,
        206965766, 206966018, 209455114, 223613963, 223614475, 223617546, 224791299, 224791301, 224791303,
        224791305, 224791307,
    ];
}
