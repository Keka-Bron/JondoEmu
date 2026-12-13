using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// The ship of the Ouginaks: element 538607 on the Asse coast, Amakna [12,3], and 538606 on the
/// Pack's Coast [7,-66]. Without a route the server left both inert, so the ship could not be
/// clicked and the Ouginak temple could only be reached through the god's statue.
/// </summary>
[Collection("MapManager")]
public sealed class OuginakShipTests
{
    private static readonly Jondo.Unity.Protocol.Game.Wire.GameCodec Codec = new();
    private const long Amakna = 88086292, PacksCoast = 176556034;
    private const int ShipAtAmakna = 538607, ShipAtPacksCoast = 538606;
    private const int Captain = 3717;   // Capitaine Belithe

    private static bool WorldLoaded()
    {
        MapManager.Initialize();
        if (MapManager.GetMapInfo(Amakna) == null || MapManager.GetMapInfo(PacksCoast) == null) return false;
        Interactives.Initialize();
        TeleportManager.Initialize();
        InteractiveRegistry.Initialize();
        return true;
    }

    [Theory]
    [InlineData(Amakna, ShipAtAmakna, PacksCoast)]
    [InlineData(PacksCoast, ShipAtPacksCoast, Amakna)]
    public void The_ship_sails_to_the_other_shore_and_lands_on_a_walkable_cell(long map, int element, long to)
    {
        if (!WorldLoaded()) return;   // no world data

        Assert.True(TeleportManager.TryGet(map, element, out var route));
        Assert.Equal(to, route.DestinationMapId);
        Assert.Equal(184, route.SkillId);
        Assert.Contains(route.DestinationCellId, MapManager.WalkableCells[to]);
    }

    [Theory]
    [InlineData(Amakna, ShipAtAmakna)]
    [InlineData(PacksCoast, ShipAtPacksCoast)]
    public void The_ship_is_offered_to_the_client_with_Use(long map, int element)
    {
        if (!WorldLoaded()) return;   // no world data

        var ship = Assert.Single(MapInteractiveMessages.Snapshot(map, 0).Elements, e => e.ElementId == element);
        Assert.Equal(184, Assert.Single(ship.EnabledSkills).SkillId);
    }

    /// <summary>
    /// Capitaine Belithe by her ship on each shore: the ship's element is drawn as nothing a
    /// player sees (graphic 809477), and her reply is how one boards.
    /// </summary>
    [Theory]
    [InlineData(Amakna, 385, 32051, 32052, PacksCoast, 214)]
    [InlineData(PacksCoast, 186, 32052, 32051, Amakna, 371)]
    public void The_captain_on_each_shore_takes_you_to_the_other(long map, int cell, int embark, int otherShore,
                                                                 long to, int landing)
    {
        if (!WorldLoaded()) return;   // no world data
        Npcs.Initialize();

        Assert.Contains(Npcs.Of(map), spawn => spawn.NpcId == Captain && spawn.Cell == cell);
        var tree = NpcDialogues.For(Captain, map);
        Assert.NotNull(tree);
        foreach (long line in new long[] { 26684, 26685 })
        {
            Assert.Equal(embark, tree!.Line(line)!.Choice(embark)!.TeleportPassage);
            Assert.Null(tree.Line(line)!.Choice(otherShore));
        }
        Assert.True(TeleportManager.TryGetNpcPassage(map, embark, Captain, out var route));
        Assert.Equal((to, landing), (route.DestinationMapId, route.DestinationCellId));
        Assert.Contains(landing, MapManager.WalkableCells[to]);
    }

    [Fact]
    public async Task Boarding_at_Amakna_reaches_the_Packs_Coast_and_the_ship_brings_you_back()
    {
        if (!WorldLoaded()) return;   // no world data

        await using var pipe = await ClientPipe.OpenAsync(8_853_200_041, 8_853_200_041, Amakna);
        var session = pipe.Session;
        using var scope = SessionContext.Push(session);
        var entry = new GameEntryService(session, new GameEntryBackend());

        async Task<MapCurrentEvent> NextMapCurrent()
        {
            for (int i = 0; i < 20; i++)
            {
                var bytes = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
                if (Codec.Decode(bytes).Content is MapCurrentEvent current) return current;
            }
            throw new Xunit.Sdk.XunitException("no map change after boarding");
        }

        async Task Board(int element, long target)
        {
            var ship = Assert.Single(MapInteractiveMessages.Snapshot(session.MapId, session.AccountId).Elements,
                e => e.ElementId == element);
            session.State.ElementsUsed.Add(element);
            await pipe.DispatchAsync(new InteractiveUseRequest(ship.EnabledSkills[0].SkillInstanceUid, element, null), entry);
            Assert.Equal(new MapCurrentEvent(target), await NextMapCurrent());
            Assert.Equal(target, session.MapId);
            Assert.Contains(session.State.CellId, MapManager.WalkableCells[target]);
        }

        await Board(ShipAtAmakna, PacksCoast);
        await Board(ShipAtPacksCoast, Amakna);
    }
}
