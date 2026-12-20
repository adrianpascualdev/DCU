using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using G1.Identity.Mock;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenIddict.Abstractions;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba la infraestructura DEV1 del selector: contexto opaco, validación con OpenIddict,
    /// antiforgery, CSP, archivos estáticos y restricción de entorno.
    /// </summary>
    public sealed class SelectorInfrastructureTests
    {
        private const string ClientId = @"selector-client";
        private const string RegisteredRedirectUri = @"https://localhost:3000/callback";
        private const string InvalidRequestTitle = @"Solicitud no válida";
        private const string InvalidRequestHeading = @"No se pudo continuar con el acceso";
        private const string InvalidRequestMessage =
            @"La solicitud no es válida o ha caducado. Cierra esta página y vuelve a iniciar el acceso desde la aplicación que lo solicitó.";
        private const string ForbiddenTitle = @"Acceso no permitido";
        private const string ForbiddenHeading = @"No se pudo seleccionar la persona";
        private const string ForbiddenMessage =
            @"La persona seleccionada no está disponible. Cierra esta página y vuelve a elegir una persona desde la aplicación que inició el acceso.";
        private const string UnavailableTitle = @"Servicio no disponible";
        private const string UnavailableHeading = @"El selector no está disponible temporalmente";
        private const string UnavailableMessage =
            @"Vuelve a intentarlo en unos minutos. Si el problema continúa, contacta con soporte.";
        private static readonly string RequestUriPrefix = Constants.Selector.RequestUriPrefix;

        [Fact]
        public async Task RequestUriIdentifierRejectsManipulation()
        {
            var valid = RequestUriPrefix + "Abc123_-";
            Assert.True(AuthorizationContextBinder.TryGetIdentifier(valid, out var identifier));
            Assert.Equal(@"Abc123_-", identifier);

            foreach (var invalid in new[]
                     {
                         string.Empty,
                         @"https://example.com/authorize?x=1",
                         RequestUriPrefix,
                         RequestUriPrefix + new string('a', Constants.Selector.MaximumIdentifierLength + 1),
                         RequestUriPrefix + "abc/../admin",
                         RequestUriPrefix + "abc?client_id=other",
                         RequestUriPrefix + "abc#fragment",
                         "URN:IETF:PARAMS:OAUTH:REQUEST_URI:abc",
                     })
            {
                Assert.False(
                    AuthorizationContextBinder.TryGetIdentifier(invalid, out _),
                    $"La referencia {invalid} no debería aceptarse");
            }
        }

        [Fact]
        public async Task BindingIsTiedToBrowserExpiresAndIsSingleUse()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            var binder = new AuthorizationContextBinder(time);
            var requestUri = RequestUriPrefix + @"flow-one";

            var initiator = new DefaultHttpContext();
            Assert.True(await binder.BindContextAsync(
                initiator,
                new OpenIddictRequest { RequestUri = requestUri, ClientId = ClientId },
                cancellationToken));

            var flowCookie = GetCookieHeader(initiator.Response.Headers.SetCookie.ToString());
            var browser = CreateContextWithCookies(flowCookie);
            Assert.True(AuthorizationContextBinder.TryGetIdentifier(requestUri, out var flowIdentifier));
            var otherBrowser = CreateContextWithCookies(
                $"{Constants.Selector.BuildFlowCookieName(flowIdentifier)}=tampered");

            Assert.True(await binder.MatchesAsync(browser, requestUri, ClientId, cancellationToken));
            Assert.False(await binder.MatchesAsync(otherBrowser, requestUri, ClientId, cancellationToken));
            Assert.False(await binder.MatchesAsync(browser, RequestUriPrefix + @"flow-two", ClientId, cancellationToken));
            Assert.False(await binder.MatchesAsync(browser, requestUri, @"another-client", cancellationToken));

            Assert.True(await binder.TryConsumeAsync(browser, requestUri, ClientId, cancellationToken));
            Assert.False(await binder.TryConsumeAsync(browser, requestUri, ClientId, cancellationToken));
            Assert.False(await binder.MatchesAsync(browser, requestUri, ClientId, cancellationToken));

            var expiringUri = RequestUriPrefix + @"flow-expiring";
            var expiringInitiator = new DefaultHttpContext();
            Assert.True(await binder.BindContextAsync(
                expiringInitiator,
                new OpenIddictRequest { RequestUri = expiringUri, ClientId = ClientId },
                cancellationToken));
            time.Advance(Constants.Selector.BindingLifetime + TimeSpan.FromSeconds(1));
            Assert.False(await binder.MatchesAsync(
                CreateContextWithCookies(GetCookieHeader(expiringInitiator.Response.Headers.SetCookie.ToString())),
                expiringUri,
                ClientId,
                cancellationToken));
        }

        [Fact]
        public async Task MultipleAuthorizationsFromSameBrowserRemainIndependent()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var first = await TokenFixture.CreateAsync(host.App.Services, time, cancellationToken);
            var applicationId = await first.Tokens.GetApplicationIdAsync(first.Token, cancellationToken);
            var second = await TokenFixture.CreateTokenAsync(first.Tokens, applicationId!, time, cancellationToken);
            var firstUri = RequestUriPrefix + first.ReferenceId;
            var secondUri = RequestUriPrefix + second.ReferenceId;

            var firstCookie = await host.BindAsync(firstUri, cancellationToken);
            var secondCookie = await host.BindAsync(secondUri, cancellationToken);
            var browserCookies = MergeCookies(firstCookie, new[] { secondCookie });

            var antiforgeryTokens = new Dictionary<string, string>();
            foreach (var uri in new[] { firstUri, secondUri })
            {
                using var get = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"{Constants.Paths.Selector}?clientId={ClientId}&requestUri={Uri.EscapeDataString(uri)}");
                get.Headers.Add(@"Cookie", browserCookies);
                using var rendered = await host.Client.SendAsync(get, cancellationToken);

                Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);
                var html = await rendered.Content.ReadAsStringAsync(cancellationToken);
                var antiforgery = Regex.Match(html, $"{Constants.Selector.AntiforgeryAttribute}=\"([^\"]+)\"");
                Assert.True(antiforgery.Success);
                antiforgeryTokens[uri] = antiforgery.Groups[1].Value;
                if (rendered.Headers.TryGetValues(@"Set-Cookie", out var newCookies))
                {
                    browserCookies = MergeCookies(browserCookies, newCookies);
                }
            }

            foreach (var uri in new[] { firstUri, secondUri })
            {
                using var post = new HttpRequestMessage(HttpMethod.Post, Constants.Paths.Selector)
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        [@"requestUri"] = uri,
                        [@"clientId"] = ClientId,
                        [@"personaKey"] = @"persona-activa",
                    }),
                };
                post.Headers.Add(@"Cookie", browserCookies);
                post.Headers.Add(Constants.Headers.AntiforgeryToken, antiforgeryTokens[uri]);
                using var selected = await host.Client.SendAsync(post, cancellationToken);

                Assert.Equal(HttpStatusCode.SeeOther, selected.StatusCode);
            }
        }

        [Fact]
        public async Task ValidatorUsesOpenIddictTokenStoreAndFailsClosed()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var fixture = await TokenFixture.CreateAsync(time, cancellationToken);

            var requestUri = RequestUriPrefix + fixture.ReferenceId;
            Assert.True(await fixture.Validator.IsValidAsync(requestUri, ClientId, cancellationToken));
            Assert.False(await fixture.Validator.IsValidAsync(
                RequestUriPrefix + fixture.TokenId,
                ClientId,
                cancellationToken));
            Assert.False(await fixture.Validator.IsValidAsync(requestUri, @"other-client", cancellationToken));
            Assert.False(await fixture.Validator.IsValidAsync(
                RequestUriPrefix + @"unknown-token",
                ClientId,
                cancellationToken));
            Assert.False(await fixture.Validator.IsValidAsync(@"not-a-request-uri", ClientId, cancellationToken));

            Assert.True(await fixture.Tokens.TryRedeemAsync(fixture.Token, cancellationToken));
            Assert.False(await fixture.Validator.IsValidAsync(requestUri, ClientId, cancellationToken));

            var descriptor = new OpenIddictTokenDescriptor();
            await fixture.Tokens.PopulateAsync(descriptor, fixture.Token, cancellationToken);
            descriptor.Status = OpenIddictConstants.Statuses.Valid;
            descriptor.ExpirationDate = time.GetUtcNow().AddMinutes(-1);
            await fixture.Tokens.UpdateAsync(fixture.Token, descriptor, cancellationToken);
            Assert.False(await fixture.Validator.IsValidAsync(requestUri, ClientId, cancellationToken));
        }

        [Fact]
        public async Task ValidatorFailsClosedWhenOpenIddictIsNotRegistered()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<TimeProvider>(TimeProvider.System);
            services.AddScoped<IAuthorizationContextValidator, AuthorizationContextValidator>();
            await using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            var validator = scope.ServiceProvider.GetRequiredService<IAuthorizationContextValidator>();
            Assert.False(await validator.IsValidAsync(RequestUriPrefix + @"anything", ClientId, cancellationToken));
        }

        [Theory]
        [InlineData(@"Development")]
        [InlineData(@"Testing")]
        public async Task SelectorRendersBoundContextWithHardenedHeaders(string environment)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(environment, time, cancellationToken);
            var fixture = await TokenFixture.CreateAsync(host.App.Services, time, cancellationToken);
            var requestUri = RequestUriPrefix + fixture.ReferenceId;
            var flowCookie = await host.BindAsync(requestUri, cancellationToken);

            using var get = new HttpRequestMessage(
                HttpMethod.Get,
                $"{Constants.Paths.Selector}?clientId={ClientId}&requestUri={Uri.EscapeDataString(requestUri)}");
            get.Headers.Add(@"Cookie", flowCookie);
            using var rendered = await host.Client.SendAsync(get, cancellationToken);

            Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);
            Assert.Equal(
                Constants.SecurityHeaders.SelectorContentSecurityPolicy,
                Assert.Single(rendered.Headers.GetValues(Constants.Headers.ContentSecurityPolicy)));
            Assert.DoesNotContain(@"unsafe-inline", rendered.Headers.GetValues(Constants.Headers.ContentSecurityPolicy));
            Assert.Contains(
                Constants.Headers.NoStore,
                Assert.Single(rendered.Headers.GetValues(Constants.Headers.CacheControl)),
                StringComparison.Ordinal);

            var html = await rendered.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains($"{Constants.Selector.RequestUriAttribute}=\"{WebUtility.HtmlEncode(requestUri)}\"", html);
            Assert.Contains($"{Constants.Selector.ClientIdAttribute}=\"{ClientId}\"", html);
            var antiforgery = Regex.Match(
                html,
                $"{Constants.Selector.AntiforgeryAttribute}=\"([^\"]+)\"");
            Assert.True(antiforgery.Success);
            Assert.False(string.IsNullOrWhiteSpace(antiforgery.Groups[1].Value));
            Assert.Contains($@"src=""{Constants.Paths.SelectorAssets}/assets/", html);

            var cookies = MergeCookies(flowCookie, rendered.Headers.GetValues(@"Set-Cookie"));
            using var post = new HttpRequestMessage(HttpMethod.Post, Constants.Paths.Selector)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    [@"requestUri"] = requestUri,
                    [@"clientId"] = ClientId,
                    [@"personaKey"] = @"persona-activa",
                }),
            };
            post.Headers.Add(@"Cookie", cookies);
            post.Headers.Add(Constants.Headers.AntiforgeryToken, antiforgery.Groups[1].Value);
            using var selected = await host.Client.SendAsync(post, cancellationToken);

            Assert.Equal(HttpStatusCode.SeeOther, selected.StatusCode);
            var location = Assert.Single(selected.Headers.GetValues(@"Location"));
            Assert.StartsWith(Constants.Paths.Authorize, location, StringComparison.Ordinal);
            Assert.Contains($@"client_id={ClientId}", location, StringComparison.Ordinal);
            Assert.Contains($@"request_uri={Uri.EscapeDataString(requestUri)}", location, StringComparison.Ordinal);

            // El mismo contexto no puede utilizarse dos veces, aunque se reenvíe el antiforgery válido.
            using var replay = new HttpRequestMessage(HttpMethod.Post, Constants.Paths.Selector)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    [@"requestUri"] = requestUri,
                    [@"clientId"] = ClientId,
                    [@"personaKey"] = @"persona-activa",
                }),
            };
            replay.Headers.Add(@"Cookie", cookies);
            replay.Headers.Add(Constants.Headers.AntiforgeryToken, antiforgery.Groups[1].Value);
            using var replayed = await host.Client.SendAsync(replay, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, replayed.StatusCode);
        }

        [Fact]
        public async Task SelectorRejectsInvalidContextAndReturnUrl()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var fixture = await TokenFixture.CreateAsync(host.App.Services, time, cancellationToken);
            var requestUri = RequestUriPrefix + fixture.ReferenceId;

            // Sin vinculación con el navegador: la sola referencia opaca no basta.
            using var unbound = new HttpRequestMessage(
                HttpMethod.Get,
                $"{Constants.Paths.Selector}?clientId={ClientId}&requestUri={Uri.EscapeDataString(requestUri)}");
            using var unboundResponse = await host.Client.SendAsync(unbound, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, unboundResponse.StatusCode);

            var flowCookie = await host.BindAsync(requestUri, cancellationToken);
            using var get = new HttpRequestMessage(
                HttpMethod.Get,
                $"{Constants.Paths.Selector}?clientId={ClientId}&requestUri={Uri.EscapeDataString(requestUri)}&returnUrl=/admin");
            get.Headers.Add(@"Cookie", flowCookie);
            using var rendered = await host.Client.SendAsync(get, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);

            var html = await rendered.Content.ReadAsStringAsync(cancellationToken);
            var antiforgery = Regex.Match(
                html,
                $"{Constants.Selector.AntiforgeryAttribute}=\"([^\"]+)\"");
            Assert.True(antiforgery.Success);

            using var post = new HttpRequestMessage(HttpMethod.Post, Constants.Paths.Selector)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    [@"requestUri"] = requestUri,
                    [@"clientId"] = ClientId,
                    [@"personaKey"] = @"persona-activa",
                    [@"returnUrl"] = @"https://evil.example/phishing",
                }),
            };
            post.Headers.Add(@"Cookie", MergeCookies(flowCookie, rendered.Headers.GetValues(@"Set-Cookie")));
            post.Headers.Add(Constants.Headers.AntiforgeryToken, antiforgery.Groups[1].Value);
            using var rejected = await host.Client.SendAsync(post, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

            // El contexto rechazado sigue intacto: un POST legítimo posterior debe funcionar.
            using var retry = new HttpRequestMessage(HttpMethod.Post, Constants.Paths.Selector)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    [@"requestUri"] = requestUri,
                    [@"clientId"] = ClientId,
                    [@"personaKey"] = @"persona-activa",
                }),
            };
            retry.Headers.Add(@"Cookie", MergeCookies(flowCookie, rendered.Headers.GetValues(@"Set-Cookie")));
            retry.Headers.Add(Constants.Headers.AntiforgeryToken, antiforgery.Groups[1].Value);
            using var accepted = await host.Client.SendAsync(retry, cancellationToken);
            Assert.Equal(HttpStatusCode.SeeOther, accepted.StatusCode);
        }

        [Fact]
        public async Task SelectorFailsClosedWhenPersonaValidatorIsMissing()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(
                @"Testing",
                time,
                cancellationToken,
                registerPersonaValidator: false);
            var fixture = await TokenFixture.CreateAsync(host.App.Services, time, cancellationToken);
            var requestUri = RequestUriPrefix + fixture.ReferenceId;
            var flowCookie = await host.BindAsync(requestUri, cancellationToken);

            using var get = new HttpRequestMessage(
                HttpMethod.Get,
                $"{Constants.Paths.Selector}?clientId={ClientId}&requestUri={Uri.EscapeDataString(requestUri)}");
            get.Headers.Add(@"Cookie", flowCookie);
            using var rendered = await host.Client.SendAsync(get, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);

            var html = await rendered.Content.ReadAsStringAsync(cancellationToken);
            var antiforgery = Regex.Match(html, $"{Constants.Selector.AntiforgeryAttribute}=\"([^\"]+)\"");
            Assert.True(antiforgery.Success);

            using var post = new HttpRequestMessage(HttpMethod.Post, Constants.Paths.Selector)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    [@"requestUri"] = requestUri,
                    [@"clientId"] = ClientId,
                    [@"personaKey"] = @"persona-activa",
                }),
            };
            post.Headers.Add(@"Cookie", MergeCookies(flowCookie, rendered.Headers.GetValues(@"Set-Cookie")));
            post.Headers.Add(Constants.Headers.AntiforgeryToken, antiforgery.Groups[1].Value);
            using var response = await host.Client.SendAsync(post, cancellationToken);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.False(
                response.Headers.TryGetValues(@"Set-Cookie", out var cookies)
                && cookies.Any(cookie => cookie.Contains(@"__Host-g1.session", StringComparison.Ordinal)));
        }

        [Fact]
        public async Task SelectorRejectsPostWithoutAntiforgeryToken()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var fixture = await TokenFixture.CreateAsync(host.App.Services, time, cancellationToken);
            var requestUri = RequestUriPrefix + fixture.ReferenceId;
            var flowCookie = await host.BindAsync(requestUri, cancellationToken);

            using var post = new HttpRequestMessage(HttpMethod.Post, Constants.Paths.Selector)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    [@"requestUri"] = requestUri,
                    [@"clientId"] = ClientId,
                    [@"personaKey"] = @"persona-activa",
                }),
            };
            post.Headers.Add(@"Cookie", flowCookie);
            using var response = await host.Client.SendAsync(post, cancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task SelectorCookieUsesDistinctServerGeneratedBrowserIdsPerBrowser()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var fixture = await TokenFixture.CreateAsync(host.App.Services, time, cancellationToken);

            var first = await CompleteSelectionAsync(host, fixture, @"persona-activa", cancellationToken);
            var second = await CompleteSelectionAsync(host, fixture, @"persona-activa", cancellationToken, first.Cookies);
            var otherBrowser = await CompleteSelectionAsync(host, fixture, @"persona-activa", cancellationToken);
            var changedUser = await CompleteSelectionAsync(host, fixture, @"persona-alternativa", cancellationToken, first.Cookies);

            var firstId = await host.GetBrowserIdAsync(first.Cookies, cancellationToken);
            var secondId = await host.GetBrowserIdAsync(second.Cookies, cancellationToken);
            var otherBrowserId = await host.GetBrowserIdAsync(otherBrowser.Cookies, cancellationToken);
            var changedUserId = await host.GetBrowserIdAsync(changedUser.Cookies, cancellationToken);

            Assert.Matches(@"^[A-Za-z0-9_-]{43}$", firstId);
            Assert.Equal(firstId, secondId);
            Assert.NotEqual(firstId, otherBrowserId);
            Assert.NotEqual(firstId, changedUserId);
            Assert.Null(await host.GetBrowserIdClaimAsync(first.Cookies, cancellationToken));
            Assert.DoesNotContain(firstId, first.ResponseBody, StringComparison.Ordinal);
        }

        [Fact]
        public async Task SelectorErrorsReturnAccessibleHtmlWithoutInternalDetails()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var fixture = await TokenFixture.CreateAsync(host.App.Services, time, cancellationToken);
            var requestUri = RequestUriPrefix + fixture.ReferenceId;

            using var unbound = new HttpRequestMessage(
                HttpMethod.Get,
                $"{Constants.Paths.Selector}?clientId={ClientId}&requestUri={Uri.EscapeDataString(requestUri)}");
            using var invalidContext = await host.Client.SendAsync(unbound, cancellationToken);
            await AssertAccessibleError(
                invalidContext,
                HttpStatusCode.BadRequest,
                InvalidRequestTitle,
                InvalidRequestHeading,
                InvalidRequestMessage);

            var flowCookie = await host.BindAsync(requestUri, cancellationToken);
            using var rendered = await RenderSelectorAsync(host, requestUri, flowCookie, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);
            var html = await rendered.Content.ReadAsStringAsync(cancellationToken);
            var antiforgery = Regex.Match(html, $"{Constants.Selector.AntiforgeryAttribute}=\"([^\"]+)\"");
            Assert.True(antiforgery.Success);
            var cookies = MergeCookies(flowCookie, rendered.Headers.GetValues(@"Set-Cookie"));

            using var noToken = CreateSelectionPost(requestUri, @"persona-activa");
            noToken.Headers.Add(@"Cookie", cookies);
            using var antiforgeryError = await host.Client.SendAsync(noToken, cancellationToken);
            await AssertAccessibleError(
                antiforgeryError,
                HttpStatusCode.BadRequest,
                InvalidRequestTitle,
                InvalidRequestHeading,
                InvalidRequestMessage);

            using var unsafeReturn = CreateSelectionPost(requestUri, @"persona-activa");
            unsafeReturn.Headers.Add(@"Cookie", cookies);
            unsafeReturn.Headers.Add(Constants.Headers.AntiforgeryToken, antiforgery.Groups[1].Value);
            unsafeReturn.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [@"requestUri"] = requestUri,
                [@"clientId"] = ClientId,
                [@"personaKey"] = @"persona-activa",
                [@"returnUrl"] = @"https://evil.example/phishing",
            });
            using var returnUrlError = await host.Client.SendAsync(unsafeReturn, cancellationToken);
            await AssertAccessibleError(
                returnUrlError,
                HttpStatusCode.BadRequest,
                InvalidRequestTitle,
                InvalidRequestHeading,
                InvalidRequestMessage);

            var forbiddenApplicationId = await fixture.Tokens.GetApplicationIdAsync(fixture.Token, cancellationToken);
            var forbiddenToken = await TokenFixture.CreateTokenAsync(
                fixture.Tokens,
                forbiddenApplicationId!,
                time,
                cancellationToken);
            var forbiddenUri = RequestUriPrefix + forbiddenToken.ReferenceId;
            var forbiddenFlow = await host.BindAsync(forbiddenUri, cancellationToken);
            using var forbiddenRender = await RenderSelectorAsync(host, forbiddenUri, forbiddenFlow, cancellationToken);
            var forbiddenHtml = await forbiddenRender.Content.ReadAsStringAsync(cancellationToken);
            var forbiddenAntiforgery = Regex.Match(
                forbiddenHtml,
                $"{Constants.Selector.AntiforgeryAttribute}=\"([^\"]+)\"");
            Assert.True(forbiddenAntiforgery.Success);

            using var forbiddenPost = CreateSelectionPost(forbiddenUri, @"persona-inexistente");
            forbiddenPost.Headers.Add(
                @"Cookie",
                MergeCookies(forbiddenFlow, forbiddenRender.Headers.GetValues(@"Set-Cookie")));
            forbiddenPost.Headers.Add(
                Constants.Headers.AntiforgeryToken,
                forbiddenAntiforgery.Groups[1].Value);
            using var forbiddenError = await host.Client.SendAsync(forbiddenPost, cancellationToken);
            await AssertAccessibleError(
                forbiddenError,
                HttpStatusCode.Forbidden,
                ForbiddenTitle,
                ForbiddenHeading,
                ForbiddenMessage);

            await using var unavailableHost = await SelectorHost.CreateAsync(
                @"Testing",
                time,
                cancellationToken,
                registerPersonaValidator: false);
            var unavailableFixture = await TokenFixture.CreateAsync(
                unavailableHost.App.Services,
                time,
                cancellationToken);
            var unavailableUri = RequestUriPrefix + unavailableFixture.ReferenceId;
            var unavailableFlow = await unavailableHost.BindAsync(unavailableUri, cancellationToken);
            using var unavailableRender = await RenderSelectorAsync(
                unavailableHost,
                unavailableUri,
                unavailableFlow,
                cancellationToken);
            var unavailableHtml = await unavailableRender.Content.ReadAsStringAsync(cancellationToken);
            var unavailableAntiforgery = Regex.Match(
                unavailableHtml,
                $"{Constants.Selector.AntiforgeryAttribute}=\"([^\"]+)\"");
            Assert.True(unavailableAntiforgery.Success);

            using var unavailablePost = CreateSelectionPost(unavailableUri, @"persona-activa");
            unavailablePost.Headers.Add(
                @"Cookie",
                MergeCookies(unavailableFlow, unavailableRender.Headers.GetValues(@"Set-Cookie")));
            unavailablePost.Headers.Add(
                Constants.Headers.AntiforgeryToken,
                unavailableAntiforgery.Groups[1].Value);
            using var unavailableError = await unavailableHost.Client.SendAsync(unavailablePost, cancellationToken);
            await AssertAccessibleError(
                unavailableError,
                HttpStatusCode.ServiceUnavailable,
                UnavailableTitle,
                UnavailableHeading,
                UnavailableMessage);
        }

        [Fact]
        public async Task SelectorCspAddsOnlyValidatedCrossOriginRedirect()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var fixture = await TokenFixture.CreateAsync(
                host.App.Services,
                time,
                cancellationToken,
                registeredRedirectUri: RegisteredRedirectUri);
            var requestUri = RequestUriPrefix + fixture.ReferenceId;
            var flowCookie = await host.BindAsync(requestUri, cancellationToken, RegisteredRedirectUri);

            var applicationId = await fixture.Tokens.GetApplicationIdAsync(fixture.Token, cancellationToken);
            var application = await fixture.Applications.FindByIdAsync(applicationId!, cancellationToken);
            Assert.True(await fixture.Applications.ValidateRedirectUriAsync(
                application!,
                RegisteredRedirectUri,
                cancellationToken));

            using var rendered = await RenderSelectorAsync(host, requestUri, flowCookie, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);
            Assert.Equal(
                Constants.SecurityHeaders.BuildSelectorContentSecurityPolicy(@"https://localhost:3000"),
                Assert.Single(rendered.Headers.GetValues(Constants.Headers.ContentSecurityPolicy)));
            Assert.DoesNotContain(
                @"unsafe-inline",
                Assert.Single(rendered.Headers.GetValues(Constants.Headers.ContentSecurityPolicy)),
                StringComparison.Ordinal);
        }

        [Fact]
        public async Task SelectorCspRemainsStrictForSameOriginRedirect()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var selectorOrigin = host.Client.BaseAddress!.GetLeftPart(UriPartial.Authority);
            var fixture = await TokenFixture.CreateAsync(
                host.App.Services,
                time,
                cancellationToken,
                registeredRedirectUri: selectorOrigin + @"/callback");
            var requestUri = RequestUriPrefix + fixture.ReferenceId;
            var flowCookie = await host.BindAsync(requestUri, cancellationToken, selectorOrigin + @"/callback");

            using var rendered = await RenderSelectorAsync(host, requestUri, flowCookie, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);
            Assert.Equal(
                Constants.SecurityHeaders.SelectorContentSecurityPolicy,
                Assert.Single(rendered.Headers.GetValues(Constants.Headers.ContentSecurityPolicy)));
        }

        [Fact]
        public async Task SelectorCspRemainsStrictForUnregisteredRedirectOrigin()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var fixture = await TokenFixture.CreateAsync(
                host.App.Services,
                time,
                cancellationToken,
                registeredRedirectUri: RegisteredRedirectUri,
                claimedRedirectUri: @"https://evil.example/callback");
            var requestUri = RequestUriPrefix + fixture.ReferenceId;
            var flowCookie = await host.BindAsync(
                requestUri,
                cancellationToken,
                @"https://evil.example/callback");

            using var rendered = await RenderSelectorAsync(host, requestUri, flowCookie, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);
            Assert.Equal(
                Constants.SecurityHeaders.SelectorContentSecurityPolicy,
                Assert.Single(rendered.Headers.GetValues(Constants.Headers.ContentSecurityPolicy)));
        }

        [Theory]
        [InlineData(@"missing")]
        [InlineData(@"invalid")]
        public async Task SelectorCspRemainsStrictWhenFormCannotBeRendered(string indexState)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var fixture = await TokenFixture.CreateAsync(
                host.App.Services,
                time,
                cancellationToken,
                registeredRedirectUri: RegisteredRedirectUri);
            var requestUri = RequestUriPrefix + fixture.ReferenceId;
            var flowCookie = await host.BindAsync(requestUri, cancellationToken, RegisteredRedirectUri);

            // Aunque el contexto esté vinculado a un redirect_uri cruzado válido, un 503 no
            // debe heredar la excepción de form-action porque no se ha renderizado el formulario.
            var indexPath = host.SelectorIndexPath;
            if (string.Equals(indexState, @"missing", StringComparison.Ordinal))
            {
                File.Delete(indexPath);
            }
            else
            {
                await File.WriteAllTextAsync(
                    indexPath,
                    @"<!doctype html><html><head><title>Selector</title></head><body><div id=""other""></div></body></html>",
                    cancellationToken);
            }

            using var response = await RenderSelectorAsync(host, requestUri, flowCookie, cancellationToken);
            await AssertAccessibleError(
                response,
                HttpStatusCode.ServiceUnavailable,
                UnavailableTitle,
                UnavailableHeading,
                UnavailableMessage);
        }

        [Fact]
        public async Task SelectorAssetsAreIsolatedBetweenConcurrentHosts()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var firstHost = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            await using var secondHost = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);

            File.Delete(firstHost.SelectorIndexPath);

            var firstFixture = await TokenFixture.CreateAsync(firstHost.App.Services, time, cancellationToken);
            var firstRequestUri = RequestUriPrefix + firstFixture.ReferenceId;
            var firstCookie = await firstHost.BindAsync(firstRequestUri, cancellationToken);
            using var firstResponse = await RenderSelectorAsync(firstHost, firstRequestUri, firstCookie, cancellationToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, firstResponse.StatusCode);

            var secondFixture = await TokenFixture.CreateAsync(secondHost.App.Services, time, cancellationToken);
            var secondRequestUri = RequestUriPrefix + secondFixture.ReferenceId;
            var secondCookie = await secondHost.BindAsync(secondRequestUri, cancellationToken);
            using var secondResponse = await RenderSelectorAsync(secondHost, secondRequestUri, secondCookie, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
            Assert.Contains(
                Constants.Selector.AntiforgeryAttribute,
                await secondResponse.Content.ReadAsStringAsync(cancellationToken),
                StringComparison.Ordinal);
        }

        [Fact]
        public async Task SelectorAndAssetsAreNotPublishedInProduction()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Production", time, cancellationToken);
            var assetPath = SelectorTestAssets.GetJavaScriptAssetPath();

            foreach (var path in new[]
                     {
                          Constants.Paths.Selector,
                          $"{Constants.Paths.Selector}?clientId=x&requestUri=y",
                          $"{Constants.Paths.SelectorAssets}/{assetPath}",
                     })
            {
                using var response = await host.Client.GetAsync(path, cancellationToken);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }

        [Fact]
        public async Task SelectorAssetsAreServedOnlyInNonProduction()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await SelectorHost.CreateAsync(@"Testing", time, cancellationToken);
            var assetPath = SelectorTestAssets.GetJavaScriptAssetPath();
            Assert.True(File.Exists(Path.Combine(host.SelectorRootPath, assetPath)));

            using var response = await host.Client.GetAsync(
                $"{Constants.Paths.SelectorAssets}/{assetPath}",
                cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(
                Constants.SecurityHeaders.SelectorContentSecurityPolicy,
                Assert.Single(response.Headers.GetValues(Constants.Headers.ContentSecurityPolicy)));
        }

        private static string CreateRequestTokenPayload(string redirectUri)
        {
            var header = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(@"{""alg"":""none""}"));
            var claims = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [OpenIddictConstants.Claims.Private.Issuer] = @"https://localhost:7180/",
                [OpenIddictConstants.Claims.Private.RequestTokenType] = @"cached_authorization_request",
                [OpenIddictConstants.Claims.Private.RequestParameters] = new Dictionary<string, string>
                {
                    [OpenIddictConstants.Parameters.ClientId] = ClientId,
                    [OpenIddictConstants.Parameters.RedirectUri] = redirectUri,
                },
            });
            return string.Concat(
                header,
                ".",
                WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(claims)),
                ".");
        }

        private static HttpRequestMessage CreateSelectionPost(string requestUri, string personaKey) =>
            new(HttpMethod.Post, Constants.Paths.Selector)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    [@"requestUri"] = requestUri,
                    [@"clientId"] = ClientId,
                    [@"personaKey"] = personaKey,
                }),
            };

        private static async Task<HttpResponseMessage> RenderSelectorAsync(
            SelectorHost host,
            string requestUri,
            string cookies,
            CancellationToken cancellationToken)
        {
            using var get = new HttpRequestMessage(
                HttpMethod.Get,
                $"{Constants.Paths.Selector}?clientId={ClientId}&requestUri={Uri.EscapeDataString(requestUri)}");
            get.Headers.Add(@"Cookie", cookies);
            return await host.Client.SendAsync(get, cancellationToken);
        }

        private static async Task<(string Cookies, string RequestUri, string ResponseBody)> CompleteSelectionAsync(
            SelectorHost host,
            TokenFixture fixture,
            string personaKey,
            CancellationToken cancellationToken,
            string? cookies = null)
        {
            var token = await fixture.CreateTokenAsync(cancellationToken);
            var requestUri = RequestUriPrefix + token.ReferenceId;
            var flowCookie = await host.BindAsync(requestUri, cancellationToken);
            var browserCookies = string.IsNullOrWhiteSpace(cookies)
                ? flowCookie
                : MergeCookies(cookies, new[] { flowCookie });
            using var rendered = await RenderSelectorAsync(host, requestUri, browserCookies, cancellationToken);
            var html = await rendered.Content.ReadAsStringAsync(cancellationToken);
            var antiforgery = Regex.Match(html, $"{Constants.Selector.AntiforgeryAttribute}=\"([^\"]+)\"");
            Assert.True(antiforgery.Success);
            if (rendered.Headers.TryGetValues(@"Set-Cookie", out var renderedCookies))
            {
                browserCookies = MergeCookies(browserCookies, renderedCookies);
            }
            using var post = CreateSelectionPost(requestUri, personaKey);
            post.Headers.Add(@"Cookie", browserCookies);
            post.Headers.Add(Constants.Headers.AntiforgeryToken, antiforgery.Groups[1].Value);
            using var selected = await host.Client.SendAsync(post, cancellationToken);
            Assert.Equal(HttpStatusCode.SeeOther, selected.StatusCode);
            var selectedCookies = selected.Headers.TryGetValues(@"Set-Cookie", out var setCookies)
                ? MergeCookies(browserCookies, setCookies)
                : browserCookies;
            return (
                selectedCookies,
                requestUri,
                await selected.Content.ReadAsStringAsync(cancellationToken));
        }

        private static async Task AssertAccessibleError(
            HttpResponseMessage response,
            HttpStatusCode statusCode,
            string title,
            string heading,
            string message)
        {
            Assert.Equal(statusCode, response.StatusCode);
            Assert.Equal(
                Constants.ContentTypes.Html,
                response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(
                Constants.SecurityHeaders.SelectorContentSecurityPolicy,
                Assert.Single(response.Headers.GetValues(Constants.Headers.ContentSecurityPolicy)));
            Assert.Contains(
                Constants.Headers.NoStore,
                Assert.Single(response.Headers.GetValues(Constants.Headers.CacheControl)),
                StringComparison.Ordinal);

            var html = WebUtility.HtmlDecode(
                await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.Contains(@"<html lang=""es"">", html, StringComparison.Ordinal);
            Assert.Contains($"<title>{title}</title>", html, StringComparison.Ordinal);
            Assert.Contains($"<main><h1>{heading}</h1><p>{message}</p></main>", html, StringComparison.Ordinal);
            Assert.DoesNotContain(@"requestUri", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"request_uri", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"clientId", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"persona-", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"exception", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"__Host-g1.flow", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"https://evil.example", html, StringComparison.OrdinalIgnoreCase);
        }

        private static DefaultHttpContext CreateContextWithCookies(string cookies)
        {
            var context = new DefaultHttpContext();
            context.Request.Headers.Cookie = cookies;
            return context;
        }

        private static string GetCookieHeader(string setCookieHeader)
        {
            var match = Regex.Match(setCookieHeader, @"([^=;,\s]+)=([^;]+)");
            Assert.True(match.Success, "La respuesta debería contener una cookie de vinculación");
            return $"{match.Groups[1].Value}={match.Groups[2].Value}";
        }

        private static string MergeCookies(string first, IEnumerable<string> setCookieHeaders)
        {
            var cookies = new List<string> { first };
            foreach (var header in setCookieHeaders)
            {
                var match = Regex.Match(header, @"^\s*([^=;,\s]+)=([^;]+)");
                if (match.Success)
                {
                    cookies.Add($"{match.Groups[1].Value}={match.Groups[2].Value}");
                }
            }

            return string.Join("; ", cookies);
        }

        private sealed class MutableTimeProvider : TimeProvider
        {
            private DateTimeOffset _now;

            internal MutableTimeProvider(DateTimeOffset now) => _now = now;

            internal void Advance(TimeSpan value) => _now += value;

            public override DateTimeOffset GetUtcNow() => _now;
        }

        private sealed class StubPersonaValidator : IPersonaSelectionValidator
        {
            public ValueTask<ClaimsPrincipal?> ValidateAsync(string personaKey, CancellationToken cancellationToken)
            {
                if (!string.Equals(personaKey, @"persona-activa", StringComparison.Ordinal)
                    && !string.Equals(personaKey, @"persona-alternativa", StringComparison.Ordinal))
                {
                    return ValueTask.FromResult<ClaimsPrincipal?>(null);
                }

                var identity = new ClaimsIdentity(
                    new[] { new Claim(OpenIddictConstants.Claims.Subject, personaKey) },
                    @"MockPersona");
                return ValueTask.FromResult<ClaimsPrincipal?>(new ClaimsPrincipal(identity));
            }
        }

        private sealed class TokenFixture : IAsyncDisposable
        {
            private IServiceScope? _scope;
            private ServiceProvider? _ownedProvider;

            private TokenFixture(
                IOpenIddictApplicationManager applications,
                IOpenIddictTokenManager tokens,
                IAuthorizationContextValidator validator,
                TimeProvider time,
                string applicationId,
                string tokenId,
                object token,
                string referenceId)
            {
                Applications = applications;
                Tokens = tokens;
                Validator = validator;
                Time = time;
                ApplicationId = applicationId;
                TokenId = tokenId;
                Token = token;
                ReferenceId = referenceId;
            }

            internal IOpenIddictApplicationManager Applications { get; }

            internal IOpenIddictTokenManager Tokens { get; }

            internal IAuthorizationContextValidator Validator { get; }

            internal TimeProvider Time { get; }

            internal string ApplicationId { get; }

            internal string TokenId { get; }

            internal object Token { get; }

            internal string ReferenceId { get; }

            internal static async Task<TokenFixture> CreateAsync(
                TimeProvider time,
                CancellationToken cancellationToken,
                string? registeredRedirectUri = null,
                string? claimedRedirectUri = null)
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddIdentityPersistence(@"SelectorValidator_" + Guid.NewGuid().ToString("N"));
                services.AddSingleton(time);
                services.AddScoped<IAuthorizationContextValidator, AuthorizationContextValidator>();
                var provider = services.BuildServiceProvider();
                var fixture = await CreateAsync(
                    provider,
                    time,
                    cancellationToken,
                    registeredRedirectUri,
                    claimedRedirectUri);
                fixture._ownedProvider = provider;
                return fixture;
            }

            internal static async Task<TokenFixture> CreateAsync(
                IServiceProvider services,
                TimeProvider time,
                CancellationToken cancellationToken,
                string? registeredRedirectUri = null,
                string? claimedRedirectUri = null)
            {
                var scope = services.CreateScope();
                var scoped = scope.ServiceProvider;
                var applications = scoped.GetRequiredService<IOpenIddictApplicationManager>();
                var tokens = scoped.GetRequiredService<IOpenIddictTokenManager>();

                var descriptor = new OpenIddictApplicationDescriptor
                {
                    ApplicationType = OpenIddictConstants.ApplicationTypes.Web,
                    ClientId = ClientId,
                    ClientType = OpenIddictConstants.ClientTypes.Public,
                    ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
                    DisplayName = @"Selector de pruebas",
                };
                descriptor.RedirectUris.Add(new Uri(registeredRedirectUri ?? RegisteredRedirectUri, UriKind.Absolute));

                var application = await applications.CreateAsync(descriptor, cancellationToken);
                var applicationId = await applications.GetIdAsync(application, cancellationToken);

                var created = await CreateTokenAsync(
                    tokens,
                    applicationId!,
                    time,
                    cancellationToken,
                    claimedRedirectUri ?? registeredRedirectUri ?? RegisteredRedirectUri);
                var tokenId = await tokens.GetIdAsync(created.Token, cancellationToken);
                Assert.NotNull(await tokens.FindByReferenceIdAsync(created.ReferenceId, cancellationToken));

                var fixture = new TokenFixture(
                    applications,
                    tokens,
                    scoped.GetRequiredService<IAuthorizationContextValidator>(),
                    time,
                    applicationId!,
                    tokenId!,
                    created.Token,
                    created.ReferenceId);
                fixture._scope = scope;
                return fixture;
            }

            internal ValueTask<(object Token, string ReferenceId)> CreateTokenAsync(CancellationToken cancellationToken) =>
                CreateTokenAsync(Tokens, ApplicationId, Time, cancellationToken);

            internal static async ValueTask<(object Token, string ReferenceId)> CreateTokenAsync(
                IOpenIddictTokenManager tokens,
                string applicationId,
                TimeProvider time,
                CancellationToken cancellationToken,
                string? redirectUri = null)
            {
                var referenceId = Guid.NewGuid().ToString("N");
                var token = await tokens.CreateAsync(
                    new OpenIddictTokenDescriptor
                    {
                        ApplicationId = applicationId,
                        ExpirationDate = time.GetUtcNow().Add(Constants.Selector.TokenLifetime),
                        Payload = CreateRequestTokenPayload(redirectUri ?? RegisteredRedirectUri),
                        Status = OpenIddictConstants.Statuses.Valid,
                        ReferenceId = referenceId,
                        Subject = @"usuario-prueba",
                        Type = OpenIddictConstants.TokenTypeIdentifiers.Private.RequestToken,
                    },
                    cancellationToken);
                return (token, referenceId);
            }

            public async ValueTask DisposeAsync()
            {
                _scope?.Dispose();
                if (_ownedProvider is not null)
                {
                    await _ownedProvider.DisposeAsync();
                }
            }
        }

        private sealed class SelectorHost : IAsyncDisposable
        {
            private readonly WebApplication _app;
            private readonly string _contentRoot;

            private SelectorHost(
                WebApplication app,
                HttpClient client,
                string contentRoot,
                CancellationToken cancellationToken)
            {
                _app = app;
                Client = client;
                _contentRoot = contentRoot;
                CancellationToken = cancellationToken;
            }

            internal WebApplication App => _app;

            internal HttpClient Client { get; }

            internal string SelectorIndexPath => Path.Combine(_contentRoot, @"wwwroot", @"selector", @"index.html");

            internal string SelectorRootPath => Path.Combine(_contentRoot, @"wwwroot", @"selector");

            private CancellationToken CancellationToken { get; }

            internal async Task<string> BindAsync(
                string requestUri,
                CancellationToken cancellationToken,
                string? redirectUri = null)
            {
                using var scope = _app.Services.CreateScope();
                var binder = scope.ServiceProvider.GetRequiredService<IAuthorizationContextBinder>();
                var context = new DefaultHttpContext();
                Assert.True(await binder.BindContextAsync(
                    context,
                    new OpenIddictRequest
                    {
                        RequestUri = requestUri,
                        ClientId = ClientId,
                        RedirectUri = redirectUri,
                    },
                    cancellationToken));
                return GetCookieHeader(context.Response.Headers.SetCookie.ToString());
            }

            internal async Task<string> GetBrowserIdAsync(string cookies, CancellationToken cancellationToken)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, @"/browser-id");
                request.Headers.Add(@"Cookie", cookies);
                using var response = await Client.SendAsync(request, cancellationToken);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(cancellationToken);
            }

            internal async Task<string?> GetBrowserIdClaimAsync(string cookies, CancellationToken cancellationToken)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, @"/browser-id-claim");
                request.Headers.Add(@"Cookie", cookies);
                using var response = await Client.SendAsync(request, cancellationToken);
                response.EnsureSuccessStatusCode();
                var value = await response.Content.ReadAsStringAsync(cancellationToken);
                return string.IsNullOrEmpty(value) ? null : value;
            }

            internal static async Task<SelectorHost> CreateAsync(
                string environment,
                MutableTimeProvider time,
                CancellationToken cancellationToken,
                bool registerPersonaValidator = true)
            {
                var root = SelectorTestAssets.CreateContentRoot();

                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    Args = [],
                    ContentRootPath = root,
                    WebRootPath = Path.Combine(root, @"wwwroot"),
                    EnvironmentName = environment,
                });
                builder.Configuration.AddJsonFile(
                    Path.Combine(AppContext.BaseDirectory, @"appsettings.mock.json"),
                    optional: false);
                builder.WebHost.UseUrls(@"http://127.0.0.1:0");
                builder.Configure().ConfigureIdentityHost(services => services.AddIdentityPersistence(@"SelectorHost_" + Guid.NewGuid().ToString("N")));
                builder.Services.AddSingleton<TimeProvider>(time);
                builder.Services.AddAuthentication().AddCookie();
                if (registerPersonaValidator)
                {
                    builder.Services.AddScoped<IPersonaSelectionValidator, StubPersonaValidator>();
                }

                // El host de prueba usa HTTP; la configuración real exige HTTPS en producción.
                builder.Services.Configure<AntiforgeryOptions>(
                    options => options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);

                var app = builder.Build();
                (await app.UseMiddlewaresAsync(cancellationToken)).UseRegisterEndpointDefinitions();
                app.MapGet(@"/browser-id", async context =>
                {
                    var authentication = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    string? browserId = null;
                    authentication.Properties?.Items.TryGetValue(@"browser_id", out browserId);
                    await context.Response.WriteAsync(browserId ?? string.Empty);
                });
                app.MapGet(@"/browser-id-claim", async context =>
                {
                    var authentication = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    await context.Response.WriteAsync(authentication.Principal?.FindFirst(@"browser_id")?.Value ?? string.Empty);
                });
                await app.StartAsync(cancellationToken);

                var handler = new HttpClientHandler
                {
                    UseCookies = false,
                    AllowAutoRedirect = false,
                };
                var client = new HttpClient(handler)
                {
                    BaseAddress = new Uri(app.Urls.Single()),
                };
                return new SelectorHost(app, client, root, cancellationToken);
            }

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                try
                {
                    await _app.StopAsync(CancellationToken);
                    await _app.DisposeAsync();
                }
                finally
                {
                    if (Directory.Exists(_contentRoot))
                    {
                        Directory.Delete(_contentRoot, recursive: true);
                    }
                }
            }
        }
    }
}
