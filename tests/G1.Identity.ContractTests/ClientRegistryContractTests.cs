using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using YamlDotNet.RepresentationModel;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Valida de forma estática el registro de clientes y el modelo de permisos de la
    /// propuesta 2.0.0. No acredita el runtime, el SSO real ni un despliegue en Azure.
    /// </summary>
    public sealed class ClientRegistryContractTests
    {
        private static readonly string[] WebClients =
        {
            @"g2-web",
            @"g3-web",
            @"g4-web",
        };

        private static readonly string[] ServiceClients =
        {
            @"g3-service",
            @"g4-service",
        };

        private static readonly string[] ModuleResourceScopes =
        {
            @"deportiva.api",
            @"socios.api",
            @"g4.api",
        };

        [Fact]
        public void WebClientsUsePkceWithoutSecretsOrRefresh()
        {
            var clients = LoadClients();

            foreach (var clientId in WebClients)
            {
                var client = clients[clientId];

                Assert.Equal(@"public", Scalar(client, @"type"));
                Assert.Equal(@"none", Scalar(client, @"tokenEndpointAuthMethod"));
                Assert.Equal(@"S256", Scalar(client, @"pkce"));
                Assert.Equal(@"true", Scalar(client, @"browser"));
                Assert.Equal(@"false", Scalar(client, @"refreshTokens"));
                Assert.Equal(@"authorization_code", Scalar(Assert.Single(Sequence(client, @"grantTypes"))));

                var map = Map(client);
                Assert.False(map.ContainsKey(@"clientSecret"));
                Assert.False(map.ContainsKey(@"secret"));
                Assert.False(map.ContainsKey(@"client_secret"));

                var scopes = Sequence(client, @"scopes").Select(Scalar).ToArray();
                Assert.DoesNotContain(@"offline_access", scopes);
                Assert.DoesNotContain(@"refresh_token", scopes);
            }
        }

        [Fact]
        public void G2WebDeclaresOnlyApprovedScopesWithoutIdentityApiWhileD019Pending()
        {
            var g2 = LoadClients()[@"g2-web"];
            Assert.Equal(
                new[] { @"openid", @"profile", @"deportiva.api" },
                Sequence(g2, @"scopes").Select(Scalar).ToArray());
        }

        [Fact]
        public void EachWebClientDeclaresItsOwnModuleScopeAndAudience()
        {
            var contract = LoadContract();
            var clients = LoadClients(contract);
            var audiences = LoadAudiences(contract);

            foreach (var clientId in WebClients)
            {
                var client = clients[clientId];
                var scopes = Sequence(client, @"scopes").Select(Scalar).ToArray();
                var moduleScopes = scopes.Where(ModuleResourceScopes.Contains).ToArray();
                var defaultAudience = Scalar(client, @"defaultAudience");

                Assert.True(audiences.TryGetValue(defaultAudience, out var audienceScope),
                    $@"La audiencia {defaultAudience} de {clientId} no está declarada en x-audiences.");
                Assert.Contains(audienceScope, moduleScopes);

                // Solo la aplicación conjunta de G4 puede pedir también las API de otros módulos.
                var expectedModules = clientId == @"g4-web" ? ModuleResourceScopes : [audienceScope];
                Assert.Equal(expectedModules.Order(StringComparer.Ordinal), moduleScopes.Order(StringComparer.Ordinal));
            }
        }

        [Fact]
        public void WebClientCallbacksAreExactHttpsUris()
        {
            var clients = LoadClients();

            foreach (var clientId in WebClients)
            {
                var client = clients[clientId];
                var redirect = Scalar(Assert.Single(Sequence(client, @"redirectUris")));
                var logout = Scalar(Assert.Single(Sequence(client, @"postLogoutRedirectUris")));

                AssertExactHttpsUri(redirect, clientId);
                AssertExactHttpsUri(logout, clientId);
            }
        }

        [Fact]
        public void ServiceClientsAreConfidentialBackendsWithSeparateAudiences()
        {
            var contract = LoadContract();
            var clients = LoadClients(contract);
            var audiences = LoadAudiences(contract);

            foreach (var clientId in ServiceClients)
            {
                var client = clients[clientId];
                var map = Map(client);

                Assert.Equal(@"confidential", Scalar(client, @"type"));
                Assert.Equal(@"false", Scalar(client, @"browser"));
                Assert.Equal(@"client_credentials", Scalar(Assert.Single(Sequence(client, @"grantTypes"))));
                Assert.Equal(@"false", Scalar(client, @"refreshTokens"));
                Assert.Equal(@"external-environment-secret-store", Scalar(client, @"secretSource"));
                Assert.False(map.ContainsKey(@"redirectUris"));
                Assert.False(map.ContainsKey(@"postLogoutRedirectUris"));

                var declared = Sequence(client, @"audiences").Select(Scalar).ToArray();
                Assert.NotEmpty(declared);
                Assert.All(declared, audience => Assert.True(audiences.ContainsKey(audience)));
            }

            Assert.Equal(
                new[] { @"identity-api" },
                Sequence(clients[@"g3-service"], @"audiences").Select(Scalar));
            Assert.Equal(
                new[] { @"identity-api", @"deportiva-api", @"socios-api" },
                Sequence(clients[@"g4-service"], @"audiences").Select(Scalar));
        }

        [Fact]
        public void ServicePermissionsBelongToTheirDeclaredAudience()
        {
            var contract = LoadContract();
            var audiences = LoadAudiences(contract);
            var servicePermissions = Map(contract, @"x-service-permissions");

            foreach (var entry in servicePermissions)
            {
                var permissions = Sequence(entry.Value).ToArray();
                Assert.NotEmpty(permissions);

                foreach (var permission in permissions)
                {
                    Assert.False(string.IsNullOrWhiteSpace(Scalar(permission, @"permission")));
                    Assert.True(audiences.ContainsKey(Scalar(permission, @"audience")));
                }
            }
        }

        [Fact]
        public void AudiencesAndScopesAreBijective()
        {
            var contract = LoadContract();
            var audiences = Sequence(contract, @"x-audiences")
                .Select(entry => (
                    Audience: Scalar(entry, @"audience"),
                    Scope: Scalar(entry, @"scope")))
                .ToArray();

            Assert.Equal(4, audiences.Length);
            Assert.Equal(4, audiences.Select(entry => entry.Audience).Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(4, audiences.Select(entry => entry.Scope).Distinct(StringComparer.Ordinal).Count());
        }

        [Fact]
        public void PermissionModelNeverDerivesPermissionsFromRoles()
        {
            var model = Map(LoadContract(), @"x-permission-model");

            Assert.Equal(@"false", Scalar(model, @"rolesGrantPermissions"));
            Assert.Equal(@"false", Scalar(model, @"rolePermissionsUsedForToken"));
            Assert.Equal(@"forbidden", Scalar(model, @"crossAudiencePermissions"));
            Assert.Equal(@"explicit-service-grant", Scalar(model, @"intergroupPermissionsSource"));
            Assert.Contains(@"explicit-user-assignment", Scalar(model, @"userPermissionsSource"), StringComparison.Ordinal);
        }

        [Fact]
        public async Task AllIntergroupClientsMatchContractConfigurationAndRuntimeRegistry()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var contract = LoadContract();
            var clients = LoadClients(contract)
                .Where(pair => !(Map(pair.Value).TryGetValue(@"intergroup", out var intergroup)
                    && Scalar(intergroup) == @"false"))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            Assert.Equal(5, clients.Count);

            var development = (
                Web: LoadConfiguredClients(@"appsettings.Development.json", @"WebClients"),
                Service: LoadConfiguredClients(@"appsettings.Development.json", @"ServiceClients"));
            var testing = (
                Web: LoadConfiguredClients(@"integrationclients.testing.json", @"WebClients"),
                Service: LoadConfiguredClients(@"integrationclients.testing.json", @"ServiceClients"));
            var expectedClientIds = clients.Keys.OrderBy(clientId => clientId, StringComparer.Ordinal).ToArray();
            Assert.Equal(
                expectedClientIds,
                development.Web.Keys.Concat(development.Service.Keys).OrderBy(clientId => clientId, StringComparer.Ordinal).ToArray());
            Assert.Equal(
                expectedClientIds,
                testing.Web.Keys.Concat(testing.Service.Keys).OrderBy(clientId => clientId, StringComparer.Ordinal).ToArray());

            var approvedWebScopes = new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [@"g2-web"] = [@"openid", @"profile", @"deportiva.api"],
                [@"g3-web"] = [@"openid", @"profile", @"identity.api", @"socios.api"],
                [@"g4-web"] = [@"openid", @"profile", @"identity.api", @"g4.api", @"deportiva.api", @"socios.api"],
            };

            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: new Dictionary<string, string?>
                {
                    [@"Identity:IntegrationClients:ServiceClients:0:ClientSecret"] = @"test-only-g3-registry-secret",
                    [@"Identity:IntegrationClients:ServiceClients:1:ClientSecret"] = @"test-only-g4-registry-secret",
                });
            using var scope = host.Services.CreateScope();
            var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

            foreach (var (clientId, client) in clients)
            {
                var contractType = Scalar(client, @"type");
                var contractScopes = Sequence(client, @"scopes").Select(Scalar).ToArray();
                var resourceScopes = contractScopes
                    .Where(scopeName => scopeName is not (@"openid" or @"profile" or @"email"))
                    .OrderBy(scopeName => scopeName, StringComparer.Ordinal)
                    .ToArray();

                var isWeb = string.Equals(contractType, @"public", StringComparison.Ordinal);
                if (isWeb)
                {
                    Assert.Equal(approvedWebScopes[clientId], contractScopes);
                    Assert.DoesNotContain(@"email", contractScopes);
                    Assert.DoesNotContain(@"offline_access", contractScopes);
                }

                var devConfig = (isWeb ? development.Web : development.Service)[clientId];
                var testConfig = (isWeb ? testing.Web : testing.Service)[clientId];
                Assert.Equal(resourceScopes, devConfig.Scopes.OrderBy(scopeName => scopeName, StringComparer.Ordinal).ToArray());
                Assert.Equal(resourceScopes, testConfig.Scopes.OrderBy(scopeName => scopeName, StringComparer.Ordinal).ToArray());

                if (isWeb)
                {
                    var redirectUri = Scalar(Assert.Single(Sequence(client, @"redirectUris")));
                    var postLogoutRedirectUri = Scalar(Assert.Single(Sequence(client, @"postLogoutRedirectUris")));
                    Assert.Equal(redirectUri, devConfig.RedirectUri);
                    Assert.Equal(postLogoutRedirectUri, devConfig.PostLogoutRedirectUri);
                    Assert.Equal(redirectUri, testConfig.RedirectUri);
                    Assert.Equal(postLogoutRedirectUri, testConfig.PostLogoutRedirectUri);
                }

                var application = await applications.FindByClientIdAsync(clientId, cancellationToken);
                Assert.NotNull(application);
                Assert.Equal(contractType, await applications.GetClientTypeAsync(application, cancellationToken));
                var permissions = await applications.GetPermissionsAsync(application, cancellationToken);
                var expectedScopePermissions = new List<string>();
                if (contractScopes.Contains(@"profile", StringComparer.Ordinal))
                {
                    expectedScopePermissions.Add(OpenIddictConstants.Permissions.Scopes.Profile);
                }

                if (contractScopes.Contains(@"email", StringComparer.Ordinal))
                {
                    expectedScopePermissions.Add(OpenIddictConstants.Permissions.Scopes.Email);
                }

                expectedScopePermissions.AddRange(
                    resourceScopes.Select(scopeName => OpenIddictConstants.Permissions.Prefixes.Scope + scopeName));
                Assert.Equal(
                    expectedScopePermissions.OrderBy(permission => permission, StringComparer.Ordinal).ToArray(),
                    permissions
                        .Where(permission => permission.StartsWith(OpenIddictConstants.Permissions.Prefixes.Scope, StringComparison.Ordinal))
                        .OrderBy(permission => permission, StringComparer.Ordinal)
                        .ToArray());

                if (isWeb)
                {
                    Assert.Contains(OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode, permissions);
                    Assert.DoesNotContain(OpenIddictConstants.Permissions.GrantTypes.ClientCredentials, permissions);
                    Assert.Equal(
                        Scalar(Assert.Single(Sequence(client, @"redirectUris"))),
                        Assert.Single(await applications.GetRedirectUrisAsync(application, cancellationToken)).ToString());
                    Assert.Equal(
                        Scalar(Assert.Single(Sequence(client, @"postLogoutRedirectUris"))),
                        Assert.Single(await applications.GetPostLogoutRedirectUrisAsync(application, cancellationToken)).ToString());
                }
                else
                {
                    Assert.Contains(OpenIddictConstants.Permissions.GrantTypes.ClientCredentials, permissions);
                    Assert.DoesNotContain(OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode, permissions);
                    Assert.Empty(await applications.GetRedirectUrisAsync(application, cancellationToken));
                    Assert.Empty(await applications.GetPostLogoutRedirectUrisAsync(application, cancellationToken));
                }
            }
        }

        [Fact]
        public void InternalFixtureIsNotAnIntergroupClient()
        {
            var clients = LoadClients();
            var fixture = clients[@"cli_mock_spa"];

            Assert.Equal(@"false", Scalar(fixture, @"intergroup"));
            Assert.Contains(@"Development", Scalar(fixture, @"environment"), StringComparison.Ordinal);
            Assert.Contains(@"Testing", Scalar(fixture, @"environment"), StringComparison.Ordinal);
            Assert.DoesNotContain(@"cli_mock_spa", WebClients.Concat(ServiceClients));
        }

        private static void AssertExactHttpsUri(string value, string clientId)
        {
            Assert.True(Uri.TryCreate(value, UriKind.Absolute, out var uri),
                $@"La URI de {clientId} no es absoluta: {value}.");
            Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
            Assert.False(string.IsNullOrEmpty(uri.AbsolutePath));
            Assert.Equal(@"/", uri.AbsolutePath[..1]);
            Assert.False(value.Contains('*', StringComparison.Ordinal));
            Assert.True(string.IsNullOrEmpty(uri.Query), $@"La URI de {clientId} no debe incluir query.");
            Assert.True(string.IsNullOrEmpty(uri.Fragment), $@"La URI de {clientId} no debe incluir fragment.");
        }

        private static IReadOnlyDictionary<string, ConfiguredClient> LoadConfiguredClients(
            string fileName,
            string sectionName)
        {
            var path = Path.Combine(AppContext.BaseDirectory, fileName);
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement
                .GetProperty(@"Identity")
                .GetProperty(@"IntegrationClients")
                .GetProperty(sectionName)
                .EnumerateArray()
                .ToDictionary(
                    element => element.GetProperty(@"ClientId").GetString()!,
                    element => new ConfiguredClient(
                        element.GetProperty(@"Scopes").EnumerateArray().Select(scope => scope.GetString()!).ToArray(),
                        element.TryGetProperty(@"RedirectUri", out var redirect) ? redirect.GetString() : null,
                        element.TryGetProperty(@"PostLogoutRedirectUri", out var postLogout) ? postLogout.GetString() : null),
                    StringComparer.Ordinal);
        }

        private static IReadOnlyDictionary<string, YamlNode> LoadClients(YamlNode? contract = null)
        {
            contract ??= LoadContract();
            return Sequence(contract, @"x-oauth-clients")
                .ToDictionary(client => Scalar(client, @"clientId"), client => client, StringComparer.Ordinal);
        }

        private static IReadOnlyDictionary<string, string> LoadAudiences(YamlNode? contract = null)
        {
            contract ??= LoadContract();
            return Sequence(contract, @"x-audiences")
                .ToDictionary(
                    entry => Scalar(entry, @"audience"),
                    entry => Scalar(entry, @"scope"),
                    StringComparer.Ordinal);
        }

        private static YamlMappingNode LoadContract()
        {
            var path = Path.Combine(AppContext.BaseDirectory, @"openapi.v2.yaml");
            using var reader = new StreamReader(path);
            var stream = new YamlStream();
            stream.Load(reader);

            return (YamlMappingNode)stream.Documents.Single().RootNode;
        }

        private static YamlNode Node(YamlNode node, params string[] keys)
        {
            var current = node;
            foreach (var key in keys)
            {
                current = Map(current)[key];
            }

            return current;
        }

        private static IReadOnlyDictionary<string, YamlNode> Map(YamlNode node, params string[] keys)
        {
            var target = (YamlMappingNode)Node(node, keys);
            return target.Children.ToDictionary(
                entry => Scalar(entry.Key),
                entry => entry.Value,
                StringComparer.Ordinal);
        }

        private static IReadOnlyList<YamlNode> Sequence(YamlNode node, params string[] keys)
        {
            return ((YamlSequenceNode)Node(node, keys)).Children.ToArray();
        }

        private static string Scalar(YamlNode node, params string[] keys)
        {
            return Scalar(Node(node, keys));
        }

        private static string Scalar(IReadOnlyDictionary<string, YamlNode> map, string key)
        {
            return Scalar(map[key]);
        }

        private static string Scalar(YamlNode node)
        {
            return ((YamlScalarNode)node).Value
                ?? throw new InvalidOperationException(@"El contrato contiene un escalar vacío.");
        }

        private sealed record ConfiguredClient(
            string[] Scopes,
            string? RedirectUri,
            string? PostLogoutRedirectUri);
    }
}
