using System.Diagnostics;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>
/// Walking from the territory of a clan member to that of another. The client shuts the window of what each one wishes when the character that it draws
/// steps over the border (bZM.h), and opens it again with what we tell it after that (ckc, message 13033): told before, it stays shut.
/// </summary>
public sealed class TerritoryBorderTests : IAsyncLifetime
{
    private const long Astrub = 527;
    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private static byte[] Walk(IReadOnlyList<Place> cells)
    {
        byte[] ways = [1, 3, 5, 7];
        var writer = new WireWriter().Int(1);
        new WalkPath(cells[0].X, cells[0].Y, cells[0].Altitude, [.. cells.Zip(cells.Skip(1), (from, to) =>
            new Step(ways.First(way => new Step(way, 0).Way == (to.X - from.X, to.Y - from.Y)), (sbyte)(to.Altitude - from.Altitude)))]).Write(writer);
        return writer.ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_a_clan_member_wishes_is_told_once_the_border_is_behind(bool ofSomebody)
    {
        if (MapTests.Client is not { } folder)
            return;
        WorldMaps maps = _server.World.Maps!;
        var kinds = Monster.All(folder);
        var lands = new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds, new WakfuSettings().ContentFolder));
        const int length = 8, border = 5;
        List<List<Place>> lines = [];
        for (int x = -200; x < 200; x++)
            for (int y = -200; y < 200; y += 9)
            {
                List<Place> line = [.. Enumerable.Range(0, length).Select(step => maps.At(Astrub, x + step, y).FirstOrDefault(ground => ground.Walkable) is { Walkable: true } ground
                    ? new Place(Astrub, x + step, y, ground.Altitude) : default)];
                if (line.Any(each => each.World == 0 || each.Altitude != line[0].Altitude || !maps.IsReached(each)))
                    continue;
                int?[] whose = [.. line.Select(each => lands.At(each)?.Id)];
                if (whose[0] is not null && whose[..border].Distinct().Count() == 1 && whose[border..].Distinct().Count() == 1 && whose[border] != whose[0] && whose[border] is not null == ofSomebody)
                    lines.Add(line);
            }

        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(Astrub, 8, 53, 0)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
            await client.WaitForAsync("Ecosystem");
            WakfuConnection side = _server.Parts.Population.Everybody().Single();
            // One where nothing stands in the way.
            List<Place>? cells = null;
            foreach (List<Place> line in lines)
            {
                side.Character = side.Character! with { Place = line[0] };
                await client.SayAsync("WalkRequest", 3, Walk(line));
                await client.SayAsync("ServerPingRequest", 3, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
                await client.WaitForAsync("PingResult");
                if (side.Character.Place != line[^1])
                    continue;
                cells = line;
                break;
            }

            Assert.NotNull(cells);
            await Task.Delay(300 * length + 700);
            cells.Reverse();
            // There and back, twice: each time that somebody's border has been stepped over it is told, and not before.
            for (int turn = 0; turn < 4; turn++)
            {
                if (turn > 0)
                    cells.Reverse();
                int over = turn % 2 == 0 ? length - border : border;
                await client.SayAsync("ServerPingRequest", 3, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
                await client.WaitForAsync("PingResult");             // what a round had still to say of the time before is heard by now
                long began = Stopwatch.GetTimestamp();
                await client.SayAsync("WalkRequest", 3, Walk(cells));
                if (lands.At(cells[^1]) is { } protector)
                {
                    while ((await client.WaitForAsync("Ecosystem")).Int() != lands.LandOf(protector).Id)
                    {
                        // The round of every ten seconds may have said again what it was before.
                    }

                    Assert.True(Stopwatch.GetElapsedTime(began) >= TimeSpan.FromMilliseconds(300 * over), $"walk {turn}: told after {Stopwatch.GetElapsedTime(began)}");
                }
                else
                {
                    await Task.Delay(300 * length + 700);
                }

                Assert.Equal(cells[^1], side.Character.Place);
            }
        }
    }
}
