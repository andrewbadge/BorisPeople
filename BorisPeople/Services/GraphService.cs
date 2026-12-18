using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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

    /// <summary>Teams availability (Available, Busy, Away, ...) by user ID; empty without Presence.Read.All.</summary>
    Task<Dictionary<string, string>> GetPresencesAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default);

    /// <summary>The person's automatic reply while it is on, else null (also without Mail.Read).</summary>
    Task<AutomaticReply?> GetAutomaticReplyAsync(string mail, CancellationToken cancellationToken = default);

    /// <summary>The time zone of the person's working hours, or null (also without Calendars.ReadBasic).</summary>
    Task<TimeZoneInfo?> GetTimeZoneAsync(string mail, CancellationToken cancellationToken = default);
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

    /// <summary>
    /// Presence: POST /communications/getPresencesByUserId (Presence.Read.All).
    /// </summary>
    public async Task<Dictionary<string, string>> GetPresencesAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default)
    {
        var presences = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // ponytail: one call, so at most 650 people (Graph's limit); a card never shows that many.
        using var json = await PostOptionalAsync("Presence.Read.All", $"{BaseUrl}/communications/getPresencesByUserId",
            new { ids = userIds.Take(650) }, cancellationToken).ConfigureAwait(false);
        if (json?.RootElement.TryGetProperty("value", out var value) == true)
        {
            foreach (var p in value.EnumerateArray())
            {
                if (p.TryGetProperty("id", out var id) && p.TryGetProperty("availability", out var availability))
                {
                    presences[id.GetString()!] = availability.GetString()!;
                }
            }
        }
        return presences;
    }

    /// <summary>
    /// Automatic reply: POST /me/getMailTips with MailTipsOptions automaticReplies (Mail.Read). Graph
    /// leaves the message empty when the reply is off.
    /// </summary>
    public async Task<AutomaticReply?> GetAutomaticReplyAsync(string mail, CancellationToken cancellationToken = default)
    {
        using var json = await PostOptionalAsync("Mail.Read", $"{BaseUrl}/me/getMailTips",
            new { EmailAddresses = new[] { mail }, MailTipsOptions = "automaticReplies" }, cancellationToken).ConfigureAwait(false);
        if (json?.RootElement.TryGetProperty("value", out var value) != true || value.GetArrayLength() == 0 ||
            !value[0].TryGetProperty("automaticReplies", out var replies) ||
            !replies.TryGetProperty("message", out var message) || string.IsNullOrWhiteSpace(message.GetString()))
        {
            return null;
        }

        // The end time comes back as a dateTime in UTC unless the request asks for another zone.
        DateTime? until = replies.TryGetProperty("scheduledEndTime", out var end) && end.TryGetProperty("dateTime", out var endTime) &&
                          DateTime.TryParse(endTime.GetString(), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var utc)
            ? utc.ToLocalTime()
            : null;
        return new AutomaticReply(AutomaticReply.PlainText(message.GetString()!), until);
    }

    /// <summary>
    /// Time zone: POST /me/calendar/getSchedule for the next hour (Calendars.ReadBasic), which
    /// returns the person's working hours and the Windows time zone they are set in.
    /// </summary>
    public async Task<TimeZoneInfo?> GetTimeZoneAsync(string mail, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        using var json = await PostOptionalAsync("Calendars.ReadBasic", $"{BaseUrl}/me/calendar/getSchedule", new
        {
            schedules = new[] { mail },
            startTime = new { dateTime = now.ToString("s"), timeZone = "UTC" },
            endTime = new { dateTime = now.AddHours(1).ToString("s"), timeZone = "UTC" }
        }, cancellationToken).ConfigureAwait(false);

        // A custom zone (no Windows name) isn't worth decoding: no local time is shown for it.
        if (json?.RootElement.TryGetProperty("value", out var value) != true || value.GetArrayLength() == 0 ||
            !value[0].TryGetProperty("workingHours", out var hours) || !hours.TryGetProperty("timeZone", out var zone) ||
            !zone.TryGetProperty("name", out var name) ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(name.GetString() ?? string.Empty, out var timeZone))
        {
            return null;
        }
        return timeZone;
    }

    /// <summary>Optional permissions found missing this session, so they aren't asked for again.</summary>
    private readonly HashSet<string> _missingScopes = [];

    /// <summary>
    /// POSTs JSON for a feature that needs an optional permission. Never throws (except when
    /// cancelled): null if the permission isn't granted (remembered until the app restarts) or
    /// the call fails, so the feature just doesn't show. No retries: it's asked again next selection.
    /// </summary>
    private async Task<JsonDocument?> PostOptionalAsync(string scope, string url, object body, CancellationToken cancellationToken)
    {
        lock (_missingScopes)
        {
            if (_missingScopes.Contains(scope))
            {
                return null;
            }
        }

        try
        {
            var token = await _authService.TryAcquireOptionalTokenAsync(scope, cancellationToken).ConfigureAwait(false);
            if (token is not null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                Log.Info("Graph returned {Status} for {Url}", (int)response.StatusCode, url);
                if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized))
                {
                    return null; // a passing problem: try again next time
                }
            }

            lock (_missingScopes)
            {
                _missingScopes.Add(scope);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn(ex, "Optional Graph call {Url} failed", url);
        }
        return null;
    }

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
