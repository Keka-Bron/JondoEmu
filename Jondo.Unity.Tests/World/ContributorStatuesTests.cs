using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// The contributors' statues in Pandala's secret garden (content/world/contributor_statues.json), and the
/// gates there and by the Amakna village zaap: each one an NPC actor of its own on a free walkable cell,
/// talked to for a sign that names it; a gate's one reply takes the player to the other.
/// </summary>
public sealed class ContributorStatuesTests
{
    private static ContributorStatues.Table Table()
    {
        string path = Paths.ContentFile(ContributorStatues.File);
        Assert.True(File.Exists(path), path);
        return ContributorStatues.Read(path);
    }

    /// <summary>Every NPC placed anywhere, with its map and cell: the database's, spawns.json's and official.json's.</summary>
    private static List<(long Map, int Cell, int Npc)> Placed()
    {
        var placed = new List<(long, int, int)>();
        using (var connection = new SqliteConnection(DatabaseManager.WorldConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT MapId, CellId, NpcId FROM NpcSpawns";
            using var reader = command.ExecuteReader();
            while (reader.Read()) placed.Add((reader.GetInt64(0), reader.GetInt32(1), reader.GetInt32(2)));
        }
        using (var spawns = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/spawns.json"))))
            foreach (var row in spawns.RootElement.GetProperty("spawns").EnumerateArray())
                placed.Add((row.GetProperty("map").GetInt64(), row.GetProperty("cell").GetInt32(), row.GetProperty("npc").GetInt32()));
        using (var official = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/official.json"))))
            foreach (var map in official.RootElement.GetProperty("maps").EnumerateArray())
                foreach (var row in map.GetProperty("spawns").EnumerateArray())
                    placed.Add((map.GetProperty("map").GetInt64(), row.GetProperty("cell").GetInt32(), row.GetProperty("npc").GetInt32()));
        return placed;
    }

    /// <summary>Each NPC template's own messages or replies (its «dialogMessages» or «dialogReplies» ids).</summary>
    private static Dictionary<int, HashSet<int>> TemplateEntries(string list)
    {
        var own = new Dictionary<int, HashSet<int>>();
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Data FROM NpcTemplates";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            using var data = JsonDocument.Parse(reader.GetString(1));
            if (!data.RootElement.TryGetProperty(list, out var entries)) continue;
            own[reader.GetInt32(0)] = entries.GetProperty("Array").EnumerateArray()
                .Select(pair => pair.GetProperty("values").GetProperty("Array")[0].GetInt32()).ToHashSet();
        }
        return own;
    }

    [Fact]
    public void One_founder_and_every_login_once_each_with_an_actor_id_of_its_own()
    {
        var table = Table();
        Assert.NotEmpty(table.Statues);
        Assert.Single(table.Statues, s => s.Role == "founder");
        Assert.Equal(2, table.Statues.Count(s => s.Role == "cofounder"));
        Assert.All(table.Statues, s => Assert.Contains(s.Role, new[] { "founder", "cofounder", "contributor", "gate" }));
        Assert.All(table.Statues, s => Assert.True(table.Texts.ContainsKey(s.Role), s.Role));
        var people = table.Statues.Where(s => s.Role != "gate").ToList();
        Assert.Equal(people.Count, people.Select(s => s.Login.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(table.Statues.Count, table.Statues.Select(s => s.ContextId).Distinct().Count());
        Assert.All(table.Statues, s => Assert.InRange(s.ContextId, ContributorStatues.ContextBase - 999, ContributorStatues.ContextBase - 1));
        Assert.Equal(table.Statues.Count, table.Statues.Select(s => s.Npc).Distinct().Count());
    }

    [Fact]
    public void Every_statue_stands_on_a_walkable_cell_no_one_else_has()
    {
        var table = Table();
        var placed = Placed();
        Assert.Contains(placed, p => p.Map == 88213271);   // the village zaap's two NPCs, where its gate stands
        Assert.All(table.Statues.GroupBy(s => s.Map), map =>
        {
            var floor = Floor(map.Key);
            var taken = placed.Where(p => p.Map == map.Key).Select(p => p.Cell).ToHashSet();
            Assert.Equal(map.Count(), map.Select(s => s.Cell).Distinct().Count());
            Assert.All(map, s =>
            {
                Assert.Contains(s.Cell, floor);
                Assert.DoesNotContain(s.Cell, taken);
            });
        });
        Assert.Equal(table.MapId, table.Statues.Single(s => s.Role == "founder").Map);
    }

    private static HashSet<int> Floor(long map)
    {
        string walkable = Path.Combine(Path.GetDirectoryName(Paths.DungeonsJson)!, "map_walkable_cells.json");
        Assert.True(File.Exists(walkable), walkable);
        using var cells = JsonDocument.Parse(File.ReadAllText(walkable));
        return cells.RootElement.GetProperty(map.ToString()).EnumerateArray().Select(c => c.GetInt32()).ToHashSet();
    }

    [Fact]
    public void The_gates_lead_from_the_village_zaap_to_the_garden_and_back_with_a_reply_of_their_own_template()
    {
        // The garden is on no road (Pandala's secret garden, subarea 965, has no way in): the gate by the
        // village zaap is the way there, and the garden's own gate the way back.
        var table = Table();
        var gates = table.Statues.Where(s => s.Role == "gate").ToList();
        Assert.Contains(gates, g => g.Map == 88213271 && g.ToMap == table.MapId);
        Assert.Contains(gates, g => g.Map == table.MapId && g.ToMap == 88213271);
        Assert.All(table.Statues.Where(s => s.Role != "gate"), s => Assert.Equal(0, s.Reply));
        var replies = TemplateEntries("dialogReplies");
        Assert.All(gates, g =>
        {
            Assert.Contains(g.Reply, replies[g.Npc]);
            Assert.Contains(g.ToCell, Floor(g.ToMap));
            Assert.DoesNotContain(table.Statues, s => s.Map == g.ToMap && s.Cell == g.ToCell);
            Assert.False(string.IsNullOrWhiteSpace(ContributorStatues.ReplyWords(g, "es")));
        });

        // Its NPC keeps its own name: no «nameId» for JondoFix to rename.
        using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("world/contributor_statues.json")));
        foreach (var row in file.RootElement.GetProperty("statues").EnumerateArray())
        {
            if (row.GetProperty("role").GetString() != "gate") continue;
            Assert.False(row.TryGetProperty("nameId", out _));
        }
    }

    [Fact]
    public void No_npc_standing_elsewhere_speaks_a_statue_s_message()
    {
        // JondoFix puts the sign the server sends in place of a statue's message. A statue's template may
        // also stand on other maps -- the gates speak as Goultard, who keeps his own places -- but there it
        // must never say that message: not as its opening (the template's first dialogData block, what
        // the server opens with when no tree is written for it) nor anywhere in a tree written for it.
        var table = Table();
        var placed = Placed().Select(p => p.Npc).ToHashSet();
        var spoken = new Dictionary<int, HashSet<int>>();
        using (var dialogues = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/dialogues.json"))))
            foreach (var row in dialogues.RootElement.GetProperty("dialogues").EnumerateArray())
            {
                if (!row.TryGetProperty("npc", out var npc) || npc.ValueKind != JsonValueKind.Number || !npc.TryGetInt32(out int id)) continue;
                if (!spoken.TryGetValue(id, out var messages)) spoken[id] = messages = new HashSet<int>();
                Collect(row, messages);
            }
        var openings = Openings();
        Assert.All(table.Statues.Where(s => placed.Contains(s.Npc)), s =>
        {
            Assert.NotEqual(openings.GetValueOrDefault(s.Npc), s.Message);
            if (spoken.TryGetValue(s.Npc, out var messages)) Assert.DoesNotContain(s.Message, messages);
        });
        Assert.Equal(table.Statues.Count(s => s.Role != "gate"),
                     table.Statues.Count(s => s.Role != "gate" && !placed.Contains(s.Npc)));
    }

    private static void Collect(JsonElement element, HashSet<int> messages)
    {
        if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject())
            {
                if ((property.Name is "message" or "opening" or "next") && property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out int id))
                    messages.Add(id);
                Collect(property.Value, messages);
            }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) Collect(item, messages);
    }

    private static Dictionary<int, int> Openings()
    {
        var first = new Dictionary<int, int>();
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Data FROM NpcTemplates";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            using var data = JsonDocument.Parse(reader.GetString(1));
            if (!data.RootElement.TryGetProperty("dialogData", out var blocks)) continue;
            foreach (var block in blocks.GetProperty("Array").EnumerateArray())
                if (block.TryGetProperty("messageId", out var id) && id.TryGetInt32(out int message))
                {
                    first[reader.GetInt32(0)] = message;
                    break;
                }
        }
        return first;
    }

    [Fact]
    public void Each_statue_speaks_its_sign_with_a_message_of_its_own_template()
    {
        // The client opens no dialogue with another NPC's message: the question went out and nothing showed.
        var table = Table();
        var own = TemplateEntries("dialogMessages");
        Assert.All(table.Statues, s =>
        {
            Assert.True(s.Message > 0, s.Login);
            Assert.True(own.TryGetValue(s.Npc, out var messages), s.Login);
            Assert.Contains(s.Message, messages!);
        });
    }

    [Theory]
    [InlineData("es", "Fundador de JondoEmu", "Contribuidor de JondoEmu")]
    [InlineData("en", "Founder of JondoEmu", "Contributor to JondoEmu")]
    [InlineData("fr", "Fondateur de JondoEmu", "Contributeur de JondoEmu")]
    [InlineData("xx", "Fundador de JondoEmu", "Contribuidor de JondoEmu")]
    public void The_sign_names_the_login_in_the_players_language(string language, string founder, string contributor)
    {
        var table = Table();
        var first = table.Statues.Single(s => s.Role == "founder");
        var other = table.Statues.First(s => s.Role == "contributor");
        Assert.StartsWith($"{first.Login}, {founder}\n", ContributorStatues.Sign(first, language));
        Assert.StartsWith($"{other.Login}, {contributor}\n", ContributorStatues.Sign(other, language));
    }

    [Fact]
    public void Every_statue_tells_its_contributors_work_in_every_language_of_the_signs()
    {
        // The dialogue's bubble holds a few lines: a tale longer than that runs off it.
        var table = Table();
        var languages = table.Texts.Values.SelectMany(t => t.Keys).ToHashSet();
        Assert.Contains("es", languages);
        Assert.All(table.Statues, s => Assert.All(languages, language =>
        {
            Assert.True(s.Deeds.TryGetValue(language, out var deeds) && deeds.Trim().Length > 40, $"{s.Login} {language}");
            Assert.InRange(deeds!.Length, 41, 300);
            Assert.DoesNotContain("\n", deeds);
        }));
    }
}
