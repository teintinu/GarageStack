using GarageStack.Api.Authentication;

namespace GarageStack.Tests;

public class DeviceTokenAuthenticationTests
{
    [Fact]
    public void Matches_AcceptsOnlyTheExactToken()
    {
        const string configured = "gsd_abcdefghijklmnopqrstuvwxyz0123456789";

        Assert.True(DeviceTokenAuthentication.Matches(configured, configured));
        Assert.False(DeviceTokenAuthentication.Matches(configured + "x", configured));
        Assert.False(DeviceTokenAuthentication.Matches("gsd_", configured));
        Assert.False(DeviceTokenAuthentication.Matches("", configured));
    }
}
