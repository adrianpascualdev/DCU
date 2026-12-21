using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using G1.Identity.Mock.Accounts;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.ContractTests;

/// <summary>
/// Cuentas locales de la fase B: registro, verificación de correo, login con contraseña y recuperación.
/// </summary>
public sealed class LocalAccountsTests : IDisposable
{
    private const string ClientId = "g3-web";
    private const string RedirectUri = "https://localhost:5173/auth/callback";
    private const string Verifier = "local-accounts-verifier-1234567890123456789012345678901";
    private const string Email = "nora.socia@example.test";
    private const string Password = "melon-trueno-farola-27";
    private const string NewPassword = "canguro-violeta-tren-58";
    private const string Login = "/identity/account/login";
    private const string Register = "/identity/account/register";

    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;
    private readonly string _root = Directory.CreateTempSubdirectory("g1-local-accounts-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task RegisteredPersonConfirmsEmailLogsInAndGetsContractTokens()
    {
        await using var host = await CreateHostAsync();
        using var client = host.CreateClient();

        using var registered = await RegisterAsync(client);
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);

        // Sin confirmar el correo no se entra, aunque la contraseña sea correcta.
        var flow = await StartFlowAsync(client);
        using (var pending = await LoginAsync(client, flow, Email, Password))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, pending.StatusCode);
        }

        // El titular recibe un enlace nuevo aunque la respuesta no lo diga.
        Assert.Equal(2, Messages().Count(text => text.Contains("Asunto: Confirma tu correo", StringComparison.Ordinal)));

        await ConfirmAsync(client);
        var tokens = await CompleteAsync(client, flow, Password);
        var access = Payload(tokens.GetProperty("access_token").GetString()!);
        var userId = access.GetProperty("sub").GetString()!;
        Assert.StartsWith("usr_", userId);
        Assert.Contains("pwd", access.GetProperty("amr").ToString());
        Assert.DoesNotContain("mock_persona", access.GetProperty("amr").ToString());
        Assert.False(access.TryGetProperty("permissions", out var permissions) && permissions.GetArrayLength() > 0);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.GetProperty("access_token").GetString());
        using var me = await client.SendAsync(request, _cancellation);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync(_cancellation)).RootElement;
        Assert.Equal(userId, body.GetProperty("userId").GetString());
        Assert.True(body.GetProperty("emailVerified").GetBoolean());
        Assert.Equal(["supporter"], body.GetProperty("roles").EnumerateArray().Select(role => role.GetString()));
        Assert.Empty(body.GetProperty("permissions").EnumerateArray());

        // El rol inicial no abre ningún recurso protegido.
        foreach (var path in new[] { "users/usr_coach_ana/summary", "users/usr_coach_ana/verification", "users/lookup", "contacts/lookup" })
        {
            using var denied = new HttpRequestMessage(
                path.EndsWith("lookup", StringComparison.Ordinal) ? HttpMethod.Post : HttpMethod.Get, $"/api/v1/identity/{path}");
            denied.Headers.Authorization = request.Headers.Authorization;
            if (denied.Method == HttpMethod.Post)
            {
                denied.Content = new StringContent(
                    """{"purpose":"club-notification","userIds":["usr_coach_ana"]}""", System.Text.Encoding.UTF8, "application/json");
            }

            using var response = await client.SendAsync(denied, _cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        await using var scope = host.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>()
            .Set<LocalAccount>().SingleAsync(_cancellation);
        Assert.DoesNotContain(Password, account.PasswordHash);
    }

    [Theory]
    [InlineData("corta-7", "yes", "al menos 12 caracteres")]
    [InlineData("password-1234567", "yes", "menos previsible")]
    [InlineData("nora.socia-club-9", "yes", "menos previsible")]
    [InlineData(Password, "", "menores de 18")]
    public async Task RegistrationRejectsWeakPasswordsAndMinors(string password, string adult, string expected)
    {
        await using var host = await CreateHostAsync();
        using var client = host.CreateClient();

        using var response = await RegisterAsync(client, password: password, adult: adult);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expected, await TextAsync(response));
        Assert.Empty(Messages());
    }

    [Fact]
    public async Task ResponsesDoNotRevealWhetherAnEmailIsRegistered()
    {
        await using var host = await CreateHostAsync();
        using var client = host.CreateClient();
        using var first = await RegisterAsync(client);
        using var repeated = await RegisterAsync(client, password: NewPassword);
        Assert.Equal(first.StatusCode, repeated.StatusCode);
        Assert.Equal(await TextAsync(first), await TextAsync(repeated));
        await ConfirmAsync(client);

        var flow = await StartFlowAsync(client);
        using var wrong = await LoginAsync(client, flow, Email, NewPassword);
        using var unknown = await LoginAsync(client, flow, "nadie@example.test", NewPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(wrong.StatusCode, unknown.StatusCode);
        Assert.Equal(ErrorText(await TextAsync(wrong)), ErrorText(await TextAsync(unknown)));

        const string forgot = "/identity/account/forgot-password";
        using var known = await PostAsync(client, forgot, forgot, new() { ["email"] = Email });
        using var missing = await PostAsync(client, forgot, forgot, new() { ["email"] = "nadie@example.test" });
        Assert.Equal(await TextAsync(known), await TextAsync(missing));
    }

    [Fact]
    public async Task EveryRejectedLoginGetsTheSameResponse()
    {
        await using var host = await CreateHostAsync();
        using var client = host.CreateClient();
        using var registered = await RegisterAsync(client);
        var flow = await StartFlowAsync(client);
        var responses = new Dictionary<string, (HttpStatusCode Status, string Error)>();

        async Task TryAsync(string reason, string email, string password)
        {
            using var response = await LoginAsync(client, flow, email, password);
            responses[reason] = (response.StatusCode, ErrorText(await TextAsync(response)));
        }

        // Quien registra un correo ajeno conoce la contraseña que ha puesto.
        await TryAsync("correo sin confirmar", Email, Password);
        await TryAsync("sin confirmar y contraseña incorrecta", Email, NewPassword);
        await TryAsync("correo inexistente", "nadie@example.test", Password);
        await ConfirmAsync(client);
        await TryAsync("contraseña incorrecta", Email, NewPassword);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await TryAsync("intento fallido", Email, NewPassword);
        }

        await TryAsync("cuenta bloqueada", Email, Password);

        var expected = responses["correo inexistente"];
        Assert.Equal(HttpStatusCode.Unauthorized, expected.Status);
        Assert.NotEmpty(expected.Error);
        Assert.All(responses, response => Assert.Equal(expected, response.Value));
    }

    [Fact]
    public async Task RepeatedFailuresLockTheAccountTemporarily()
    {
        await using var host = await CreateHostAsync();
        using var client = host.CreateClient();
        using var registered = await RegisterAsync(client);
        await ConfirmAsync(client);
        var flow = await StartFlowAsync(client);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var failed = await LoginAsync(client, flow, Email, "incorrecta-larga-99");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        using var locked = await LoginAsync(client, flow, Email, Password);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
    }

    [Fact]
    public async Task PasswordResetInvalidatesOldPasswordSessionsAndLink()
    {
        await using var host = await CreateHostAsync();
        using var client = host.CreateClient();
        using var registered = await RegisterAsync(client);
        await ConfirmAsync(client);
        var tokens = await CompleteAsync(client, await StartFlowAsync(client), Password);

        using var other = host.CreateClient();
        const string forgot = "/identity/account/forgot-password";
        using var requested = await PostAsync(other, forgot, forgot, new() { ["email"] = Email });
        var link = Link("Cambia tu contraseña");
        using (var changed = await SubmitLinkAsync(other, link, new() { ["password"] = NewPassword }))
        {
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        }

        using (var reused = await SubmitLinkAsync(other, link, new() { ["password"] = Password }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
        }

        // El token anterior deja de servir y la cookie SSO previa vuelve a pedir la contraseña.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.GetProperty("access_token").GetString());
        using var me = await client.SendAsync(request, _cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);

        var flow = await StartFlowAsync(client);
        using (var old = await LoginAsync(client, flow, Email, Password))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        }

        await CompleteAsync(client, flow, NewPassword);
    }

    [Fact]
    public async Task SelectorListAndResetCannotReachRegisteredPeople()
    {
        await using var host = await CreateHostAsync();
        using var client = host.CreateClient();
        using var registered = await RegisterAsync(client);
        await ConfirmAsync(client);
        string userId;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            userId = (await scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>()
                .Set<LocalAccount>().SingleAsync(_cancellation)).Id;
        }

        var flow = await StartFlowAsync(client);
        using var selected = await PostAsync(
            client,
            QueryHelpers.AddQueryString("/identity/select-persona", new Dictionary<string, string?>
            {
                ["requestUri"] = flow.RequestUri,
                ["clientId"] = ClientId,
            }),
            "/identity/select-persona",
            new() { ["requestUri"] = flow.RequestUri, ["clientId"] = ClientId, ["personaKey"] = userId });
        Assert.Equal(HttpStatusCode.Forbidden, selected.StatusCode);

        Assert.Null(await G1.Identity.Mock.Auth.MockPersonaAuthenticationHandler.ResolvePrincipalAsync(
            host.Services.CreateScope().ServiceProvider.GetRequiredService<G1IdentityDbContext>(),
            userId, "test", _cancellation));

        const string personas = "/api/v1/identity/mock/personas?pageSize=100";
        var before = await client.GetStringAsync(personas, _cancellation);
        Assert.Contains("coach.ana", before);
        Assert.DoesNotContain(userId, before);
        Assert.DoesNotContain(Email, before);

        // Restaurar los fixtures no borra cuentas: se puede volver a entrar.
        using var reset = await client.PostAsync("/api/v1/identity/mock/reset", content: null, _cancellation);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Contains("coach.ana", await client.GetStringAsync(personas, _cancellation));
        using var another = host.CreateClient();
        await CompleteAsync(another, await StartFlowAsync(another), Password);
    }

    [Fact]
    public async Task FormsRequireAntiforgeryAndPagesAreHardened()
    {
        await using var host = await CreateHostAsync();
        using var client = host.CreateClient();

        using var forged = await client.PostAsync(Register, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["displayName"] = "Nora", ["email"] = Email, ["password"] = Password, ["adult"] = "yes",
        }), _cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Empty(Messages());

        using var page = await client.GetAsync(Register, _cancellation);
        Assert.Contains("script-src 'self'", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.True(page.Headers.CacheControl!.NoStore);

        using var injected = await RegisterAsync(client, name: "<script>alert(1)</script>", password: "x");
        Assert.DoesNotContain("<script>", await injected.Content.ReadAsStringAsync(_cancellation));

        using var withoutFlow = await client.GetAsync(Login, _cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, withoutFlow.StatusCode);
    }

    [Fact]
    public async Task SqliteAccountsSurviveARestartInProduction()
    {
        var production = new Dictionary<string, string?>
        {
            ["Identity:LocalAccounts:DatabasePath"] = Path.Combine(_root, "g1.db"),
            ["Identity:IntegrationClients:WebClients:0:ClientId"] = ClientId,
            ["Identity:IntegrationClients:WebClients:0:RedirectUri"] = "https://socios.example.test/auth/callback",
            ["Identity:IntegrationClients:WebClients:0:PostLogoutRedirectUri"] = "https://socios.example.test/auth/logout-callback",
            ["Identity:IntegrationClients:WebClients:0:Scopes:0"] = "identity.api",
        };
        const string redirect = "https://socios.example.test/auth/callback";

        await using (var host = await CreateHostAsync(production, "Production"))
        {
            using var client = host.CreateClient();
            using var registered = await RegisterAsync(client);
            await ConfirmAsync(client);
        }

        await using (var host = await CreateHostAsync(production, "Production"))
        {
            using var client = host.CreateClient();
            var flow = await StartFlowAsync(client, redirect);
            using var page = await client.GetAsync(flow.LoginUrl, _cancellation);
            Assert.DoesNotContain("persona de prueba", await TextAsync(page));
            await CompleteAsync(client, flow, Password, redirect);
        }
    }

    [Fact]
    public async Task DisabledAccountsKeepThePhaseABehaviour()
    {
        await using var host = await TokenValidationTests.OidcHost.CreateAsync(_cancellation);
        using var client = host.CreateClient();

        Assert.Equal("/identity/select-persona", (await StartFlowAsync(client)).LoginUrl.Split('?')[0]);
        using var page = await client.GetAsync(Register, _cancellation);
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
    }

    private Task<TokenValidationTests.OidcHost> CreateHostAsync(
        Dictionary<string, string?>? extra = null, string environment = "Testing")
    {
        var configuration = new Dictionary<string, string?>(extra ?? [])
        {
            ["Identity:LocalAccounts:Enabled"] = "true",
            ["Identity:LocalAccounts:MessageDirectory"] = Path.Combine(_root, "mail"),
        };
        return TokenValidationTests.OidcHost.CreateAsync(
            _cancellation, configuration: configuration, environmentName: environment,
            mapCurrentIdentity: true, mapMockPersonas: true);
    }

    private Task<HttpResponseMessage> RegisterAsync(
        HttpClient client, string name = "Nora Socia", string password = Password, string adult = "yes") =>
        PostAsync(client, Register, Register, new()
        {
            ["displayName"] = name, ["email"] = Email, ["password"] = password, ["adult"] = adult,
        });

    private async Task ConfirmAsync(HttpClient client)
    {
        using var confirmed = await SubmitLinkAsync(client, Link("Confirma tu correo"), []);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
    }

    private async Task<HttpResponseMessage> SubmitLinkAsync(HttpClient client, Uri link, Dictionary<string, string> fields)
    {
        var query = QueryHelpers.ParseQuery(link.Query);
        fields["userId"] = query["userId"].ToString();
        fields["code"] = query["code"].ToString();
        return await PostAsync(client, link.PathAndQuery, link.AbsolutePath, fields);
    }

    private async Task<Flow> StartFlowAsync(HttpClient client, string redirectUri = RedirectUri)
    {
        using var first = await client.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = ClientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid profile identity.api",
            ["state"] = "local-state",
            ["nonce"] = "local-nonce",
            ["code_challenge"] = TokenValidationTests.CreateS256Challenge(Verifier),
            ["code_challenge_method"] = "S256",
        }), _cancellation);
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        using var resumed = await client.GetAsync(first.Headers.Location, _cancellation);
        Assert.Equal(HttpStatusCode.Redirect, resumed.StatusCode);
        var location = resumed.Headers.Location!.OriginalString;
        var requestUri = QueryHelpers.ParseQuery(location[location.IndexOf('?')..])["requestUri"].ToString();
        return new(location, requestUri);
    }

    private Task<HttpResponseMessage> LoginAsync(HttpClient client, Flow flow, string email, string password) =>
        PostAsync(client, flow.LoginUrl, Login, new()
        {
            ["requestUri"] = flow.RequestUri, ["clientId"] = ClientId, ["email"] = email, ["password"] = password,
        });

    private async Task<JsonElement> CompleteAsync(
        HttpClient client, Flow flow, string password, string redirectUri = RedirectUri)
    {
        using var login = await LoginAsync(client, flow, Email, password);
        Assert.Equal(HttpStatusCode.SeeOther, login.StatusCode);
        using var callback = await client.GetAsync(login.Headers.Location, _cancellation);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.StartsWith(redirectUri, callback.Headers.Location!.OriginalString);
        using var tokens = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = ClientId,
            ["code"] = QueryHelpers.ParseQuery(callback.Headers.Location.Query)["code"].ToString(),
            ["redirect_uri"] = redirectUri,
            ["code_verifier"] = Verifier,
        }), _cancellation);
        Assert.Equal(HttpStatusCode.OK, tokens.StatusCode);
        return JsonDocument.Parse(await tokens.Content.ReadAsStringAsync(_cancellation)).RootElement.Clone();
    }

    private async Task<HttpResponseMessage> PostAsync(
        HttpClient client, string pageUrl, string action, Dictionary<string, string> fields)
    {
        using var page = await client.GetAsync(pageUrl, _cancellation);
        var html = await page.Content.ReadAsStringAsync(_cancellation);
        var match = Regex.Match(html, "(?:name=\"__RequestVerificationToken\" value|data-antiforgery)=\"([^\"]+)\"");
        Assert.True(match.Success, html);
        fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(match.Groups[1].Value);
        return await client.PostAsync(action, new FormUrlEncodedContent(fields), _cancellation);
    }

    private string[] Messages()
    {
        var directory = Path.Combine(_root, "mail");
        return Directory.Exists(directory)
            ? Directory.GetFiles(directory).Order(StringComparer.Ordinal).Select(File.ReadAllText).ToArray()
            : [];
    }

    private Uri Link(string subject)
    {
        var message = Messages().Last(text => text.Contains($"Asunto: {subject}", StringComparison.Ordinal));
        return new Uri(Regex.Match(message, "https://\\S+").Value);
    }

    private async Task<string> TextAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(_cancellation));

    private static string ErrorText(string html) => Regex.Match(html, "role=\"alert\">(.*?)</div>").Groups[1].Value;

    private static JsonElement Payload(string jwt) =>
        JsonDocument.Parse(WebEncoders.Base64UrlDecode(jwt.Split('.')[1])).RootElement.Clone();

    private sealed record Flow(string LoginUrl, string RequestUri);
}
