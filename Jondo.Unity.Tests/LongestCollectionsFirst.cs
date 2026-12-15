using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Tests.Quests;
using Xunit;
using Xunit.Abstractions;

[assembly: TestCollectionOrderer("Jondo.Unity.Tests.LongestCollectionsFirst", "Jondo.Unity.Tests")]

namespace Jondo.Unity.Tests;

/// <summary>The two longest collections start first, the others in xunit's own order.</summary>
/// <remarks>
/// xunit runs at most one collection per core at a time and starts them in the order of their
/// id's hash, which is new at every run. The MapManager collection runs its two thousand tests one
/// after the other, so it is the longest path of the whole run. When it came up late, it waited
/// behind hundreds of short collections, and the run lasted that much longer: on four cores, about
/// half a minute in the middle case and a minute in one run out of ten. Started first, it runs
/// beside all the others. The Almanax clock collection, the second longest, starts next for the
/// same reason.
/// </remarks>
public sealed class LongestCollectionsFirst : ITestCollectionOrderer
{
    static readonly string[] Longest = ["MapManager", AlmanaxTests.AlmanaxClock];

    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections) =>
        testCollections
            .OrderBy(c => Array.IndexOf(Longest, c.DisplayName) is var i && i >= 0 ? i : Longest.Length)
            .ThenBy(c => c.UniqueID.GetHashCode());
}
