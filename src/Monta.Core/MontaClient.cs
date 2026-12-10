using System.Globalization;
using Monta.Core.Models;

namespace Monta.Core;

public sealed class MontaClient(HttpClient httpClient, IMontaTokenProvider tokens)
{
    private readonly MontaTransport _transport = new(httpClient);

    public Task<MontaPage<ChargePoint>> ListChargePointsAsync(
        PageRequest? page = null,
        CancellationToken cancellationToken = default
    ) => GetAsync<MontaPage<ChargePoint>>(Query("charge-points", page), cancellationToken);

    public Task<ChargePoint> GetChargePointAsync(
        long chargePointId,
        CancellationToken cancellationToken = default
    ) => GetAsync<ChargePoint>($"charge-points/{Id(chargePointId)}", cancellationToken);

    public Task<MontaPage<Charge>> ListChargesAsync(
        PageRequest? page = null,
        ChargeFilter? filter = null,
        CancellationToken cancellationToken = default
    )
    {
        ValidateDates(filter?.From, filter?.To);
        return GetAsync<MontaPage<Charge>>(
            Query(
                "charges",
                page,
                ("chargePointId", filter?.ChargePointId is long id ? Id(id) : null),
                ("fromDate", Utc(filter?.From)),
                ("toDate", Utc(filter?.To)),
                ("state", FilterState(filter?.State))
            ),
            cancellationToken
        );
    }

    public Task<Charge> GetChargeAsync(
        long chargeId,
        CancellationToken cancellationToken = default
    ) => GetAsync<Charge>($"charges/{Id(chargeId)}", cancellationToken);

    public Task<ChargeConsumption> GetConsumptionAsync(
        long chargeId,
        int interval = 900,
        CancellationToken cancellationToken = default
    )
    {
        if (interval is not (300 or 600 or 900 or 1800 or 3600))
            throw new ArgumentOutOfRangeException(nameof(interval));
        return GetAsync<ChargeConsumption>(
            FormattableString.Invariant(
                $"charges/{Id(chargeId)}/kwh-consumption?consumptionPeriodSizeInSeconds={interval}"
            ),
            cancellationToken
        );
    }

    public Task<MontaPage<WalletTransaction>> ListWalletTransactionsAsync(
        PageRequest? page = null,
        WalletFilter? filter = null,
        CancellationToken cancellationToken = default
    )
    {
        ValidateDates(filter?.From, filter?.To);
        return GetAsync<MontaPage<WalletTransaction>>(
            Query(
                "wallet-transactions",
                page,
                ("fromDate", Utc(filter?.From)),
                ("toDate", Utc(filter?.To)),
                ("state", FilterState(filter?.State))
            ),
            cancellationToken
        );
    }

    public async Task<Charge> StartChargeAsync(
        long chargePointId,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chargePointId);
        var charge = await ControlAsync("charges", new { chargePointId }, cancellationToken)
            .ConfigureAwait(false);
        if (charge.Id <= 0 || (charge.ChargePointId is long actual && actual != chargePointId))
            throw InvalidReceipt();
        return charge;
    }

    public async Task<Charge> StopChargeAsync(
        long chargeId,
        CancellationToken cancellationToken = default
    )
    {
        var charge = await ControlAsync($"charges/{Id(chargeId)}/stop", null, cancellationToken)
            .ConfigureAwait(false);
        if (charge.Id != chargeId)
            throw InvalidReceipt();
        return charge;
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        var token = await tokens.GetAccessTokenAsync(ct).ConfigureAwait(false);
        return await _transport
            .SendAsync<T>(_transport.Request(HttpMethod.Get, path, token), ct)
            .ConfigureAwait(false);
    }

    private async Task<Charge> ControlAsync(string path, object? body, CancellationToken ct)
    {
        var token = await tokens.GetAccessTokenAsync(ct).ConfigureAwait(false);
        return await _transport
            .SendAsync<Charge>(_transport.Post(path, body, token), ct, control: true)
            .ConfigureAwait(false);
    }

    private static MontaApiException InvalidReceipt() =>
        new("Monta did not return a matching charge ID for the action.") { OutcomeUnknown = true };

    private static string Query(
        string path,
        PageRequest? paging,
        params (string Key, string? Value)[] filters
    )
    {
        var page = paging ?? new PageRequest(0);
        ArgumentOutOfRangeException.ThrowIfNegative(page.Page, nameof(page.Page));
        if (page.PerPage is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(page.PerPage));

        var query = FormattableString.Invariant($"page={page.Page}&perPage={page.PerPage}");
        foreach (var (key, value) in filters)
            if (value is not null)
                query += $"&{key}={Uri.EscapeDataString(value)}";
        return $"{path}?{query}";
    }

    private static string? FilterState<T>(T? state)
        where T : struct, Enum =>
        state is null
            ? null
            : Enum.GetName(state.Value)?.ToLowerInvariant()
                ?? throw new ArgumentOutOfRangeException(nameof(state));

    private static string? Utc(DateTimeOffset? date) =>
        date?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static string Id(long id)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        return id.ToString(CultureInfo.InvariantCulture);
    }

    private static void ValidateDates(DateTimeOffset? from, DateTimeOffset? to)
    {
        if (from > to)
            throw new ArgumentException("The from date must not be later than the to date.");
    }
}
