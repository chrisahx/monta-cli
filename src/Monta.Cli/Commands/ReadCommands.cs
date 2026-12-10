using System.Globalization;
using Monta.Cli.Output;
using Monta.Core;
using Monta.Core.Models;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Monta.Cli.Commands;

internal sealed class ChargePointList(MontaClient client, CommandOutput output)
    : AsyncCommand<PagingSettings>
{
    public override Task<int> ExecuteAsync(
        CommandContext context,
        PagingSettings settings,
        CancellationToken ct
    ) =>
        ReadPages.RunAsync(
            settings,
            client.ListChargePointsAsync,
            output,
            points =>
                output.Table(
                    ["ID", "Name", "State", "Max kW"],
                    points.Select(x =>
                        new[] { ReadPages.Format(x.Id), x.Name, x.State, ReadPages.Format(x.MaxKw) }
                    )
                ),
            ct
        );
}

internal sealed class ChargePointGet(MontaClient client, CommandOutput output)
    : AsyncCommand<ChargePointSettings>
{
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        ChargePointSettings settings,
        CancellationToken ct
    )
    {
        Settings.RequireId(settings.Id, "Charge point ID");
        return output.Data(await client.GetChargePointAsync(settings.Id, ct));
    }
}

internal sealed class ChargeList(MontaClient client, CommandOutput output)
    : AsyncCommand<ChargeListSettings>
{
    public override Task<int> ExecuteAsync(
        CommandContext context,
        ChargeListSettings settings,
        CancellationToken ct
    )
    {
        var filter = settings.ToFilter();
        return ReadPages.RunAsync(
            settings,
            (page, token) => client.ListChargesAsync(page, filter, token),
            output,
            charges =>
                output.Table(
                    ["ID", "Charger", "Created", "State", "kWh", "Cost", "Currency"],
                    charges.Select(x =>
                        new[]
                        {
                            ReadPages.Format(x.Id),
                            ReadPages.Format(x.ChargePointId),
                            x.CreatedAt.ToString("u"),
                            x.State,
                            ReadPages.Format(x.ConsumedKwh),
                            ReadPages.Format(x.Cost),
                            x.Currency?.Identifier,
                        }
                    )
                ),
            ct
        );
    }
}

internal sealed class ChargeGet(MontaClient client, CommandOutput output)
    : AsyncCommand<ChargeSettings>
{
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        ChargeSettings settings,
        CancellationToken ct
    )
    {
        Settings.RequireId(settings.Id, "Charge ID");
        return output.Data(await client.GetChargeAsync(settings.Id, ct));
    }
}

internal sealed class ConsumptionGet(MontaClient client, CommandOutput output)
    : AsyncCommand<ConsumptionSettings>
{
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        ConsumptionSettings settings,
        CancellationToken ct
    )
    {
        Settings.RequireId(settings.Id, "Charge ID");
        var interval = settings.Interval ?? 900;
        if (interval is not (300 or 600 or 900 or 1800 or 3600))
            throw new InvalidArgumentsException(
                "--interval must be 300, 600, 900, 1800, or 3600 seconds."
            );

        var data = await client.GetConsumptionAsync(settings.Id, interval, ct);
        if (data.KwhConsumption is { } values)
            return output.Data(data, () =>
                output.Table(
                    ["Time", "kWh"],
                    values.Select(x => new[] { x.Time.ToString("u"), ReadPages.Format(x.Value) })
                )
            );

        return output.Data(data, () =>
            output.Console.WriteLine(
                "Monta returned no breakdown. This feature requires a supported OCPP integration."
            )
        );
    }
}

internal sealed class WalletList(MontaClient client, CommandOutput output)
    : AsyncCommand<PagingSettings>
{
    public override Task<int> ExecuteAsync(
        CommandContext context,
        PagingSettings settings,
        CancellationToken ct
    ) =>
        ReadPages.RunAsync(
            settings,
            (page, token) => client.ListWalletTransactionsAsync(page, cancellationToken: token),
            output,
            transactions =>
                output.Table(
                    ["ID", "Created", "State", "From", "To"],
                    transactions.Select(x =>
                        new[]
                        {
                            ReadPages.Format(x.Id),
                            x.CreatedAt.ToString("u"),
                            x.State,
                            $"{ReadPages.Format(x.FromAmount)} {x.FromCurrency?.Identifier}",
                            $"{ReadPages.Format(x.ToAmount)} {x.ToCurrency?.Identifier}",
                        }
                    )
                ),
            ct
        );
}

internal static class ReadPages
{
    internal static async Task<int> RunAsync<T>(
        PagingSettings settings,
        Func<PageRequest?, CancellationToken, Task<MontaPage<T>>> fetch,
        CommandOutput output,
        Action<IReadOnlyList<T>> render,
        CancellationToken ct
    )
    {
        var request = settings.ToPageRequest();
        if (!settings.All)
        {
            var first = await fetch(request, ct);
            return IsValid(first, request) ? output.Page(first, render) : InvalidPage(output);
        }

        var data = new List<T>();
        var pages = new List<PageMetadata>();
        while (true)
        {
            var page = await fetch(request, ct);
            if (!IsValid(page, request))
                return InvalidPage(output);
            data.AddRange(page.Data);
            pages.Add(page.Meta);
            if (page.Meta.CurrentPage >= page.Meta.TotalPageCount - 1)
                return output.All(data, pages, render);
            if (page.Data.Count == 0)
                return InvalidPage(output);
            request = request with { Page = request.Page + 1 };
        }
    }

    private static bool IsValid<T>(MontaPage<T> page, PageRequest request) =>
        page.Meta is { TotalPageCount: >= 0 }
        && page.Meta.CurrentPage == request.Page
        && page.Data is not null;

    private static int InvalidPage(CommandOutput output) =>
        output.Failure(
            1,
            new(
                "invalid_pagination",
                "Monta returned inconsistent pagination; results are incomplete."
            )
        );

    internal static string? Format<T>(T? value)
        where T : struct, IFormattable => value?.ToString(null, CultureInfo.InvariantCulture);

    internal static string Format<T>(T value)
        where T : struct, IFormattable => value.ToString(null, CultureInfo.InvariantCulture);
}
