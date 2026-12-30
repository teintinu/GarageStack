using GarageStack.Core.Helpers;
using GarageStack.Core.Models;

namespace GarageStack.Tests;

public class PhoneProximityTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
    private const double CarLatitude = -4.183497;
    private const double CarLongitude = -38.099029;

    private static PhoneFix FixAt(double metresNorth, DateTime? at = null, double? accuracyM = 5) =>
        new(at ?? Now, CarLatitude + metresNorth / 111_195, CarLongitude, accuracyM, null, "app:tracker");

    [Theory]
    [InlineData(0, true)]
    [InlineData(25, true)]
    [InlineData(35, false)]
    public void PlacesThePhoneAtTheCarWithinThirtyMetres(double metres, bool expected)
    {
        Assert.Equal(expected, PhoneProximity.IsAtCar(FixAt(metres), CarLatitude, CarLongitude, Now));
    }

    [Fact]
    public void IgnoresAStaleOrInaccurateFix()
    {
        Assert.False(PhoneProximity.IsAtCar(FixAt(0, Now.AddMinutes(-6)), CarLatitude, CarLongitude, Now));
        Assert.False(PhoneProximity.IsAtCar(FixAt(0, accuracyM: 101), CarLatitude, CarLongitude, Now));
        Assert.True(PhoneProximity.IsAtCar(FixAt(0, Now.AddMinutes(-1)), CarLatitude, CarLongitude, Now));
    }
}
