using System.Net;
using System.Text.Json;
using GarageStack.Core.Interfaces;
using GarageStack.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarageStack.Tests;

/// <summary>Walk-away locking as the settings read and save it, on the demo car.</summary>
public sealed class AutoLockEndpointTests : ApiHostTests
{
    private const string Url = $"/api/vehicles/{DemoVin}/auto-lock";

    [Fact]
    public async Task TheDemoCar_LocksItselfAndDidLastNight()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreatePasswordOnlyFactory();
        using var client = CreateClient(factory);
        await PasswordLoginAsync(client, ct);

        var rule = await client.GetFromJsonAsync<JsonElement>(Url, ct);

        Assert.True(rule.GetProperty("enabled").GetBoolean());
        Assert.Equal("locked", rule.GetProperty("lastOutcome").GetString());
        Assert.Equal("polls", rule.GetProperty("lastTrigger").GetString());
        Assert.EndsWith("Z", rule.GetProperty("lastRunAt").GetString());
    }

    // The Worker's record of the last lock is not the user's to set, and a save leaves it.
    [Fact]
    public async Task Saving_ChangesTheRule_AndKeepsTheLastLock()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreatePasswordOnlyFactory();
        using var client = CreateClient(factory);
        await PasswordLoginAsync(client, ct);
        var before = await client.GetFromJsonAsync<JsonElement>(Url, ct);

        var response = await client.PutAsJsonAsync(Url,
            new { enabled = true, delayMinutes = 12, usePhone = false, phoneDistanceMeters = 300 }, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await client.GetFromJsonAsync<JsonElement>(Url, ct);
        Assert.Equal(12, saved.GetProperty("delayMinutes").GetInt32());
        Assert.False(saved.GetProperty("usePhone").GetBoolean());
        Assert.Equal(300, saved.GetProperty("phoneDistanceMeters").GetInt32());
        Assert.Equal(before.GetProperty("lastRunAt").GetString(), saved.GetProperty("lastRunAt").GetString());
    }

    // One host for every case: each host takes a moment to start.
    [Fact]
    public async Task OutOfRange_IsRefusedWithTheReason()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreatePasswordOnlyFactory();
        using var client = CreateClient(factory);
        await PasswordLoginAsync(client, ct);

        (int DelayMinutes, int PhoneDistanceMeters, string Code)[] cases =
        [
            (-1, 150, "autoLock.delayOutOfRange"),
            (61, 150, "autoLock.delayOutOfRange"),
            (0, 49, "autoLock.phoneDistanceOutOfRange"),
            (0, 1001, "autoLock.phoneDistanceOutOfRange"),
        ];
        foreach (var (delayMinutes, phoneDistanceMeters, code) in cases)
        {
            var response = await client.PutAsJsonAsync(Url,
                new { enabled = true, delayMinutes, usePhone = true, phoneDistanceMeters }, ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, await ProblemCodeAsync(response, ct));
        }
    }

    [Fact]
    public async Task AnUnknownCar_IsNotFound()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreatePasswordOnlyFactory();
        using var client = CreateClient(factory);
        await PasswordLoginAsync(client, ct);

        var response = await client.GetAsync("/api/vehicles/FAKEVN00000000009/auto-lock", ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ALockFromTheApp_IsRememberedForTheWorker_AndUnlockingClearsIt()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreatePasswordOnlyFactory();
        using var client = CreateClient(factory);
        await PasswordLoginAsync(client, ct);
        var commands = $"/api/vehicles/{DemoVin}/commands";

        var locked = await client.PostAsJsonAsync($"{commands}/lock", new { value = "True" }, ct);

        Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var vehicleId = await db.Vehicles.Where(v => v.Vin == DemoVin).Select(v => v.Id).SingleAsync(ct);
            var rule = await scope.ServiceProvider.GetRequiredService<IAutoLockRuleRepository>().GetAsync(vehicleId, ct);
            Assert.NotNull(rule?.LockRequestedAt);
        }
        var attempting = await client.GetFromJsonAsync<JsonElement>(Url, ct);
        Assert.True(attempting.GetProperty("lockAttempting").GetBoolean());

        var unlocked = await client.PostAsJsonAsync($"{commands}/lock", new { value = "False" }, ct);

        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var vehicleId = await db.Vehicles.Where(v => v.Vin == DemoVin).Select(v => v.Id).SingleAsync(ct);
            var rule = await scope.ServiceProvider.GetRequiredService<IAutoLockRuleRepository>().GetAsync(vehicleId, ct);
            Assert.Null(rule?.LockRequestedAt);
        }
        var idle = await client.GetFromJsonAsync<JsonElement>(Url, ct);
        Assert.False(idle.GetProperty("lockAttempting").GetBoolean());
    }
}
