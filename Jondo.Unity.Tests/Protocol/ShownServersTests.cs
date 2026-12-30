using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Network.Connection;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Protocol;

/// <summary>
/// Which servers an account is told of. The fourteen rows of the table are the official list and one of them
/// has a world behind it: an English client with no characters opened on another, offline, with a dead button.
/// </summary>
[Collection("MapManager")]
public sealed class ShownServersTests
{
    private const long Newcomer = 8_965_730_001, Veteran = 8_965_730_002;

    private static (int[] Connection, int[] Http) Told(long account)
    {
        var connection = new ConnectionBackend().Identify(account).ServerList!.Servers.Select(s => s.Server!.Id).ToArray();
        using var http = JsonDocument.Parse(HaapiServer.RouteHaapi("/json/Ankama/v5/Game/ServerList", "GET", "", account));
        return (connection, http.RootElement.GetProperty("servers").EnumerateArray().Select(s => s.GetProperty("id").GetInt32()).ToArray());
    }

    [Fact]
    public void A_newcomer_is_told_of_the_servers_he_can_join_and_nobody_else_s()
    {
        DatabaseManager.EnsureProgressionTables();
        var all = DatabaseManager.GetServers();
        Assert.True(all.Count > 1, "the table of servers holds one row: nothing to choose from");
        int[] open = all.Where(s => s.Joinable).Select(s => s.Id).ToArray();
        Assert.NotEmpty(open);

        var (connection, http) = Told(Newcomer);
        Assert.Equal(open, connection);
        Assert.Equal(open, http);
    }

    [Fact]
    public void A_closed_server_that_holds_a_character_of_the_account_stays_in_his_list()
    {
        DatabaseManager.EnsureProgressionTables();
        var closed = DatabaseManager.GetServers().First(s => !s.Joinable);
        long character = DatabaseManager.CreateCharacter(Veteran, closed.Id, "Shown-Servers", 11, 0,
            HeadTable.DefaultHeadId(11, 0), [-1, -1, -1, -1, -1], 191105026, 50, 0, 0, []);
        Assert.True(character > 0);
        try
        {
            var (connection, http) = Told(Veteran);
            Assert.Contains(closed.Id, connection);
            Assert.Equal(connection, http);
            Assert.DoesNotContain(closed.Id, Told(Newcomer).Connection);
        }
        finally { DatabaseManager.DeleteCharacter(character, Veteran); }
    }

    [Theory]
    [InlineData("/json/Ankama/v5/Cms/PollInGame/Get")]
    [InlineData("/json/Ankama/v5/Cms/Items/GetFeeds")]
    public void Polls_and_news_are_lists_and_empty_ones(string path)
        => Assert.Equal("[]", HaapiServer.RouteHaapi(path, "GET", "", 0));

    [Fact]
    public void With_no_server_open_the_whole_list_is_told()
    {
        List<DatabaseManager.DbServer> none = [new() { Id = 290 }, new() { Id = 291 }];
        Assert.Equal(none, DatabaseManager.ServersShownTo(none, []));
    }
}
