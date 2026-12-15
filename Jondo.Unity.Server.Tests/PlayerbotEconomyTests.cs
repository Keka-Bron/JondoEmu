using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Bots;
using Xunit;
namespace Jondo.Unity.Server.Tests;
public sealed class PlayerbotEconomyTests
{
    [Theory]
    [InlineData(1_000_000L,25,250_000L)]
    [InlineData(7L,25,1L)]
    [InlineData(-10L,25,0L)]
    [InlineData(long.MaxValue,100,long.MaxValue)]
    [InlineData(long.MaxValue,25,2_305_843_009_213_693_951L)]
    public void Budget(long funds,int percent,long expected)
        => Assert.Equal(expected,PlayerbotEconomyPolicy.Allowance(funds,percent));

    [Fact] public void One_buyer_or_one_repeating_seller_cannot_teach_a_new_market_price()
    {
        var seller=Enumerable.Range(0,400).Select(i=>new PlayerbotEconomyPolicy.Sale(9_000_000,1,i+10));
        Assert.Equal(300,PlayerbotEconomyPolicy.Reference(seller,300));
        var buyer=Enumerable.Range(1,20).Select(i=>new PlayerbotEconomyPolicy.Sale(9_000_000,i,500));
        Assert.Equal(300,PlayerbotEconomyPolicy.Reference(buyer,300));
    }
    [Fact] public void Outlier_and_volume_do_not_dominate_independent_sales()
    {
        var normal=new[] { new PlayerbotEconomyPolicy.Sale(98,1,101),new PlayerbotEconomyPolicy.Sale(100,2,102),
            new PlayerbotEconomyPolicy.Sale(102,3,103),new PlayerbotEconomyPolicy.Sale(104,4,104) };
        var flood=Enumerable.Repeat(new PlayerbotEconomyPolicy.Sale(1_000_000,9,109),400);
        Assert.Equal(102,PlayerbotEconomyPolicy.Reference(normal.Concat(flood),100));
    }
    [Fact] public void Reference_bounds_coordinated_outliers()
    {
        Assert.Equal(400,PlayerbotEconomyPolicy.Reference(Enumerable.Range(1,3).Select(i=>new PlayerbotEconomyPolicy.Sale(99_999,i,i+10)),100));
        Assert.Equal(25,PlayerbotEconomyPolicy.Reference(Enumerable.Range(1,3).Select(i=>new PlayerbotEconomyPolicy.Sale(1,i,i+10)),100));
    }
    [Fact] public void Self_trades_and_invalid_rows_are_not_evidence()
    {
        var invalid=Enumerable.Range(1,100).Select(i=>new PlayerbotEconomyPolicy.Sale(100_000,i,i))
            .Append(new(-10,2,3)).Append(new(10,0,3));
        Assert.Equal(80,PlayerbotEconomyPolicy.Reference(invalid,80));
    }
    [Fact] public void Prices_and_medians_do_not_overflow()
    {
        Assert.Equal(long.MaxValue,PlayerbotEconomyPolicy.Multiply(long.MaxValue,1000,1.5m));
        Assert.Equal(long.MaxValue-1,PlayerbotEconomyPolicy.Median(new[]{long.MaxValue-2,long.MaxValue}));
        Assert.Equal(0,PlayerbotEconomyPolicy.Multiply(500,0));
    }
    [Theory]
    [InlineData(29,30,0)]
    [InlineData(40,30,10)]
    [InlineData(139,40,10)]
    [InlineData(140,40,100)]
    [InlineData(10_000,500,100)]
    public void Surplus_keeps_quest_reserves_and_limits_lot_size(int owned,int reserved,int expected)
        => Assert.Equal(expected,PlayerbotEconomyPolicy.SaleLot(owned,reserved,new[]{1,10,100,1000}));
    [Fact] public void Ten_thousand_simultaneous_bots_share_one_bounded_burst()
    {
        var gate=new PlayerbotMarketGate();
        var now=new DateTime(2026,12,13,20,0,0,DateTimeKind.Utc);
        int allowed=0;
        Parallel.For(0,10_000,_=>{if(gate.TryTake(now,90))Interlocked.Increment(ref allowed);});
        Assert.Equal(12,allowed);
        Assert.False(gate.TryTake(now,90));
    }
    [Fact] public void Sustained_rate_and_clock_rollback()
    {
        var gate=new PlayerbotMarketGate();
        var now=new DateTime(2026,12,13,20,0,0,DateTimeKind.Utc);
        for(int i=0;i<12;i++) Assert.True(gate.TryTake(now,90));
        Assert.False(gate.TryTake(now.AddMinutes(-5),90));
        int allowed=0;
        for(int step=1;step<=240;step++)
            if(gate.TryTake(now.AddMilliseconds(step*250),90))allowed++;
        Assert.InRange(allowed,89,90);
    }
}
