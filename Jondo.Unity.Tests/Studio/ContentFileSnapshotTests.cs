using System;
using System.IO;
using Jondo.Unity.Studio.Data;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class ContentFileSnapshotTests
{
    [Fact]
    public void Detects_creation_changes_and_deletion_until_refreshed()
    {
        string path = Path.Combine(Path.GetTempPath(), $"jondo-snapshot-{Guid.NewGuid():N}.json");
        try
        {
            var snapshot = new ContentFileSnapshot(path);
            snapshot.EnsureUnchanged();
            File.WriteAllText(path, "first");
            Assert.Throws<IOException>(snapshot.EnsureUnchanged);
            snapshot.Refresh();
            snapshot.EnsureUnchanged();
            File.WriteAllText(path, "second");
            Assert.Throws<IOException>(snapshot.EnsureUnchanged);
            snapshot.Refresh();
            File.Delete(path);
            Assert.Throws<IOException>(snapshot.EnsureUnchanged);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
