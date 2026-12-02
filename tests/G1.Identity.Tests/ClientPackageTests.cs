using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using G1.Identity.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.Tests;

/// <summary>
/// Simula la API de un módulo consumidor (G2) que usa el paquete contra el mock.
/// </summary>
public sealed class ClientPackageTests(MockFactory mock) : IClassFixture<MockFactory>, IAsyncLifetime
{
    private readonly CancellationToken cancellationToken = TestContext.Current.CancellationToken;
    private WebApplication? consumer;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        builder.Services.AddG1Authentication(options =>
        {
            options.Authority = new Uri("https://localhost:7180");
            options.Audience = G1Audiences.G2Api;
            options.BackchannelHttpHandler = mock.Server.CreateHandler();
        });
        builder.Services.AddG1IdentityClient(new Uri("https://localhost:7180"))
            .ForwardCurrentUserAccessToken()
            .ConfigurePrimaryHttpMessageHandler(() => mock.Server.CreateHandler());

        consumer = builder.Build();
        consumer.UseAuthentication();
        consumer.UseAuthorization();

        consumer.MapGet("/whoami", (ClaimsPrincipal user) => new
        {
            userId = user.GetG1UserId(),
            sessionId = user.GetG1SessionId(),
            roles = user.GetG1Roles(),
            name = user.Identity?.Name,
        }).RequireAuthorization();
        consumer.MapGet("/coaches-only", () => "ok").RequireG1Role(G1Roles.Coach, G1Roles.SportsManager);
        consumer.MapGet("/lookup-only", () => "ok").RequireG1Permission(G1Permissions.UsersLookup);
        consumer.MapGet("/g1/me", async (IG1IdentityClient g1, CancellationToken ct) => await g1.GetCurrentIdentityAsync(ct)).RequireAuthorization();
        consumer.MapGet("/g1/lookup", async (IG1IdentityClient g1, CancellationToken ct) =>
        {
            var ids = Enumerable.Range(0, 150).Select(index => $"usr_missing{index}").Append("usr_01HXCOACHANA").Append("usr_01HXCOACHANA");
            var result = await g1.LookupUsersAsync(ids, ct);
            return new { users = result.Users.Count, missing = result.Missing.Count };
        }).RequireAuthorization();
        consumer.MapGet("/g1/summary/{userId}", async (string userId, IG1IdentityClient g1, CancellationToken ct) =>
        {
            try
            {
                var summary = await g1.GetUserSummaryAsync(userId, ct);
                return summary is null ? Results.Text("missing") : Results.Text(summary.DisplayName);
            }
            catch (G1IdentityApiException exception)
            {
                return Results.Text($"{(int)exception.StatusCode}:{exception.ErrorCode}");
            }
        }).RequireAuthorization();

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
    public async Task ValidToken_IsAcceptedWithG1Claims()
    {
        var tokens = await mock.LoginAsync("coach.ana");
        using var client = CreateConsumerClient(tokens.AccessToken);

        var response = await client.GetAsync("/whoami", cancellationToken);
        var body = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("usr_01HXCOACHANA", body.GetProperty("userId").GetString());
        Assert.Equal("Ana Entrenadora", body.GetProperty("name").GetString());
        Assert.Equal(["coach"], body.GetProperty("roles").EnumerateArray().Select(role => role.GetString()));
    }

    [Fact]
    public async Task MissingOrInvalidToken_Returns401ProblemDetails()
    {
        using var anonymous = CreateConsumerClient(accessToken: null);
        await (await anonymous.GetAsync("/whoami", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.SessionRequired);

        foreach (var persona in new[] { "token.expired", "token.wrong-audience", "token.invalid-signature" })
        {
            var tokens = await mock.LoginAsync(persona);
            using var client = CreateConsumerClient(tokens.AccessToken);
            await (await client.GetAsync("/whoami", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.SessionInvalid);
        }
    }

    [Fact]
    public async Task RoleAndPermissionPolicies_DenyByDefault()
    {
        var coach = await mock.LoginAsync("coach.ana");
        using var coachClient = CreateConsumerClient(coach.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await coachClient.GetAsync("/coaches-only", cancellationToken)).StatusCode);
        await (await coachClient.GetAsync("/lookup-only", cancellationToken)).AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.PermissionDenied);

        var comms = await mock.LoginAsync("comms.staff");
        using var commsClient = CreateConsumerClient(comms.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await commsClient.GetAsync("/lookup-only", cancellationToken)).StatusCode);
        await (await commsClient.GetAsync("/coaches-only", cancellationToken)).AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.PermissionDenied);
    }

    [Fact]
    public async Task TypedClient_ForwardsTokenChunksLookupAndMapsErrors()
    {
        var admin = await mock.LoginAsync("admin.club");
        using var adminClient = CreateConsumerClient(admin.AccessToken);

        var me = await (await adminClient.GetAsync("/g1/me", cancellationToken)).ReadJsonAsync();
        Assert.Equal("usr_01HXADMINCLUB", me.GetProperty("userId").GetString());

        var lookup = await (await adminClient.GetAsync("/g1/lookup", cancellationToken)).ReadJsonAsync();
        Assert.Equal(1, lookup.GetProperty("users").GetInt32());
        Assert.Equal(150, lookup.GetProperty("missing").GetInt32());

        Assert.Equal("Ana Entrenadora", await adminClient.GetStringAsync("/g1/summary/usr_01HXCOACHANA", cancellationToken));
        Assert.Equal("missing", await adminClient.GetStringAsync("/g1/summary/usr_01HXDESCONOCIDO", cancellationToken));

        var coach = await mock.LoginAsync("coach.ana");
        using var coachClient = CreateConsumerClient(coach.AccessToken);
        Assert.Equal("403:identity.permission.denied", await coachClient.GetStringAsync("/g1/summary/usr_01HXADMINCLUB", cancellationToken));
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
