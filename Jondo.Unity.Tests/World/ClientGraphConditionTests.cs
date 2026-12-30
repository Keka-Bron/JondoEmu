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

/// <summary>What the client's world graph hangs its conditions on: an element's state, the shape one has, and the
/// things of Frigost that are clicked and lead nowhere but to death.</summary>
[Collection("MapManager")]
public class ClientGraphConditionTests
{
    private static void LoadWorld()
    {
        MapManager.Initialize();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveMessages.Forget();
        InteractiveTriggers.Forget();
        InteractiveRegistry.Initialize();
    }

    private static Task Click(GameSession session, long map, int element)
    {
        session.State.MapId = map;
        session.State.CellId = Interactives.ByElementId(map, element).Cell;
        return InteractiveActionHandler.UseAsync(session, new InteractiveUseRequest(Interactives.SkillInstanceOf(element), element, null));
    }

    [Theory]
    [InlineData(8_812_303_001, 54173008, 480626, 0, 14219)]      // a road sign of the Bu Fissure
    [InlineData(8_812_303_002, 108794633, 480781, 14255, 14222)] // a potion of the Winter Gardens, with the funnel
    [InlineData(8_812_303_003, 109314048, 480775, 14256, 14223)] // a crate of the Tapan Wall, with the mittens
    [InlineData(8_812_303_004, 108922645, 480774, 14257, 14229)] // a hide, with the leather cutter
    [InlineData(8_812_303_005, 108004873, 480723, 14258, 14230)] // a frozen weapon, with the crow beak
    [InlineData(8_812_303_006, 112461060, 480730, 14259, 14260)] // a marble, with the magnifying glass
    [InlineData(8_812_303_007, 60036608, 480715, 0, 14220)]      // Dremoan's rot
    [InlineData(8_812_303_008, 62128640, 480641, 0, 14221)]      // a worm of the hive
    [InlineData(8_812_303_009, 54160713, 457993, 0, 14218)]      // a chest of the Cradle of Alma
    public async Task A_thing_of_Frigost_gives_its_piece_to_whoever_has_the_tool(long id, long map, int element, int tool, int piece)
    {
        LoadWorld();
        await using var player = await ClientPipe.OpenAsync(id, id, map, "Collector");
        using var scope = SessionContext.Push(player.Session);
        var offered = MapInteractiveMessages.Snapshot(map, id).Elements.Single(e => e.ElementId == element);
        Assert.NotEmpty(offered.EnabledSkills);
        if (tool != 0)
        {
            await Click(player.Session, map, element);
            Assert.Equal(0, Equipment.HowMany(player.Session, piece));
            Equipment.Add(player.Session, id + 500, tool, 1, Equipment.Bag, null);
        }
        await Click(player.Session, map, element);
        await Click(player.Session, map, element); // not ready again yet
        Assert.Equal(1, Equipment.HowMany(player.Session, piece));
        Assert.Equal(map, player.Session.MapId);
    }

    [Fact]
    public async Task The_five_crates_make_the_prototype()
    {
        LoadWorld();
        const long id = 8_812_303_020;
        await using var player = await ClientPipe.OpenAsync(id, id, 112984066, "Assembler");
        using var scope = SessionContext.Push(player.Session);
        Equipment.Add(player.Session, id + 1, 14256, 1, Equipment.Bag, null);
        for (int crate = 14223; crate < 14227; crate++) Assert.True(await Equipment.GiveAsync(player.Session, crate, 1));
        await Click(player.Session, 112984066, 480801);
        Assert.Equal((0, 1), (Equipment.HowMany(player.Session, 14228), Equipment.HowMany(player.Session, 14223)));
        Assert.True(await Equipment.GiveAsync(player.Session, 14227, 1));
        await Click(player.Session, 112984066, 480801);
        Assert.Equal((1, 0), (Equipment.HowMany(player.Session, 14228), Equipment.HowMany(player.Session, 14223)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1040, true)]  // the striped cat, bones 225
    [InlineData(884, false)]  // a camouflage, bones 761
    public async Task Only_a_cat_goes_through_the_shop_s_cat_door(int appearance, bool through)
    {
        LoadWorld();
        long id = 8_812_303_030 + appearance;
        await using var player = await ClientPipe.OpenAsync(id, id, 103547392, "Tomcat");
        using var scope = SessionContext.Push(player.Session);
        if (appearance != 0)
            Equipment.Create(player.Session, 2062, 1, [new Equipment.ItemEffect(SlotLooks.ChangesAppearance, appearance, 0, 0)])!
                .Position = SlotLooks.RoleplayBuffer;
        await TeleportHandler.UseAsync(player.Session, 502537, 184);
        Assert.Equal(through ? 103547394 : 103547392, player.Session.MapId);
    }

    [Fact]
    public async Task The_crypt_s_door_opens_with_its_grille()
    {
        LoadWorld();
        const long id = 8_812_303_040, crypt = 83101184;
        await using var player = await ClientPipe.OpenAsync(id, id, crypt, "Digger");
        using var scope = SessionContext.Push(player.Session);
        Assert.False(ItemCriteria.Holds("MI=464015,1"));
        Assert.True(ItemCriteria.Holds("MI=464015,0"));
        await TeleportHandler.UseAsync(player.Session, 463969, 114);
        Assert.Equal(crypt, player.Session.MapId);
        Assert.True(await InteractiveTriggers.ActivateAsync(crypt, 502036));
        Assert.True(ItemCriteria.Holds("MI=464015,1"));
        await TeleportHandler.UseAsync(player.Session, 463969, 114);
        Assert.Equal(83102218, player.Session.MapId);
        InteractiveTriggers.Forget();
    }

    /// <summary>A door that leads two ways, each under its own condition, has both.</summary>
    [Theory]
    [InlineData(106695186, 482623, 106696210)]
    [InlineData(106695186, 482623, 106694162)]
    [InlineData(164889088, 503076, 164889090)]
    [InlineData(164889088, 503076, 164890112)]
    [InlineData(210764546, 520628, 211295238)]
    [InlineData(210764546, 520628, 211291140)]
    [InlineData(211291140, 520629, 206047751)]
    [InlineData(211291140, 520629, 210764546)]
    [InlineData(88085773, 473019, 156762120)]
    [InlineData(88085773, 473019, 156893704)]
    [InlineData(203689222, 517975, 201850880)]
    [InlineData(203689222, 517975, 202246150)]
    [InlineData(203689222, 517976, 201588736)]
    [InlineData(203689222, 517976, 201850882)]
    [InlineData(203689222, 517977, 202117632)]
    [InlineData(203689222, 517977, 201458178)]
    [InlineData(203689222, 518028, 201326592)]
    [InlineData(203689222, 518028, 201588736)]
    [InlineData(239081984, 539864, 239079430)]
    [InlineData(239081984, 539864, 239080960)]
    public void A_door_with_two_ways_has_both(long map, int element, long to)
    {
        LoadWorld();
        Assert.True(TeleportManager.TryGet(map, element, out var route));
        var ways = new System.Collections.Generic.List<InteractiveTeleport>();
        for (var way = route; way != null; way = way.Otherwise) ways.Add(way);
        Assert.All(ways, way => Assert.NotEmpty(way.Criterion));
        var found = Assert.Single(ways, way => way.DestinationMapId == to);
        Assert.Contains(found.DestinationCellId, MapManager.WalkableCells[to]);
    }

    /// <summary>What only the 3.8 client draws has its row, and a 3.6 world leaves it out.</summary>
    [Theory]
    [InlineData(164889088, 541961)] // the caravan hall's door
    [InlineData(192939018, 542725)] // Saketsu's way out to the street
    [InlineData(180357120, 541950)] // the first mushroom of quest 1863
    public void An_element_of_3_8_alone_has_its_row_and_3_6_leaves_it_out(long map, int element)
    {
        LoadWorld();
        var rows = Jondo.Unity.World.Content.TeleportContent.Load(Jondo.Unity.Launcher.Paths.ContentFile(Jondo.Unity.World.Content.TeleportContent.AuthoredFile)).Rows;
        Assert.True(InteractiveMessages.Of(map, element) != null || rows.Any(row => row.Key.SourceMapId == map && row.Key.ElementId == element));
        if (Interactives.ByElementId(map, element).Id != 0) return; // a 3.8 world
        Assert.DoesNotContain(MapInteractiveMessages.Snapshot(map, 0).Elements, e => e.ElementId == element);
    }

    [Fact]
    public void The_grocery_sells_the_five_tools_for_ice_kamas()
    {
        NpcShops.Initialize();
        Assert.Equal(Enumerable.Range(14255, 5), NpcShops.CatalogueOf(1992));
        var pricing = NpcShops.AuthoredPricingOf(1992)!;
        Assert.Equal(11196, pricing.TokenGid);
        Assert.All(Enumerable.Range(14255, 5), tool => Assert.Equal(10, pricing.Prices[tool]));
    }
}
