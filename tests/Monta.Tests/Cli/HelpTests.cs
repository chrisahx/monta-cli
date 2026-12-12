using System.ComponentModel;
using System.Reflection;
using System.Text.RegularExpressions;
using Monta.Cli.Commands;
using Spectre.Console.Cli;

namespace Monta.Tests.Cli;

public class HelpTests
{
    private static readonly IReadOnlyDictionary<string, string[]> Screens = new Dictionary<
        string,
        string[]
    >
    {
        [""] =
        [
            "Read Monta chargers",
            "auth",
            "charge-points",
            "charges",
            "wallet",
            "MONTA_ACCESS_TOKEN",
            "MONTA_CLIENT_ID",
            "MONTA_CLIENT_SECRET",
            "data.text",
            "README",
            "monta <group> <command> --help",
        ],
        ["auth"] =
        [
            "Manage local authentication",
            "login",
            "save encrypted tokens locally",
            "status",
            "token expiry",
            "me",
            "granted scopes",
            "logout",
            "without revoking remote tokens",
        ],
        ["charge-points"] =
        [
            "Discover charge points",
            "list",
            "authenticated application",
            "get",
            "by ID",
        ],
        ["charges"] =
        [
            "real charging actions",
            "list",
            "creation time",
            "get",
            "reported state",
            "consumption",
            "time intervals",
            "start",
            "selected charge point",
            "stop",
            "selected charging session",
        ],
        ["wallet"] =
        [
            "Read paginated wallet transactions",
            "transactions",
            "authenticated application",
        ],
        ["auth login"] =
        [
            "save encrypted tokens locally",
            "hides both credential inputs",
            "MONTA_CLIENT_ID",
            "MONTA_CLIENT_SECRET",
            "not saved",
            "Unset MONTA_ACCESS_TOKEN",
            "private file key",
            "weaker",
            "MONTA_ENCRYPTION_KEY",
        ],
        ["auth status"] =
        [
            "token expiry",
            "key provider",
            "saved charge ID",
            "without calling Monta",
            "not proof",
            "environment-token mode",
            "never an implicit stop target",
        ],
        ["auth me"] = ["granted scopes", "active authentication source", "live API request"],
        ["auth logout"] =
        [
            "without revoking remote tokens",
            "CLI-managed key",
            "Does not unset MONTA_ACCESS_TOKEN",
            "external key",
            "not secure erasure",
        ],
        ["charge-points list"] =
        [
            "authenticated application",
            "one page by default",
            "not an atomic snapshot",
        ],
        ["charge-points get"] =
        [
            "<charge-point-id>",
            "Required positive 64-bit",
            "monta charge-points list",
        ],
        ["charges list"] =
        [
            "one page by default",
            "--charge-point-id",
            "other users' sessions",
            "Without --charge-point-id",
            "application's user",
            "--from",
            "--to",
            "inclusive",
            "session creation time, not energy delivery",
            "Z or +00:00",
            "nonzero offsets are rejected",
            "Must not exceed --to",
            "Must not precede --from",
            "Missing cost is not zero",
        ],
        ["charges get"] =
        [
            "<charge-id>",
            "Required positive 64-bit charging-session ID, not charger ID",
            "monta charges list",
            "unknown action outcomes",
            "not independent physical verification",
        ],
        ["charges consumption"] =
        [
            "<charge-id>",
            "Required positive 64-bit charging-session ID",
            "--interval",
            "seconds: 300, 600, 900, 1800, or 3600",
            "default: 900",
            "supported Monta-connected OCPP integration",
            "not estimated",
        ],
        ["charges start"] =
        [
            "--charge-point-id",
            "Required positive 64-bit charger ID",
            "Keep the returned session ID",
            "recovery pointer",
            "stateless environment-token mode does not",
            "monta charges list --charge-point-id <id>",
        ],
        ["charges stop"] =
        [
            "--charge-id",
            "Required positive 64-bit session ID to stop, not charger ID",
            "Never inferred from the saved ID",
            "monta charges get <charge-id>",
        ],
        ["wallet transactions"] =
        [
            "authenticated application",
            "one page by default",
            "not an atomic snapshot",
            "do not sum different currencies together",
        ],
    };

    public static IEnumerable<object[]> HelpCases()
    {
        foreach (var command in Screens.Keys)
        foreach (var json in new[] { false, true })
        foreach (var environmentToken in new[] { false, true })
            yield return [command, json, environmentToken];
    }

    [Theory]
    [MemberData(nameof(HelpCases))]
    public async Task HelpIsCompleteAndHasNoSideEffects(
        string command,
        bool json,
        bool environmentToken
    )
    {
        using var harness = new CliHarness();
        var vault = new FakeNativeTokenStore { Unavailable = true };
        harness.NativeStore = vault;
        harness.Environment["MONTA_CLIENT_ID"] = "help-client-id-secret";
        harness.Environment["MONTA_CLIENT_SECRET"] = "help-client-secret";
        if (environmentToken)
            harness.Environment["MONTA_ACCESS_TOKEN"] = "help-access-token-secret";
        var handler = new FakeHttp(_ =>
            throw new InvalidOperationException("Help must not call Monta.")
        );
        using var http = new HttpClient(handler);
        var args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries).Append("--help");
        if (json)
            args = args.Append("--json");

        var result = await harness.RunAsync(http, args.ToArray());

        Assert.Equal(0, result.Code);
        Assert.Empty(result.Stderr);
        Assert.Equal(0, handler.Attempts);
        Assert.False(Directory.Exists(harness.DirectoryPath));
        Assert.Equal(0, vault.Reads + vault.Writes + vault.Deletes);
        foreach (var secret in harness.Environment.Values)
            Assert.DoesNotContain(secret, result.Stdout);
        var text = Normalize(
            json
                ? result.Json().GetProperty("data").GetProperty("text").GetString()!
                : result.Stdout
        );
        Assert.DoesNotContain('\u001b', text);
        foreach (var phrase in Screens[command])
            Assert.Contains(phrase, text);
        Assert.Contains("USAGE:", text);
        Assert.Contains("EXAMPLES:", text);
        if (command.Contains(' '))
        {
            Assert.Contains($"monta {command}", text);
            Assert.Contains("--json", text);
            Assert.Contains("one JSON success/error envelope", text);
            Assert.Contains("data.text", text);
        }
        if (command.EndsWith(" list", StringComparison.Ordinal) || command == "wallet transactions")
            AssertPagingHelp(text);
        if (command is "charges start" or "charges stop")
            AssertControlHelp(text);
    }

    [Fact]
    public void EveryDeclaredOptionAndArgumentHasADescription()
    {
        var settings = typeof(Settings)
            .Assembly.GetTypes()
            .Where(type => typeof(Settings).IsAssignableFrom(type));
        foreach (
            var property in settings.SelectMany(type =>
                type.GetProperties(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly
                )
            )
        )
        {
            if (
                property.IsDefined(typeof(CommandOptionAttribute))
                || property.IsDefined(typeof(CommandArgumentAttribute))
            )
            {
                var description = property.GetCustomAttribute<DescriptionAttribute>();
                Assert.True(
                    !string.IsNullOrWhiteSpace(description?.Description),
                    $"Missing help for {property.DeclaringType!.Name}.{property.Name}"
                );
            }
        }
    }

    private static void AssertPagingHelp(string text)
    {
        foreach (
            var phrase in new[]
            {
                "--page",
                "Zero-based",
                "default: 0",
                "--per-page",
                "1–100",
                "default: 10",
                "--all",
                "100 items per request",
                "Cannot combine with --all",
                "Excludes --page/--per-page",
                "results can change between requests",
            }
        )
            Assert.Contains(phrase, text);
    }

    private static void AssertControlHelp(string text)
    {
        Assert.True(
            text.IndexOf("REAL ACTION", StringComparison.Ordinal)
                < text.IndexOf("EXAMPLES:", StringComparison.Ordinal)
        );
        foreach (
            var phrase in new[]
            {
                "REAL ACTION",
                "IDs are illustrative",
                "--yes",
                "JSON/noninteractive use requires --yes",
                "does not bypass API permissions",
                "not a guarantee of physical energy delivery or cessation",
                "one follow-up state check",
                "warnings with exit 0",
                "Do not replay an accepted action",
                "unknown outcome returns exit 4",
                "do not blindly retry",
            }
        )
            Assert.Contains(phrase, text);
    }

    private static string Normalize(string text)
    {
        // Human help may use terminal styling; JSON is checked for raw escapes by Json().
        var plain = Regex.Replace(text, @"\x1B\[[0-?]*[ -/]*[@-~]", "");
        return Regex.Replace(plain, @"\s+", " ").Trim();
    }
}
