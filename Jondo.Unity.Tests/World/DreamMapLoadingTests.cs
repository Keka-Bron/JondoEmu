using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

// The scenario temporarily stages a not-yet-loaded category. Keep this small fixture
// exclusive so unrelated combat tests cannot observe its deliberately incomplete catalogue.
[CollectionDefinition("DreamMapLoading", DisableParallelization = true)]
public sealed class DreamMapLoadingCollection { }

[Collection("DreamMapLoading")]
public sealed class DreamMapLoadingTests
{
    [Theory]
    [InlineData("_mapasDeSala")]
    [InlineData("_mapasDeFavor")]
    public void A_category_that_arrives_after_an_early_lookup_is_recognized(string category)
    {
        Interactives.Initialize();
        var all = Dreams.TodosLosMapasDeSala().ToArray();
        var field = typeof(Dreams).GetField(category, BindingFlags.NonPublic | BindingFlags.Static)!;
        var ready = Assert.IsType<List<long>>(field.GetValue(null));
        long map = Assert.Single(ready.Take(1));
        Assert.Contains(map, all);

        // The former aggregate is cleared when present, allowing the same regression
        // scenario to run against the preceding implementation as a negative control.
        var formerAggregate = typeof(Dreams).GetField("_mapasDelSueno", BindingFlags.NonPublic | BindingFlags.Static);
        object? aggregateBefore = formerAggregate?.GetValue(null);
        try
        {
            formerAggregate?.SetValue(null, null);
            // The first reader has no rooms from this category yet, while the other
            // categories are already available, as during concurrent startup loading.
            field.SetValue(null, new List<long>());
            Assert.False(Dreams.IsDreamMap(map));
            // Once the category arrives, an earlier lookup must not leave it unknown.
            field.SetValue(null, ready);
            Assert.True(Dreams.IsDreamMap(map));
            Assert.True(Dreams.IsDreamMap(Dreams.MapaDeEntrada));
            Assert.False(Dreams.IsDreamMap(0));
        }
        finally
        {
            field.SetValue(null, ready);
            formerAggregate?.SetValue(null, aggregateBefore);
        }
    }
}
