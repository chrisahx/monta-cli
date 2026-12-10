using System.Text.Json;
using Monta.Cli;
using Monta.Cli.Auth;

namespace Monta.Tests.Cli;

internal sealed class CliHarness : IDisposable
{
    internal string DirectoryPath { get; } =
        Path.Combine(Path.GetTempPath(), "monta-tests", Guid.NewGuid().ToString("N"));
    internal Dictionary<string, string> Environment { get; } = new();
    internal TestClock Clock { get; } = new();
    internal INativeTokenStore NativeStore { get; set; } =
        new FakeNativeTokenStore { Unavailable = true };

    internal string? GetEnvironment(string name) =>
        Environment.GetValueOrDefault(name)
        ?? (name == "XDG_CONFIG_HOME" ? Path.Combine(DirectoryPath, "config") : null);

    internal async Task<CommandResult> RunAsync(HttpClient client, params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = await CliApplication.RunAsync(
            args,
            client,
            DirectoryPath,
            GetEnvironment,
            stdout,
            stderr,
            false,
            Clock,
            CancellationToken.None,
            NativeStore
        );
        return new(code, stdout.ToString(), stderr.ToString());
    }

    public void Dispose()
    {
        if (Directory.Exists(DirectoryPath))
            Directory.Delete(DirectoryPath, recursive: true);
    }
}

internal sealed record CommandResult(int Code, string Stdout, string Stderr)
{
    internal JsonElement Json()
    {
        Assert.Empty(Stderr);
        Assert.DoesNotContain('\u001b', Stdout);
        using var document = JsonDocument.Parse(Stdout);
        return document.RootElement.Clone();
    }
}

internal sealed class TestClock : TimeProvider
{
    internal DateTimeOffset Now { get; set; } = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

    public override DateTimeOffset GetUtcNow() => Now;
}
