namespace Jondo.Wakfu.Server.Data;

/// <summary>Something a machine gives for something else.</summary>
/// <param name="When">Who can have it.</param>
/// <param name="Wants">The items it takes, and <paramref name="Kamas"/> besides.</param>
/// <param name="Orbs">The orbs of glory it costs: the machines of Ecaflipus ask for nothing else.</param>
/// <param name="GivesKamas">The money it gives, when it does.</param>
public sealed record MachineExchange(int Id, string When, IReadOnlyList<(int Item, int Quantity)> Wants, int Kamas, int Orbs, IReadOnlyList<(int Item, int Quantity)> Gives, int GivesKamas);

/// <summary>A machine of the world that changes some things for others.</summary>
public sealed record ExchangeMachine(int Id, IReadOnlyDictionary<int, MachineExchange> Exchanges)
{
    public static IReadOnlyDictionary<int, ExchangeMachine> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.ExchangeMachine).Rows(Read, whole: true).ToDictionary(machine => machine.Id);

    private static ExchangeMachine Read(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // how one seems to use it, how it looks and in which order it goes
        row.Int();
        row.Byte();
        row.Bool();
        return new ExchangeMachine(id, row.Many(() =>
        {
            int number = row.Int();
            string when = row.Text();
            (int, int)[] wants = row.Many(() => (row.Int(), (int)row.Short()));
            int kamas = row.Int(), orbs = row.Int();
            (int, int)[] gives = row.Many(() =>
            {
                (int, int) one = (row.Int(), row.Short());
                row.Byte();                              // whom it is bound to
                row.Bool();
                return one;
            });
            return new MachineExchange(number, when, wants, kamas, orbs, gives, row.Int());
        }).ToDictionary(exchange => exchange.Id));
    }
}
