using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Monta.Core;
using Monta.Core.Models;
using static Monta.Tests.FakeHttp;

namespace Monta.Tests.Core;

public class ClientTests
{
    private const long PointId = 4000000001L;
    private const long ChargeId = 4000000002L;

    [Fact]
    public async Task TokenRequestsUseDocumentedBodiesAndParseExpiry()
    {
        var handler = new FakeHttp(
            async (request, ct) =>
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Null(request.Headers.Authorization);
                Assert.Equal("application/json", request.Content!.Headers.ContentType?.MediaType);
                using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync(ct));
                if (request.RequestUri!.AbsolutePath.EndsWith("/token"))
                {
                    Assert.Equal("/api/v1/auth/token", request.RequestUri.AbsolutePath);
                    Assert.Equal("id", body.RootElement.GetProperty("clientId").GetString());
                    Assert.Equal(
                        "secret",
                        body.RootElement.GetProperty("clientSecret").GetString()
                    );
                    return Response("tokens");
                }
                Assert.Equal("/api/v1/auth/refresh", request.RequestUri.AbsolutePath);
                Assert.Equal(
                    "fixture-refresh",
                    body.RootElement.GetProperty("refreshToken").GetString()
                );
                return Json(Fixture("tokens").Replace("fixture-refresh", "rotated-refresh"));
            }
        );
        using var http = new HttpClient(handler);
        var client = new MontaAuthClient(http);
        var original = await client.GetTokenAsync("id", "secret");
        var rotated = await client.RefreshTokenAsync(original.RefreshToken);
        Assert.Equal("fixture-access", original.AccessToken);
        Assert.Equal(
            DateTimeOffset.Parse("2026-01-01T01:00:00.123456Z"),
            original.AccessTokenExpirationDate
        );
        Assert.Equal(
            DateTimeOffset.Parse("2026-01-31T00:00:00Z"),
            rotated.RefreshTokenExpirationDate
        );
        Assert.Equal("rotated-refresh", rotated.RefreshToken);
        Assert.Equal(2, handler.Attempts);
    }

    [Fact]
    public async Task ChargeQueryUsesTypedFiltersAndPreservesWireValues()
    {
        var handler = new FakeHttp(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(
                new AuthenticationHeaderValue("Bearer", "sample-token"),
                request.Headers.Authorization
            );
            Assert.Equal(
                "https://fake.example/v1/charges?page=2&perPage=2&chargePointId=4000000001&fromDate=2026-02-01T10%3A30%3A00.0000000Z&state=completed",
                request.RequestUri!.AbsoluteUri
            );
            return Response("charges");
        });
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://fake.example/v1/"),
        };
        var client = new MontaClient(http, new FixedToken("sample-token"));
        var result = await client.ListChargesAsync(
            new(2, 2),
            new(
                PointId,
                DateTimeOffset.Parse("2026-02-01T11:30:00+01:00"),
                State: ChargeState.Completed
            )
        );
        Assert.Equal(ChargeId, result.Data[0].Id);
        Assert.Equal("future-state", result.Data[0].State);
        Assert.Equal(3.125m, result.Data[0].ConsumedKwh);
        Assert.Equal(DateTimeOffset.Parse("2026-02-01T10:30:00.123456Z"), result.Data[0].CreatedAt);
        Assert.Null(result.Data[0].Cost);
        Assert.Equal("DKK", result.Data[0].Currency?.Identifier);
        Assert.Equal(0m, result.Data[1].Cost);
        Assert.Equal(new PageMetadata(2, 2, 2, 3, 6), result.Meta);
        Assert.Null(http.DefaultRequestHeaders.Authorization);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ControlsUseDocumentedRequestsAndDoNotReplay(bool start)
    {
        var handler = new FakeHttp(
            async (request, ct) =>
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                if (start)
                {
                    Assert.Equal("/api/v1/charges", request.RequestUri!.AbsolutePath);
                    Assert.Equal(
                        """{"chargePointId":4000000001}""",
                        await request.Content!.ReadAsStringAsync(ct)
                    );
                }
                else
                {
                    Assert.Equal(
                        $"/api/v1/charges/{ChargeId}/stop",
                        request.RequestUri!.AbsolutePath
                    );
                    Assert.Null(request.Content);
                }
                return start
                    ? Response("control")
                    : Json(Fixture("control").Replace("starting", "stopping"));
            }
        );
        using var http = new HttpClient(handler);
        var client = new MontaClient(http, new FixedToken("token"));

        var receipt = await (
            start ? client.StartChargeAsync(PointId) : client.StopChargeAsync(ChargeId)
        );
        Assert.Equal(ChargeId, receipt.Id);
        Assert.Equal(start ? "starting" : "stopping", receipt.State);
        Assert.Equal(1, handler.Attempts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InterruptedControlHasUnknownOutcome(bool start)
    {
        var handler = new FakeHttp((_, _) => throw new TaskCanceledException("private data"));
        using var http = new HttpClient(handler);
        var client = new MontaClient(http, new FixedToken("token"));

        var error = await Assert.ThrowsAsync<MontaApiException>(() =>
            start ? client.StartChargeAsync(PointId) : client.StopChargeAsync(ChargeId)
        );
        Assert.True(error.OutcomeUnknown);
        Assert.DoesNotContain("private data", error.ToString());
        Assert.Equal(1, handler.Attempts);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "{}")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "{\"id\":713}")]
    [InlineData(HttpStatusCode.OK, "this is not JSON")]
    public async Task IndeterminateControlResponseIsNotSafeToReplay(
        HttpStatusCode status,
        string body
    )
    {
        var handler = new FakeHttp(_ => Json(body, status));
        using var http = new HttpClient(handler);
        var client = new MontaClient(http, new FixedToken("token"));

        var error = await Assert.ThrowsAsync<MontaApiException>(() =>
            client.StopChargeAsync(ChargeId)
        );
        Assert.True(error.OutcomeUnknown);
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task ErrorsExposeOnlySafeDetails()
    {
        var handler = new FakeHttp(_ =>
        {
            var response = Json(
                """{"status":"UNAUTHORIZED","message":"secret-value","errorCode":"INVALID_ACCESS_TOKEN","context":"secret-value"}""",
                HttpStatusCode.Unauthorized
            );
            response.Headers.Add("X-Request-Id", "request-42");
            return response;
        });
        using var http = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<MontaApiException>(() =>
            new MontaAuthClient(http).GetTokenAsync("id", "secret-value")
        );
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal("INVALID_ACCESS_TOKEN", error.ErrorCode);
        Assert.Equal("request-42", error.RequestId);
        Assert.DoesNotContain("secret-value", error.ToString());
    }

    [Fact]
    public async Task ReadCancellationFlowsThroughTransport()
    {
        var handler = new FakeHttp(
            async (_, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                throw new InvalidOperationException();
            }
        );
        using var http = new HttpClient(handler);
        using var cancel = new CancellationTokenSource();
        var client = new MontaClient(http, new FixedToken("token"));

        var request = client.GetChargePointAsync(PointId, cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task ConsumptionAndWalletUseTheirDocumentedEnvelopes()
    {
        var handler = new FakeHttp(request =>
            request.RequestUri!.PathAndQuery switch
            {
                "/api/v1/charges/4000000002/kwh-consumption?consumptionPeriodSizeInSeconds=900" =>
                    Response("consumption"),
                "/api/v1/wallet-transactions?page=0&perPage=10&state=complete" => Response(
                    "wallet"
                ),
                _ => throw new InvalidOperationException(),
            }
        );
        using var http = new HttpClient(handler);
        var client = new MontaClient(http, new FixedToken("token"));

        var consumption = await client.GetConsumptionAsync(ChargeId);
        var wallet = await client.ListWalletTransactionsAsync(
            filter: new(State: WalletState.Complete)
        );
        Assert.Equal(1.125m, consumption.KwhConsumption![0].Value);
        Assert.Equal(11.23m, Assert.Single(wallet.Data).FromAmount);
        Assert.Equal("EUR", wallet.Data[0].ToCurrency.Identifier);
    }
}
