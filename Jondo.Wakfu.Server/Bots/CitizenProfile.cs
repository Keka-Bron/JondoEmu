namespace Jondo.Wakfu.Server.Bots;

internal enum Vocation { Trader, Grower, Ranger, Traveller, Poacher, Artisan }
internal enum Destination { Market, Council, Fields, Transit, Home }

/// Stable preferences are derived from the simulated account, never the display name.
internal readonly record struct CitizenProfile(int Nation, Vocation Job, int Shift, int Ambition, int Caution)
{
    // Three possible ballots per nation irrespective of the crowd size. These residents
    // have dedicated persistent accounts, separate from ordinary and dungeon characters.
    private static readonly int[] Residents = [1, 2, 3, 6, 11, 12, 13, 16, 21, 22, 23, 26];
    private static readonly int[] Stalls = [7, 8, 17, 18, 27, 28, 31, 32];
    private static readonly int[] Merchants = [6006, 6007, 6008, 6011, 6012, 6013, 6016, 6017];
    // Four patrols and four workers share the regular session budget.
    private static readonly int[] Watch = [4, 9, 14, 19, 33, 34, 35, 36];
    internal static bool FieldWorker(long account) => account - SimulatedAccounts.First is >= 8000 and < 8008;

    /// <summary>The account that takes a place. With what a post is for turned off, it is of who has always had that place.</summary>
    internal static long Identity(int slot, int population, WakfuRules rules)
    {
        int post = rules.SimulatedPatrols ? Array.IndexOf(Watch, slot) : -1;
        if (population >= 36 && post >= 0) return SimulatedAccounts.First + 8000 + post;
        int seat = rules.SimulatedPolitics ? Array.IndexOf(Residents, slot) : -1;
        if (seat >= 0 && population >= 6) return SimulatedAccounts.First + 7000 + seat;
        int stall = rules.SimulatedTrade ? Array.IndexOf(Stalls, slot) : -1;
        return SimulatedAccounts.First + (stall >= 0 ? Merchants[stall] : slot);
    }

    internal static bool Delegate(long account) => account - SimulatedAccounts.First is >= 7000 and < 7012;

    internal static bool Merchant(long account) => account - SimulatedAccounts.First is >= 6000 and < 7000 && Merchants.Contains((int)(account - SimulatedAccounts.First));

    internal static CitizenProfile For(long account)
    {
        var dice = new Random(unchecked((int)(account ^ (account >> 32)) * 7919));
        if (FieldWorker(account))
        {
            int post = (int)(account - SimulatedAccounts.First - 8000);
            return new(30 + post % 4, post < 4 ? Vocation.Ranger : post % 2 == 0 ? Vocation.Grower : Vocation.Poacher,
                dice.Next(-2, 4), dice.Next(100), dice.Next(100));
        }
        if (Delegate(account))
        {
            int seat = (int)(account - SimulatedAccounts.First - 7000);
            Vocation role = seat switch
            {
                0 or 6 => Vocation.Grower, 1 or 7 => Vocation.Trader, 2 or 5 => Vocation.Ranger,
                4 => Vocation.Poacher, 3 => Vocation.Traveller, _ => Vocation.Artisan
            };
            return new(30 + seat % 4, role, dice.Next(-2, 6), seat < 8 ? 90 : 30, dice.Next(100));
        }
        return new(30 + dice.Next(4), Merchant(account) ? Vocation.Trader : dice.Next(100) switch
        {
            < 18 => Vocation.Trader, < 43 => Vocation.Grower, < 60 => Vocation.Ranger,
            < 77 => Vocation.Traveller, < 84 => Vocation.Poacher, _ => Vocation.Artisan
        }, dice.Next(100) < 80 ? dice.Next(-2, 4) : dice.Next(6, 15), dice.Next(100), dice.Next(100));
    }

    internal long Capital => Nation switch { 30 => 1134, 31 => 1136, 32 => 1137, 33 => 1135, _ => 527 };

    internal Destination At(int hour) => ((hour + Shift + 24) % 24) switch
    {
        < 6 => Destination.Home,
        6 or 14 or 21 => Destination.Transit,
        7 or 18 or 19 => Destination.Market,
        12 when Ambition >= 55 => Destination.Council,
        _ => Job switch
        {
            Vocation.Trader or Vocation.Artisan => Destination.Market,
            Vocation.Ranger when hour % 2 == 0 => Destination.Council,
            Vocation.Traveller => Destination.Transit,
            _ => Destination.Fields
        }
    };
}
