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
        public void EachWebClientDeclaresItsOwnSingleModuleScopeAndAudience()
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

                Assert.Single(moduleScopes);
                Assert.True(audiences.TryGetValue(defaultAudience, out var audienceScope),
                    $@"La audiencia {defaultAudience} de {clientId} no está declarada en x-audiences.");
                Assert.Equal(audienceScope, Assert.Single(moduleScopes));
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
    }
}
