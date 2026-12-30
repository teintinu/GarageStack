using GarageStack.Core.Helpers;
using GarageStack.Core.Models;

namespace GarageStack.Tests;

public class ClimateRefreshTests
{
    [Fact]
    public void MaxRefresh_SetsTheLowestTemperature_ThenSwitchesClimateOn()
    {
        Assert.Equal(16, ClimateRefreshPlan.TemperatureC);
        Assert.Equal(10, ClimateRefreshPlan.Minutes);
        Assert.Equal(["climate-temperature", "climate"], ClimateRefreshPlan.Commands.Select(c => c.Command));
        Assert.Equal(["16", "on"], ClimateRefreshPlan.Commands.Select(c => c.Value));
    }

    [Fact]
    public void TheRunLength_IsTheCarsOwnCycle()
    {
        Assert.Equal(ClimateRunLimits.Cycle, TimeSpan.FromMinutes(ClimateRefreshPlan.Minutes));
    }
}
