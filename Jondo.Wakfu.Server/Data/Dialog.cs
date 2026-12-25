namespace Jondo.Wakfu.Server.Data;

/// <summary>Something the player can answer. A kind above zero is not said but done: the client gives it its own meaning.</summary>
public sealed record DialogReply(int Id, string Criterion, int Kind, bool OnlyForTheClient);

/// <summary>What somebody says, by number: the words are in the client's texts, and so are those of the replies.</summary>
public sealed record Dialog(int Id, IReadOnlyList<DialogReply> Replies)
{
    public static IReadOnlyDictionary<int, Dialog> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Dialog).Rows(Read, whole: true).ToDictionary(dialog => dialog.Id);

    private static Dialog Read(RowReader row)
    {
        int id = row.Int();
        row.Text();
        row.Text();
        row.Text();
        var replies = new DialogReply[row.Int()];
        for (int at = 0; at < replies.Length; at++)
            replies[at] = new DialogReply(row.Int(), row.Text(), row.Int(), row.Bool());
        return new Dialog(id, replies);
    }
}
