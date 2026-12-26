namespace Jondo.Wakfu.Server.Data;

/// <summary>Something a character may do for others to see.</summary>
/// <param name="Lasts">It goes on until the character does something else.</param>
public sealed record Emote(int Id, bool Lasts, int Milliseconds)
{
    /// <summary>Sitting down on the ground, for which there is an order of its own besides the emote.</summary>
    public const int Sit = 20015;

    /// <summary>Those everybody can do: greeting, getting angry, applauding, crying, yawning and sitting down. The client says that they are had at the
    /// start of the game, and has nobody who teaches them; laughing and being scared are taught by the first quests.</summary>
    public static readonly IReadOnlyList<int> FromTheStart = [20001, 20002, 20003, 20005, 20007, Sit];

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
