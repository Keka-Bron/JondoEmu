using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

public class NaturalRuneThresholdTests
{
    [Theory]
    [InlineData(81,100,96,false)]
    [InlineData(81,100,97,true)]
    [InlineData(16,20,19,false)]
    [InlineData(16,20,20,true)]
    [InlineData(0,100,80,false)]
    [InlineData(0,100,81,true)]
    [InlineData(0,100,101,false)]
    [InlineData(1,1,1,false)]
    [InlineData(0,1,1,false)]
    public void Test_result_on_the_natural_interval(int min, int max, int after, bool expected)
        => Assert.Equal(expected, Forgemagic.NearNaturalMaximum(new(123,min,max,0), after));
}
