using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class InteractiveContentFlowTests
{
    [Fact]
    public async Task Only_accepting_the_current_notice_marks_its_element()
    {
        const int element = 489412;
        const long map = 153878787;
        var notice = new Readables.Readable { Document = 420, Question = 151, Accept = 152, Decline = 153 };
        await using var reader = await ClientPipe.OpenAsync(8_853_201_001, 8_853_201_001, map);
        await using var other = await ClientPipe.OpenAsync(8_853_201_002, 8_853_201_002, map);
        var entry = new GameEntryService(reader.Session, new GameEntryBackend());
        async Task Open(ClientPipe pipe)
        {
            await ReadingItemHandler.ReadElementAsync(pipe.Session, element, notice);
            Assert.Equal(new InteractiveUsedEvent(true, element, 0, Readables.Skill, pipe.Session.CharacterId), await pipe.NextEvent<InteractiveUsedEvent>());
            Assert.Equal(new DocumentReadingBeginEvent(420), await pipe.NextEvent<DocumentReadingBeginEvent>());
            var question = await pipe.NextEvent<NpcDialogQuestionEvent>();
            Assert.Equal(151, question.MessageId);
            Assert.Equal(new[] {152, 153}, question.VisibleReplies.Select(r => r.ReplyId));
            Assert.DoesNotContain(element, pipe.Session.State.ElementsUsed);
        }

        await Open(other);
        await Open(reader);
        await reader.DispatchAsync(new NpcDialogReplyRequest(153), entry);
        Assert.Equal(DialogType.DialogDialog, (await reader.NextEvent<DialogLeaveEvent>()).DialogType);
        Assert.False(await ReadingItemHandler.ReplyToNoticeAsync(reader.Session, 152));
        await Open(reader);
        await reader.DispatchAsync(new DialogLeaveRequest(), entry);
        await reader.NextEvent<DialogLeaveEvent>();
        Assert.False(await ReadingItemHandler.ReplyToNoticeAsync(reader.Session, 152));
        await Open(reader);
        reader.Session.State.MapId = map + 1;
        reader.Session.State.MapId = map;
        Assert.False(await ReadingItemHandler.ReplyToNoticeAsync(reader.Session, 152));
        await Open(reader);
        await reader.DispatchAsync(new NpcDialogReplyRequest(152), entry);
        Assert.Equal(DialogType.DialogDialog, (await reader.NextEvent<DialogLeaveEvent>()).DialogType);
        Assert.Contains(element, reader.Session.State.ElementsUsed);
        Assert.DoesNotContain(element, other.Session.State.ElementsUsed);
        Assert.False(await ReadingItemHandler.ReplyToNoticeAsync(reader.Session, 152));
    }

    [Fact]
    public async Task A_plain_notice_opens_and_closes_as_a_book()
    {
        const long map = 153878787;
        const int element = 489412;
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        await using var pipe = await ClientPipe.OpenAsync(8_853_201_003, 8_853_201_003, map);
        var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
        int skill = Interactives.SkillInstanceOf(element);
        await pipe.DispatchAsync(new InteractiveUseRequest(skill + 1, element, null), entry);
        Assert.DoesNotContain(element, pipe.Session.State.ElementsUsed);
        await pipe.DispatchAsync(new InteractiveUseRequest(skill, element, null), entry);
        Assert.Equal(element, (await pipe.NextEvent<InteractiveUsedEvent>()).ElementId);
        Assert.Equal(new DocumentReadingBeginEvent(420), await pipe.NextEvent<DocumentReadingBeginEvent>());
        Assert.Contains(element, pipe.Session.State.ElementsUsed);
        await pipe.DispatchAsync(new DialogLeaveRequest(), entry);
        Assert.Equal(DialogType.DialogBook, (await pipe.NextEvent<DialogLeaveEvent>()).DialogType);
        Assert.False(pipe.Session.State.DocumentOpen);
    }

    [Fact]
    public async Task The_piano_reverses_only_the_clickers_obstacle_on_the_same_map_visit()
    {
        const long map = 95685123;
        const int piano = 471368, door = 471367;
        Interactives.Initialize();
        InteractiveRegistry.Initialize();
        await using var staying = await ClientPipe.OpenAsync(8_853_201_004, 8_853_201_004, map);
        await using var leaving = await ClientPipe.OpenAsync(8_853_201_005, 8_853_201_005, map);
        foreach (var pipe in new[] { leaving, staying })
        {
            await pipe.DispatchAsync(new InteractiveUseRequest(Interactives.SkillInstanceOf(piano), piano, null),
                new GameEntryService(pipe.Session, new GameEntryBackend()));
            Assert.Equal(piano, (await pipe.NextEvent<InteractiveUsedEvent>()).ElementId);
            Assert.Equal(new StatedElement(door, 291, 1, false), (await pipe.NextEvent<StatedElementUpdatedEvent>()).StatedElement);
            Assert.Equal(new MapObstacle(277, MapObstacleState.ObstacleOpened), Assert.Single((await pipe.NextEvent<MapObstacleUpdateEvent>()).Obstacles));
        }
        leaving.Session.State.MapId++;
        leaving.Session.State.MapId = map;
        // The authored piano closes after ten seconds (the normal read timeout is ten too).
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.Equal(new StatedElement(door, 291, 0, false), (await staying.NextEvent<StatedElementUpdatedEvent>()).StatedElement);
        Assert.Equal(new MapObstacle(277, MapObstacleState.ObstacleClosed), Assert.Single((await staying.NextEvent<MapObstacleUpdateEvent>()).Obstacles));
        await leaving.Quiet();
    }
}
