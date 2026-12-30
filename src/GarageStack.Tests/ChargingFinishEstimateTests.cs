using GarageStack.Core.Helpers;
using GarageStack.Core.Models;

namespace GarageStack.Tests;

public class ChargingFinishEstimateTests
{
    private static TelemetrySnapshot Charging(double soc, double? power = 7.4) => new()
    {
        IsCharging = true,
        EvSocPercent = soc,
        ObcPowerSinglePhase = power,
    };

    [Fact]
    public void NearTheSelectedTarget_Warns()
    {
        Assert.True(ChargingFinishEstimate.IsNearCompletion(Charging(79), 80));
        Assert.True(ChargingFinishEstimate.IsNearCompletion(Charging(99), 100));
        Assert.True(ChargingFinishEstimate.IsNearCompletion(Charging(80), 80));
    }

    [Fact]
    public void WithinTenEstimatedMinutes_Warns()
    {
        // 80 - 70 = 10% of 53.9 kWh = 5.39 kWh; at 32.34 kW that is exactly ten minutes.
        Assert.True(ChargingFinishEstimate.IsNearCompletion(Charging(70, 32.34), 80));
        Assert.False(ChargingFinishEstimate.IsNearCompletion(Charging(70, 16.17), 80));
    }

    [Fact]
    public void WithoutPower_TheRemainingPercentStillWarnsCloseToTheTarget()
    {
        Assert.True(ChargingFinishEstimate.IsNearCompletion(Charging(79, null), 80));
        Assert.False(ChargingFinishEstimate.IsNearCompletion(Charging(70, null), 80));
    }

    [Fact]
    public void NotCharging_NeverWarns()
    {
        var snapshot = Charging(99);
        snapshot.IsCharging = false;

        Assert.False(ChargingFinishEstimate.IsNearCompletion(snapshot, 100));
    }

    [Fact]
    public void ProgressBar_HasTenBlocksFilledToTheNearestTenth()
    {
        Assert.Equal("▰▰▰▰▰▰▱▱▱▱", ChargingFinishEstimate.ProgressBar(60));
        Assert.Equal("▰▰▰▰▰▰▰▰▱▱", ChargingFinishEstimate.ProgressBar(79.5));
        Assert.Equal("▰▰▰▰▰▰▰▰▰▰", ChargingFinishEstimate.ProgressBar(100));
    }
}
