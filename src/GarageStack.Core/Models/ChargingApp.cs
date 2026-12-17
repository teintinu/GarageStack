namespace GarageStack.Core.Models;

/// <summary>
/// A charging app the user registered for an app balance. Charges link to it by name only.
/// </summary>
public class ChargingApp
{
    public long Id { get; set; }
    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
    public double Credit { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public static class ChargingAppLimits
{
    public const int NameMaxLength = 100;
    public const double CreditMax = 1_000_000;
}
