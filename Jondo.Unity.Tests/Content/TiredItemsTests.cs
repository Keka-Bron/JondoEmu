using System.Collections.Generic;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>The quest items that tire after so many objectives (quest 2157's dictionary spirit).</summary>
    public class TiredItemsTests
    {
        private const string Text = "{\"tired\":[{\"item\":1,\"becomes\":2,\"quest\":7,\"objectives\":[10,11,12,13,14],\"every\":2,\"rested\":\"DH>23,2\"},"
            + "{\"item\":1,\"becomes\":2,\"quest\":7,\"objectives\":[10],\"every\":0}]}";

        [Fact]
        public void Every_so_many_objectives_tire_it()
        {
            var rows = TiredItems.Parse(Text);
            var row = Assert.Single(rows);
            Assert.Equal("DH>23,2", row.Rested);

            var done = new HashSet<int> { 10 };
            Assert.Null(TiredItems.TiredBy(rows, 7, 10, done.Contains));
            done.Add(12);
            Assert.Same(row, TiredItems.TiredBy(rows, 7, 12, done.Contains));
            Assert.Null(TiredItems.TiredBy(rows, 7, 99, done.Contains));
            Assert.Null(TiredItems.TiredBy(rows, 8, 12, done.Contains));
            done.Add(13);
            Assert.Null(TiredItems.TiredBy(rows, 7, 13, done.Contains));
        }
    }
}
