using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using G1.Identity.Client;
using G1.Identity.Client.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.Tests;

/// <summary>
/// Simula el backend de G3 (API <c>socios-api</c>, cliente de servicio <c>g3-service</c>) usando el paquete contra el mock.
/// </summary>
public sealed class ClientPackageTests(MockFactory mock) : IClassFixture<MockFactory>, IAsyncLifetime
{
    private readonly CancellationToken cancellationToken = TestContext.Current.CancellationToken;
    private WebApplication? consumer;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OIDC_AUTHORITY"] = "https://localhost:7180",
            ["Identity:Audience"] = G1Audiences.SociosApi,
            ["Identity:ServiceClient:ClientId"] = G1Clients.G3Service,
            ["Identity:ServiceClient:ClientSecret"] = MockFactory.G3ServiceSecret,
        });

        builder.Services.AddG1Authentication(builder.Configuration).Services
            .Configure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(
                Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme,
                jwt => jwt.BackchannelHttpHandler = mock.Server.CreateHandler());

        builder.Services.AddG1IdentityClient(builder.Configuration)
            .UseG1ServiceCredentials()
            .ConfigurePrimaryHttpMessageHandler(() => mock.Server.CreateHandler());
        builder.Services.AddHttpClient(G1ServiceTokenProvider.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => mock.Server.CreateHandler());

        consumer = builder.Build();
        consumer.UseAuthentication();
        consumer.UseAuthorization();

        consumer.MapGet("/whoami", (ClaimsPrincipal user) => new
        {
            userId = user.GetG1UserId(),
            roles = user.GetG1Roles(),
            name = user.Identity?.Name,
        }).RequireAuthorization();
        consumer.MapGet("/coaches-only", () => "ok").RequireG1Role(G1Roles.Coach);
        consumer.MapGet("/recipients", () => "ok").RequireG1Permission(G1ModulePermissions.SociosRecipientsResolve);

        // Regla de G3: crear la membresía solo con una identidad activa; si G1 falla, no crearla.
        consumer.MapPost("/memberships/{userId}", async (string userId, IG1IdentityClient g1, CancellationToken ct) =>
        {
            try
            {
                var verification = await g1.VerifyUserAsync(userId, ct);
                return verification switch
                {
                    null => Results.Text("422 IDENTITY_NOT_FOUND"),
                    { IsActive: false } => Results.Text("403 IDENTITY_INACTIVE"),
                    _ => Results.Text("201"),
                };
            }
            catch (G1IdentityApiException exception)
            {
                return Results.Text($"retry {(int)exception.StatusCode} {exception.ErrorCode}");
            }
        });
        consumer.MapPost("/contacts", async (IG1IdentityClient g1, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await g1.LookupContactsAsync(["usr_01HXMEMBERACTIVE"], ct));
            }
            catch (G1IdentityApiException exception)
            {
                return Results.Text($"{(int)exception.StatusCode} {exception.ErrorCode}");
            }
        });

        await consumer.StartAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (consumer is not null)
        {
            await consumer.DisposeAsync();
        }
    }

    [Fact]
    public async Task UserTokenForTheApiAudience_IsAcceptedWithG1Claims()
    {
        var tokens = await mock.LoginAsync("coach.ana", "openid profile socios.api");
        using var client = CreateConsumerClient(tokens.AccessToken);

        var response = await client.GetAsync("/whoami", cancellationToken);
        var body = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("usr_01HXCOACHANA", body.GetProperty("userId").GetString());
        Assert.Equal("Ana Entrenadora", body.GetProperty("name").GetString());
        Assert.Equal(["coach"], body.GetProperty("roles").EnumerateArray().Select(role => role.GetString()));
    }

    [Fact]
    public async Task MissingInvalidOrOtherAudienceToken_Returns401()
    {
        using var anonymous = CreateConsumerClient(accessToken: null);
        await (await anonymous.GetAsync("/whoami", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);

        foreach (var persona in new[] { "token.expired", "token.wrong-audience", "token.invalid-signature" })
        {
            var tokens = await mock.LoginAsync(persona, "openid profile socios.api");
            using var client = CreateConsumerClient(tokens.AccessToken);
            await (await client.GetAsync("/whoami", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);
        }

        // Un token de identity-api no autoriza socios-api.
        var identityToken = await mock.LoginAsync("coach.ana");
        using var identityClient = CreateConsumerClient(identityToken.AccessToken);
        await (await identityClient.GetAsync("/whoami", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task RoleAndPermissionPolicies_DenyByDefault()
    {
        var coach = await mock.LoginAsync("coach.ana", "openid profile socios.api");
        using var coachClient = CreateConsumerClient(coach.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await coachClient.GetAsync("/coaches-only", cancellationToken)).StatusCode);
        await (await coachClient.GetAsync("/recipients", cancellationToken)).AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.Forbidden);

        // g4-service con audiencia socios-api sí tiene socios.recipients.resolve.
        using var g4 = CreateConsumerClient(await mock.GetServiceTokenAsync("g4-service", "socios.api"));
        Assert.Equal(HttpStatusCode.OK, (await g4.GetAsync("/recipients", cancellationToken)).StatusCode);
        await (await g4.GetAsync("/coaches-only", cancellationToken)).AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.Forbidden);
    }

    [Theory]
    [InlineData("usr_01HXMEMBERACTIVE", "201")]
    [InlineData("usr_01HXINACTIVE", "403 IDENTITY_INACTIVE")]
    [InlineData("usr_01HXDESCONOCIDO", "422 IDENTITY_NOT_FOUND")]
    public async Task ServiceCredentials_VerifyIdentityBeforeCreatingMembership(string userId, string expected)
    {
        using var client = CreateConsumerClient(accessToken: null);

        var response = await client.PostAsync($"/memberships/{userId}", content: null, cancellationToken);

        Assert.Equal(expected, await response.Content.ReadAsStringAsync(cancellationToken));
    }

    [Fact]
    public async Task ServiceCredentials_WithoutPermission_SurfaceForbidden()
    {
        using var client = CreateConsumerClient(accessToken: null);

        var response = await client.PostAsync("/contacts", content: null, cancellationToken);

        Assert.Equal("403 FORBIDDEN", await response.Content.ReadAsStringAsync(cancellationToken));
    }

    [Fact]
    public void Options_ReadAuthorityFromEnvironmentAndRequireAudience()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OIDC_AUTHORITY"] = "https://localhost:7180",
        }).Build();

        var exception = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddG1Authentication(configuration));
        Assert.Contains("Identity:Audience", exception.Message);
    }

    private HttpClient CreateConsumerClient(string? accessToken)
    {
        var client = consumer!.GetTestClient();
        if (accessToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return client;
    }
}
