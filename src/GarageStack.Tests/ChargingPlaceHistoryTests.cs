using GarageStack.Api.Services;
using GarageStack.Core.Models;
using GarageStack.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GarageStack.Tests;

public sealed class ChargingPlaceHistoryTests : IDisposable
{
    private const double Latitude = -4.18345;
    private const double Longitude = -38.09897;

    private readonly AppDbContext _db;

    public ChargingPlaceHistoryTests()
    {
        var root = new InMemoryDatabaseRoot();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString(), root).Options);
    }

    public void Dispose() => _db.Dispose();

    private static ChargingPlan Registered(Action<ChargingPlan>? configure = null)
    {
        var plan = new ChargingPlan
        {
            VehicleId = 1,
            StartedAt = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc),
            EndedAt = new DateTime(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc),
            StartSocPercent = 20,
            TargetSocPercent = 80,
            ChargerType = "fast",
            PricePerKwh = 1,
            GpsLatitude = Latitude,
            GpsLongitude = Longitude,
            Latitude = Latitude,
            Longitude = Longitude,
            LocationName = "Posto Central",
            AppName = "App de recarga",
            City = "Quixada",
        };
        configure?.Invoke(plan);
        return plan;
    }

    private static ChargingPlan Pending() => new()
    {
        VehicleId = 1,
        StartedAt = new DateTime(2026, 12, 29, 22, 0, 0, DateTimeKind.Utc),
        StartSocPercent = 30,
        TargetSocPercent = 80,
        ChargerType = "fast",
        IsPending = true,
        GpsLatitude = Latitude + 0.00002,
        GpsLongitude = Longitude - 0.00002,
    };

    [Fact]
    public async Task AChargeAtTheSamePlace_ReusesStationAppAndCity()
    {
        _db.ChargingPlans.Add(Registered());
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var current = Pending();

        await ChargingPlaceHistory.ApplyAsync(_db, current, TestContext.Current.CancellationToken);

        Assert.Equal("Posto Central", current.LocationName);
        Assert.Equal("App de recarga", current.AppName);
        Assert.Equal("Quixada", current.City);
        Assert.False(current.IsPrivate);
    }

    [Fact]
    public async Task APrivatePlace_IsReusedAsPrivate_WithoutAnAppOrCity()
    {
        _db.ChargingPlans.Add(Registered(p =>
        {
            p.LocationName = "Casa";
            p.IsPrivate = true;
            p.AppName = null;
            p.City = null;
        }));
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var current = Pending();

        await ChargingPlaceHistory.ApplyAsync(_db, current, TestContext.Current.CancellationToken);

        Assert.Equal("Casa", current.LocationName);
        Assert.Null(current.AppName);
        Assert.Null(current.City);
        Assert.True(current.IsPrivate);
    }

    [Fact]
    public async Task AChargeFarAway_DoesNotReuseTheLastPlace()
    {
        _db.ChargingPlans.Add(Registered());
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var current = Pending();
        current.GpsLatitude = Latitude + 1;

        await ChargingPlaceHistory.ApplyAsync(_db, current, TestContext.Current.CancellationToken);

        Assert.Null(current.LocationName);
        Assert.Null(current.AppName);
        Assert.False(current.IsPrivate);
    }
}
