using GarageStack.Core.Helpers;

namespace GarageStack.Tests;

public class LiveRangeCalculatorTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 20, 0, 0, DateTimeKind.Utc);

    private static LiveRangeSample Sample(int secondsAgo, double speed, double power, bool charging = false, double soc = 80) =>
        new(Now.AddSeconds(-secondsAgo), speed, power, 8.5, charging, soc);

    [Fact]
    public void Averages_only_moving_intervals_and_ignores_charging()
    {
        var result = LiveRangeCalculator.Calculate(
        [
            Sample(300, 60, 12, charging: true),
            Sample(240, 60, 12),
            Sample(180, 60, 12),
            Sample(120, 60, 12),
            Sample(60, 60, 12),
            Sample(0, 0, 0),
        ], Now);

        Assert.True(result.Available);
        Assert.Equal(180, result.MovingSeconds, 1);
        Assert.Equal(60, result.AverageSpeedKmh);
        Assert.Equal(20, result.AverageConsumptionKwhPer100Km);
        Assert.Equal(80, result.SocPercent);
        Assert.Equal(6, result.SampleCount);
    }

    [Fact]
    public void Fewer_than_two_minutes_is_not_available()
    {
        var result = LiveRangeCalculator.Calculate(
            [Sample(60, 50, 10), Sample(0, 50, 10)], Now);

        Assert.False(result.Available);
        Assert.Null(result.AverageConsumptionKwhPer100Km);
    }

    [Fact]
    public void Uses_battery_kwh_when_power_is_missing_and_scores_acceleration()
    {
        var samples = new List<LiveRangeSample>
        {
            new(Now.AddSeconds(-120), 36, null, 9.0, false, 80),
            new(Now.AddSeconds(-60), 72, null, 8.7, false, 79),
            new(Now, 72, null, 8.4, false, 78),
        };
        var result = LiveRangeCalculator.Calculate(samples, Now);

        Assert.True(result.Available);
        Assert.NotNull(result.AverageConsumptionKwhPer100Km);
        Assert.True(result.AggressionKwhPer100Km > 0);
    }
}
