using Jondo.Dofus2.Data;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Dofus2.Data.Tests;

/// <summary>
/// Reads the files of an installed 2.07 Flash client. The client folder comes from
/// JONDO_FLASH_CLIENT or a "Cliente 2.07" (or "Cliente 2.7.6") folder next to the repository; without it the
/// tests pass without checking anything.
/// </summary>
public sealed class ClientDataTests(ITestOutputHelper output)
{
    private const uint KnownMapId = 84674563;

    private static readonly Lazy<string?> ClientFolder = new(FindClient);

    private static string? FindClient()
    {
        var configured = Environment.GetEnvironmentVariable("JONDO_FLASH_CLIENT");
        if (!string.IsNullOrEmpty(configured))
            return Directory.Exists(configured) ? configured : null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, Directory.Exists(Path.Combine(dir.FullName, "Cliente 2.07")) ? "Cliente 2.07" : "Cliente 2.7.6");
            if (Directory.Exists(Path.Combine(candidate, "content", "maps")))
                return candidate;
        }
        return null;
    }

    private bool TryClient(out string folder)
    {
        folder = ClientFolder.Value ?? "";
        if (folder.Length == 0)
            output.WriteLine("No 2.07 client found; nothing checked.");
        return folder.Length > 0;
    }

    private static string Common(string client, string file) => Path.Combine(client, "data", "common", file);

    private static D2iFile Texts(string client)
    {
        var es = Path.Combine(client, "data", "i18n", "i18n_es.d2i");
        return D2iFile.Open(File.Exists(es) ? es : Path.Combine(client, "data", "i18n", "i18n_fr.d2i"));
    }

    [Fact]
    public void EveryMapOfEveryPackageParsesCompletely()
    {
        if (!TryClient(out var client))
            return;
        using var store = new MapStore(client);
        var versions = new SortedDictionary<int, int>();
        int parsed = 0, encrypted = 0, entries = 0;
        var failures = new List<string>();
        foreach (var archive in store.Archives)
        {
            foreach (var entry in archive.EntryNames)
            {
                entries++;
                try
                {
                    var map = DlmMap.Parse(archive.ReadEntry(entry));
                    if (map.UnconsumedBytes != 0)
                        failures.Add($"{entry}: {map.UnconsumedBytes} bytes left");
                    else if (map.Cells.Count != DlmMap.CellCount)
                        failures.Add($"{entry}: {map.Cells.Count} cells");
                    else if (!MapStore.TryParseMapId(entry, out var id) || id != map.Id)
                        failures.Add($"{entry}: id {map.Id}");
                    else
                        parsed++;
                    versions[map.Version] = versions.GetValueOrDefault(map.Version) + 1;
                    if (map.Encrypted)
                        encrypted++;
                }
                catch (Exception e)
                {
                    failures.Add($"{entry}: {e.GetType().Name} {e.Message}");
                }
            }
        }

        output.WriteLine($"packages {store.Archives.Count} ({string.Join(", ", store.Archives.Select(a => a.Files.Count))} files each)");
        output.WriteLine($"entries {entries}, distinct maps {store.Count}, parsed {parsed}, encrypted {encrypted}");
        output.WriteLine("versions " + string.Join(", ", versions.Select(v => $"v{v.Key}={v.Value}")));
        foreach (var failure in failures.Take(20))
            output.WriteLine("FAIL " + failure);
        Assert.Empty(failures);
        Assert.True(parsed > 1000);
    }

    [Fact]
    public void KnownMapHasCellsAndNeighboursMatchingMapPositions()
    {
        if (!TryClient(out var client))
            return;
        using var store = new MapStore(client);
        var map = store.GetMap(KnownMapId);
        Assert.NotNull(map);
        Assert.Same(map, store.GetMap(KnownMapId));
        Assert.Equal(KnownMapId, map.Id);
        Assert.Equal(560, map.Cells.Count);
        Assert.Contains(map.Cells, c => c.Mov && !c.IsEmpty);
        Assert.NotEmpty(map.Layers);

        var positions = D2oFile.Open(Common(client, "MapPositions.d2o"));
        var position = positions.GetObject((int)KnownMapId);
        Assert.NotNull(position);
        var (x, y) = ((int)position["posX"]!, (int)position["posY"]!);
        output.WriteLine($"map {map.Id} v{map.Version} subArea {map.SubAreaId} at {x},{y} enc={map.Encrypted} " +
            $"top {map.TopNeighbourId} bottom {map.BottomNeighbourId} left {map.LeftNeighbourId} right {map.RightNeighbourId} " +
            $"layers {map.Layers.Count} bg {map.BackgroundsCount} fg {map.ForegroundsCount} walkable {map.Cells.Count(c => c.Mov)}");

        var checkedNeighbours = 0;
        foreach (var (neighbour, dx, dy) in new[]
                 {
                     (map.TopNeighbourId, 0, -1), (map.BottomNeighbourId, 0, 1),
                     (map.LeftNeighbourId, -1, 0), (map.RightNeighbourId, 1, 0),
                 })
        {
            if (neighbour <= 0)
                continue;
            Assert.True(store.Contains(neighbour), $"neighbour {neighbour} missing");
            var other = positions.GetObject(neighbour);
            Assert.NotNull(other);
            Assert.Equal(x + dx, (int)other["posX"]!);
            Assert.Equal(y + dy, (int)other["posY"]!);
            checkedNeighbours++;
        }
        Assert.True(checkedNeighbours >= 2, $"only {checkedNeighbours} neighbours");
    }

    [Fact]
    public void NeighboursAgreeWithMapPositionsAcrossTheWorld()
    {
        if (!TryClient(out var client))
            return;
        using var store = new MapStore(client);
        var positions = D2oFile.Open(Common(client, "MapPositions.d2o"));
        int links = 0, agree = 0;
        foreach (var id in store.MapIds)
        {
            var map = store.GetMap(id)!;
            var here = positions.GetObject((int)id);
            if (here is null || map.RightNeighbourId <= 0)
                continue;
            var right = positions.GetObject(map.RightNeighbourId);
            if (right is null)
                continue;
            links++;
            if ((int)right["posX"]! == (int)here["posX"]! + 1 && (int)right["posY"]! == (int)here["posY"]!)
                agree++;
        }
        output.WriteLine($"right neighbours with positions {links}, one column to the right {agree}");
        Assert.True(links > 1000);
        Assert.True(agree > links * 0.9, $"{agree}/{links}");
    }

    [Fact]
    public void BreedsResolveTheirNamesThroughI18n()
    {
        if (!TryClient(out var client))
            return;
        var breeds = D2oFile.Open(Common(client, "Breeds.d2o"));
        var texts = Texts(client);
        var names = breeds.ReadAll()
            .Select(b => (Id: (int)b["id"]!, Name: texts.GetText((int)b["shortNameId"]!)))
            .ToList();
        output.WriteLine(string.Join(", ", names.Select(n => $"{n.Id}={n.Name}")));
        Assert.True(names.Count >= 12);
        Assert.All(names, n => Assert.False(string.IsNullOrWhiteSpace(n.Name)));
        Assert.Equal("Breed", breeds.GetObject(1)![D2oFile.ClassKey]);
        Assert.Contains(names, n => n.Name is "Feca" or "Féca");
        Assert.Contains(names, n => n.Name == "Sram");
    }

    [Fact]
    public void EveryGameDataFileDescribesItsDataExactly()
    {
        if (!TryClient(out var client))
            return;
        var failures = new List<string>();
        int files = 0, objects = 0;
        foreach (var path in Directory.GetFiles(Path.Combine(client, "data", "common"), "*.d2o").Order())
        {
            try
            {
                var file = D2oFile.Open(path);
                var gap = file.CheckLayout();
                if (gap != 0)
                    failures.Add($"{file.ModuleName}: {gap} bytes before the index");
                foreach (var id in file.Ids.Take(50))
                    Assert.NotNull(file.GetObject(id));
                files++;
                objects += file.Count;
            }
            catch (Exception e)
            {
                failures.Add($"{Path.GetFileName(path)}: {e.GetType().Name} {e.Message}");
            }
        }
        output.WriteLine($"d2o files {files}, objects {objects}");
        foreach (var failure in failures)
            output.WriteLine("FAIL " + failure);
        Assert.Empty(failures);
    }

    [Fact]
    public void TextsAndElementsLoad()
    {
        if (!TryClient(out var client))
            return;
        var texts = Texts(client);
        output.WriteLine($"d2i texts {texts.TextIds.Count}, keys {texts.Keys.Count}");
        Assert.True(texts.TextIds.Count > 10000);
        Assert.True(texts.Keys.Count > 1000);
        var key = texts.Keys.First(k => texts.GetNamedText(k) is { Length: > 0 });
        Assert.NotNull(texts.GetNamedText(key));

        var elements = ElementsFile.Open(Path.Combine(client, "content", "maps", "elements.ele"));
        output.WriteLine($"elements.ele v{elements.Version}: {elements.Elements.Count} elements, {elements.JpgGfxIds.Count} jpg, " +
            string.Join(", ", elements.Elements.Values.GroupBy(e => e.Kind).Select(g => $"{g.Key}={g.Count()}")));
        Assert.Equal(0, elements.UnconsumedBytes);
        Assert.True(elements.Elements.Count > 1000);

        using var store = new MapStore(client);
        var map = store.GetMap(KnownMapId)!;
        var used = map.Layers.SelectMany(l => l.Cells).SelectMany(c => c.Elements).OfType<GraphicalElement>().ToList();
        Assert.NotEmpty(used);
        Assert.All(used, e => Assert.NotNull(elements.Get((int)e.ElementId)));
    }
}
