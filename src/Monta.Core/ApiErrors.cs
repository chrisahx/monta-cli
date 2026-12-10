using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Monta.Core;

internal static class ApiErrors
{
    private static readonly string[] IdHeaders =
    [
        "X-Request-Id",
        "X-Correlation-Id",
        "Request-Id",
        "Correlation-Id",
    ];
    private static readonly HashSet<string> KnownCodes =
    [
        "APPLICATION_NOT_FOUND",
        "INVALID_ACCESS_TOKEN",
        "ACCESS_FORBIDDEN",
        "BAD_REQUEST",
        "RESOURCE_NOT_FOUND",
    ];

    internal static async Task<MontaApiException> FromResponseAsync(
        HttpResponseMessage response,
        bool control,
        CancellationToken ct
    ) =>
        new(Message(response.StatusCode))
        {
            StatusCode = response.StatusCode,
            ErrorCode = await ReadCodeAsync(response.Content, ct).ConfigureAwait(false),
            RequestId = RequestId(response),
            RetryAfter = RetryAfter(response),
            OutcomeUnknown = control && IsAmbiguous(response.StatusCode),
        };

    private static string Message(HttpStatusCode status) =>
        status switch
        {
            HttpStatusCode.Unauthorized => "Monta rejected authentication.",
            HttpStatusCode.Forbidden =>
                "Monta denied access; verify the application scope and resource permissions.",
            HttpStatusCode.TooManyRequests =>
                "Monta rate-limited the request; respect Retry-After when supplied.",
            HttpStatusCode.NotFound => "Monta did not find the requested resource.",
            _ => $"Monta returned HTTP {(int)status}.",
        };

    private static bool IsAmbiguous(HttpStatusCode status) =>
        (int)status >= 500
        || status == HttpStatusCode.RequestTimeout
        || (int)status is >= 300 and < 400;

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var retry = response.Headers.RetryAfter;
        var after = retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow;
        return after < TimeSpan.Zero ? TimeSpan.Zero : after;
    }

    internal static string? RequestId(HttpResponseMessage response)
    {
        foreach (var header in IdHeaders)
        {
            if (
                response.Headers.TryGetValues(header, out var values)
                && values.FirstOrDefault() is { Length: > 0 and <= 128 } id
                && id.All(IsIdCharacter)
            )
                return id;
        }
        return null;
    }

    private static bool IsIdCharacter(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.';

    private static async Task<string?> ReadCodeAsync(HttpContent content, CancellationToken ct)
    {
        // Only known codes are exposed; never echo remote messages or arbitrary bodies.
        try
        {
            var body = await content.ReadFromJsonAsync<ErrorBody>(ct).ConfigureAwait(false);
            return body?.ErrorCode is { } code && KnownCodes.Contains(code) ? code : null;
        }
        catch (Exception ex) when (IsBodyReadFailure(ex))
        {
            // HTTP status remains useful even if the body is not JSON.
            return null;
        }
    }

    private static bool IsBodyReadFailure(Exception error) =>
        error
            is JsonException
                or IOException
                or HttpRequestException
                or OperationCanceledException
                or InvalidOperationException
                or NotSupportedException;

    private sealed record ErrorBody(string? ErrorCode);
}
