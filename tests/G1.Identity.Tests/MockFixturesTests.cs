using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using G1.Identity.Client;
using G1.Identity.Client.Models;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.Tests;

public sealed class MockFixturesTests(MockFactory factory) : IClassFixture<MockFactory>
{
    private readonly CancellationToken cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Personas_AreDeterministicAndMatchTheMatrix()
    {
        using var client = factory.CreateApiClient();
        var list = await client.GetFromJsonAsync<PersonaList>("/api/v1/identity/mock/personas?pageSize=100", cancellationToken);

        Assert.Equal("1.0.0", list!.FixtureVersion);
        Assert.Equal(19, list.Total);
        Assert.Equal(list.Items.Count, list.Items.Select(persona => persona.UserId).Distinct().Count());
        Assert.All(list.Items, persona => Assert.Matches("^usr_[A-Za-z0-9_-]+$", persona.UserId));

        var sports = Assert.Single(list.Items, persona => persona.Key == "sports.manager");
        Assert.Equal([G1Permissions.UsersLookup, G1Permissions.UsersSummaryRead], sports.Permissions);
        Assert.True(Assert.Single(list.Items, persona => persona.Key == "player.minor").IsMinor);
    }

    [Fact]
    public async Task Reset_IsIdempotentAndInvalidatesSessions()
    {
        var tokens = await factory.LoginAsync("coach.ana");
        using var client = factory.CreateApiClient(tokens.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/identity/mock/reset", content: null, cancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/identity/mock/reset", content: null, cancellationToken)).StatusCode);

        await (await client.GetAsync("/api/v1/identity/me", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.SessionInvalid);
    }

    [Fact]
    public async Task PersonaSelector_IsAccessibleSpanishForm()
    {
        using var client = factory.CreateApiClient();
        var returnUrl = Uri.EscapeDataString("/connect/authorize?client_id=cli_mock_spa");
        var html = await client.GetStringAsync($"/mock/login?returnUrl={returnUrl}", cancellationToken);

        Assert.Contains("<html lang=\"es\">", html);
        Assert.Contains("<legend>Elige una persona</legend>", html);
        Assert.Contains("for=\"persona-coach-ana\"", html);
        Assert.Contains("__RequestVerificationToken", html);

        var external = await client.GetAsync($"/mock/login?returnUrl={Uri.EscapeDataString("https://evil.test/")}", cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, external.StatusCode);
    }

    [Fact]
    public void Contract_DocumentsExactlyTheMappedRoutes()
    {
        var contract = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contract", "openapi.v1.yaml"));
        var documented = Regex.Matches(contract, "^  (/[^:]+):", RegexOptions.Multiline).Select(match => match.Groups[1].Value).ToHashSet();

        var mapped = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText!.TrimStart('/'))
            .Where(route => route.StartsWith("/api/", StringComparison.Ordinal) || route.StartsWith("/connect/", StringComparison.Ordinal) || route.StartsWith("/.well-known/", StringComparison.Ordinal))
            .ToHashSet();

        Assert.Equal(documented.Order(), mapped.Order());
    }
}

public sealed class ProductionEnvironmentTests : IDisposable
{
    private readonly MockFactory factory = new() { Environment = "Production" };

    [Fact]
    public async Task MockEndpointsAndSwagger_AreNotAvailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = factory.CreateApiClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/identity/mock/personas", cancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/identity/mock/reset", content: null, cancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/index.html", cancellationToken)).StatusCode);

        var authorize = await factory.AuthorizeAsync("coach.ana");
        Assert.Equal("access_denied", authorize.Error);
    }

    public void Dispose() => factory.Dispose();
}
