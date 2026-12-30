namespace Jondo.Wakfu.Server.Bots;

internal enum Vocation { Trader, Grower, Ranger, Traveller, Poacher, Artisan }
internal enum Destination { Market, Council, Fields, Transit, Home }

/// Stable preferences are derived from the simulated account, never the display name.
internal readonly record struct CitizenProfile(int Nation, Vocation Job, int Shift, int Ambition, int Caution)
{
    internal static bool Merchant(long account) => account - SimulatedAccounts.First is 6006 or 6007 or 6008 or 6011 or 6012 or 6013 or 6016 or 6017;

    internal static CitizenProfile For(long account)
    {
        var dice = new Random(unchecked((int)(account ^ (account >> 32)) * 7919));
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
