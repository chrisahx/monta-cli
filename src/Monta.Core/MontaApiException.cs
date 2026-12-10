using System.Net;

namespace Monta.Core;

public sealed class MontaApiException : Exception
{
    internal MontaApiException(string message)
        : base(message) { }

    public HttpStatusCode? StatusCode { get; internal init; }
    public string? ErrorCode { get; internal init; }
    public string? RequestId { get; internal init; }
    public TimeSpan? RetryAfter { get; internal init; }

    /// <summary>A control POST may have taken effect. Inspect the session instead of replaying the POST.</summary>
    public bool OutcomeUnknown { get; internal init; }
}
