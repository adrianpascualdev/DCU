using G1.Identity.Mock.Settings;
using G1.Identity.Mock.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using System.Text.Json;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba la configuración independiente de OpenIddict para la tarea T015.
    /// </summary>
    public sealed class OpenIddictConfigurationTests
    {
        /// <summary>
        /// Registra el servidor sin requerir todavía los stores EF ni la autenticación de persona.
        /// </summary>
        [Fact]
        public void ConfigureOpenIddictUsesOnlyApprovedProtocolOptions()
        {
            var services = new ServiceCollection();
            var options = CreateOptions();

            var configured = services.ConfigureOpenIddict(options);

            Assert.Same(services, configured);
            using var provider = services.BuildServiceProvider();
            var server = provider.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value;

            Assert.Equal(options.Issuer, server.Issuer);
            Assert.Contains(new Uri("/connect/authorize", UriKind.Relative), server.AuthorizationEndpointUris);
            Assert.Contains(new Uri("/connect/token", UriKind.Relative), server.TokenEndpointUris);
            Assert.Contains(new Uri("/connect/userinfo", UriKind.Relative), server.UserInfoEndpointUris);
            Assert.Contains(new Uri("/connect/revoke", UriKind.Relative), server.RevocationEndpointUris);
            Assert.Contains(new Uri("/connect/logout", UriKind.Relative), server.EndSessionEndpointUris);
            Assert.Equal(
                [
                    OpenIddictConstants.GrantTypes.AuthorizationCode,
                    OpenIddictConstants.GrantTypes.ClientCredentials,
                    OpenIddictConstants.GrantTypes.RefreshToken,
                ],
                server.GrantTypes.OrderBy(grantType => grantType));
            Assert.True(server.RequireProofKeyForCodeExchange);
            Assert.Equal([OpenIddictConstants.CodeChallengeMethods.Sha256], server.CodeChallengeMethods);
            Assert.Equal(options.Scopes.OrderBy(scope => scope), server.Scopes.OrderBy(scope => scope));
            Assert.Equal(options.Lifetimes.AuthorizationCode, server.AuthorizationCodeLifetime);
            Assert.Equal(options.Lifetimes.AccessToken, server.AccessTokenLifetime);
            Assert.Equal(options.Lifetimes.IdentityToken, server.IdentityTokenLifetime);
            Assert.Equal(options.Lifetimes.RefreshToken, server.RefreshTokenLifetime);
            Assert.Equal(TimeSpan.FromMinutes(5), server.RequestTokenLifetime);
            Assert.True(server.EnableAuthorizationRequestCaching);
            Assert.True(server.DisableAccessTokenEncryption);
            Assert.NotEmpty(server.SigningCredentials);
            Assert.NotEmpty(server.EncryptionCredentials);
        }

        /// <summary>
        /// Rechaza opciones nulas para evitar una configuración incompleta del servidor.
        /// </summary>
        [Fact]
        public void ConfigureOpenIddictRejectsNullOptions()
        {
            var services = new ServiceCollection();

            Assert.Throws<ArgumentNullException>(() => services.ConfigureOpenIddict(null!));
        }

        /// <summary>
        /// Comprueba que discover y JWKS devuelven el problema 500 contractual si falla su propia operación.
        /// </summary>
        [Theory]
        [InlineData(@"/.well-known/openid-configuration", true)]
        [InlineData(@"/.well-known/jwks.json", false)]
        public async Task DiscoveryAndJwksErrorsMatchTheContractProblem(string path, bool failConfiguration)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configureServices: services =>
                {
                    services.AddOpenIddict().AddServer(options =>
                    {
                        if (failConfiguration)
                        {
                            options.AddEventHandler(
                                OpenIddictServerHandlerDescriptor
                                    .CreateBuilder<OpenIddictServerEvents.HandleConfigurationRequestContext>()
                                    .UseSingletonHandler<FailingConfigurationHandler>()
                                    .SetOrder(OpenIddictServerHandlers.Discovery.HandleConfigurationRequest.Descriptor.Order + 500)
                                    .Build());
                        }
                        else
                        {
                            options.AddEventHandler(
                                OpenIddictServerHandlerDescriptor
                                    .CreateBuilder<OpenIddictServerEvents.HandleJsonWebKeySetRequestContext>()
                                    .UseSingletonHandler<FailingJwksHandler>()
                                    .SetOrder(OpenIddictServerHandlers.Discovery.HandleJsonWebKeySetRequest.Descriptor.Order + 500)
                                    .Build());
                        }
                    });
                });

            using var response = await host.Client.GetAsync(path, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                path,
                @"get",
                HttpStatusCode.InternalServerError,
                cancellationToken);

            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(@"identity.internal_error", problem.RootElement.GetProperty(@"code").GetString());
            Assert.Equal(500, problem.RootElement.GetProperty(@"status").GetInt32());
        }

        /// <summary>
        /// Publica el descubrimiento y las claves públicas de firma sin requerir una persona autenticada.
        /// </summary>
        [Fact]
        public async Task DiscoveryAndJwksAreAvailableWithoutPersonaAuthentication()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = [],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Testing",
            });
            builder.Configuration.AddJsonFile(
                Path.Combine(AppContext.BaseDirectory, "appsettings.mock.json"),
                optional: false);
            builder.WebHost.UseUrls("https://127.0.0.1:0");
            using var certificate = CreateHostCertificate();
            builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
            builder.Configure().ConfigureIdentityHost();

            var app = builder.Build();
            await app.UseMiddlewaresAsync(cancellationToken);
            await app.StartAsync(cancellationToken);

            try
            {
                var handler = new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = (_, serverCertificate, _, errors) =>
                        serverCertificate is not null
                        && string.Equals(serverCertificate.GetCertHashString(), certificate.GetCertHashString(), StringComparison.Ordinal)
                        && errors == SslPolicyErrors.RemoteCertificateChainErrors,
                };
                using var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.Single()) };
                using var discovery = await client.GetAsync("/.well-known/openid-configuration", cancellationToken);

                await ContractResponseAssertions.MatchesAsync(
                    discovery, "/.well-known/openid-configuration", "get", HttpStatusCode.OK, cancellationToken);

                var discoveryJson = await discovery.Content.ReadAsStringAsync(cancellationToken);
                using var discoveryDocument = JsonDocument.Parse(discoveryJson);
                var jwksUri = discoveryDocument.RootElement
                    .GetProperty("jwks_uri")
                    .GetString();
                Assert.False(string.IsNullOrWhiteSpace(jwksUri));
                Assert.Equal("https://localhost:7180/", discoveryDocument.RootElement.GetProperty("issuer").GetString());
                Assert.True(Uri.TryCreate(jwksUri, UriKind.Absolute, out var jwksEndpoint));
                Assert.Equal(Uri.UriSchemeHttps, jwksEndpoint.Scheme);
                Assert.Equal(client.BaseAddress!.Host, jwksEndpoint.Host);
                Assert.Equal(client.BaseAddress.Port, jwksEndpoint.Port);
                Assert.Equal("/.well-known/jwks.json", jwksEndpoint.AbsolutePath);

                using var jwks = await client.GetAsync(jwksEndpoint.PathAndQuery, cancellationToken);
                await ContractResponseAssertions.MatchesAsync(
                    jwks, "/.well-known/jwks.json", "get", HttpStatusCode.OK, cancellationToken);

                var jwksJson = await jwks.Content.ReadAsStringAsync(cancellationToken);
                Assert.Contains("\"authorization_code\"", discoveryJson, StringComparison.Ordinal);
                Assert.Contains("\"refresh_token\"", discoveryJson, StringComparison.Ordinal);
                Assert.Contains("\"S256\"", discoveryJson, StringComparison.Ordinal);
                Assert.DoesNotContain("\"implicit\"", discoveryJson, StringComparison.Ordinal);
                Assert.DoesNotContain("\"password\"", discoveryJson, StringComparison.Ordinal);
                Assert.Contains("\"client_credentials\"", discoveryJson, StringComparison.Ordinal);

                using var jwksDocument = JsonDocument.Parse(jwksJson);
                Assert.Contains(
                    jwksDocument.RootElement.GetProperty("keys").EnumerateArray(),
                    key => string.Equals(key.GetProperty("kty").GetString(), "RSA", StringComparison.Ordinal));
            }
            finally
            {
                await app.StopAsync(cancellationToken);
                await app.DisposeAsync();
            }
        }

        private sealed class FailingConfigurationHandler
            : IOpenIddictServerHandler<OpenIddictServerEvents.HandleConfigurationRequestContext>
        {
            public ValueTask HandleAsync(OpenIddictServerEvents.HandleConfigurationRequestContext context)
            {
                throw new InvalidOperationException(@"Fallo controlado de discover en la prueba T052.");
            }
        }

        private sealed class FailingJwksHandler
            : IOpenIddictServerHandler<OpenIddictServerEvents.HandleJsonWebKeySetRequestContext>
        {
            public ValueTask HandleAsync(OpenIddictServerEvents.HandleJsonWebKeySetRequestContext context)
            {
                throw new InvalidOperationException(@"Fallo controlado de JWKS en la prueba T052.");
            }
        }

        private static MockOptions CreateOptions()
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = [],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Production",
            });
            builder.Configuration.AddJsonFile(
                Path.Combine(AppContext.BaseDirectory, "appsettings.mock.json"),
                optional: false);
            builder.Configure();

            using var provider = builder.Services.BuildServiceProvider();
            return provider.GetRequiredService<IOptions<MockOptions>>().Value;
        }

        private static X509Certificate2 CreateHostCertificate()
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var subjectAlternativeNames = new SubjectAlternativeNameBuilder();
            subjectAlternativeNames.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(subjectAlternativeNames.Build());
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
            return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), password: null, X509KeyStorageFlags.Exportable);
        }
    }
}
