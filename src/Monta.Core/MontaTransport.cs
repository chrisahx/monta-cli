using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Monta.Core;

internal sealed class MontaTransport(HttpClient http)
{
    private static readonly Uri DefaultAddress = new("https://public-api.monta.com/api/v1/");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        RespectNullableAnnotations = true,
    };

    internal HttpRequestMessage Request(HttpMethod method, string path, string? token = null)
    {
        var request = new HttpRequestMessage(
            method,
            new Uri(http.BaseAddress ?? DefaultAddress, path)
        );
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    internal HttpRequestMessage Post(string path, object? body, string? token = null)
    {
        var request = Request(HttpMethod.Post, path, token);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: Json);
        return request;
    }

    internal async Task<T> SendAsync<T>(
        HttpRequestMessage request,
        CancellationToken ct,
        bool control = false
    )
    {
        using (request)
        {
            ct.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(http.Timeout);
            try
            {
                return await ReceiveAsync<T>(request, control, deadline.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (control || !ct.IsCancellationRequested)
            {
                throw new MontaApiException("The Monta request was interrupted or timed out.")
                {
                    OutcomeUnknown = control,
                };
            }
            catch (HttpRequestException)
            {
                throw new MontaApiException("The Monta response could not be received.")
                {
                    OutcomeUnknown = control,
                };
            }
            catch (IOException)
            {
                throw new MontaApiException("The Monta response could not be read.")
                {
                    OutcomeUnknown = control,
                };
            }
        }
    }

    private async Task<T> ReceiveAsync<T>(
        HttpRequestMessage request,
        bool control,
        CancellationToken ct
    )
    {
        using var response = await http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                ct
            )
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw await ApiErrors.FromResponseAsync(response, control, ct).ConfigureAwait(false);

        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json, ct).ConfigureAwait(false)
                ?? throw new JsonException();
        }
        catch (Exception ex)
            when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            throw new MontaApiException("Monta returned an unreadable response.")
            {
                StatusCode = response.StatusCode,
                RequestId = ApiErrors.RequestId(response),
                OutcomeUnknown = control,
            };
        }
    }
}
