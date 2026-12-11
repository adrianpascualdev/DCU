using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using G1.Identity.Mock;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Filters;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Regresiones del esquema smart del host real: cookie o Bearer según la petición.
    /// </summary>
    public sealed class SmartAuthenticationTests
    {
        [Fact]
        public async Task ServiceBearerWithPermissionCanAccessVerification()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await SmartAuthHost.CreateAsync(cancellationToken);
            var token = await host.GetServiceTokenAsync(@"g3-service", @"test-g3-secret", @"identity.api", cancellationToken);

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                @"/api/v1/identity/users/usr_member_active/verification");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(@"Bearer", token);
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(@"usr_member_active", body.RootElement.GetProperty(@"userId").GetString());
            Assert.Equal(@"active", body.RootElement.GetProperty(@"status").GetString());
        }

        [Fact]
        public async Task ServiceBearerWithoutPermissionIsForbidden()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await SmartAuthHost.CreateAsync(cancellationToken);
            var token = await host.GetServiceTokenAsync(@"g3-service", @"test-g3-secret", @"identity.api", cancellationToken);

            using var request = new HttpRequestMessage(HttpMethod.Post, @"/api/v1/identity/contacts/lookup")
            {
                Content = JsonContent.Create(new
                {
                    purpose = @"club-notification",
                    userIds = new[] { @"usr_member_active" },
                }),
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(@"Bearer", token);
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(@"FORBIDDEN", body.RootElement.GetProperty(@"code").GetString());
        }

        [Fact]
        public async Task CookieWithoutAuthorizationIsAccepted()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await SmartAuthHost.CreateAsync(cancellationToken);

            using (var signIn = await host.Client.GetAsync(@"/test/sign-in-cookie", cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
            }

            using var response = await host.Client.GetAsync(@"/test/protected", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(@"Cookies", await response.Content.ReadAsStringAsync(cancellationToken));
        }

        [Fact]
        public async Task InvalidBearerWithValidCookieIsRejectedWithoutFallback()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await SmartAuthHost.CreateAsync(cancellationToken);

            using (var signIn = await host.Client.GetAsync(@"/test/sign-in-cookie", cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, @"/test/protected");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(@"Bearer", @"token-invalido");
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task AnonymousRequestIsRejected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await SmartAuthHost.CreateAsync(cancellationToken);

            using var response = await host.Client.GetAsync(@"/test/protected", cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task CookieWriteWithoutAntiforgeryIsRejected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await SmartAuthHost.CreateAsync(cancellationToken);

            using (var signIn = await host.Client.GetAsync(@"/test/sign-in-cookie", cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
            }

            using var response = await host.Client.PostAsync(@"/test/cookie-write", content: null, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        private sealed class SmartAuthHost : IAsyncDisposable
        {
            private readonly WebApplication _app;
            private readonly X509Certificate2 _certificate;
            private readonly HttpClientHandler _handler;

            private SmartAuthHost(
                WebApplication app,
                X509Certificate2 certificate,
                HttpClientHandler handler,
                HttpClient client)
            {
                _app = app;
                _certificate = certificate;
                _handler = handler;
                Client = client;
            }

            public HttpClient Client { get; }

            public static async Task<SmartAuthHost> CreateAsync(CancellationToken cancellationToken)
            {
                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    Args = [],
                    ContentRootPath = AppContext.BaseDirectory,
                    EnvironmentName = @"Testing",
                });
                builder.Configuration.AddJsonFile(
                    Path.Combine(AppContext.BaseDirectory, @"appsettings.mock.json"),
                    optional: false);
                builder.Configuration.AddJsonFile(
                    Path.Combine(AppContext.BaseDirectory, @"integrationclients.testing.json"),
                    optional: false);
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [@"Identity:IntegrationClients:ServiceClients:0:ClientSecret"] = @"test-g3-secret",
                    [@"Identity:IntegrationClients:ServiceClients:1:ClientSecret"] = @"test-g4-secret",
                });
                builder.WebHost.UseUrls(@"https://127.0.0.1:0");

                var certificate = CreateHostCertificate();
                builder.WebHost.ConfigureKestrel(options =>
                    options.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));

                builder.Configure().ConfigureIdentityHost().AddIdentityHostAuthentication();

                var app = builder.Build();
                app.MapGet(@"/test/protected", (HttpContext context) =>
                        Results.Text(context.User.Identity?.AuthenticationType ?? @"none"))
                    .RequireAuthorization();
                app.MapGet(@"/test/sign-in-cookie", async (HttpContext context) =>
                {
                    var identity = new ClaimsIdentity(
                        [
                            new Claim(ClaimTypes.NameIdentifier, @"usr_member_active"),
                            new Claim(@"sub", @"usr_member_active"),
                            new Claim(@"sid", @"ses_smart_auth"),
                        ],
                        CookieAuthenticationDefaults.AuthenticationScheme);
                    await context.SignInAsync(
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        new ClaimsPrincipal(identity));
                    return Results.Ok();
                });
                app.MapPost(@"/test/cookie-write", () => Results.Ok())
                    .RequireAuthorization()
                    .AddEndpointFilter<CookieAntiforgeryFilter>();

                await app.UseMiddlewaresAsync(cancellationToken);
                app.UseRegisterEndpointDefinitions();
                app.MapIdentityEndpoints();
                app.MapMockPersonaEndpoints();
                await app.StartAsync(cancellationToken);

                var handler = new HttpClientHandler
                {
                    UseCookies = true,
                    CookieContainer = new CookieContainer(),
                    ServerCertificateCustomValidationCallback = (_, serverCertificate, _, errors) =>
                        serverCertificate is not null
                        && string.Equals(
                            serverCertificate.GetCertHashString(),
                            certificate.GetCertHashString(),
                            StringComparison.Ordinal)
                        && errors == System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors,
                };
                var client = new HttpClient(handler)
                {
                    BaseAddress = new Uri(app.Urls.Single()),
                };

                return new SmartAuthHost(app, certificate, handler, client);
            }

            public async Task<string> GetServiceTokenAsync(
                string clientId,
                string clientSecret,
                string scope,
                CancellationToken cancellationToken)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, @"/connect/token")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        [@"grant_type"] = @"client_credentials",
                        [@"client_id"] = clientId,
                        [@"client_secret"] = clientSecret,
                        [@"scope"] = scope,
                    }),
                };
                using var response = await Client.SendAsync(request, cancellationToken);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                return body.RootElement.GetProperty(@"access_token").GetString()
                    ?? throw new InvalidOperationException(@"El token de servicio no contiene access_token.");
            }

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                _handler.Dispose();
                await _app.StopAsync();
                await _app.DisposeAsync();
                _certificate.Dispose();
            }

            private static X509Certificate2 CreateHostCertificate()
            {
                using var key = RSA.Create(2048);
                var request = new CertificateRequest(
                    @"CN=127.0.0.1",
                    key,
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
                var alternativeNames = new SubjectAlternativeNameBuilder();
                alternativeNames.AddIpAddress(System.Net.IPAddress.Loopback);
                request.CertificateExtensions.Add(alternativeNames.Build());
                using var certificate = request.CreateSelfSigned(
                    DateTimeOffset.UtcNow.AddDays(-1),
                    DateTimeOffset.UtcNow.AddDays(30));
                return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), password: null);
            }
        }
    }
}
