using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Monta.Cli.Auth;
using Monta.Core;
using Monta.Core.Models;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Monta.Cli.Output;

internal sealed record CliError(
    string Code,
    string Message,
    int? HttpStatus = null,
    string? ApiCode = null,
    string? RequestId = null,
    double? RetryAfterSeconds = null,
    long? ChargePointId = null,
    long? ChargeId = null
);

internal sealed class InvalidArgumentsException(string message) : Exception(message);

internal sealed class CommandOutput(
    bool json,
    bool interactive,
    TextWriter stdout,
    TextWriter stderr,
    IAnsiConsole console
)
{
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions ErrorWire = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal bool Interactive => !json && interactive;
    internal IAnsiConsole Console => console;
    internal bool Written { get; private set; }

    internal int Data<T>(T data, Action? human = null)
    {
        Written = true;
        if (json)
            stdout.WriteLine(JsonSerializer.Serialize(new { data }, Wire));
        else if (human is not null)
            human();
        else
            Details(data);
        return 0;
    }

    internal int Page<T>(MontaPage<T> page, Action<IReadOnlyList<T>> human)
    {
        Written = true;
        if (json)
            stdout.WriteLine(JsonSerializer.Serialize(page, Wire));
        else
        {
            human(page.Data);
            var meta = page.Meta;
            console.WriteLine(
                $"Page {meta.CurrentPage} (zero-based), {meta.ItemCount} items; {meta.TotalPageCount} pages reported. Use --all to traverse them."
            );
        }
        return 0;
    }

    internal int All<T>(
        IReadOnlyList<T> data,
        IReadOnlyList<PageMetadata> pages,
        Action<IReadOnlyList<T>> human
    )
    {
        Written = true;
        if (json)
            stdout.WriteLine(JsonSerializer.Serialize(new { data, pages }, Wire));
        else
        {
            human(data);
            console.WriteLine($"{data.Count} items across {pages.Count} fetched page(s).");
        }
        return 0;
    }

    internal int Failure(int exitCode, CliError error)
    {
        Written = true;
        if (json)
            stdout.WriteLine(JsonSerializer.Serialize(new { error }, ErrorWire));
        else
        {
            stderr.WriteLine($"{error.Code}: {error.Message}");
            if (error.RequestId is { } id)
                stderr.WriteLine($"Request ID: {id}");
            if (error.RetryAfterSeconds is { } seconds)
                stderr.WriteLine($"Retry after {Math.Ceiling(seconds)} second(s).");
        }
        return exitCode;
    }

    internal int Failure(Exception exception) =>
        exception switch
        {
            InvalidArgumentsException ex => Failure(2, new("invalid_arguments", ex.Message)),
            CommandParseException or CommandRuntimeException => Failure(
                2,
                new("invalid_arguments", "Invalid command or arguments. See monta --help.")
            ),
            LoginRequiredException ex => Failure(3, new("authentication_required", ex.Message)),
            MontaApiException ex => ApiFailure(ex),
            OperationCanceledException => Failure(
                1,
                new("cancelled", "The operation was cancelled.")
            ),
            UnauthorizedAccessException or IOException => Failure(
                1,
                new(
                    "local_state_error",
                    "Could not access local state. Check permissions and other running Monta commands."
                )
            ),
            _ => Failure(
                1,
                new(
                    "unexpected_failure",
                    "The command could not complete. Check local setup and try a read-only command to diagnose."
                )
            ),
        };

    internal static CliError ApiError(MontaApiException ex, string code, string message) =>
        new(
            code,
            message,
            (int?)ex.StatusCode,
            ex.ErrorCode,
            ex.RequestId,
            ex.RetryAfter?.TotalSeconds
        );

    private int ApiFailure(MontaApiException ex) =>
        ex.StatusCode switch
        {
            HttpStatusCode.Unauthorized => Failure(
                3,
                ApiError(
                    ex,
                    "authentication_required",
                    "Monta rejected authentication. Run monta auth login or replace MONTA_ACCESS_TOKEN."
                )
            ),
            HttpStatusCode.Forbidden => Failure(3, ApiError(ex, "permission_denied", ex.Message)),
            HttpStatusCode.TooManyRequests => Failure(1, ApiError(ex, "rate_limited", ex.Message)),
            _ => Failure(1, ApiError(ex, "api_failure", ex.Message)),
        };

    internal void Table(string[] headers, IEnumerable<string?[]> rows)
    {
        var table = new Table().Border(TableBorder.Simple);
        foreach (var header in headers)
            table.AddColumn(header);
        foreach (var row in rows)
            table.AddRow(row.Select(value => new Text(Clean(value))).ToArray());
        console.Write(table);
    }

    private void Details<T>(T data)
    {
        var obj = JsonSerializer.SerializeToElement(data, Wire);
        Table(
            ["Field", "Value"],
            obj.EnumerateObject()
                .Select(field =>
                    new[]
                    {
                        field.Name,
                        field.Value.ValueKind == JsonValueKind.Null ? null : field.Value.ToString(),
                    }
                )
        );
    }

    private static string Clean(string? value) =>
        value is null ? "—" : string.Concat(value.Where(c => !char.IsControl(c)));
}
