namespace Jondo.Wakfu.Server.Data;

/// <summary>What the client does by itself when something happens to its player. The server only cares about the quests it asks for that way.</summary>
public static class ClientEvent
{
    /// <summary>The action that asks for a quest; its only value is which (REQUEST_QUEST_ACTIVATION in the client).</summary>
    private const int AsksForQuest = 3;

    /// <summary>The quests the client asks for, with what has to hold for it; more than one event may ask for the same.</summary>
    public static ILookup<int, string> Quests(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.ClientEvent).Rows(Read, whole: true).SelectMany(each => each).ToLookup(each => each.Quest, each => each.When);

    private static List<(int Quest, string When)> Read(RowReader row)
    {
        List<(int, string)> asked = [];
        row.Int();
        row.Int();                                       // what kind of event it waits for
        row.Short();
        row.Short();
        string when = row.Text();
        row.Texts();
        row.Bool();
        for (int groups = row.Int(); groups > 0; groups--)
        {
            row.Int();
            row.Short();
            row.Text();
            for (int actions = row.Int(); actions > 0; actions--)
            {
                row.Int();
                int kind = row.Int();
                string[] values = row.Texts();
                if (kind == AsksForQuest && values is [var value] && int.TryParse(value, out int quest))
                    asked.Add((quest, when));
            }
        }

        return asked;
    }
}
