using System.Net;
using System.Text.Json;
using G1.Identity.Mock.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ForwardedHeadersConfiguration = G1.Identity.Mock.Settings.ForwardedHeadersConfiguration;
using ForwardedHeadersSettings = G1.Identity.Mock.Settings.ForwardedHeadersOptions;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Verifica la confianza explícita y el procesamiento seguro de cabeceras reenviadas.
    /// </summary>
    public sealed class ForwardedHeadersTests
    {
        private const string PublicHost = "identity.example.test";
        private const string TrustedProxy = "127.0.0.1";
        private const string UntrustedProxy = "192.0.2.10";

        [Fact]
        public void DefaultConfigurationDisablesForwardingAndClearsFrameworkTrust()
        {
            using var provider = CreateOptionsProvider();

            var settings = provider.GetRequiredService<IOptions<ForwardedHeadersSettings>>().Value;
            Assert.False(settings.Enabled);
            Assert.Empty(settings.KnownProxies);
            Assert.Empty(settings.KnownNetworks);
            Assert.Equal(1, settings.ForwardLimit);
            Assert.Empty(settings.AllowedHosts);

            var framework = provider
                .GetRequiredService<IOptions<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>>()
                .Value;
            Assert.Equal(ForwardedHeaders.None, framework.ForwardedHeaders);
            Assert.Empty(framework.KnownProxies);
            Assert.Empty(framework.KnownIPNetworks);
            Assert.Empty(framework.AllowedHosts);
        }

        [Fact]
        public void ExplicitTrustIsMappedToAspNetCoreForwardedHeadersOptions()
        {
            using var provider = CreateOptionsProvider(new Dictionary<string, string?>
            {
                [@"ForwardedHeaders:Enabled"] = @"true",
                [@"ForwardedHeaders:KnownProxies:0"] = UntrustedProxy,
                [@"ForwardedHeaders:KnownNetworks:0"] = @"127.0.0.0/8",
                [@"ForwardedHeaders:AllowedHosts:0"] = PublicHost,
                [@"ForwardedHeaders:ForwardLimit"] = @"3",
            });

            var framework = provider
                .GetRequiredService<IOptions<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>>()
                .Value;

            Assert.Equal(
                ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost,
                framework.ForwardedHeaders);
            Assert.Equal(3, framework.ForwardLimit);
            Assert.False(framework.RequireHeaderSymmetry);
            Assert.Contains(IPAddress.Parse(UntrustedProxy), framework.KnownProxies);
            var network = Assert.Single(framework.KnownIPNetworks);
            Assert.True(network.Contains(IPAddress.Loopback));
            Assert.False(network.Contains(IPAddress.Parse(UntrustedProxy)));
            Assert.Equal([PublicHost], framework.AllowedHosts);
        }

        [Fact]
        public void WithoutAllowedHostsOnlyForwardedProtoIsProcessed()
        {
            using var provider = CreateOptionsProvider(new Dictionary<string, string?>
            {
                [@"ForwardedHeaders:Enabled"] = @"true",
                [@"ForwardedHeaders:KnownProxies:0"] = TrustedProxy,
            });

            var framework = provider
                .GetRequiredService<IOptions<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>>()
                .Value;

            Assert.Equal(ForwardedHeaders.XForwardedProto, framework.ForwardedHeaders);
            Assert.Empty(framework.AllowedHosts);
        }

        [Fact]
        public void MappingEnabledWithoutTrustedProxyFailsInsteadOfTrustingEveryOrigin()
        {
            var settings = new ForwardedHeadersSettings { Enabled = true };
            var framework = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions();

            Assert.Throws<InvalidOperationException>(
                () => ForwardedHeadersConfiguration.Apply(framework, settings));
            Assert.Equal(ForwardedHeaders.None, framework.ForwardedHeaders);
            Assert.Empty(framework.KnownProxies);
            Assert.Empty(framework.KnownIPNetworks);
        }

        [Fact]
        public void EnabledWithoutTrustedProxyFailsValidation()
        {
            using var provider = CreateOptionsProvider(new Dictionary<string, string?>
            {
                [@"ForwardedHeaders:Enabled"] = @"true",
            });

            var options = provider.GetRequiredService<IOptions<ForwardedHeadersSettings>>();
            Assert.Throws<OptionsValidationException>(() => _ = options.Value);
        }

        [Fact]
        public async Task EnabledWithoutTrustedProxyFailsBeforeStartingTheHost()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var builder = CreateHostBuilder(new Dictionary<string, string?>
            {
                [@"ForwardedHeaders:Enabled"] = @"true",
            });
            builder.Configure().ConfigureIdentityHost().AddIdentityHostAuthentication();
            var app = builder.Build();

            try
            {
                await Assert.ThrowsAsync<OptionsValidationException>(
                    () => app.UseMiddlewaresAsync(cancellationToken));
            }
            finally
            {
                await app.DisposeAsync();
            }
        }

        [Theory]
        [InlineData(@"ForwardedHeaders:KnownProxies:0", @"proxies.example.test")]
        [InlineData(@"ForwardedHeaders:KnownProxies:0", @"127.0.0.1 ")]
        [InlineData(@"ForwardedHeaders:KnownNetworks:0", @"127.0.0.1")]
        [InlineData(@"ForwardedHeaders:KnownNetworks:0", @"127.0.0.0/33")]
        [InlineData(@"ForwardedHeaders:KnownNetworks:0", @"0.0.0.0/0")]
        [InlineData(@"ForwardedHeaders:KnownNetworks:0", @"::/0")]
        [InlineData(@"ForwardedHeaders:AllowedHosts:0", @"*")]
        [InlineData(@"ForwardedHeaders:AllowedHosts:0", @"*.example.test")]
        [InlineData(@"ForwardedHeaders:AllowedHosts:0", @"https://identity.example.test")]
        [InlineData(@"ForwardedHeaders:AllowedHosts:0", @"identity.example.test:443")]
        [InlineData(@"ForwardedHeaders:ForwardLimit", @"0")]
        [InlineData(@"ForwardedHeaders:ForwardLimit", @"11")]
        public void InvalidForwardedHeadersConfigurationFailsValidation(string key, string value)
        {
            var overrides = new Dictionary<string, string?>
            {
                [@"ForwardedHeaders:Enabled"] = @"true",
                [@"ForwardedHeaders:KnownProxies:0"] = TrustedProxy,
            };
            overrides[key] = value;

            using var provider = CreateOptionsProvider(overrides);
            var options = provider.GetRequiredService<IOptions<ForwardedHeadersSettings>>();
            Assert.Throws<OptionsValidationException>(() => _ = options.Value);
        }

        [Fact]
        public async Task TrustedProxyAppliesForwardedProtoAndAllowedHost()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(
                TrustedProxyConfiguration(includeAllowedHost: true),
                cancellationToken);

            var request = CreateRequest(
                @"/__test/request",
                (@"X-Forwarded-Proto", @"https"),
                (@"X-Forwarded-Host", PublicHost));
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var requestInfo = await ReadRequestInfoAsync(response, cancellationToken);
            Assert.Equal(@"https", requestInfo.Scheme);
            Assert.Equal(PublicHost, requestInfo.Host);
        }

        [Fact]
        public async Task TrustedNetworkCanApplyForwardedProto()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(
                new Dictionary<string, string?>
                {
                    [@"ForwardedHeaders:Enabled"] = @"true",
                    [@"ForwardedHeaders:KnownNetworks:0"] = @"127.0.0.0/8",
                },
                cancellationToken);

            var request = CreateRequest(
                @"/__test/request",
                (@"X-Forwarded-Proto", @"https"));
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var requestInfo = await ReadRequestInfoAsync(response, cancellationToken);
            Assert.Equal(@"https", requestInfo.Scheme);
            Assert.Equal(host.Client.BaseAddress!.Authority, requestInfo.Host);
        }

        [Fact]
        public async Task UntrustedOriginForwardedHeadersAreIgnored()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(
                new Dictionary<string, string?>
                {
                    [@"ForwardedHeaders:Enabled"] = @"true",
                    [@"ForwardedHeaders:KnownProxies:0"] = UntrustedProxy,
                    [@"ForwardedHeaders:AllowedHosts:0"] = PublicHost,
                },
                cancellationToken);

            var request = CreateRequest(
                @"/__test/request",
                (@"X-Forwarded-Proto", @"https"),
                (@"X-Forwarded-Host", PublicHost));
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var requestInfo = await ReadRequestInfoAsync(response, cancellationToken);
            Assert.Equal(@"http", requestInfo.Scheme);
            Assert.Equal(host.Client.BaseAddress!.Authority, requestInfo.Host);
            Assert.Equal(@"https", requestInfo.ForwardedProto);
            Assert.Equal(PublicHost, requestInfo.ForwardedHost);
            Assert.Equal(string.Empty, requestInfo.OriginalProto);
            Assert.Equal(string.Empty, requestInfo.OriginalHost);
        }

        [Fact]
        public async Task UntrustedForwardedHostIsIgnoredEvenFromTrustedProxy()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(
                TrustedProxyConfiguration(includeAllowedHost: true),
                cancellationToken);

            var request = CreateRequest(
                @"/__test/request",
                (@"X-Forwarded-Proto", @"https"),
                (@"X-Forwarded-Host", @"attacker.example.test"));
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var requestInfo = await ReadRequestInfoAsync(response, cancellationToken);
            Assert.Equal(@"https", requestInfo.Scheme);
            Assert.Equal(host.Client.BaseAddress!.Authority, requestInfo.Host);
        }

        [Fact]
        public async Task ForwardedHostIsIgnoredWhenNoAllowedHostsAreConfigured()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(
                new Dictionary<string, string?>
                {
                    [@"ForwardedHeaders:Enabled"] = @"true",
                    [@"ForwardedHeaders:KnownProxies:0"] = TrustedProxy,
                },
                cancellationToken);

            var request = CreateRequest(
                @"/__test/request",
                (@"X-Forwarded-Proto", @"https"),
                (@"X-Forwarded-Host", PublicHost));
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var requestInfo = await ReadRequestInfoAsync(response, cancellationToken);
            Assert.Equal(@"https", requestInfo.Scheme);
            Assert.Equal(host.Client.BaseAddress!.Authority, requestInfo.Host);
        }

        [Fact]
        public async Task ForwardLimitProcessesOnlyTheConfiguredNumberOfProxyEntries()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(
                new Dictionary<string, string?>
                {
                    [@"ForwardedHeaders:Enabled"] = @"true",
                    [@"ForwardedHeaders:KnownProxies:0"] = TrustedProxy,
                    [@"ForwardedHeaders:ForwardLimit"] = @"1",
                },
                cancellationToken);

            using var first = await host.Client.SendAsync(
                CreateRequest(@"/__test/request", (@"X-Forwarded-Proto", @"https, http")),
                cancellationToken);
            var firstInfo = await ReadRequestInfoAsync(first, cancellationToken);
            Assert.Equal(@"http", firstInfo.Scheme);

            using var second = await host.Client.SendAsync(
                CreateRequest(@"/__test/request", (@"X-Forwarded-Proto", @"http, https")),
                cancellationToken);
            var secondInfo = await ReadRequestInfoAsync(second, cancellationToken);
            Assert.Equal(@"https", secondInfo.Scheme);
        }

        [Fact]
        public async Task DiscoveryUsesForwardedHttpsOriginAndKeepsTheConfiguredIssuer()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var configuration = TrustedProxyConfiguration(includeAllowedHost: true);
            configuration[@"Identity:Authority"] = $@"https://{PublicHost}";
            await using var host = await CreateHostAsync(configuration, cancellationToken);

            using var discoveryRequest = CreateRequest(
                @"/.well-known/openid-configuration",
                (@"X-Forwarded-Proto", @"https"),
                (@"X-Forwarded-Host", PublicHost));
            using var discovery = await host.Client.SendAsync(discoveryRequest, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                discovery,
                @"/.well-known/openid-configuration",
                @"get",
                HttpStatusCode.OK,
                cancellationToken);

            var discoveryJson = await discovery.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(discoveryJson);
            var root = document.RootElement;

            Assert.Equal($@"https://{PublicHost}/", root.GetProperty(@"issuer").GetString());
            Assert.Equal(
                $@"https://{PublicHost}/.well-known/jwks.json",
                root.GetProperty(@"jwks_uri").GetString());

            var endpoints = root.EnumerateObject()
                .Where(property => property.Value.ValueKind == JsonValueKind.String
                    && (property.Name == @"jwks_uri"
                        || property.Name.EndsWith(@"_endpoint", StringComparison.Ordinal)))
                .ToArray();
            Assert.NotEmpty(endpoints);
            foreach (var endpoint in endpoints)
            {
                var value = endpoint.Value.GetString();
                Assert.True(
                    Uri.TryCreate(value, UriKind.Absolute, out var uri),
                    $"{endpoint.Name} no es una URL absoluta: {value}");
                Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
                Assert.Equal(PublicHost, uri.Host);
                Assert.True(uri.IsDefaultPort, $"{endpoint.Name} conserva un puerto interno: {value}");
            }

            Assert.DoesNotContain(@"localhost", discoveryJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"127.0.0.1", discoveryJson, StringComparison.Ordinal);
            Assert.DoesNotContain(host.Client.BaseAddress!.Authority, discoveryJson, StringComparison.Ordinal);
            Assert.Contains("\"authorization_code\"", discoveryJson, StringComparison.Ordinal);
            Assert.Contains("\"S256\"", discoveryJson, StringComparison.Ordinal);
            Assert.DoesNotContain("\"implicit\"", discoveryJson, StringComparison.Ordinal);
            Assert.DoesNotContain("\"password\"", discoveryJson, StringComparison.Ordinal);

            using var jwksRequest = CreateRequest(
                @"/.well-known/jwks.json",
                (@"X-Forwarded-Proto", @"https"),
                (@"X-Forwarded-Host", PublicHost));
            using var jwks = await host.Client.SendAsync(jwksRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                jwks,
                @"/.well-known/jwks.json",
                @"get",
                HttpStatusCode.OK,
                cancellationToken);

            using var jwksDocument = JsonDocument.Parse(
                await jwks.Content.ReadAsStringAsync(cancellationToken));
            Assert.Contains(
                jwksDocument.RootElement.GetProperty(@"keys").EnumerateArray(),
                key => string.Equals(key.GetProperty(@"kty").GetString(), @"RSA", StringComparison.Ordinal));
        }

        [Fact]
        public async Task ConfiguredIssuerIsNotAlteredByUntrustedForwardedHost()
        {
            const string authority = @"https://issuer.example.test";
            var cancellationToken = TestContext.Current.CancellationToken;
            var configuration = TrustedProxyConfiguration(includeAllowedHost: true);
            configuration[@"Identity:Authority"] = authority;
            await using var host = await CreateHostAsync(configuration, cancellationToken);

            using var request = CreateRequest(
                @"/.well-known/openid-configuration",
                (@"X-Forwarded-Proto", @"https"),
                (@"X-Forwarded-Host", @"attacker.example.test"));
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(json);
            Assert.Equal(@"https://issuer.example.test/", document.RootElement.GetProperty(@"issuer").GetString());
            Assert.DoesNotContain(@"attacker.example.test", json, StringComparison.Ordinal);
            Assert.Equal(
                $@"https://{host.Client.BaseAddress!.Authority}/.well-known/jwks.json",
                document.RootElement.GetProperty(@"jwks_uri").GetString());
        }

        [Fact]
        public async Task FrameworkForwardedHeadersSwitchCannotEnableUntrustedProcessing()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(
                new Dictionary<string, string?>
                {
                    [@"ForwardedHeaders_Enabled"] = @"true",
                },
                cancellationToken);

            var request = CreateRequest(
                @"/__test/request",
                (@"X-Forwarded-Proto", @"https"),
                (@"X-Forwarded-Host", PublicHost));
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var requestInfo = await ReadRequestInfoAsync(response, cancellationToken);
            Assert.Equal(@"http", requestInfo.Scheme);
            Assert.Equal(host.Client.BaseAddress!.Authority, requestInfo.Host);
        }

        private static Dictionary<string, string?> TrustedProxyConfiguration(bool includeAllowedHost)
        {
            var configuration = new Dictionary<string, string?>
            {
                [@"ForwardedHeaders:Enabled"] = @"true",
                [@"ForwardedHeaders:KnownProxies:0"] = TrustedProxy,
            };

            if (includeAllowedHost)
            {
                configuration[@"ForwardedHeaders:AllowedHosts:0"] = PublicHost;
            }

            return configuration;
        }

        private static HttpRequestMessage CreateRequest(
            string path,
            params (string Name, string Value)[] headers)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            foreach (var (name, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }

            return request;
        }

        private static async Task<RequestInfo> ReadRequestInfoAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            using var document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;
            return new RequestInfo(
                root.GetProperty(@"scheme").GetString()!,
                root.GetProperty(@"host").GetString()!,
                root.GetProperty(@"forwardedProto").GetString()!,
                root.GetProperty(@"forwardedHost").GetString()!,
                root.GetProperty(@"originalProto").GetString()!,
                root.GetProperty(@"originalHost").GetString()!);
        }

        private static ServiceProvider CreateOptionsProvider(
            IDictionary<string, string?>? overrides = null)
        {
            var builder = CreateBuilder(overrides);
            builder.Configure();
            return builder.Services.BuildServiceProvider();
        }

        private static async Task<ForwardingHost> CreateHostAsync(
            IDictionary<string, string?>? overrides,
            CancellationToken cancellationToken)
        {
            var builder = CreateHostBuilder(overrides);
            builder.Configure().ConfigureIdentityHost().AddIdentityHostAuthentication();

            var app = builder.Build();
            await app.UseMiddlewaresAsync(cancellationToken);
            app.UseRegisterEndpointDefinitions();
            app.MapGet(
                @"/__test/request",
                (HttpContext context) => TypedResults.Json(new
                {
                    scheme = context.Request.Scheme,
                    host = context.Request.Host.Value,
                    forwardedProto = context.Request.Headers[@"X-Forwarded-Proto"].ToString(),
                    forwardedHost = context.Request.Headers[@"X-Forwarded-Host"].ToString(),
                    originalProto = context.Request.Headers[@"X-Original-Proto"].ToString(),
                    originalHost = context.Request.Headers[@"X-Original-Host"].ToString(),
                }));
            await app.StartAsync(cancellationToken);

            return new ForwardingHost(
                app,
                new HttpClient { BaseAddress = new Uri(app.Urls.Single()) },
                cancellationToken);
        }

        private static WebApplicationBuilder CreateBuilder(IDictionary<string, string?>? overrides)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = [],
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = @"Production",
            });

            builder.Configuration.AddJsonFile(
                Path.Combine(AppContext.BaseDirectory, @"appsettings.mock.json"),
                optional: false);

            if (overrides is not null)
            {
                builder.Configuration.AddInMemoryCollection(overrides);
            }

            return builder;
        }

        private static WebApplicationBuilder CreateHostBuilder(IDictionary<string, string?>? overrides)
        {
            var builder = CreateBuilder(overrides);
            builder.WebHost.UseUrls(@"http://127.0.0.1:0");
            return builder;
        }

        private sealed record RequestInfo(
            string Scheme,
            string Host,
            string ForwardedProto,
            string ForwardedHost,
            string OriginalProto,
            string OriginalHost);

        private sealed class ForwardingHost : IAsyncDisposable
        {
            private readonly WebApplication _app;
            private readonly CancellationToken _cancellationToken;

            internal ForwardingHost(
                WebApplication app,
                HttpClient client,
                CancellationToken cancellationToken)
            {
                _app = app;
                Client = client;
                _cancellationToken = cancellationToken;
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
