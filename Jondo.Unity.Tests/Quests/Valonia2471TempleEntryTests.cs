using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

[Collection("MapManager")]
public sealed class Valonia2471TempleEntryTests
{
    private const long Outside = 223481613, Temple = 226492929;
    private const int Door = 529079;

    [Fact]
    public void The_native_temple_door_loads_without_class_or_quest_restrictions_and_round_trips()
    {
        var messages = new List<string>();
        var store = TeleportContent.Load(Paths.ContentFile(TeleportContent.AuthoredFile), messages.Add);
        Assert.Empty(messages);
        Assert.True(store.TryGet(new PassageKey(Outside, Door), out var row));
        var passage = row.Value;
        Assert.Equal(468, passage.SourceCell);
        Assert.Equal(69821, passage.GfxId);
        Assert.Equal(184, passage.SkillId);
        Assert.Equal(TeleportContent.DefaultType, passage.InteractiveType);
        Assert.Equal(Temple, passage.DestinationMapId);
        // The native graph supplies the destination map, not its arrival cell.
        Assert.Equal(436, passage.DestinationCell);
        Assert.Equal(0, passage.NpcId);
        Assert.Empty(passage.Criterion);
        Assert.Null(passage.Alternatives);
        Assert.Equal(0, passage.InsteadMapId);
        Assert.Equal(ContentLayer.Authored, row.From.Layer);
        Assert.Empty(TeleportContent.Complaints(new[] { passage }));

        string path = Path.Combine(Path.GetTempPath(), "jondo-valonia-temple-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            // Save only this route: this regression does not assert order preservation
            // by the global serializer for unrelated multi-destination doors.
            TeleportContent.Save(path, new[] { passage }, Array.Empty<PassageKey>());
            var reloaded = TeleportContent.Load(path, messages.Add);
            Assert.Empty(messages);
            Assert.Equal(1, reloaded.Count);
            Assert.True(reloaded.TryGet(new PassageKey(Outside, Door), out var again));
            Assert.Equal(JsonSerializer.Serialize(passage), JsonSerializer.Serialize(again.Value));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_real_registry_advertises_one_traversal_and_resolves_the_visible_door()
    {
        if (MapManager.GetMapInfo(Outside) == null) MapManager.Initialize();
        Assert.NotNull(MapManager.GetMapInfo(Outside));
        Assert.NotNull(MapManager.GetMapInfo(Temple));
        var session = GameSession.SinSocket();
        session.State.MapId = Outside;
        session.State.CharacterLevel = 200;
        using var context = SessionContext.Push(session);
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveWays.Forget();
        InteractiveRegistry.Initialize();
        Assert.True(TeleportManager.TryGet(Outside, Door, out var route));
        Assert.Equal(Temple, route.DestinationMapId);
        Assert.Equal(436, route.DestinationCellId);
        Assert.Equal(-1, route.InteractiveType);
        Assert.Empty(route.Criterion);
        var snapshot = MapInteractiveMessages.Snapshot(Outside, 0);
        var declaration = Assert.Single(snapshot.Elements, e => e.ElementId == Door);
        var skill = Assert.Single(declaration.EnabledSkills);
        Assert.Equal(184, skill.SkillId);
        Assert.True(InteractiveRegistry.TryResolveUse(Outside, Door, skill.SkillInstanceUid, out _, out var action));
        Assert.Equal(InteractiveActionKind.Teleport, action.Kind);
    }
}
