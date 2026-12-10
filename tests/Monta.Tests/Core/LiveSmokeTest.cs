using Monta.Core;

namespace Monta.Tests.Core;

internal sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (
            string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable("MONTA_SMOKE_ACCESS_TOKEN")
            )
        )
            Skip = "Set MONTA_SMOKE_ACCESS_TOKEN explicitly to run this read-only test.";
    }
}

public sealed class LiveSmokeTest
{
    [LiveFact]
    [Trait("Category", "Live")]
    public async Task CanReadFirstPageOfChargePoints()
    {
        var token = Environment.GetEnvironmentVariable("MONTA_SMOKE_ACCESS_TOKEN");
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var result = await new MontaClient(http, new FixedToken(token!)).ListChargePointsAsync(
            new(0, 1)
        );
        Assert.Equal(0, result.Meta.CurrentPage);
    }
}
