using System.Text.Json;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Settings;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba el registro y la configuración de los clientes acordados con G2, G3 y G4.
    /// </summary>
    public sealed class IntegrationClientsTests
    {
        private const string DevelopmentRedirectUri = "https://localhost:5173/auth/callback";
        private const string DevelopmentPostLogoutRedirectUri =
            "https://localhost:5173/auth/logout-callback";

        private static readonly (string ClientId, string ApiScope)[] WebClients =
        [
            (IntegrationClients.G2WebClientId, "deportiva.api"),
            (IntegrationClients.G3WebClientId, "socios.api"),
            (IntegrationClients.G4WebClientId, "g4.api"),
        ];

        private static readonly (string ClientId, string[] ApiScopes)[] ServiceClients =
        [
            (IntegrationClients.G3ServiceClientId, ["identity.api"]),
            (
                IntegrationClients.G4ServiceClientId,
                ["deportiva.api", "socios.api", "identity.api"]
            ),
        ];

        [Fact]
        public async Task HostRegistersPublicWebClientsWithPkceAndApiScopes()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var manager = host.Services.GetRequiredService<IOpenIddictApplicationManager>();

            foreach (var (clientId, apiScope) in WebClients)
            {
                var application = await manager.FindByClientIdAsync(clientId, cancellationToken);

                Assert.NotNull(application);
                Assert.Equal(
                    OpenIddictConstants.ClientTypes.Public,
                    await manager.GetClientTypeAsync(application, cancellationToken));
                Assert.Equal(
                    [DevelopmentRedirectUri],
                    (await manager.GetRedirectUrisAsync(application, cancellationToken))
                        .Select(uri => uri.ToString())
                        .ToArray());
                Assert.Equal(
                    [DevelopmentPostLogoutRedirectUri],
                    (await manager.GetPostLogoutRedirectUrisAsync(application, cancellationToken))
                        .Select(uri => uri.ToString())
                        .ToArray());

                var permissions = await manager.GetPermissionsAsync(application, cancellationToken);
                Assert.Contains(
                    OpenIddictConstants.Permissions.Endpoints.Authorization,
                    permissions);
                Assert.Contains(OpenIddictConstants.Permissions.Endpoints.EndSession, permissions);
                Assert.Contains(OpenIddictConstants.Permissions.Endpoints.Token, permissions);
                Assert.Contains(
                    OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                    permissions);
                Assert.Contains(OpenIddictConstants.Permissions.ResponseTypes.Code, permissions);
                Assert.Contains(OpenIddictConstants.Permissions.Scopes.Profile, permissions);
                Assert.Contains(
                    OpenIddictConstants.Permissions.Prefixes.Scope + apiScope,
                    permissions);
                Assert.DoesNotContain(
                    OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                    permissions);
                Assert.DoesNotContain(
                    OpenIddictConstants.Permissions.GrantTypes.ClientCredentials,
                    permissions);
                Assert.DoesNotContain(OpenIddictConstants.Permissions.Scopes.Email, permissions);
                Assert.DoesNotContain(
                    OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                    permissions);

                Assert.Equal(
                    [OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange],
                    (await manager.GetRequirementsAsync(application, cancellationToken)).ToArray());
            }

            Assert.NotNull(
                await manager.FindByClientIdAsync(MockClients.ClientId, cancellationToken));
        }

        [Fact]
        public async Task HostRegistersServiceClientsWithConfiguredSecretsOnly()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var manager = host.Services.GetRequiredService<IOpenIddictApplicationManager>();

            foreach (var (clientId, _) in ServiceClients)
            {
                Assert.Null(await manager.FindByClientIdAsync(clientId, cancellationToken));
            }
        }

        [Fact]
        public async Task HostRegistersConfidentialServiceClientsWithoutWebGrants()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: new Dictionary<string, string?>
                {
                    [@"Identity:IntegrationClients:ServiceClients:0:ClientSecret"] =
                        "test-only-g3-secret",
                    [@"Identity:IntegrationClients:ServiceClients:1:ClientSecret"] =
                        "test-only-g4-secret",
                });
            var manager = host.Services.GetRequiredService<IOpenIddictApplicationManager>();

            foreach (var (clientId, apiScopes) in ServiceClients)
            {
                var application = await manager.FindByClientIdAsync(clientId, cancellationToken);

                Assert.NotNull(application);
                Assert.Equal(
                    OpenIddictConstants.ClientTypes.Confidential,
                    await manager.GetClientTypeAsync(application, cancellationToken));
                Assert.Empty(await manager.GetRedirectUrisAsync(application, cancellationToken));
                Assert.Empty(
                    await manager.GetPostLogoutRedirectUrisAsync(application, cancellationToken));

                var permissions = await manager.GetPermissionsAsync(application, cancellationToken);
                Assert.Contains(OpenIddictConstants.Permissions.Endpoints.Token, permissions);
                Assert.Contains(
                    OpenIddictConstants.Permissions.GrantTypes.ClientCredentials,
                    permissions);
                Assert.DoesNotContain(
                    OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                    permissions);
                Assert.DoesNotContain(
                    OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                    permissions);
                Assert.DoesNotContain(
                    OpenIddictConstants.Permissions.Endpoints.Authorization,
                    permissions);

                foreach (var apiScope in apiScopes)
                {
                    Assert.Contains(
                        OpenIddictConstants.Permissions.Prefixes.Scope + apiScope,
                        permissions);
                }
            }

            var g3Service = await manager.FindByClientIdAsync(
                IntegrationClients.G3ServiceClientId,
                cancellationToken);
            Assert.NotNull(g3Service);
            Assert.True(
                await manager.ValidateClientSecretAsync(
                    g3Service,
                    "test-only-g3-secret",
                    cancellationToken));
            Assert.False(
                await manager.ValidateClientSecretAsync(
                    g3Service,
                    "wrong-secret",
                    cancellationToken));
        }

        [Fact]
        public async Task DevelopmentHostRegistersWebAndExternalServiceClients()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: new Dictionary<string, string?>
                {
                    [@"Identity:IntegrationClients:ServiceClients:0:ClientSecret"] =
                        "development-g3-service-secret",
                    [@"Identity:IntegrationClients:ServiceClients:1:ClientSecret"] =
                        "development-g4-service-secret",
                },
                environmentName: "Development");
            using var scope = host.Services.CreateScope();
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

            foreach (var (clientId, _) in WebClients)
            {
                var application = await manager.FindByClientIdAsync(clientId, cancellationToken);
                Assert.NotNull(application);
                Assert.Equal(
                    OpenIddictConstants.ClientTypes.Public,
                    await manager.GetClientTypeAsync(application, cancellationToken));
                Assert.Equal(
                    [DevelopmentRedirectUri],
                    (await manager.GetRedirectUrisAsync(application, cancellationToken))
                        .Select(uri => uri.ToString())
                        .ToArray());
            }

            foreach (var (clientId, _) in ServiceClients)
            {
                var application = await manager.FindByClientIdAsync(clientId, cancellationToken);
                Assert.NotNull(application);
                Assert.Equal(
                    OpenIddictConstants.ClientTypes.Confidential,
                    await manager.GetClientTypeAsync(application, cancellationToken));
                Assert.True(
                    await manager.ValidateClientSecretAsync(
                        application,
                        string.Equals(
                            clientId,
                            IntegrationClients.G3ServiceClientId,
                            StringComparison.Ordinal)
                            ? "development-g3-service-secret"
                            : "development-g4-service-secret",
                        cancellationToken));
            }
        }

        [Fact]
        public async Task WebClientUrisFollowEnvironmentConfiguration()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            const string RedirectUri = "https://app.example.test/auth/callback";
            const string PostLogoutRedirectUri = "https://app.example.test/auth/logout-callback";
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: new Dictionary<string, string?>
                {
                    [@"Identity:IntegrationClients:WebClients:0:RedirectUri"] = RedirectUri,
                    [@"Identity:IntegrationClients:WebClients:0:PostLogoutRedirectUri"] =
                        PostLogoutRedirectUri,
                });
            var manager = host.Services.GetRequiredService<IOpenIddictApplicationManager>();

            var g2Web = await manager.FindByClientIdAsync(
                IntegrationClients.G2WebClientId,
                cancellationToken);
            Assert.NotNull(g2Web);
            Assert.Equal(
                [RedirectUri],
                (await manager.GetRedirectUrisAsync(g2Web, cancellationToken))
                    .Select(uri => uri.ToString())
                    .ToArray());
            Assert.Equal(
                [PostLogoutRedirectUri],
                (await manager.GetPostLogoutRedirectUrisAsync(g2Web, cancellationToken))
                    .Select(uri => uri.ToString())
                    .ToArray());

            var g3Web = await manager.FindByClientIdAsync(
                IntegrationClients.G3WebClientId,
                cancellationToken);
            Assert.NotNull(g3Web);
            Assert.Equal(
                [DevelopmentRedirectUri],
                (await manager.GetRedirectUrisAsync(g3Web, cancellationToken))
                    .Select(uri => uri.ToString())
                    .ToArray());
        }

        [Fact]
        public async Task InitializationUpdatesWebClientsAndRotatesServiceSecrets()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: new Dictionary<string, string?>
                {
                    [@"Identity:IntegrationClients:ServiceClients:0:ClientSecret"] =
                        "initial-g3-service-secret",
                    [@"Identity:IntegrationClients:ServiceClients:1:ClientSecret"] =
                        "initial-g4-service-secret",
                });
            var manager = host.Services.GetRequiredService<IOpenIddictApplicationManager>();
            var environment = host.Services.GetRequiredService<IWebHostEnvironment>();

            const string updatedRedirectUri = "https://app.example.test/auth/callback";
            const string updatedPostLogoutRedirectUri =
                "https://app.example.test/auth/logout-callback";
            var options = CreateOptions(
                updatedRedirectUri,
                updatedPostLogoutRedirectUri,
                "rotated-g3-service-secret",
                "rotated-g4-service-secret");

            await IntegrationClients.InitializeAsync(
                host.Services,
                options,
                environment,
                cancellationToken);

            foreach (var (clientId, _) in WebClients)
            {
                var application = await manager.FindByClientIdAsync(clientId, cancellationToken);
                Assert.NotNull(application);
                Assert.Equal(
                    [updatedRedirectUri],
                    (await manager.GetRedirectUrisAsync(application, cancellationToken))
                        .Select(uri => uri.ToString())
                        .ToArray());
                Assert.Equal(
                    [updatedPostLogoutRedirectUri],
                    (await manager.GetPostLogoutRedirectUrisAsync(application, cancellationToken))
                        .Select(uri => uri.ToString())
                        .ToArray());
            }

            var g3Service = await manager.FindByClientIdAsync(
                IntegrationClients.G3ServiceClientId,
                cancellationToken);
            Assert.NotNull(g3Service);
            Assert.True(
                await manager.ValidateClientSecretAsync(
                    g3Service,
                    "rotated-g3-service-secret",
                    cancellationToken));
            Assert.False(
                await manager.ValidateClientSecretAsync(
                    g3Service,
                    "initial-g3-service-secret",
                    cancellationToken));

            var g4Service = await manager.FindByClientIdAsync(
                IntegrationClients.G4ServiceClientId,
                cancellationToken);
            Assert.NotNull(g4Service);
            Assert.True(
                await manager.ValidateClientSecretAsync(
                    g4Service,
                    "rotated-g4-service-secret",
                    cancellationToken));
            Assert.False(
                await manager.ValidateClientSecretAsync(
                    g4Service,
                    "initial-g4-service-secret",
                    cancellationToken));
        }

        [Fact]
        public async Task InitializationRejectsDevelopmentUrisOutsideDevelopmentAndTesting()
        {
            var options = CreateOptions(
                DevelopmentRedirectUri,
                DevelopmentPostLogoutRedirectUri,
                "g3-service-secret",
                "g4-service-secret");
            using var services = new ServiceCollection().BuildServiceProvider();

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => IntegrationClients.InitializeAsync(
                    services,
                    options,
                    new MockEnvironment("Production"),
                    TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task InitializationRejectsUnknownClientsAndUnauthorizedScopes()
        {
            using var services = new ServiceCollection().BuildServiceProvider();
            var unknownClientOptions = new IntegrationClientsOptions
            {
                WebClients =
                [
                    new IntegrationWebClientOptions
                    {
                        ClientId = "unknown-web",
                        RedirectUri = DevelopmentRedirectUri,
                        PostLogoutRedirectUri = DevelopmentPostLogoutRedirectUri,
                        Scopes = ["deportiva.api"],
                    },
                ],
            };
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => IntegrationClients.InitializeAsync(
                    services,
                    unknownClientOptions,
                    new MockEnvironment("Development"),
                    TestContext.Current.CancellationToken));

            var unauthorizedScopeOptions = new IntegrationClientsOptions
            {
                WebClients =
                [
                    new IntegrationWebClientOptions
                    {
                        ClientId = IntegrationClients.G2WebClientId,
                        RedirectUri = DevelopmentRedirectUri,
                        PostLogoutRedirectUri = DevelopmentPostLogoutRedirectUri,
                        Scopes = ["socios.api"],
                    },
                ],
            };
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => IntegrationClients.InitializeAsync(
                    services,
                    unauthorizedScopeOptions,
                    new MockEnvironment("Development"),
                    TestContext.Current.CancellationToken));
        }

        private static IntegrationClientsOptions CreateOptions(
            string redirectUri,
            string postLogoutRedirectUri,
            string g3ServiceSecret,
            string g4ServiceSecret) =>
            new()
            {
                WebClients =
                [
                    new IntegrationWebClientOptions
                    {
                        ClientId = IntegrationClients.G2WebClientId,
                        RedirectUri = redirectUri,
                        PostLogoutRedirectUri = postLogoutRedirectUri,
                        Scopes = ["deportiva.api"],
                    },
                    new IntegrationWebClientOptions
                    {
                        ClientId = IntegrationClients.G3WebClientId,
                        RedirectUri = redirectUri,
                        PostLogoutRedirectUri = postLogoutRedirectUri,
                        Scopes = ["socios.api", "identity.api"],
                    },
                    new IntegrationWebClientOptions
                    {
                        ClientId = IntegrationClients.G4WebClientId,
                        RedirectUri = redirectUri,
                        PostLogoutRedirectUri = postLogoutRedirectUri,
                        Scopes = ["g4.api", "identity.api"],
                    },
                ],
                ServiceClients =
                [
                    new IntegrationServiceClientOptions
                    {
                        ClientId = IntegrationClients.G3ServiceClientId,
                        ClientSecret = g3ServiceSecret,
                        Scopes = ["identity.api"],
                    },
                    new IntegrationServiceClientOptions
                    {
                        ClientId = IntegrationClients.G4ServiceClientId,
                        ClientSecret = g4ServiceSecret,
                        Scopes = ["deportiva.api", "socios.api", "identity.api"],
                    },
                ],
            };

        private sealed class MockEnvironment(string environmentName) : IWebHostEnvironment
        {
            public string ApplicationName { get; set; } = "G1.Identity.ContractTests";

            public string EnvironmentName { get; set; } = environmentName;

            public string WebRootPath { get; set; } = string.Empty;

            public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider
            {
                get;
                set;
            } = new Microsoft.Extensions.FileProviders.NullFileProvider();

            public string ContentRootPath { get; set; } = string.Empty;

            public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider
            {
                get;
                set;
            } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        }

        [Fact]
        public async Task DiscoveryPublishesIntegrationApiScopesAndServiceGrant()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);

            using var response = await host.Client.GetAsync(
                "/.well-known/openid-configuration",
                cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;

            var scopes = root
                .GetProperty("scopes_supported")
                .EnumerateArray()
                .Select(scope => scope.GetString())
                .ToArray();
            Assert.Contains("identity.api", scopes);
            Assert.Contains("deportiva.api", scopes);
            Assert.Contains("socios.api", scopes);
            Assert.Contains("g4.api", scopes);

            var grantTypes = root
                .GetProperty("grant_types_supported")
                .EnumerateArray()
                .Select(grantType => grantType.GetString())
                .ToArray();
            Assert.Contains(OpenIddictConstants.GrantTypes.ClientCredentials, grantTypes);
        }
    }
}
