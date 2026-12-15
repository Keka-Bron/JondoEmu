using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

public sealed class ShopCatalogReloadTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(),
        "shop-live-refresh-" + Guid.NewGuid().ToString("N"));
    private string PathToCatalog => Path.Combine(_directory, "catalogue.json");
    private int _revision;

    public ShopCatalogReloadTests() => Directory.CreateDirectory(_directory);

    private static string Content(string version, string euroPrice, long subscriptionDays = 1) =>
        JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            version,
            capturedAt = "2026-12-14T00:00:00Z",
            categories = new[] { new { id = "21", name = "Seasonal" } },
            articles = new[]
            {
                new
                {
                    id = "111", name = "Seasonal subscription", categoryIds = new[] { "21" },
                    enabled = true, officialEuroPrice = euroPrice, maxQuantity = 1,
                    deliveries = new[]
                    {
                        new { kind = "subscriptionDays", gid = 0, quantity = subscriptionDays }
                    }
                }
            }
        });

    private void Publish(string content)
    {
        var staging = Path.Combine(_directory, "catalogue-new.json");
        File.WriteAllText(staging, content);
        File.SetLastWriteTimeUtc(staging,
            new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc).AddMinutes(++_revision));
        File.Move(staging, PathToCatalog, overwrite: true);
    }

    [Fact]
    public void Live_catalogue_refreshes_without_restart_but_refuses_invalid_updates()
    {
        long milliseconds = 0;
        Publish(Content("season-1", "1.00"));
        var reload = new ShopCatalogReloader(PathToCatalog, TimeSpan.FromSeconds(5),
            () => milliseconds);
        var first = reload.Current;
        Assert.Equal("season-1", first.Version);
        Assert.Equal(100, first.Find("111")!.JondoCoinPrice);

        Publish(Content("season-2", "2.00"));
        Assert.Same(first, reload.Current); // Small polling interval prevents filesystem churn.
        milliseconds = 5000;
        var second = reload.Current;
        Assert.Equal("season-2", second.Version);
        Assert.Equal(200, second.Find("111")!.JondoCoinPrice);
        Assert.NotEqual(first.Fingerprint, second.Fingerprint);

        Publish(Content("malformed", "3.00", subscriptionDays: 0));
        milliseconds = 10000;
        Assert.Same(second, reload.Current);
        Assert.Equal(nameof(InvalidDataException), reload.LastError);

        Publish("{ \"unfinished\":");
        milliseconds = 15000;
        Assert.Same(second, reload.Current);
        Assert.Equal(nameof(JsonException), reload.LastError);

        File.Delete(PathToCatalog);
        milliseconds = 20000;
        Assert.Same(second, reload.Current);
        Assert.Equal(nameof(FileNotFoundException), reload.LastError);

        Publish(Content("season-3", "3.00"));
        milliseconds = 25000;
        var third = reload.Current;
        Assert.Equal("season-3", third.Version);
        Assert.Equal(300, third.Find("111")!.JondoCoinPrice);
        Assert.Null(reload.LastError);

        // A metadata-only file touch should not unnecessarily invalidate
        // players' open carts when its contents have the same fingerprint.
        Publish(Content("season-3", "3.00"));
        milliseconds = 30000;
        Assert.Same(third, reload.Current);
    }

    [Fact]
    public async Task Parallel_requests_share_only_verified_immutable_catalogues()
    {
        Publish(Content("first", "1.00"));
        var cache = new ShopCatalogReloader(PathToCatalog, TimeSpan.Zero);
        var first = cache.Current;
        Publish(Content("second", "2.00"));
        var all = await Task.WhenAll(Enumerable.Range(0, 24)
            .Select(_ => Task.Run(() => cache.Current)));
        Assert.All(all, entry => Assert.Equal("second", entry.Version));
        Assert.All(all, entry => Assert.Same(all[0], entry));
        Assert.NotSame(first, all[0]);
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }
}
