using System.Net;
using System.Text.Json;

namespace GarageStack.Tests;

/// <summary>The charging limit is saved on the server, so every browser reads the same one.</summary>
public sealed class ChargeLimitEndpointTests : ApiHostTests
{
    private const string Url = $"/api/vehicles/{DemoVin}/charge-limit";

    [Fact]
    public async Task ASavedLimit_IsReadBack_ByAnotherRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreatePasswordOnlyFactory();
        using var client = CreateClient(factory);
        await PasswordLoginAsync(client, ct);

        var saved = await client.PutAsJsonAsync(Url,
            new { targetSocPercent = 80, autoStop = true }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var read = await client.GetFromJsonAsync<JsonElement>(Url, ct);
        Assert.Equal(80, read.GetProperty("targetSocPercent").GetDouble());
        Assert.True(read.GetProperty("autoStop").GetBoolean());
    }

    [Fact]
    public async Task AtOneHundredPercent_AutoStopIsOff()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreatePasswordOnlyFactory();
        using var client = CreateClient(factory);
        await PasswordLoginAsync(client, ct);

        await client.PutAsJsonAsync(Url, new { targetSocPercent = 100, autoStop = true }, ct);
        var read = await client.GetFromJsonAsync<JsonElement>(Url, ct);

        Assert.Equal(100, read.GetProperty("targetSocPercent").GetDouble());
        Assert.False(read.GetProperty("autoStop").GetBoolean());
    }

    [Fact]
    public async Task OutOfRange_IsRefusedWithTheReason()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreatePasswordOnlyFactory();
        using var client = CreateClient(factory);
        await PasswordLoginAsync(client, ct);

        var response = await client.PutAsJsonAsync(Url,
            new { targetSocPercent = 40, autoStop = true }, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("chargeLimit.target", await ProblemCodeAsync(response, ct));
    }
}
