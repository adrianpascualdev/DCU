using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace G1.Identity.ContractTests;

/// <summary>
/// Valida el flujo real de <c>request_uri</c> de OpenIddict y la reanudación de
/// <c>/connect/authorize</c> sin el stub del fixture E2E.
/// </summary>
public sealed class RealRequestUriFlowTests
{
    private const string ClientId = "g3-web";
    private const string RedirectUri = "https://localhost:5173/auth/callback";

    [Fact]
    public async Task CachedAuthorizationUsesReferenceRequestUriAndCompletesWithPkce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
        using var client = host.CreateClient();

        var verifier = "real-request-uri-verifier-123456789012345678901234567890";
        var challenge = TokenValidationTests.CreateS256Challenge(verifier);
        var authorizeUrl = QueryHelpers.AddQueryString(
            new Uri(client.BaseAddress!, "/connect/authorize").AbsoluteUri,
            new Dictionary<string, string?>
            {
                ["client_id"] = ClientId,
                ["redirect_uri"] = RedirectUri,
                ["response_type"] = "code",
                ["scope"] = "openid profile identity.api",
                ["state"] = "real-state",
                ["nonce"] = "real-nonce",
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
            });

        using var first = await client.GetAsync(authorizeUrl, cancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        var firstLocation = new Uri(client.BaseAddress!, first.Headers.Location!.OriginalString);
        Assert.Equal("/connect/authorize", firstLocation.AbsolutePath);
        var firstQuery = QueryHelpers.ParseQuery(firstLocation.Query);
        var requestUri = Assert.Single(firstQuery["request_uri"])!;
        Assert.StartsWith("urn:ietf:params:oauth:request_uri:", requestUri, StringComparison.Ordinal);

        using var resumed = await client.GetAsync(firstLocation.OriginalString, cancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, resumed.StatusCode);
        var selector = new Uri(client.BaseAddress!, resumed.Headers.Location!.OriginalString);
        Assert.Equal("/identity/select-persona", selector.AbsolutePath);
        var selectorQuery = QueryHelpers.ParseQuery(selector.Query);
        Assert.Equal(requestUri, selectorQuery["requestUri"].ToString());
        Assert.Equal(ClientId, selectorQuery["clientId"].ToString());

        using var page = await client.GetAsync(selector.PathAndQuery, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var antiforgery = ExtractAttribute(
            await page.Content.ReadAsStringAsync(cancellationToken),
            "data-antiforgery");

        using var selection = await client.PostAsync(
            "/identity/select-persona",
            new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["requestUri"] = requestUri,
                ["clientId"] = ClientId,
                ["personaKey"] = "admin.club",
                ["__RequestVerificationToken"] = antiforgery,
            }),
            cancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, selection.StatusCode);

        using var callback = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var callbackQuery = QueryHelpers.ParseQuery(callback.Headers.Location!.Query);
        Assert.Equal("real-state", callbackQuery["state"].ToString());
        var code = Assert.Single(callbackQuery["code"]);
        Assert.False(string.IsNullOrWhiteSpace(code));

        using var tokens = await client.PostAsync(
            "/connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = ClientId,
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
                ["code_verifier"] = verifier,
            }),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, tokens.StatusCode);
        using var document = JsonDocument.Parse(await tokens.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal("Bearer", document.RootElement.GetProperty("token_type").GetString());
        Assert.False(string.IsNullOrWhiteSpace(document.RootElement.GetProperty("access_token").GetString()));
    }

    [Fact]
    public async Task UnknownReferenceRequestUriReturnsAControlledError()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
        using var client = host.CreateClient();

        using var response = await client.GetAsync(
            "/connect/authorize?client_id=g3-web&response_type=code"
                + "&request_uri=urn%3Aietf%3Aparams%3Aoauth%3Arequest_uri%3Ainexistente",
            cancellationToken);

        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(
            response.StatusCode,
            new[] { HttpStatusCode.BadRequest, HttpStatusCode.Redirect, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
    }

    private static string ExtractAttribute(string html, string attribute)
    {
        var marker = $"{attribute}=\"";
        var start = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.NotEqual(-1, start);
        start += marker.Length;
        var end = html.IndexOf('"', start);
        Assert.NotEqual(-1, end);
        return WebUtility.HtmlDecode(html[start..end]);
    }
}
