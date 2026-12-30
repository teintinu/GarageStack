using System.Net;
using System.Text.Json;

namespace GarageStack.Tests;

/// <summary>The parked maximum refresh starts the car's own 10-minute climate cycle.</summary>
public sealed class ClimateRefreshEndpointTests : ApiHostTests
{
    private const string Url = $"/api/vehicles/{DemoVin}/climate-run/max";

    [Fact]
    public async Task AParkedCar_GetsAMaximumRefreshForTenMinutes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreatePasswordOnlyFactory();
        using var client = CreateClient(factory);
        await PasswordLoginAsync(client, ct);

        var parked = await client.PostAsJsonAsync($"/api/demo/status/{DemoVin}",
            new { engineRunning = false, speed = 0.0, driving = false }, ct);
        Assert.Equal(HttpStatusCode.NoContent, parked.StatusCode);

        var response = await client.PostAsync(Url, content: null, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var run = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(run.GetProperty("active").GetBoolean());
        Assert.Equal("on", run.GetProperty("mode").GetString());
        var started = run.GetProperty("startedAt").GetDateTime();
        var until = run.GetProperty("until").GetDateTime();
        Assert.Equal(TimeSpan.FromMinutes(10), until - started);
        Assert.Equal(JsonValueKind.Null, run.GetProperty("nextRestartAt").ValueKind);
    }
}
