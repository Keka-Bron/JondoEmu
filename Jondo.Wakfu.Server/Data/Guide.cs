namespace Jondo.Wakfu.Server.Data;

/// <summary>The guides of the client: pages that explain a part of the game, in groups.</summary>
public static class Guide
{
    /// <summary>All of them; the client itself looks at the conditions of each before it shows it.</summary>
    public static IReadOnlyList<int> All(string clientFolder) => [.. GameTable.Open(clientFolder, TableId.Guide).Rows(row =>
    {
        row.Int();                                       // the group: its place, its picture and its name
        row.Short();
        row.Int();
        row.Int();
        var guides = new int[row.Int()];
        for (int i = 0; i < guides.Length; i++)
        {
            guides[i] = row.Int();
            row.Short();                                 // its place, and when it can be seen and comes up by itself
            row.Text();
            row.Text();
            row.Bool();
            for (int page = row.Int(); page > 0; page--)
            {
                row.Int();
                row.Short();
                row.Text();
            }
        }

        return guides;
    }).SelectMany(guides => guides)];
}
