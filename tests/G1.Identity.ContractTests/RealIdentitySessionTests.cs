using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using G1.Identity.Mock;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Models;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Persistence.Entities;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Validation.AspNetCore;

namespace G1.Identity.ContractTests
{
    /// <summary>Pruebas integradas reales de identidad con PKCE, Bearer y sesiones G1.</summary>
    public sealed class RealIdentitySessionTests
    {
        private const string MePath = "/api/v1/identity/me";
        private const string SummaryPath = "/api/v1/identity/users/usr_member_active/summary";
        private const string LookupPath = "/api/v1/identity/users/lookup";
        private const string UserId = "usr_admin_club";
        private const string TargetUserId = "usr_member_active";

        [Fact]
        public async Task RealBearerAuthorizesMeSummaryAndLookup()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await IdentityHost.CreateAsync(cancellationToken);
            var issued = await host.IssueAccessTokenAsync(cancellationToken);

            await AssertIdentityAsync(host.Client, issued.AccessToken, HttpStatusCode.OK, cancellationToken);
            using var summary = await SendAsync(host.Client, HttpMethod.Get, SummaryPath, issued.AccessToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, summary.StatusCode);
            Assert.Equal("no-store", summary.Headers.CacheControl?.ToString());
            Assert.True(summary.Headers.Contains(Constants.Headers.CorrelationId));
            using var summaryJson = JsonDocument.Parse(await summary.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(TargetUserId, summaryJson.RootElement.GetProperty("userId").GetString());
            AssertMinimized(summaryJson.RootElement);

            using var lookup = await SendAsync(
                host.Client,
                HttpMethod.Post,
                LookupPath,
                issued.AccessToken,
                cancellationToken,
                new { userIds = new[] { TargetUserId, UserId, TargetUserId, "usr_missing_01" } });
            Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
            Assert.Equal("no-store", lookup.Headers.CacheControl?.ToString());
            using var lookupJson = JsonDocument.Parse(await lookup.Content.ReadAsStringAsync(cancellationToken));
            var users = lookupJson.RootElement.GetProperty("users").EnumerateArray().ToArray();
            Assert.Equal(2, users.Length);
            Assert.Equal(TargetUserId, users[0].GetProperty("userId").GetString());
            Assert.Equal(UserId, users[1].GetProperty("userId").GetString());
            Assert.Equal(["usr_missing_01"], lookupJson.RootElement.GetProperty("missing").EnumerateArray().Select(x => x.GetString()).ToArray());
            Assert.All(users, AssertMinimized);
        }

        [Fact]
        public async Task RevokedSessionRejectsPreviouslyIssuedBearerOnAllIdentityEndpoints()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await IdentityHost.CreateAsync(cancellationToken);
            var issued = await host.IssueAccessTokenAsync(cancellationToken);
            await AssertIdentityAsync(host.Client, issued.AccessToken, HttpStatusCode.OK, cancellationToken);

            var sessions = host.Services.GetRequiredService<ISessionService>();
            Assert.Equal(SessionMutationResult.Revoked, sessions.Revoke(UserId, issued.SessionId, "test"));

            await AssertIdentityAsync(host.Client, issued.AccessToken, HttpStatusCode.Unauthorized, cancellationToken);
        }

        [Fact]
        public async Task ExpiredSessionRejectsPreviouslyIssuedBearerOnAllIdentityEndpoints()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await IdentityHost.CreateAsync(cancellationToken);
            var issued = await host.IssueAccessTokenAsync(cancellationToken);
            await AssertIdentityAsync(host.Client, issued.AccessToken, HttpStatusCode.OK, cancellationToken);

            using (var scope = host.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
                db.Sessions.Add(new Session
                {
                    SessionId = issued.SessionId,
                    UserId = UserId,
                    ClientId = MockClients.ClientId,
                    CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
                    LastSeenAt = DateTimeOffset.UtcNow.AddMinutes(-10),
                    ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                    AbsoluteExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                    Status = G1.Identity.Mock.Persistence.Entities.SessionStatus.Active,
                    AuthenticationMethods = ["mock_persona"],
                    DeviceLabel = "test",
                });
                await db.SaveChangesAsync(cancellationToken);
            }

            await AssertIdentityAsync(host.Client, issued.AccessToken, HttpStatusCode.Unauthorized, cancellationToken);
        }

        private static async Task AssertIdentityAsync(
            HttpClient client,
            string accessToken,
            HttpStatusCode expected,
            CancellationToken cancellationToken)
        {
            using var me = await SendAsync(client, HttpMethod.Get, MePath, accessToken, cancellationToken);
            Assert.Equal(expected, me.StatusCode);
            Assert.Equal("no-store", me.Headers.CacheControl?.ToString());
            if (expected == HttpStatusCode.OK)
            {
                using var json = JsonDocument.Parse(await me.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(UserId, json.RootElement.GetProperty("userId").GetString());
            }

            using var summary = await SendAsync(client, HttpMethod.Get, SummaryPath, accessToken, cancellationToken);

            using var lookup = await SendAsync(
                client,
                HttpMethod.Post,
                LookupPath,
                accessToken,
                cancellationToken,
                new { userIds = new[] { TargetUserId } });
            var expectedSummaryStatus = expected == HttpStatusCode.OK ? HttpStatusCode.OK : HttpStatusCode.Unauthorized;
            Assert.True(summary.StatusCode == expectedSummaryStatus && lookup.StatusCode == expectedSummaryStatus,
                $"summary={(int)summary.StatusCode} lookup={(int)lookup.StatusCode} expected={(int)expectedSummaryStatus}");
        }

        private static void AssertMinimized(JsonElement element)
        {
            var properties = element.EnumerateObject().Select(x => x.Name).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(["active", "displayName", "roles", "userId"], properties);
            Assert.False(element.TryGetProperty("email", out _));
            Assert.False(element.TryGetProperty("phone", out _));
            Assert.False(element.TryGetProperty("tutor", out _));
        }

        private static async Task<HttpResponseMessage> SendAsync(
            HttpClient client,
            HttpMethod method,
            string path,
            string accessToken,
            CancellationToken cancellationToken,
            object? content = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if (content is not null)
            {
                request.Content = JsonContent.Create(content);
            }

            return await client.SendAsync(request, cancellationToken);
        }

        private sealed record Issued(string AccessToken, string SessionId);

        private sealed class IdentityHost : IAsyncDisposable
        {
            private readonly WebApplication _app;
            private readonly X509Certificate2 _certificate;
            private readonly string _testRoot;

            private IdentityHost(WebApplication app, HttpClient client, X509Certificate2 certificate, string testRoot)
            {
                _app = app;
                Client = client;
                _certificate = certificate;
                _testRoot = testRoot;
            }

            internal HttpClient Client { get; }
            internal IServiceProvider Services => _app.Services;

            internal static async Task<IdentityHost> CreateAsync(CancellationToken cancellationToken)
            {
                var appRoot = AppContext.BaseDirectory;
                var testRoot = Path.Combine(Path.GetTempPath(), "g1-identity-session-" + Guid.NewGuid().ToString("N"));
                var selectorRoot = Path.Combine(testRoot, "wwwroot", "selector");
                Directory.CreateDirectory(selectorRoot);
                await File.WriteAllTextAsync(
                    Path.Combine(selectorRoot, "index.html"),
                    "<!doctype html><html lang=\"es\"><body><div id=\"root\"></div></body></html>",
                    cancellationToken);

                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    Args = [],
                    ContentRootPath = appRoot,
                    EnvironmentName = "Testing",
                    WebRootPath = Path.Combine(testRoot, "wwwroot"),
                });
                builder.Configuration.AddJsonFile(Path.Combine(appRoot, "appsettings.mock.json"), optional: false);
                builder.WebHost.UseUrls("https://127.0.0.1:0");
                using var key = RSA.Create(2048);
                var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var san = new SubjectAlternativeNameBuilder();
                san.AddIpAddress(IPAddress.Loopback);
                request.CertificateExtensions.Add(san.Build());
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
                request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
                using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
                var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), password: null, X509KeyStorageFlags.Exportable);
                builder.WebHost.ConfigureKestrel(o => o.ConfigureHttpsDefaults(h => h.ServerCertificate = certificate));
                builder.Configure();
                builder.Services.AddAuthentication().AddCookie(CookieAuthenticationDefaults.AuthenticationScheme).AddMockPersona();

                builder.Services.PostConfigure<AuthorizationOptions>(options =>
                {
                    var schemes = new[] { CookieAuthenticationDefaults.AuthenticationScheme, OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme };
                    options.DefaultPolicy = new AuthorizationPolicyBuilder(schemes).RequireAuthenticatedUser().Build();
                    foreach (var name in new[] { Constants.Permissions.IdentityAdmin, Constants.Permissions.UserSummaryRead, Constants.Permissions.UserLookup })
                    {
                        var policy = options.GetPolicy(name);
                        if (policy is null) continue;
                        var p = new AuthorizationPolicyBuilder(policy.AuthenticationSchemes.Concat(schemes).Distinct(StringComparer.Ordinal).ToArray());
                        p.AddRequirements(policy.Requirements.ToArray());
                        options.AddPolicy(name, p.Build());
                    }
                });

                var app = builder.Build();
                (await app.UseMiddlewaresAsync(cancellationToken)).UseRegisterEndpointDefinitions();
                app.MapIdentityEndpoints();
                await app.StartAsync(cancellationToken);

                var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    ServerCertificateCustomValidationCallback = (_, cert, _, errors) =>
                        cert is not null && string.Equals(cert.Thumbprint, certificate.Thumbprint, StringComparison.Ordinal)
                        && (errors == SslPolicyErrors.None || errors == SslPolicyErrors.RemoteCertificateChainErrors),
                };
                var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.Single()) };
                return new IdentityHost(app, client, certificate, testRoot);
            }

            internal async Task<Issued> IssueAccessTokenAsync(CancellationToken cancellationToken)
            {
                const string verifier = "verificador-pkce-seguro-para-pruebas-123456789";
                var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
                using var authorize = await Client.GetAsync(
                    $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid%20identity.api&code_challenge={challenge}&code_challenge_method=S256",
                    cancellationToken);
                using var selectorRedirect = await Client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
                var selector = new Uri(Client.BaseAddress!, selectorRedirect.Headers.Location!);
                var query = QueryHelpers.ParseQuery(selector.Query);
                using var selectorPage = await Client.GetAsync(selector.PathAndQuery, cancellationToken);
                selectorPage.EnsureSuccessStatusCode();
                var html = await selectorPage.Content.ReadAsStringAsync(cancellationToken);
                var marker = "data-antiforgery=\"";
                var start = html.IndexOf(marker, StringComparison.Ordinal);
                Assert.NotEqual(-1, start);
                start += marker.Length;
                var end = html.IndexOf('"', start);
                var antiforgery = WebUtility.HtmlDecode(html[start..end]);
                using var selection = await Client.PostAsync(
                    "/identity/select-persona",
                    new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["requestUri"] = query["requestUri"].ToString(),
                        ["clientId"] = MockClients.ClientId,
                        ["personaKey"] = "admin.club",
                        ["__RequestVerificationToken"] = antiforgery,
                    }), cancellationToken);
                using var authorization = await Client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
                var callback = QueryHelpers.ParseQuery(authorization.Headers.Location!.Query);
                using var token = await Client.PostAsync(
                    "/connect/token",
                    new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["grant_type"] = "authorization_code",
                        ["client_id"] = MockClients.ClientId,
                        ["code"] = callback["code"].ToString(),
                        ["redirect_uri"] = MockClients.RedirectUri,
                        ["code_verifier"] = verifier,
                    }), cancellationToken);
                token.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await token.Content.ReadAsStringAsync(cancellationToken));
                var accessToken = json.RootElement.GetProperty("access_token").GetString()!;
                var sid = ReadSid(accessToken);
                return new Issued(accessToken, sid);
            }

            private static string ReadSid(string accessToken)
            {
                var payload = accessToken.Split('.')[1];
                payload += new string('=', (4 - payload.Length % 4) % 4);
                using var json = JsonDocument.Parse(Convert.FromBase64String(payload.Replace('-', '+').Replace('_', '/')));
                return json.RootElement.GetProperty("sid").GetString()!;
            }

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                await _app.StopAsync();
                await _app.DisposeAsync();
                _certificate.Dispose();
                if (Directory.Exists(_testRoot)) Directory.Delete(_testRoot, recursive: true);
            }
        }
    }
}
