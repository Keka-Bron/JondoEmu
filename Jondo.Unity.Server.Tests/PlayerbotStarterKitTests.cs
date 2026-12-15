using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Bots;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerbotStarterKitTests
{
    [Theory]
    [InlineData(12)]
    [InlineData(45)]
    [InlineData(100)]
    [InlineData(200)]
    public void Catchup_kit_uses_authentic_wearable_templates_never_above_level(int level)
    {
        foreach (Outfitter.Element element in Enum.GetValues<Outfitter.Element>())
        {
            var plan = PlayerbotStarterKit.PlanFor(level, element);
            Assert.True(plan.Slots.Count >= 3, $"level {level}, {element}, pieces {plan.Slots.Count}");
            Assert.All(plan.Slots, pair =>
            {
                Assert.True(pair.Value.Level > 0 && pair.Value.Level <= level);
                Assert.Contains(pair.Key, Outfitter.SlotsOf(pair.Value.Type));
                Assert.True(Outfitter.Score(pair.Value, element) > 0 || pair.Value.SetId > 0);
            });
        }
    }

    [Fact]
    public void Kit_marker_and_item_uids_survive_a_second_read_without_regranting()
    {
        long character = 9_876_543_210;
        long uid = 9_876_543_211;
        PlayerbotStarterKit.RecordItem(character, uid);
        PlayerbotStarterKit.RecordItem(character, uid);
        var before = PlayerbotStarterKit.Read(character);
        Assert.Contains(uid, before.Tagged);
        PlayerbotStarterKit.Finish(character);
        PlayerbotStarterKit.Finish(character);
        var after = PlayerbotStarterKit.Read(character);
        Assert.True(after.Finished);
        Assert.Single(after.Tagged);
        Assert.Contains(uid, after.Tagged);
    }
}
