using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Bots;

internal static class PlayerbotEconomyPolicy
{
    internal readonly record struct Sale(long UnitPrice, long SellerAccount, long BuyerAccount);
    internal static long Allowance(long kamas, int percent)
        => kamas <= 0 ? 0 : (long)((decimal)kamas * Math.Clamp(percent, 0, 100) / 100m);
    internal static long Multiply(long unitPrice, int quantity, decimal factor = 1m)
    {
        if (unitPrice <= 0 || quantity <= 0 || factor <= 0) return 0;
        decimal result = unitPrice * (decimal)quantity * factor;
        return (long)Math.Clamp(result, 1m, long.MaxValue);
    }
    internal static long Reference(IEnumerable<Sale> sales, long independentReference)
    {
        var useful = sales.Where(s => s.UnitPrice > 0 && s.SellerAccount > 0
                                  && s.BuyerAccount > 0 && s.SellerAccount != s.BuyerAccount).Take(501).ToArray();
        var sellers = useful.GroupBy(s => s.SellerAccount)
            .Select(g => Median(g.Select(s => s.UnitPrice))).OrderBy(x => x).ToArray();
        if (sellers.Length < 3 || useful.Select(s => s.BuyerAccount).Distinct().Take(3).Count() < 3)
            return Math.Max(1, independentReference);
        long median = Median(sellers);
        if (independentReference <= 0) return median;
        return Math.Clamp(median, Math.Max(1, independentReference / 4), Multiply(independentReference, 4));
    }
    internal static long Median(IEnumerable<long> samples)
    {
        var values = samples.Where(p => p > 0).OrderBy(p => p).ToArray();
        if (values.Length == 0) return 0;
        int middle = values.Length / 2;
        return values.Length % 2 == 1 ? values[middle]
            : values[middle - 1] + (values[middle] - values[middle - 1]) / 2;
    }
    internal static int SaleLot(int owned, int reserved, IReadOnlyList<int> lots)
    {
        int surplus = Math.Max(0, owned - Math.Max(0, reserved));
        return lots.Where(q => q > 0 && q <= surplus && q <= 100).DefaultIfEmpty(0).Max();
    }
}

internal sealed class PlayerbotMarketGate
{
    private readonly object _gate = new();
    private DateTime _last;
    private double _credit;
    private bool _started;
    internal bool TryTake(DateTime utcNow, int perMinute)
    {
        perMinute = Math.Clamp(perMinute, 1, 3600);
        int burst = Math.Min(12, perMinute);
        lock (_gate)
        {
            if (!_started) { _started = true; _last = utcNow; _credit = burst; }
            double seconds = Math.Clamp((utcNow - _last).TotalSeconds, 0, 60);
            if (utcNow > _last) _last = utcNow;
            _credit = Math.Min(burst, _credit + seconds * perMinute / 60d);
            if (_credit < 1) return false;
            _credit -= 1;
            return true;
        }
    }
}
