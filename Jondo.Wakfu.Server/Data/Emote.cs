namespace Jondo.Wakfu.Server.Data;

/// <summary>Something a character may do for others to see.</summary>
/// <param name="Lasts">It goes on until the character does something else.</param>
public sealed record Emote(int Id, bool Lasts, int Milliseconds)
{
    public static IReadOnlyDictionary<int, Emote> All(string clientFolder) => GameTable.Open(clientFolder, TableId.Emote).Rows(row =>
    {
        int id = row.Int();
        row.Short();                                     // its kind, and what one types for it
        row.Text();
        row.Bool();                                      // done to somebody, and from beside it
        row.Bool();
        bool lasts = row.Bool();
        row.Texts();
        int milliseconds = row.Int(), other = row.Int(); // of each sex
        return new Emote(id, lasts, Math.Max(milliseconds, other));
    }).ToDictionary(emote => emote.Id);
}
