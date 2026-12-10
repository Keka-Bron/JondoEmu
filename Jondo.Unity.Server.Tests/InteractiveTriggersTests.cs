using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class InteractiveTriggersTests
{
    private const string Content = """
        {"triggers":[
          {"map":1,"element":10,"targets":[
            {"targetMap":2,"element":20,"state":1,"timeoutSeconds":5},
            {"targetMap":3,"element":30,"state":1,"timeoutSeconds":null}]},
          {"map":4,"element":40,"targets":[
            {"targetMap":2,"element":20,"state":0,"obstacles":[123]},
            {"targetMap":3,"element":30,"state":1,"timeoutSeconds":0}]},
          {"map":4,"element":41,"targets":[
            {"targetMap":2,"element":20,"state":1}]}
        ]}
        """;

    [Fact]
    public void Levers_share_targets_across_maps_and_repeated_states_do_not_refresh_timers()
    {
        var engine = InteractiveTriggers.Engine.Parse(Content);
        var first = engine.Find(1, 10)!;
        var second = engine.Find(4, 40)!;
        Assert.True(engine.HasObstacle(2, 123, InteractiveTriggers.ClosedState));
        var changes = engine.Apply(first);
        Assert.Equal(2, changes.Length);
        Assert.Equal(5, changes[0].TimeoutSeconds);
        Assert.Equal(0, changes[1].TimeoutSeconds);
        Assert.Equal(new[] { 123 }, changes[0].Target.Obstacles);
        Assert.Equal(1, engine.State(changes[0].Target));
        Assert.False(engine.HasObstacle(2, 123, InteractiveTriggers.ClosedState));
        Assert.Empty(engine.Apply(first));

        var close = Assert.Single(engine.Apply(second));
        Assert.Equal(0, close.State);
        Assert.True(engine.HasObstacle(2, 123, InteractiveTriggers.ClosedState));
        Assert.Null(engine.Expire(changes[0]));
        var reopen = Assert.Single(engine.Apply(engine.Find(4, 41)!));
        Assert.Equal(1, engine.State(reopen.Target));
        Assert.Null(engine.Expire(changes[0]));
    }

    [Fact]
    public void Expiration_closes_the_target_and_indefinite_actions_have_no_timeout()
    {
        var engine = InteractiveTriggers.Engine.Parse(Content);
        var changes = engine.Apply(engine.Find(1, 10)!);
        var closed = engine.Expire(changes[0]);
        Assert.NotNull(closed);
        Assert.Equal(0, closed.Value.State);
        Assert.Equal(0, engine.State(changes[0].Target));
        Assert.Equal(1, engine.State(changes[1].Target));
    }

    [Fact]
    public void Conflicting_shared_target_definitions_are_rejected()
    {
        const string json = """
          {"triggers":[
            {"map":1,"element":10,"targets":[{"element":20,"state":1,"obstacles":[10]}]},
            {"map":1,"element":11,"targets":[{"element":20,"state":0,"obstacles":[11]}]}
          ]}
          """;
        Assert.Throws<InvalidDataException>(() => InteractiveTriggers.Engine.Parse(json));
    }
}
