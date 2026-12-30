using GarageStack.Core.Helpers;
using GarageStack.Core.Models;

namespace GarageStack.Tests;

public class ChargeLimitTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(79.9, 80, true, false)]
    [InlineData(80, 80, true, false)]
    [InlineData(80.8, 80, true, false)]
    [InlineData(80.9, 80, true, true)]
    [InlineData(85, 80, false, false)]
    [InlineData(100, 100, true, false)]
    public void StopsOnlyWhenTheTargetIsReached_AndAutoStopIsOn(
        double soc, double target, bool autoStop, bool expected)
    {
        Assert.Equal(expected, ChargeLimitPolicy.ShouldStop(soc, target, autoStop));
    }

    [Fact]
    public void TheStopThreshold_IsJustBeforeTheNextWholePercent()
    {
        Assert.Equal(80.9, ChargeLimitPolicy.StopThreshold(80));
        Assert.Equal(100, ChargeLimitPolicy.StopThreshold(100));
    }

    [Fact]
    public void ARefusedOrMissedStop_IsTriedAgainAfterTheInterval()
    {
        var interval = TimeSpan.FromSeconds(30);

        Assert.True(ChargeLimitPolicy.StopDue(null, Now, interval));
        Assert.False(ChargeLimitPolicy.StopDue(Now, Now.AddSeconds(29), interval));
        Assert.True(ChargeLimitPolicy.StopDue(Now, Now.AddSeconds(30), interval));
    }

    [Fact]
    public void DefaultLimit_DoesNotStopTheCharge()
    {
        Assert.False(ChargeLimitPolicy.ShouldStop(100, ChargeLimitLimits.DefaultTargetSocPercent, ChargeLimitLimits.DefaultAutoStop));
        Assert.Equal(100, ChargeLimitLimits.DefaultTargetSocPercent);
    }
}
