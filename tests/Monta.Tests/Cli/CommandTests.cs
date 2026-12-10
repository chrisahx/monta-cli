using System.Net;
using System.Net.Http.Headers;
using static Monta.Tests.FakeHttp;

namespace Monta.Tests.Cli;

public class CommandTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VersionIsAvailableWithoutAuthenticationOrStorage(bool json)
    {
        using var harness = new CliHarness();
        var handler = new FakeHttp(_ => throw new InvalidOperationException());
        using var http = new HttpClient(handler);
        var args = json ? new[] { "--version", "--json" } : new[] { "--version" };

        var result = await harness.RunAsync(http, args);
        Assert.Equal(0, result.Code);
        // CLI releases may have a prerelease suffix independent of the Core version.
        var text = json
            ? result.Json().GetProperty("data").GetProperty("text").GetString()!
            : result.Stdout;
        Assert.Matches(@"^\d+\.\d+\.\d+", text.Trim());
        Assert.Empty(result.Stderr);
        Assert.Equal(0, handler.Attempts);
        Assert.False(Directory.Exists(harness.DirectoryPath));
    }

    [Theory]
    [InlineData("charges start --charge-point-id 1")]
    [InlineData("charges stop --charge-id 1")]
    [InlineData("charges start --yes")]
    [InlineData("charges stop --charge-id -1 --yes")]
    [InlineData("charges stop --charge-id 42 --yes extra-argument")]
    [InlineData("charges list --all --page 0")]
    [InlineData("charge-points list --per-page 101")]
    [InlineData("charge-points list --page -1")]
    [InlineData("charge-points get this-secret-is-not-an-id")]
    [InlineData("charge-points get")]
    [InlineData("charges consumption 1 --interval 60")]
    [InlineData("charges list --from 2026-01-01T00:00:00")]
    [InlineData("charges list --from 2026-01-02T00:00:00Z --to 2026-01-01T00:00:00Z")]
    [InlineData("not-a-command")]
    public async Task InvalidOrUnconfirmedCommandsNeverMakeRequests(string input)
    {
        using var harness = new CliHarness();
        var handler = new FakeHttp(_ => throw new InvalidOperationException());
        using var http = new HttpClient(handler);
        harness.Environment["MONTA_ACCESS_TOKEN"] = "unused-token";

        var result = await harness.RunAsync(http, [.. input.Split(' '), "--json"]);
        Assert.Equal(2, result.Code);
        Assert.Equal(
            "invalid_arguments",
            result.Json().GetProperty("error").GetProperty("code").GetString()
        );
        Assert.DoesNotContain("this-secret-is-not-an-id", result.Stdout);
        Assert.Equal(0, handler.Attempts);
        Assert.False(Directory.Exists(harness.DirectoryPath));
    }

    [Fact]
    public async Task HumanNoninteractiveControlRequiresConfirmationToo()
    {
        using var harness = new CliHarness();
        var handler = new FakeHttp(_ => throw new InvalidOperationException());
        using var http = new HttpClient(handler);

        var result = await harness.RunAsync(http, "charges", "start", "--charge-point-id", "42");
        Assert.Equal(2, result.Code);
        Assert.Empty(result.Stdout);
        Assert.Contains("--yes", result.Stderr);
        Assert.Equal(0, handler.Attempts);
    }

    [Fact]
    public async Task JsonListsKeepPageMetadataAndCanTraverseAllPages()
    {
        using var harness = new CliHarness();
        harness.Environment["MONTA_ACCESS_TOKEN"] = "headless-token";
        var handler = new FakeHttp(request =>
        {
            Assert.Equal(
                new AuthenticationHeaderValue("Bearer", "headless-token"),
                request.Headers.Authorization
            );
            var body = Fixture("points").Replace("\"totalPageCount\": 1", "\"totalPageCount\": 2");
            return request.RequestUri!.Query switch
            {
                "?page=0&perPage=100" => Json(body),
                "?page=1&perPage=100" => Json(
                    body.Replace("\"currentPage\": 0", "\"currentPage\": 1")
                        .Replace("4000000001", "4000000009")
                ),
                _ => throw new InvalidOperationException(),
            };
        });
        using var http = new HttpClient(handler);

        var onePage = await harness.RunAsync(
            http,
            "--json",
            "charge-points",
            "list",
            "--per-page",
            "100"
        );
        Assert.Equal(0, onePage.Code);
        Assert.Equal(
            2,
            onePage.Json().GetProperty("meta").GetProperty("totalPageCount").GetInt32()
        );
        var all = await harness.RunAsync(http, "charge-points", "list", "--json", "--all");
        Assert.Equal(0, all.Code);
        var data = all.Json().GetProperty("data");
        Assert.Equal(
            new[] { 4000000001L, 4000000009L },
            data.EnumerateArray().Select(p => p.GetProperty("id").GetInt64())
        );
        Assert.Equal(2, all.Json().GetProperty("pages").GetArrayLength());
        Assert.Equal(3, handler.Attempts);
        Assert.False(Directory.Exists(harness.DirectoryPath));
    }

    [Fact]
    public async Task ChargesPassValidUtcDateBoundsToCore()
    {
        using var harness = new CliHarness();
        harness.Environment["MONTA_ACCESS_TOKEN"] = "headless-token";
        using var http = new HttpClient(
            new FakeHttp(request =>
            {
                Assert.Equal(
                    "?page=2&perPage=2&chargePointId=4000000001&fromDate=2026-02-01T10%3A30%3A00.0000000Z&toDate=2026-02-01T11%3A30%3A00.5000000Z",
                    request.RequestUri!.Query
                );
                return Response("charges");
            })
        );

        var result = await harness.RunAsync(
            http,
            "charges",
            "list",
            "--charge-point-id",
            "4000000001",
            "--from",
            "2026-02-01T10:30:00Z",
            "--to",
            "2026-02-01T11:30:00.5+00:00",
            "--page",
            "2",
            "--per-page",
            "2",
            "--json"
        );
        Assert.Equal(0, result.Code);
        Assert.Equal(2, result.Json().GetProperty("data").GetArrayLength());
    }

    [Fact]
    public async Task MeDoesNotEchoApplicationCredentials()
    {
        using var harness = new CliHarness();
        harness.Environment["MONTA_ACCESS_TOKEN"] = "headless-token";
        using var http = new HttpClient(
            new FakeHttp(request =>
            {
                Assert.Equal("/api/v1/auth/me", request.RequestUri!.AbsolutePath);
                return Response("me");
            })
        );

        var result = await harness.RunAsync(http, "auth", "me", "--json");
        Assert.Equal(0, result.Code);
        Assert.Equal(2, result.Json().GetProperty("data").GetProperty("scopes").GetArrayLength());
        Assert.DoesNotContain("headless-token", result.Stdout);
        Assert.DoesNotContain("fixture-secret", result.Stdout);
        Assert.DoesNotContain("fixture-client", result.Stdout);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, 3, "authentication_required")]
    [InlineData(HttpStatusCode.Forbidden, 3, "permission_denied")]
    [InlineData(HttpStatusCode.TooManyRequests, 1, "rate_limited")]
    public async Task RejectedControlIsNotReplayed(HttpStatusCode status, int exitCode, string code)
    {
        using var harness = new CliHarness();
        harness.Environment["MONTA_ACCESS_TOKEN"] = "headless-token";
        var handler = new FakeHttp(_ =>
        {
            var response = Json(
                """{"message":"headless-token", "errorCode":"also-private"}""",
                status
            );
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(12));
            return response;
        });
        using var http = new HttpClient(handler);

        var result = await harness.RunAsync(
            http,
            "charges",
            "stop",
            "--charge-id",
            "42",
            "--yes",
            "--json"
        );
        Assert.Equal(exitCode, result.Code);
        var error = result.Json().GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(12, error.GetProperty("retryAfterSeconds").GetInt32());
        Assert.DoesNotContain("headless-token", result.Stdout);
        Assert.DoesNotContain("also-private", result.Stdout);
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task StartTimeoutReportsUnknownWithTargetAndNeverRetries()
    {
        using var harness = new CliHarness();
        harness.Environment["MONTA_ACCESS_TOKEN"] = "headless-token";
        var handler = new FakeHttp((_, _) => throw new TaskCanceledException());
        using var http = new HttpClient(handler);

        var result = await harness.RunAsync(
            http,
            "charges",
            "start",
            "--charge-point-id",
            "4000000001",
            "--yes",
            "--json"
        );
        Assert.Equal(4, result.Code);
        var error = result.Json().GetProperty("error");
        Assert.Equal("outcome_unknown", error.GetProperty("code").GetString());
        Assert.Equal(4000000001L, error.GetProperty("chargePointId").GetInt64());
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task FollowUpFailureDoesNotEraseAcceptedStart()
    {
        using var harness = new CliHarness();
        harness.Environment["MONTA_ACCESS_TOKEN"] = "headless-token";
        var handler = new FakeHttp(request =>
            request.Method == HttpMethod.Post
                ? Response("control")
                : Json("{}", HttpStatusCode.Forbidden)
        );
        using var http = new HttpClient(handler);

        var result = await harness.RunAsync(
            http,
            "charges",
            "start",
            "--charge-point-id",
            "4000000001",
            "--yes",
            "--json"
        );
        Assert.Equal(0, result.Code);
        var data = result.Json().GetProperty("data");
        Assert.True(data.GetProperty("accepted").GetBoolean());
        Assert.False(data.GetProperty("stateConfirmed").GetBoolean());
        Assert.Equal("starting", data.GetProperty("returnedState").GetString());
        Assert.Equal(4000000002L, data.GetProperty("chargeId").GetInt64());
        Assert.Equal(
            "state_check_failed",
            data.GetProperty("warnings")[0].GetProperty("code").GetString()
        );
        Assert.Equal(2, handler.Attempts);
        Assert.False(Directory.Exists(harness.DirectoryPath));
    }
}
