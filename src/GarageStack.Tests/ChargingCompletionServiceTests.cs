using GarageStack.Core.Interfaces;
using GarageStack.Core.Models;
using GarageStack.Data;
using GarageStack.Data.Repositories;
using GarageStack.Worker.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace GarageStack.Tests;

public sealed class ChargingCompletionServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _services;
    private readonly FakePushSender _push = new();
    private readonly FixedTimeProvider _clock = new(Now);
    private readonly ChargingCompletionService _service;

    public ChargingCompletionServiceTests()
    {
        var root = new InMemoryDatabaseRoot();
        var name = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name, root))
            .AddScoped<IVehicleRepository, VehicleRepository>()
            .AddScoped<ITelemetryRepository>(sp => new TelemetryRepository(sp.GetRequiredService<AppDbContext>(), time: _clock))
            .AddScoped<IChargeLimitRuleRepository, ChargeLimitRuleRepository>()
            .BuildServiceProvider();
        _service = new ChargingCompletionService(
            NullLogger<ChargingCompletionService>.Instance,
            _services.GetRequiredService<IServiceScopeFactory>(),
            _push,
            WorkerLocalizer.Notifications(),
            _clock);
    }

    public void Dispose() => _services.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<int> SeedAsync(double soc, double target, bool autoStop)
    {
        int vehicleId;
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var vehicle = new Vehicle { Vin = "FAKEVN00000000001" };
            db.Vehicles.Add(vehicle);
            await db.SaveChangesAsync(Ct);
            vehicleId = vehicle.Id;
        }

        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ChargeLimitRules.Add(new ChargeLimitRule
            {
                VehicleId = vehicleId,
                TargetSocPercent = target,
                AutoStop = autoStop,
            });
            db.TelemetrySnapshots.Add(new TelemetrySnapshot
            {
                VehicleId = vehicleId,
                RecordedAt = Now.UtcDateTime,
                IsCharging = true,
                EvSocPercent = soc,
                ObcPowerSinglePhase = 7.4,
            });
            await db.SaveChangesAsync(Ct);
        }

        return vehicleId;
    }

    [Fact]
    public async Task NearTheSelectedTarget_WarnsOnce_EvenWithAutoStopOff()
    {
        var vehicleId = await SeedAsync(79.5, 80, autoStop: false);
        using (var probe = _services.CreateScope())
        {
            var db = probe.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.TelemetrySnapshots.AsNoTracking().ToListAsync(Ct);
            Assert.Single(rows);
            Assert.Equal(vehicleId, rows[0].VehicleId);
            Assert.Equal(79.5, rows[0].EvSocPercent);
            Assert.True(rows[0].IsCharging);
            var snapshot = await probe.ServiceProvider.GetRequiredService<ITelemetryRepository>()
                .GetMergedLatestAsync(vehicleId, Ct);
            Assert.NotNull(snapshot);
            Assert.True(snapshot.IsCharging);
            Assert.Equal(79.5, snapshot.EvSocPercent);
        }

        await _service.RunPassAsync(Ct);
        await _service.RunPassAsync(Ct);

        var push = Assert.Single(_push.Sent);
        Assert.Equal(NotificationCategories.ChargingAlmostComplete, push.Category);
        Assert.Contains("80%", push.Body);
        Assert.Equal("ev-charge-1", _push.Tags[0]);
        Assert.True(_push.Renotifies[0]);
    }

    [Fact]
    public async Task FarFromTheTarget_AnnouncesTheStart_ThenUpdatesSilentlyEveryFiveMinutes()
    {
        await SeedAsync(60, 80, autoStop: false);

        await _service.RunPassAsync(Ct);
        await _service.RunPassAsync(Ct);

        var start = Assert.Single(_push.Sent);
        Assert.Equal(NotificationCategories.ChargingProgress, start.Category);
        Assert.Equal("Charging started", start.Title);
        Assert.Equal("ev-charge-1", _push.Tags[0]);
        Assert.True(_push.Renotifies[0]);

        _clock.Advance(TimeSpan.FromMinutes(4));
        await _service.RunPassAsync(Ct);
        Assert.Single(_push.Sent);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await _service.RunPassAsync(Ct);

        Assert.Equal(2, _push.Sent.Count);
        Assert.Equal(NotificationCategories.ChargingProgress, _push.Sent[1].Category);
        Assert.Equal("Charging progress", _push.Sent[1].Title);
        Assert.Equal("ev-charge-1", _push.Tags[1]);
        Assert.False(_push.Renotifies[1]);
    }
}
