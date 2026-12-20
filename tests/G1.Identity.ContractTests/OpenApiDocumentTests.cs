using YamlDotNet.RepresentationModel;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Valida el contrato OpenAPI 3.1 vigente (2.0.0) y conserva la comprobación del histórico 1.0.0.
    /// </summary>
    public sealed class OpenApiDocumentTests
    {
        private static readonly string[] CurrentTags =
        {
            @"OIDC",
            @"Integration",
            @"Identity",
            @"Sessions",
            @"Catalog",
            @"Mock",
        };

        private static readonly string[] HistoricalTags =
        {
            @"OIDC",
            @"Identity",
            @"Sessions",
            @"Catalog",
            @"Mock",
        };

        private static readonly string[] HttpMethods =
        {
            @"get",
            @"post",
            @"put",
            @"delete",
            @"patch",
        };

        [Fact]
        public void CurrentV2ContractIsOpenApi31WithGovernanceMetadata()
        {
            var contract = LoadContract(@"openapi.v2.yaml");

            Assert.Equal(@"3.1.0", Scalar(contract, @"openapi"));
            Assert.Equal(@"2.0.0", Scalar(contract, @"info", @"version"));
            Assert.False(string.IsNullOrWhiteSpace(Scalar(contract, @"info", @"x-reviewed-at")));
            Assert.Equal(@"docs/g1/G1.md", Scalar(contract, @"info", @"x-agreement", @"document"));
            Assert.Equal(@"1.1", Scalar(contract, @"info", @"x-agreement", @"version"));
            Assert.Equal(@"v1", Scalar(contract, @"info", @"x-route-version"));
            Assert.Equal(@"contracts/MIGRATION-v2.md", Scalar(contract, @"info", @"x-breaking-changes"));
            var runtimeStatus = Map(contract, @"info", @"x-runtime-status");
            Assert.Equal(@"2.0.0", Scalar(runtimeStatus, @"contract-version"));
            Assert.Equal(@"2.0.0", Scalar(runtimeStatus, @"implemented-version"));
            Assert.True(runtimeStatus.ContainsKey(@"note"));
            Assert.False(string.IsNullOrWhiteSpace(Scalar(runtimeStatus, @"note")));
            Assert.Equal(30, Map(contract, @"components", @"schemas").Count);

            var tags = Sequence(contract, @"tags")
                .Select(tag => Scalar(tag, @"name"))
                .ToArray();
            Assert.Equal(CurrentTags, tags);

            var paths = Map(contract, @"paths");
            Assert.Equal(21, paths.Count);
            Assert.True(paths.ContainsKey(@"/api/v1/identity/users/{userId}/verification"));
            Assert.True(paths.ContainsKey(@"/api/v1/identity/me/delegations/{subjectUserId}"));
            Assert.True(paths.ContainsKey(@"/api/v1/identity/contacts/lookup"));
        }

        [Fact]
        public void HistoricalV1ContractIsPreservedAsOpenApi31()
        {
            var contract = LoadContract(@"openapi.v1.yaml");

            Assert.Equal(@"3.1.0", Scalar(contract, @"openapi"));
            Assert.Equal(@"1.0.0", Scalar(contract, @"info", @"version"));
            Assert.False(string.IsNullOrWhiteSpace(Scalar(contract, @"info", @"x-reviewed-at")));
            Assert.Contains(@"ADR-0002", Scalar(contract, @"info", @"x-persistence-exception"), StringComparison.Ordinal);
            Assert.Equal(23, Map(contract, @"components", @"schemas").Count);
            Assert.Equal(18, Map(contract, @"paths").Count);

            var tags = Sequence(contract, @"tags")
                .Select(tag => Scalar(tag, @"name"))
                .ToArray();
            Assert.Equal(HistoricalTags, tags);

            var schemes = Map(contract, @"components", @"securitySchemes");
            var cookie = Map(schemes[@"cookieAuth"]);
            Assert.Equal(@"__Host-g1.session", Scalar(cookie, @"name"));
            Assert.False(schemes.ContainsKey(@"ssoCookie"));
            Assert.False(schemes.ContainsKey(@"clientSecretBasic"));
        }

        [Fact]
        public void CurrentV2ContractDeclaresCookieBearerAndSsoSecuritySchemes()
        {
            var contract = LoadContract(@"openapi.v2.yaml");
            var schemes = Map(contract, @"components", @"securitySchemes");

            var cookie = Map(schemes[@"cookieAuth"]);
            Assert.Equal(@"apiKey", Scalar(cookie, @"type"));
            Assert.Equal(@"cookie", Scalar(cookie, @"in"));
            Assert.Equal(@"__Host-g1.api-session", Scalar(cookie, @"name"));

            var bearer = Map(schemes[@"bearerAuth"]);
            Assert.Equal(@"http", Scalar(bearer, @"type"));
            Assert.Equal(@"bearer", Scalar(bearer, @"scheme"));

            var sso = Map(schemes[@"ssoCookie"]);
            Assert.Equal(@"apiKey", Scalar(sso, @"type"));
            Assert.Equal(@"cookie", Scalar(sso, @"in"));
            Assert.Equal(@"__Host-g1.session", Scalar(sso, @"name"));

            Assert.True(schemes.ContainsKey(@"clientSecretBasic"));
        }

        [Fact]
        public void V2CookieAuthRepresentsDedicatedApiCookieAndDocumentsSsoSeparately()
        {
            var contract = LoadContract(@"openapi.v2.yaml");
            var schemes = Map(contract, @"components", @"securitySchemes");

            var cookie = Map(schemes[@"cookieAuth"]);
            var cookieDescription = Scalar(cookie, @"description");
            Assert.Contains(@"cookie de sesión dedicada", cookieDescription, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(@"ssoCookie", cookieDescription, StringComparison.Ordinal);

            var sso = Map(schemes[@"ssoCookie"]);
            Assert.Contains(@"SSO", Scalar(sso, @"description"), StringComparison.Ordinal);
        }

        [Fact]
        public void HistoricalV1OperationsRemainAvailableInCurrentV2Contract()
        {
            var historical = LoadContract(@"openapi.v1.yaml");
            var current = LoadContract(@"openapi.v2.yaml");
            var historicalOperations = GetOperationKeys(historical);
            var currentOperations = GetOperationKeys(current);

            Assert.Equal(19, historicalOperations.Count);
            Assert.Equal(23, currentOperations.Count);
            Assert.All(historicalOperations, operation => Assert.Contains(operation, currentOperations));
            Assert.Equal(
                new[]
                {
                    @"GET /api/v1/identity/me/delegations/{subjectUserId}",
                    @"GET /api/v1/identity/users/{userId}/verification",
                    @"POST /api/v1/identity/contacts/lookup",
                    @"POST /connect/userinfo",
                },
                currentOperations.Except(historicalOperations, StringComparer.Ordinal)
                    .OrderBy(operation => operation, StringComparer.Ordinal));
        }

        [Fact]
        public void CurrentUserInfoContractDocumentsOnlyClaimsExposedByRuntimeForBothVerbs()
        {
            var contract = LoadContract(@"openapi.v2.yaml");
            var paths = Map(contract, @"paths");
            var userInfo = Map(paths[@"/connect/userinfo"]);
            Assert.Equal([@"get", @"post"], userInfo.Keys.OrderBy(method => method, StringComparer.Ordinal).ToArray());
            var postRequestBody = Map(userInfo[@"post"], @"requestBody");
            Assert.Equal(@"true", Scalar(postRequestBody, @"required"));
            Assert.True(Map(postRequestBody, @"content").ContainsKey(@"application/x-www-form-urlencoded"));

            foreach (var method in new[] { @"get", @"post" })
            {
                var operation = Map(userInfo[method]);
                Assert.Contains(@"No devuelve roles", Scalar(operation, @"description"), StringComparison.OrdinalIgnoreCase);
                var responses = Map(operation, @"responses");
                var success = Map(responses, @"200");
                var content = Map(success, @"content");
                var jsonContent = Map(content, @"application/json");
                var schemaReference = Scalar(Map(jsonContent, @"schema"), @"$ref");
                Assert.Equal(@"#/components/schemas/UserInfoResponse", schemaReference);
                var schemas = Map(contract, @"components", @"schemas");
                Assert.False(Map(schemas[@"UserInfoResponse"]).ContainsKey(@"roles"));
                var examples = Map(jsonContent, @"examples");
                var example = Map(examples, @"default");
                Assert.False(Map(example, @"value").ContainsKey(@"roles"));
            }
        }

        [Theory]
        [InlineData(@"openapi.v1.yaml", 19)]
        [InlineData(@"openapi.v2.yaml", 23)]
        public void AllContractOperationsHaveSuccessAndErrorExamples(string fileName, int expectedOperations)
        {
            var contract = LoadContract(fileName);
            var paths = Map(contract, @"paths");
            var operations = paths
                .SelectMany(path => Map(path.Value)
                    .Where(entry => HttpMethods.Contains(entry.Key, StringComparer.OrdinalIgnoreCase))
                    .Select(entry => (
                        OperationId: Scalar(Map(entry.Value), @"operationId"),
                        Operation: entry.Value)))
                .ToList();

            Assert.Equal(expectedOperations, operations.Count);
            Assert.Equal(expectedOperations, operations.Select(operation => operation.OperationId).Distinct(StringComparer.Ordinal).Count());

            foreach (var operation in operations)
            {
                var responses = Map(operation.Operation, @"responses")
                    .ToDictionary(
                        entry => entry.Key,
                        entry => ResolveReference(contract, entry.Value),
                        StringComparer.Ordinal);

                var success = responses.Where(response => IsSuccessStatus(response.Key)).ToArray();
                var errors = responses.Where(response => !IsSuccessStatus(response.Key)).ToArray();

                Assert.NotEmpty(success);
                Assert.NotEmpty(errors);
                Assert.True(
                    success.Any(response => HasExample(response.Value)),
                    $@"La operación {operation.OperationId} no documenta un ejemplo de éxito.");
                Assert.True(
                    errors.Any(response => HasExample(response.Value)),
                    $@"La operación {operation.OperationId} no documenta un ejemplo de error.");
            }
        }

        [Theory]
        [InlineData(@"openapi.v1.yaml")]
        [InlineData(@"openapi.v2.yaml")]
        public void EmptySuccessResponsesUseTheAgreedExtension(string fileName)
        {
            var contract = LoadContract(fileName);
            var paths = Map(contract, @"paths");

            var emptyResponses = paths
                .SelectMany(path => Map(path.Value)
                    .Where(entry => HttpMethods.Contains(entry.Key, StringComparer.OrdinalIgnoreCase))
                    .SelectMany(entry => Map(entry.Value, @"responses")))
                .Select(response => (
                    response.Key,
                    Value: ResolveReference(contract, response.Value)))
                .Where(response => Map(response.Value).TryGetValue(@"description", out var description)
                    && Scalar(description).Contains(@"vacía", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            Assert.NotEmpty(emptyResponses);
            Assert.All(emptyResponses, response => Assert.True(
                Map(response.Value).ContainsKey(@"x-success-example"),
                $@"La respuesta {response.Key} sin cuerpo debe conservar x-success-example."));
        }

        private static HashSet<string> GetOperationKeys(YamlMappingNode contract)
        {
            return Map(contract, @"paths")
                .SelectMany(path => Map(path.Value)
                    .Where(method => HttpMethods.Contains(method.Key, StringComparer.OrdinalIgnoreCase))
                    .Select(method => $"{method.Key.ToUpperInvariant()} {path.Key}"))
                .ToHashSet(StringComparer.Ordinal);
        }

        private static YamlMappingNode LoadContract(string fileName)
        {
            var path = Path.Combine(AppContext.BaseDirectory, fileName);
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

        private static IReadOnlyDictionary<string, YamlNode> Map(
            IReadOnlyDictionary<string, YamlNode> map,
            string key)
        {
            return Map(map[key]);
        }

        private static IReadOnlyList<YamlNode> Sequence(YamlNode node, params string[] keys)
        {
            return ((YamlSequenceNode)Node(node, keys)).Children.ToArray();
        }

        private static string Scalar(IReadOnlyDictionary<string, YamlNode> map, string key)
        {
            return Scalar(map[key]);
        }

        private static string Scalar(YamlNode node, params string[] keys)
        {
            return ((YamlScalarNode)Node(node, keys)).Value
                ?? throw new InvalidOperationException(@"El contrato contiene un escalar vacío.");
        }

        private static YamlNode ResolveReference(YamlNode root, YamlNode node)
        {
            var map = Map(node);
            if (!map.TryGetValue(@"$ref", out var reference))
            {
                return node;
            }

            var segments = Scalar(reference).TrimStart('#', '/').Split('/');
            return segments.Aggregate(root, (current, segment) => Node(current, segment));
        }

        private static bool HasExample(YamlNode response)
        {
            var map = Map(response);
            if (map.ContainsKey(@"x-success-example") || map.ContainsKey(@"x-error-example"))
            {
                return true;
            }

            if (!map.TryGetValue(@"content", out var content))
            {
                return false;
            }

            return Map(content).Values.Any(media =>
            {
                var mediaMap = Map(media);
                return mediaMap.ContainsKey(@"example") || mediaMap.ContainsKey(@"examples");
            });
        }

        private static bool IsSuccessStatus(string statusCode)
        {
            return int.TryParse(statusCode, out var status) && status is >= 100 and < 400;
        }
    }
}
