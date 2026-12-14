using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BorisPeople.Models;

namespace BorisPeople.Services;

/// <summary>
/// Where the people come from: Microsoft Graph normally, or <see cref="DemoDirectory"/> when the
/// app is started with --demo (screenshots, demos) so no real directory data is shown.
/// </summary>
public interface IDirectoryService
{
    /// <summary>Every user in the directory, sorted by name.</summary>
    Task<List<DirectoryUser>> GetAllUsersAsync(CancellationToken cancellationToken = default);

    /// <summary>The user's managers, top of the organisation first, direct manager last.</summary>
    Task<List<DirectoryUser>> GetManagementChainAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>The people who report directly to the user, sorted by name.</summary>
    Task<List<DirectoryUser>> GetDirectReportsAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>The user's profile photo, or null if they have none.</summary>
    Task<byte[]?> GetUserPhotoBytesAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Domain shown as "Connected to …" in Settings.</summary>
    string? AccountDomain { get; }
}

public sealed class GraphService : IDirectoryService
{
    private const string BaseUrl = "https://graph.microsoft.com/v1.0";
    private const string UserSelectFields = "id,accountEnabled,userType,assignedLicenses,displayName,mail,userPrincipalName,jobTitle,department,businessPhones,mobilePhone,officeLocation";

    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    private static readonly HttpClient HttpClient = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AuthService _authService;

    public GraphService(AuthService authService)
    {
        _authService = authService;
    }

    /// <summary>
    /// All users (paged): GET /users?$select=id,accountEnabled,userType,assignedLicenses,displayName,mail,userPrincipalName,jobTitle,department,businessPhones,mobilePhone,officeLocation
    /// </summary>
    public async Task<List<DirectoryUser>> GetAllUsersAsync(CancellationToken cancellationToken = default)
    {
        var users = new List<DirectoryUser>();
        var nextUrl = $"{BaseUrl}/users?$select={UserSelectFields}&$top=999";

        while (!string.IsNullOrEmpty(nextUrl))
        {
            using var response = await SendAsync(nextUrl, cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var page = await JsonSerializer.DeserializeAsync<GraphListResponse<DirectoryUser>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);

            if (page?.Value is not null)
            {
                users.AddRange(page.Value);
            }

            nextUrl = page?.NextLink;
        }

        return users
            .OrderBy(u => u.DisplayNameOrFallback, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Connection test for Settings: signs in and reads one user (GET /users?$top=1).
    /// Returns the signed-in account's domain; throws with Graph's error if it fails.
    /// </summary>
    public async Task<string?> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync($"{BaseUrl}/users?$top=1&$select=id", cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return AccountDomain;
    }

    /// <summary>Domain of the signed-in account, e.g. contoso.com.</summary>
    public string? AccountDomain => _authService.AccountUsername?.Split('@').LastOrDefault();

    /// <summary>
    /// Manager: GET /users/{id}/manager
    /// </summary>
    public async Task<DirectoryUser?> GetManagerAsync(string userId, CancellationToken cancellationToken = default)
    {
        var url = $"{BaseUrl}/users/{Uri.EscapeDataString(userId)}/manager?$select={UserSelectFields}";
        using var response = await SendAsync(url, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<DirectoryUser>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Management chain: GET /users/{id}?$expand=manager($levels=max)&$count=true with header ConsistencyLevel: eventual
    /// Returns the chain ordered from top-most leader down to the immediate manager.
    /// </summary>
    public async Task<List<DirectoryUser>> GetManagementChainAsync(string userId, CancellationToken cancellationToken = default)
    {
        var url = $"{BaseUrl}/users/{Uri.EscapeDataString(userId)}?$select={UserSelectFields}&$expand=manager($levels=max;$select={UserSelectFields})&$count=true";
        using var response = await SendAsync(url, cancellationToken, consistencyLevel: "eventual").ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return [];
        }

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var userWithManagers = await JsonSerializer.DeserializeAsync<DirectoryUser>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);

        var chain = new List<DirectoryUser>();
        var current = userWithManagers?.Manager;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (current is not null && !string.IsNullOrWhiteSpace(current.Id) && visited.Add(current.Id))
        {
            chain.Add(current);
            current = current.Manager;
        }

        // Reverse so top-of-org is first and immediate manager is last
        chain.Reverse();
        return chain;
    }

    /// <summary>
    /// Direct reports (one level): GET /users/{id}/directReports
    /// </summary>
    public async Task<List<DirectoryUser>> GetDirectReportsAsync(string userId, CancellationToken cancellationToken = default)
    {
        var reports = new List<DirectoryUser>();
        var nextUrl = $"{BaseUrl}/users/{Uri.EscapeDataString(userId)}/directReports?$select={UserSelectFields}";

        while (!string.IsNullOrEmpty(nextUrl))
        {
            using var response = await SendAsync(nextUrl, cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                break;
            }

            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var page = await JsonSerializer.DeserializeAsync<GraphListResponse<DirectoryUser>>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);

            if (page?.Value is not null)
            {
                reports.AddRange(page.Value.Where(r => !string.IsNullOrWhiteSpace(r.Id)));
            }

            nextUrl = page?.NextLink;
        }

        return reports
            .OrderBy(u => u.DisplayNameOrFallback, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Photo: GET /users/{id}/photo/$value
    /// </summary>
    public async Task<byte[]?> GetUserPhotoBytesAsync(string userId, CancellationToken cancellationToken = default)
    {
        var url = $"{BaseUrl}/users/{Uri.EscapeDataString(userId)}/photo/$value";
        using var response = await SendAsync(url, cancellationToken).ConfigureAwait(false);

        // Only a 404 means "no photo". Anything else (throttling, a network blip) throws, so the
        // caller doesn't remember this person as photo-less and asks again later.
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// GETs a Graph URL. When Graph is throttling (429) or briefly unavailable (503, 504) it waits
    /// as long as Retry-After asks (else 2, 4, 8 s; at most a minute) and tries again, up to
    /// <see cref="MaxRetries"/> times; then the last response goes back to the caller as it is.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(string url, CancellationToken cancellationToken, string? consistencyLevel = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            var authResult = await _authService.AcquireTokenAsync(cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get, url); // a request can only be sent once, so a new one each try
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authResult.AccessToken);
            if (consistencyLevel is not null)
            {
                request.Headers.Add("ConsistencyLevel", consistencyLevel);
            }

            var response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (attempt > MaxRetries ||
                response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
            {
                return response;
            }

            var retryAfter = response.Headers.RetryAfter;
            var delay = retryAfter?.Delta
                        ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : (TimeSpan?)null)
                        ?? TimeSpan.FromSeconds(Math.Pow(2, attempt));
            delay = TimeSpan.FromSeconds(Math.Clamp(delay.TotalSeconds, 1, 60));
            Log.Info("Graph returned {Status}; retrying in {Delay}s", (int)response.StatusCode, delay.TotalSeconds);
            response.Dispose();
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private const int MaxRetries = 3;

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        throw new HttpRequestException($"Microsoft Graph returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}");
    }
}
