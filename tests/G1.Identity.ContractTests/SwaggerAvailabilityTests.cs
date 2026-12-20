using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using G1.Identity.Mock;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.RepresentationModel;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba Swagger UI, el documento OpenAPI 2.0.0 publicado y su correspondencia
    /// con el contrato versionado y las rutas reales del host.
    /// </summary>
    public sealed class SwaggerAvailabilityTests
    {
        private static readonly string[] HttpMethods =
        {
            @"get",
            @"post",
            @"put",
            @"delete",
            @"patch",
        };

        [Theory]
        [InlineData(@"Development")]
        [InlineData(@"Testing")]
        public async Task DocumentationIsAvailableInDevelopmentAndTesting(string environment)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(environment, cancellationToken);

            using var root = await host.Client.GetAsync(@"/swagger", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, root.StatusCode);
            Assert.EndsWith(
                @"/swagger/index.html",
                root.RequestMessage?.RequestUri?.AbsolutePath ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);

            var html = await root.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains(@"swagger-ui", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(@"swagger-ui-bundle.js", html, StringComparison.Ordinal);
            Assert.Contains(@"index.js", html, StringComparison.Ordinal);

            using var configuration = await host.Client.GetAsync(@"/swagger/index.js", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, configuration.StatusCode);
            Assert.Contains(
                @"/openapi/v1.json",
                await configuration.Content.ReadAsStringAsync(cancellationToken),
                StringComparison.Ordinal);

            var policy = Assert.Single(root.Headers.GetValues(Constants.Headers.ContentSecurityPolicy));
            Assert.Contains(@"script-src 'self' 'unsafe-inline'", policy, StringComparison.Ordinal);
            Assert.Contains(@"style-src 'self' 'unsafe-inline'", policy, StringComparison.Ordinal);
            Assert.Contains(@"frame-ancestors 'none'", policy, StringComparison.Ordinal);
        }

        [Fact]
        public async Task SwaggerUiAssetsAreServedFromTheConfiguredRoute()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(@"Testing", cancellationToken);

            var assets = new[]
            {
                @"/swagger/swagger-ui.css",
                @"/swagger/swagger-ui-bundle.js",
                @"/swagger/swagger-ui-standalone-preset.js",
                @"/swagger/index.js",
                @"/swagger/index.css",
            };

            foreach (var asset in assets)
            {
                using var response = await host.Client.GetAsync(asset, cancellationToken);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.NotEmpty(await response.Content.ReadAsStringAsync(cancellationToken));
            }
        }

        [Fact]
        public async Task PublishedDocumentMatchesTheContractMetadataAndSupportsEtag()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(@"Testing", cancellationToken);

            using var response = await host.Client.GetAsync(@"/openapi/v1.json", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(@"application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(
                Constants.OpenApi.CacheControl,
                Assert.Single(response.Headers.GetValues(Constants.Headers.CacheControl)));

            var etag = Assert.Single(response.Headers.GetValues(Constants.Headers.ETag));
            Assert.StartsWith(@"""", etag, StringComparison.Ordinal);
            Assert.EndsWith(@"""", etag, StringComparison.Ordinal);

            var document = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))?.AsObject()
                ?? throw new InvalidOperationException(@"El documento publicado no es un objeto JSON.");

            Assert.Equal(@"3.1.0", document[@"openapi"]?.GetValue<string>());
            Assert.Equal(@"2.0.0", document[@"info"]?[@"version"]?.GetValue<string>());
            Assert.Equal(@"2.0.0", document[@"info"]?[@"x-runtime-status"]?[@"implemented-version"]?.GetValue<string>());
            Assert.NotNull(document[@"info"]?[@"x-reviewed-at"]);
            Assert.Equal(@"G1 Identity API 2.0.0", Constants.OpenApi.SwaggerTitle);
            Assert.Equal(6, document[@"tags"]?.AsArray().Count);
            Assert.Equal(21, document[@"paths"]?.AsObject().Count);
            Assert.Equal(23, ExtractJsonOperations(document).Count);
            Assert.Equal(30, document[@"components"]?[@"schemas"]?.AsObject().Count);
            Assert.Equal(
                @"__Host-g1.api-session",
                document[@"components"]?[@"securitySchemes"]?[@"cookieAuth"]?[@"name"]?.GetValue<string>());
            Assert.NotNull(document[@"paths"]?[@"/api/v1/identity/users/{userId}/verification"]);
            Assert.NotNull(document[@"paths"]?[@"/api/v1/identity/me/delegations/{subjectUserId}"]);
            Assert.NotNull(document[@"paths"]?[@"/api/v1/identity/contacts/lookup"]);

            using var conditional = new HttpRequestMessage(HttpMethod.Get, @"/openapi/v1.json");
            conditional.Headers.TryAddWithoutValidation(Constants.Headers.IfNoneMatch, etag);
            using var notModified = await host.Client.SendAsync(conditional, cancellationToken);

            Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
            Assert.Equal(etag, Assert.Single(notModified.Headers.GetValues(Constants.Headers.ETag)));
        }

        [Fact]
        public async Task PublishedDocumentMatchesVersionedV2ContractSemantics()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(@"Testing", cancellationToken);

            using var response = await host.Client.GetAsync(@"/openapi/v1.json", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var served = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))?.AsObject()
                ?? throw new InvalidOperationException(@"El documento publicado no es un objeto JSON.");
            var contract = LoadContract();

            Assert.Equal(Scalar(contract, @"openapi"), served[@"openapi"]?.GetValue<string>());
            Assert.Equal(Scalar(contract, @"info", @"version"), served[@"info"]?[@"version"]?.GetValue<string>());
            Assert.Equal(Scalar(contract, @"info", @"x-route-version"), served[@"info"]?[@"x-route-version"]?.GetValue<string>());
            Assert.Equal(
                Scalar(contract, @"info", @"x-runtime-status", @"implemented-version"),
                served[@"info"]?[@"x-runtime-status"]?[@"implemented-version"]?.GetValue<string>());
            Assert.Equal(
                Sequence(contract, @"tags").Select(tag => Scalar(tag, @"name")).ToArray(),
                served[@"tags"]?.AsArray().Select(tag => tag?[@"name"]?.GetValue<string>()).ToArray());
            Assert.Equal(
                ExtractYamlOperations(contract),
                ExtractJsonOperations(served));
            Assert.Equal(
                Map(contract, @"components", @"schemas").Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray(),
                served[@"components"]?[@"schemas"]?.AsObject().Select(entry => entry.Key)
                    .OrderBy(key => key, StringComparer.Ordinal).ToArray());
            Assert.Equal(
                ExtractYamlSecuritySchemes(contract),
                ExtractJsonSecuritySchemes(served));
            Assert.Equal(
                ExtractYamlClients(contract),
                ExtractJsonClients(served));
        }

        [Fact]
        public async Task AllPublishedOperationsAreReachableByHttp()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(@"Testing", cancellationToken);

            using var documentResponse = await host.Client.GetAsync(@"/openapi/v1.json", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, documentResponse.StatusCode);
            var document = JsonNode.Parse(await documentResponse.Content.ReadAsStringAsync(cancellationToken))?.AsObject()
                ?? throw new InvalidOperationException(@"El documento publicado no es un objeto JSON.");
            var operations = ExtractJsonOperations(document).Keys.ToArray();
            Assert.Equal(23, operations.Length);

            foreach (var operation in operations)
            {
                var separator = operation.IndexOf(' ', StringComparison.Ordinal);
                var method = operation[..separator];
                var path = operation[(separator + 1)..]
                    .Replace(@"{userId}", @"usr_member_active", StringComparison.Ordinal)
                    .Replace(@"{sessionId}", @"ses_contract_probe", StringComparison.Ordinal)
                    .Replace(@"{subjectUserId}", @"usr_player_minor", StringComparison.Ordinal);
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (operation is @"POST /connect/userinfo")
                {
                    request.Content = new FormUrlEncodedContent(new Dictionary<string, string>());
                }
                else if (method is @"POST" or @"PUT" or @"PATCH")
                {
                    request.Content = new StringContent(@"{}", Encoding.UTF8, @"application/json");
                }

                using var response = await host.Client.SendAsync(request, cancellationToken);
                Assert.True(
                    response.StatusCode is not HttpStatusCode.NotFound and not HttpStatusCode.MethodNotAllowed,
                    $@"La operación documentada {operation} no está enrutada: HTTP {(int)response.StatusCode}.");
            }
        }

        [Fact]
        public async Task DocumentationIsNotPublishedInOtherEnvironments()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(@"Production", cancellationToken);

            foreach (var path in new[] { @"/swagger", @"/swagger/index.html", @"/openapi/v1.json" })
            {
                using var response = await host.Client.GetAsync(path, cancellationToken);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }

        private static Dictionary<string, string> ExtractJsonOperations(JsonObject document)
        {
            var operations = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pathEntry in document[@"paths"]?.AsObject() ?? new JsonObject())
            {
                foreach (var methodEntry in pathEntry.Value?.AsObject() ?? new JsonObject())
                {
                    if (!HttpMethods.Contains(methodEntry.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var operationId = methodEntry.Value?[@"operationId"]?.GetValue<string>()
                        ?? throw new InvalidOperationException($@"La operación {methodEntry.Key} {pathEntry.Key} no declara operationId.");
                    operations[$"{methodEntry.Key.ToUpperInvariant()} {pathEntry.Key}"] = operationId;
                }
            }

            return operations.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        }

        private static Dictionary<string, string> ExtractYamlOperations(YamlMappingNode contract)
        {
            var operations = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pathEntry in Map(contract, @"paths"))
            {
                var path = Scalar(pathEntry.Key);
                foreach (var methodEntry in Map(pathEntry.Value))
                {
                    var method = Scalar(methodEntry.Key);
                    if (!HttpMethods.Contains(method, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var operationId = Scalar(methodEntry.Value, @"operationId");
                    operations[$"{method.ToUpperInvariant()} {path}"] = operationId;
                }
            }

            return operations.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        }

        private static Dictionary<string, string> ExtractJsonSecuritySchemes(JsonObject document)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var scheme in document[@"components"]?[@"securitySchemes"]?.AsObject() ?? new JsonObject())
            {
                result[scheme.Key] = string.Join(
                    '|',
                    new[]
                    {
                        scheme.Value?[@"type"]?.GetValue<string>() ?? string.Empty,
                        scheme.Value?[@"in"]?.GetValue<string>() ?? string.Empty,
                        scheme.Value?[@"name"]?.GetValue<string>() ?? string.Empty,
                        scheme.Value?[@"scheme"]?.GetValue<string>() ?? string.Empty,
                    });
            }

            return result.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        }

        private static Dictionary<string, string> ExtractYamlSecuritySchemes(YamlMappingNode contract)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var scheme in Map(contract, @"components", @"securitySchemes"))
            {
                var map = Map(scheme.Value);
                string Optional(string key) => map.TryGetValue(key, out var value) ? Scalar(value) : string.Empty;
                result[Scalar(scheme.Key)] = string.Join(
                    '|',
                    Optional(@"type"),
                    Optional(@"in"),
                    Optional(@"name"),
                    Optional(@"scheme"));
            }

            return result.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        }

        private static Dictionary<string, string> ExtractJsonClients(JsonObject document)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var client in document[@"x-oauth-clients"]?.AsArray() ?? new JsonArray())
            {
                var clientId = client?[@"clientId"]?.GetValue<string>()
                    ?? throw new InvalidOperationException(@"Un cliente del contrato no declara clientId.");
                var scopes = client?[@"scopes"]?.AsArray()
                    .Select(scope => scope?.GetValue<string>() ?? string.Empty)
                    .ToArray()
                    ?? [];
                result[clientId] = $"{client?[@"type"]?.GetValue<string>()}|{string.Join(',', scopes)}";
            }

            return result.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        }

        private static Dictionary<string, string> ExtractYamlClients(YamlMappingNode contract)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var client in Sequence(contract, @"x-oauth-clients"))
            {
                var map = Map(client);
                var clientId = Scalar(map[@"clientId"]);
                var scopes = map.TryGetValue(@"scopes", out var scopeNode)
                    ? ((YamlSequenceNode)scopeNode).Children.Select(Scalar).ToArray()
                    : [];
                result[clientId] = $"{Scalar(map[@"type"])}|{string.Join(',', scopes)}";
            }

            return result.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        }

        private static YamlMappingNode LoadContract()
        {
            var path = Path.Combine(AppContext.BaseDirectory, @"openapi.v2.yaml");
            using var reader = new StreamReader(path);
            var stream = new YamlStream();
            stream.Load(reader);
            return (YamlMappingNode)stream.Documents.Single().RootNode;
        }

        private static IReadOnlyDictionary<string, YamlNode> Map(YamlNode node)
        {
            return ((YamlMappingNode)node).Children.ToDictionary(
                entry => Scalar(entry.Key),
                entry => entry.Value,
                StringComparer.Ordinal);
        }

        private static IReadOnlyDictionary<string, YamlNode> Map(YamlNode node, params string[] keys)
        {
            var current = node;
            foreach (var key in keys)
            {
                current = Map(current)[key];
            }

            return Map(current);
        }

        private static IReadOnlyList<YamlNode> Sequence(YamlNode node, params string[] keys)
        {
            var current = node;
            foreach (var key in keys)
            {
                current = Map(current)[key];
            }

            return ((YamlSequenceNode)current).Children.ToArray();
        }

        private static string Scalar(YamlNode node)
        {
            return ((YamlScalarNode)node).Value
                ?? throw new InvalidOperationException(@"El contrato contiene un escalar vacío.");
        }

        private static string Scalar(YamlNode node, params string[] keys)
        {
            var current = node;
            foreach (var key in keys)
            {
                current = Map(current)[key];
            }

            return Scalar(current);
        }

        private static async Task<TestHost> CreateHostAsync(string environment, CancellationToken cancellationToken)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = [],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = environment,
            });

            builder.Configuration.AddJsonFile(
                Path.Combine(AppContext.BaseDirectory, @"appsettings.mock.json"),
                optional: false);
            builder.WebHost.UseUrls(@"http://127.0.0.1:0");
            builder.Configure().ConfigureIdentityHost();

            var app = builder.Build();
            await app.UseMiddlewaresAsync(cancellationToken);
            app.UseRegisterEndpointDefinitions();
            app.MapIdentityEndpoints();
            app.MapMockPersonaEndpoints();
            await app.StartAsync(cancellationToken);

            return new TestHost(app, new HttpClient { BaseAddress = new Uri(app.Urls.Single()) }, cancellationToken);
        }

        private sealed class TestHost : IAsyncDisposable
        {
            private readonly WebApplication _app;
            private readonly CancellationToken _cancellationToken;

            internal TestHost(WebApplication app, HttpClient client, CancellationToken cancellationToken)
            {
                _app = app;
                _cancellationToken = cancellationToken;
                Client = client;
            }

            internal HttpClient Client { get; }

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                await _app.StopAsync(_cancellationToken);
                await _app.DisposeAsync();
            }
        }
    }
}
