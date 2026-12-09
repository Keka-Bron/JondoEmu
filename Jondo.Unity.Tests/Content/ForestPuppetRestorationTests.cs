using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class ForestPuppetRestorationTests
{
    [Fact]
    public void Cottage_encounter_uses_real_puppet_and_not_its_summon()
    {
        using var fights=JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("fights/npc_fights.json")));
        var fight=Assert.Single(fights.RootElement.GetProperty("fights").EnumerateArray(),
            r=>r.TryGetProperty("npc",out var n)&&n.GetInt32()==6681&&r.GetProperty("map").GetInt64()==221250560&&r.GetProperty("reply").GetInt32()==68010);
        Assert.Equal(6921,Assert.Single(fight.GetProperty("monsters").EnumerateArray()).GetProperty("monster").GetInt32());
        Assert.True(fight.GetProperty("solo").GetBoolean());
        using var objectives=JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("quests/objectives.json")));
        var binding=Assert.Single(objectives.RootElement.GetProperty("bindings").EnumerateArray(),
            r=>r.GetProperty("objective").GetInt32()==18507);
        Assert.Equal(6921,binding.GetProperty("monster").GetInt32());
        Assert.Equal(221250560,binding.GetProperty("map").GetInt64());
        Assert.Equal(18506,Assert.Single(binding.GetProperty("afterObjectives").EnumerateArray()).GetInt32());
        Assert.Contains(SpellEffects.De(21907,1),e=>e.EffectId==181&&e.DiceNum==6942);
        Assert.Contains(SpellEffects.De(21906,1),e=>e.EffectId==950&&e.Value==56);
        Assert.Contains(SpellEffects.De(21910,2),e=>e.EffectId==952&&e.Value==56);
    }
}
