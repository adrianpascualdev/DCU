using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using G1.Identity.Client.Models;

namespace G1.Identity.Client;

/// <inheritdoc />
/// <param name="httpClient">Cliente HTTP con <see cref="HttpClient.BaseAddress"/> apuntando al emisor de G1.</param>
public sealed class G1IdentityClient(HttpClient httpClient) : IG1IdentityClient
{
    private const string BasePath = "api/v1/identity";
    private const int MaxLookupBatchSize = 100;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public async Task<IdentityVerification?> VerifyUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var response = await httpClient
            .GetAsync($"{BasePath}/users/{Uri.EscapeDataString(userId)}/verification", cancellationToken)
            .ConfigureAwait(false);

        return response.StatusCode == HttpStatusCode.NotFound
            ? null
            : await ReadAsync<IdentityVerification>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Delegation?> GetDelegationAsync(string subjectUserId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectUserId);

        using var response = await httpClient
            .GetAsync($"{BasePath}/me/delegations/{Uri.EscapeDataString(subjectUserId)}", cancellationToken)
            .ConfigureAwait(false);

        return response.StatusCode == HttpStatusCode.NotFound
            ? null
            : await ReadAsync<Delegation>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ContactsLookupResponse> LookupContactsAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userIds);

        var items = new List<ContactEntry>();
        foreach (var batch in userIds.Distinct(StringComparer.Ordinal).Chunk(MaxLookupBatchSize))
        {
            using var response = await httpClient
                .PostAsJsonAsync($"{BasePath}/contacts/lookup", new ContactsLookupRequest(ContactPurposes.ClubNotification, batch), SerializerOptions, cancellationToken)
                .ConfigureAwait(false);

            var result = await ReadAsync<ContactsLookupResponse>(response, cancellationToken).ConfigureAwait(false);
            items.AddRange(result.Items);
        }

        return new ContactsLookupResponse(items);
    }

    /// <inheritdoc />
    public async Task<MeResponse> GetCurrentIdentityAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/me", cancellationToken).ConfigureAwait(false);
        return await ReadAsync<MeResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<UserSummary?> GetUserSummaryAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var response = await httpClient
            .GetAsync($"{BasePath}/users/{Uri.EscapeDataString(userId)}/summary", cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return await ReadAsync<UserSummary>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<LookupResponse> LookupUsersAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userIds);

        var distinctIds = userIds.Distinct(StringComparer.Ordinal).ToList();
        var users = new List<UserSummary>(distinctIds.Count);
        var missing = new List<string>();

        foreach (var batch in distinctIds.Chunk(MaxLookupBatchSize))
        {
            using var response = await httpClient
                .PostAsJsonAsync($"{BasePath}/users/lookup", new LookupRequest(batch), SerializerOptions, cancellationToken)
                .ConfigureAwait(false);

            var result = await ReadAsync<LookupResponse>(response, cancellationToken).ConfigureAwait(false);
            users.AddRange(result.Users);
            missing.AddRange(result.Missing);
        }

        return new LookupResponse(users, missing);
    }

    /// <inheritdoc />
    public async Task<SessionList> ListSessionsAsync(int page = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, 100);

        using var response = await httpClient
            .GetAsync($"{BasePath}/sessions?page={page}&pageSize={pageSize}", cancellationToken)
            .ConfigureAwait(false);

        return await ReadAsync<SessionList>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> RevokeSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        using var response = await httpClient
            .DeleteAsync($"{BasePath}/sessions/{Uri.EscapeDataString(sessionId)}", cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task RevokeAllSessionsAsync(bool keepCurrentSession = true, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient
            .PostAsJsonAsync($"{BasePath}/sessions/revoke-all", new RevokeAllRequest(keepCurrentSession), SerializerOptions, cancellationToken)
            .ConfigureAwait(false);

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsync($"{BasePath}/logout", content: null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RoleCatalog> GetRoleCatalogAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/catalog/roles", cancellationToken).ConfigureAwait(false);
        return await ReadAsync<RoleCatalog>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PermissionCatalog> GetPermissionCatalogAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/catalog/permissions", cancellationToken).ConfigureAwait(false);
        return await ReadAsync<PermissionCatalog>(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        var body = await response.Content.ReadFromJsonAsync<T>(SerializerOptions, cancellationToken).ConfigureAwait(false);
        return body ?? throw new G1IdentityApiException(response.StatusCode, problem: null);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        G1Problem? problem = null;
        if (response.Content.Headers.ContentType?.MediaType is "application/problem+json" or "application/json")
        {
            try
            {
                problem = await response.Content.ReadFromJsonAsync<G1Problem>(SerializerOptions, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                problem = null;
            }
        }

        throw new G1IdentityApiException(response.StatusCode, problem);
    }
}
