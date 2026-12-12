using System.ComponentModel;
using System.Globalization;
using Monta.Cli.Output;
using Monta.Core.Models;
using Spectre.Console.Cli;

namespace Monta.Cli.Commands;

internal class Settings : CommandSettings
{
    [Description(
        "Emit one JSON success/error envelope without ANSI or CLI prompts. Help text is in data.text; actions require --yes."
    )]
    [CommandOption("--json")]
    public bool Json { get; init; }

    internal static void RequireId(long id, string name)
    {
        if (id <= 0)
            throw new InvalidArgumentsException($"{name} must be a positive 64-bit integer.");
    }
}

internal class PagingSettings : Settings
{
    [Description("Zero-based page number (default: 0). Cannot combine with --all.")]
    [CommandOption("--page <N>")]
    public int? Page { get; init; }

    [Description("Items per page: 1–100 (default: 10). Cannot combine with --all.")]
    [CommandOption("--per-page <N>")]
    public int? PerPage { get; init; }

    [Description(
        "Fetch every page, 100 items per request. Excludes --page/--per-page; results can change between requests."
    )]
    [CommandOption("--all")]
    public bool All { get; init; }

    internal PageRequest ToPageRequest()
    {
        if (All && (Page is not null || PerPage is not null))
            throw new InvalidArgumentsException(
                "--all cannot be combined with --page or --per-page."
            );
        if (Page < 0 || PerPage is < 1 or > 100)
            throw new InvalidArgumentsException(
                "Pages are zero-based; --per-page must be between 1 and 100."
            );
        return All ? new(0, 100) : new(Page ?? 0, PerPage ?? 10);
    }
}

internal sealed class ChargeListSettings : PagingSettings
{
    [Description("Filter by positive charge-point ID; may include other users' sessions.")]
    [CommandOption("--charge-point-id <ID>")]
    public long? ChargePointId { get; init; }

    [Description(
        "Inclusive session creation lower bound in ISO 8601 UTC (Z or +00:00), e.g. 2026-01-01T00:00:00Z. Must not exceed --to."
    )]
    [CommandOption("--from <UTC>")]
    public string? From { get; init; }

    [Description(
        "Inclusive session creation upper bound in ISO 8601 UTC (Z or +00:00). Must not precede --from; not an energy-delivery bound."
    )]
    [CommandOption("--to <UTC>")]
    public string? To { get; init; }

    internal ChargeFilter ToFilter()
    {
        if (ChargePointId is long id)
            RequireId(id, "--charge-point-id");
        var from = ParseUtc(From);
        var to = ParseUtc(To);
        if (from > to)
            throw new InvalidArgumentsException("--from must not be later than --to.");
        return new(ChargePointId, from, to);
    }

    private static DateTimeOffset? ParseUtc(string? value)
    {
        if (value is null)
            return null;
        if (
            DateTimeOffset.TryParseExact(
                value,
                "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var time
            )
            && time.Offset == TimeSpan.Zero
            && (value.EndsWith('Z') || value.EndsWith("+00:00", StringComparison.Ordinal))
        )
            return time;
        throw new InvalidArgumentsException(
            "Use ISO 8601 UTC for dates, e.g. 2026-01-01T00:00:00Z."
        );
    }
}

internal sealed class ChargePointSettings : Settings
{
    [Description(
        "Required positive 64-bit charge-point ID. Find it with monta charge-points list."
    )]
    [CommandArgument(0, "<charge-point-id>")]
    public long Id { get; init; }
}

internal class ChargeSettings : Settings
{
    [Description(
        "Required positive 64-bit charging-session ID, not charger ID. Find it with monta charges list or a start response."
    )]
    [CommandArgument(0, "<charge-id>")]
    public long Id { get; init; }
}

internal sealed class ConsumptionSettings : ChargeSettings
{
    [Description("Interval length in seconds: 300, 600, 900, 1800, or 3600 (default: 900).")]
    [CommandOption("--interval <SECONDS>")]
    public int? Interval { get; init; }
}
