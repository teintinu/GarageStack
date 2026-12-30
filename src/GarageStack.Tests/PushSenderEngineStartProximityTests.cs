using System.Security.Cryptography;
using GarageStack.Core.Configuration;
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

public sealed class PushSenderEngineStartProximityTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _services;
    private readonly FixedTimeProvider _clock = new(Now);
    private readonly FakeHttpHandler _http = new("{}");

    public PushSenderEngineStartProximityTests()
    {
        var root = new InMemoryDatabaseRoot();
        var name = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name, root))
            .AddScoped<IVehicleRepository, VehicleRepository>()
            .AddScoped<ITelemetryRepository>(sp => new TelemetryRepository(
                sp.GetRequiredService<AppDbContext>(), time: _clock))
            .AddScoped<INotificationRepository, NotificationRepository>()
            .AddScoped<IPushSubscriptionRepository, PushSubscriptionRepository>()
            .AddScoped<IPhonePositionRepository, PhonePositionRepository>()
            .BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PushSenderService Sender()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = ecdsa.ExportParameters(true);
        var publicKey = new byte[65];
        publicKey[0] = 0x04;
        Buffer.BlockCopy(key.Q.X!, 0, publicKey, 1, 32);
        Buffer.BlockCopy(key.Q.Y!, 0, publicKey, 33, 32);
        var vapid = new VapidOptions
        {
            PublicKey = Base64Url(publicKey),
            PrivateKey = Base64Url(key.D!),
            Subject = "mailto:test@example.com",
        };
        return new PushSenderService(
            NullLogger<PushSenderService>.Instance,
            _services.GetRequiredService<IServiceScopeFactory>(),
            vapid,
            new FakeHttpClientFactory(_http),
            WorkerLocalizer.Notifications(),
            _clock);
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private async Task<int> SeedAsync(double phoneLatitude, double phoneLongitude)
    {
        int vehicleId;
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var vehicle = new Vehicle { Vin = "FAKEVN00000000001" };
            db.Vehicles.Add(vehicle);
            await db.SaveChangesAsync(Ct);
            vehicleId = vehicle.Id;
            db.TelemetrySnapshots.Add(new TelemetrySnapshot
            {
                VehicleId = vehicleId,
                RecordedAt = Now.UtcDateTime,
                Latitude = -4.183497,
                Longitude = -38.099029,
            });
            await db.SaveChangesAsync(Ct);
        }

        using (var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            var receiver = new byte[65];
            receiver[0] = 0x04;
            var key = ecdsa.ExportParameters(false);
            Buffer.BlockCopy(key.Q.X!, 0, receiver, 1, 32);
            Buffer.BlockCopy(key.Q.Y!, 0, receiver, 33, 32);
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.PushSubscriptions.Add(new PushSubscription
            {
                Endpoint = "https://push.example/abc",
                P256DhKey = Base64Url(receiver),
                AuthKey = Base64Url(RandomNumberGenerator.GetBytes(16)),
                TimeZoneId = "America/Fortaleza",
                PhoneTrackerId = "tracker12345678",
            });
            await db.SaveChangesAsync(Ct);
        }

        using (var scope = _services.CreateScope())
        {
            var positions = scope.ServiceProvider.GetRequiredService<IPhonePositionRepository>();
            await positions.AddAsync(vehicleId, "tracker12345678",
            [
                new PhonePosition
                {
                    VehicleId = vehicleId,
                    RecordedAt = Now.UtcDateTime,
                    Latitude = phoneLatitude,
                    Longitude = phoneLongitude,
                    AccuracyM = 5,
                },
            ], Ct);
        }
        return vehicleId;
    }

    [Fact]
    public async Task PhoneAtTheCar_ReceivesNoPush_AndTheRecordDoesNotCountAsUnseen()
    {
        var vehicleId = await SeedAsync(-4.183497, -38.099029);
        using var sender = Sender();

        await sender.SendToAllAsync("Engine started", "Your car has been started.", Ct,
            NotificationCategories.EngineStart, vehicleId);

        Assert.Equal(0, _http.CallCount);
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var record = await db.AppNotifications.SingleAsync(Ct);
        Assert.True(record.IsRead);
        Assert.False(record.IsArchived);
    }

    [Fact]
    public async Task PhoneAwayFromTheCar_ReceivesThePush()
    {
        var vehicleId = await SeedAsync(-4.193497, -38.099029);
        using var sender = Sender();

        await sender.SendToAllAsync("Engine started", "Your car has been started.", Ct,
            NotificationCategories.EngineStart, vehicleId);

        Assert.Equal(1, _http.CallCount);
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False((await db.AppNotifications.SingleAsync(Ct)).IsRead);
    }
}
