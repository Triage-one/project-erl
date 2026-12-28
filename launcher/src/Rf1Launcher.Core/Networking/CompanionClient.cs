using System.Net.Http.Json;
using System.Text.Json;
using Rf1Launcher.Core.Companion;

namespace Rf1Launcher.Core.Networking;

/// <summary>
/// HTTP client for communicating with Rf1Launcher.CompanionApi.
/// </summary>
public sealed class CompanionClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HttpClient _httpClient;

    public CompanionClient(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<CompanionStatusResponse> GetStatusAsync(string baseUrl, CancellationToken ct = default)
    {
        var url = CombineUrl(baseUrl, "/api/v1/status");
        using var response = await _httpClient.GetAsync(url, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<CompanionStatusResponse>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Companion API returned an empty status payload.");
    }

    public async Task<ChallengeResponse> RequestChallengeAsync(
        string baseUrl,
        ChallengeRequest request,
        CancellationToken ct = default)
    {
        var url = CombineUrl(baseUrl, "/api/v1/challenge");
        using var response = await _httpClient.PostAsJsonAsync(url, request, JsonOptions, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ChallengeResponse>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Companion API returned an empty challenge payload.");
    }

    public async Task<JoinTicketResponse> RequestJoinTicketAsync(
        string baseUrl,
        JoinTicketRequest request,
        CancellationToken ct = default)
    {
        var url = CombineUrl(baseUrl, "/api/v1/join-ticket");
        using var response = await _httpClient.PostAsJsonAsync(url, request, JsonOptions, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<JoinTicketResponse>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Companion API returned an empty join-ticket payload.");
    }

    public async Task<HeartbeatResponse> SendHeartbeatAsync(
        string baseUrl,
        HeartbeatRequest request,
        CancellationToken ct = default)
    {
        var url = CombineUrl(baseUrl, "/api/v1/heartbeat");
        using var response = await _httpClient.PostAsJsonAsync(url, request, JsonOptions, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<HeartbeatResponse>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Companion API returned an empty heartbeat payload.");
    }

    public async Task<IReadOnlyList<AdminAlertRecord>> GetAdminAlertsAsync(
        string baseUrl,
        CancellationToken ct = default)
    {
        var url = CombineUrl(baseUrl, "/api/v1/admin/alerts");
        using var response = await _httpClient.GetAsync(url, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<IReadOnlyList<AdminAlertRecord>>(JsonOptions, ct)
            ?? Array.Empty<AdminAlertRecord>();
    }

    public async Task<IReadOnlyList<JoinedDriverInfo>> GetActiveDriversAsync(
        string baseUrl,
        CancellationToken ct = default)
    {
        var url = CombineUrl(baseUrl, "/api/v1/admin/drivers");
        using var response = await _httpClient.GetAsync(url, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<IReadOnlyList<JoinedDriverInfo>>(JsonOptions, ct)
            ?? Array.Empty<JoinedDriverInfo>();
    }

    private static async Task EnsureSuccessWithBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        string? serverError = null;
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in doc.RootElement.EnumerateObject())
                        {
                            if (string.Equals(prop.Name, "error", StringComparison.OrdinalIgnoreCase)
                                && prop.Value.ValueKind == JsonValueKind.String)
                            {
                                serverError = prop.Value.GetString();
                                break;
                            }
                        }
                    }
                }
                catch (JsonException)
                {
                    serverError = body.Length <= 300 ? body.Trim() : body[..300].Trim();
                }
            }
        }
        catch
        {
            // Ignore body read errors and fall back to status code message.
        }

        var message = !string.IsNullOrWhiteSpace(serverError)
            ? $"Companion API error ({(int)response.StatusCode} {response.ReasonPhrase}): {serverError}"
            : $"Companion API request failed with HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).";

        throw new HttpRequestException(message, null, response.StatusCode);
    }

    internal static Uri CombineUrl(string baseUrl, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);

        var trimmed = baseUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException(
                $"Invalid Companion API base URL '{baseUrl}'. Must be an absolute http:// or https:// URI.",
                nameof(baseUrl));
        }

        var normalizedBase = new Uri(trimmed.TrimEnd('/') + "/");
        return new Uri(normalizedBase, relativePath.TrimStart('/'));
    }
}
