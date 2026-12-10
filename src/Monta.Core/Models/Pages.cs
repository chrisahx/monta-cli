namespace Monta.Core.Models;

public sealed record MontaPage<T>
{
    public required IReadOnlyList<T> Data { get; init; }
    public required PageMetadata Meta { get; init; }
}

public sealed record PageMetadata(
    int CurrentPage,
    int PerPage,
    int ItemCount,
    int TotalPageCount,
    long TotalItemCount
);

public readonly record struct PageRequest(int Page, int PerPage = 10);

public sealed record ChargeFilter(
    long? ChargePointId = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    ChargeState? State = null
);

public enum ChargeState
{
    Reserved,
    Starting,
    Charging,
    Stopping,
    Paused,
    Scheduled,
    Stopped,
    Completed,
}

public sealed record WalletFilter(
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    WalletState? State = null
);

public enum WalletState
{
    Complete,
    Pending,
    Failed,
}
