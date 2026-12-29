namespace Jondo.Wakfu.Server.Data;

/// <summary>Something the player can answer. A kind above zero is not said but done: the client gives it its own meaning.</summary>
public sealed record DialogReply(int Id, string Criterion, int Kind, bool OnlyForTheClient);

/// <summary>What somebody says, by number: the words are in the client's texts, and so are those of the replies.</summary>
/// <param name="When">What has to hold for somebody to begin with this; empty for what only follows, or is always said.</param>
public sealed record Dialog(int Id, IReadOnlyList<DialogReply> Replies, string When = "")
{
    private const string ByNpc = "npc";

    /// <summary>The kind of people who say it, for those of which the client knows it; 0 is not known.</summary>
    public int Speaker { get; init; }

    /// <summary>The same when the client also says with which face, by a letter after the number.</summary>
    public int Voice { get; init; }

    public static IReadOnlyDictionary<int, Dialog> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Dialog).Rows(Read, whole: true).ToDictionary(dialog => dialog.Id);

    private static Dialog Read(RowReader row)
    {
        int id = row.Int();
        string speaker = row.Text();
        row.Text();
        string when = row.Text();
        var replies = new DialogReply[row.Int()];
        for (int at = 0; at < replies.Length; at++)
            replies[at] = new DialogReply(row.Int(), row.Text(), row.Int(), row.Bool());
        return new Dialog(id, replies, when)
        {
            Voice = speaker.StartsWith(ByNpc, StringComparison.Ordinal) && int.TryParse(speaker.AsSpan(ByNpc.Length).TrimEnd("abcdefghijklmnopqrstuvwxyz"), out int voice) ? voice : 0,
            Speaker = speaker.StartsWith(ByNpc, StringComparison.Ordinal) && int.TryParse(speaker.AsSpan(ByNpc.Length), out int kind) ? kind : 0,
        };
    }
}
