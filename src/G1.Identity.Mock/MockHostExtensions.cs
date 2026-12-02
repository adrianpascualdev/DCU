using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using G1.Identity.Client;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Security;
using G1.Identity.Mock.Settings;
using G1.Identity.Mock.State;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace G1.Identity.Mock;

/// <summary>
/// Registro de servicios y pipeline HTTP del mock.
/// </summary>
internal static partial class MockHostExtensions
{
    private const string CorrelationHeader = "X-Correlation-ID";
    private const string CorsPolicy = "g1-clients";

    public static WebApplicationBuilder AddMockServices(this WebApplicationBuilder builder)
    {
        builder.Services
            .AddOptions<MockOptions>()
            .Bind(builder.Configuration.GetSection(MockOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(options => options.Clients.All(client => client.IsValid(options.ClientSecrets)),
                $"Revisa {MockOptions.SectionName}:Clients: los públicos necesitan RedirectUris y ningún secreto; los confidenciales, un secreto de al menos 16 caracteres en {MockOptions.SectionName}:ClientSecrets.")
            .Validate(options => options.Clients.Select(client => client.ClientId).Distinct(StringComparer.Ordinal).Count() == options.Clients.Count,
                "Hay client_id repetidos.")
            .ValidateOnStart();

        var options = builder.Configuration.GetSection(MockOptions.SectionName).Get<MockOptions>() ?? new MockOptions();

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<SigningKeys>();
        builder.Services.AddSingleton<MockStore>();
        builder.Services.AddSingleton<TokenIssuer>();
        builder.Services.AddMockAuthentication(options);
        builder.Services.AddAntiforgery();
        builder.Services.Configure<RouteHandlerOptions>(routing => routing.ThrowOnBadRequest = true);
        builder.Services.Configure<JsonOptions>(json => json.SerializerOptions.Converters.Add(new UtcDateTimeOffsetConverter()));

        builder.Services.AddCors(cors => cors.AddPolicy(CorsPolicy, policy => policy
            .WithOrigins(GetClientOrigins(options))
            .WithMethods("GET", "POST", "DELETE")
            .WithHeaders("Authorization", "Content-Type", CorrelationHeader, "If-None-Match")
            .WithExposedHeaders(CorrelationHeader, "ETag", "Retry-After", "WWW-Authenticate")));

        builder.Services.AddRateLimiter(limiter =>
        {
            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "local",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = options.RequestsPerMinute,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));
            limiter.OnRejected = (context, _) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                return new ValueTask(G1Problems.WriteAsync(context.HttpContext, StatusCodes.Status429TooManyRequests, G1ErrorCodes.RateLimited));
            };
        });

        return builder;
    }

    public static WebApplication UseMockPipeline(this WebApplication app)
    {
        app.UseExceptionHandler(handler => handler.Run(context =>
        {
            var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            return error is BadHttpRequestException
                ? G1Problems.WriteAsync(context, StatusCodes.Status400BadRequest, G1ErrorCodes.InvalidRequest, "El cuerpo o los parámetros de la petición no son válidos.")
                : G1Problems.WriteAsync(context, StatusCodes.Status500InternalServerError, G1ErrorCodes.InternalError);
        }));

        app.Use(async (context, next) =>
        {
            var incoming = context.Request.Headers[CorrelationHeader].ToString();
            var correlationId = CorrelationIdRegex().IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N");
            context.TraceIdentifier = correlationId;
            context.Response.Headers[CorrelationHeader] = correlationId;
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next(context);
        });

        app.UseCors(CorsPolicy);
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("G1.Identity.Mock");
        var options = app.Services.GetRequiredService<IOptions<MockOptions>>().Value;
        logger.LogWarning(
            "Mock de identidad G1 en {Environment}. Emisor {Issuer}. Datos ficticios y volátiles: se pierden al reiniciar.",
            app.Environment.EnvironmentName, options.Issuer);

        return app;
    }

    public static WebApplication MapContractDocumentation(this WebApplication app)
    {
        if (!app.Environment.IsDevelopmentOrTesting())
        {
            return app;
        }

        var contractPath = Path.Combine(AppContext.BaseDirectory, "Contract", "openapi.v1.yaml");
        app.MapGet("/openapi/v1.yaml", () => Results.File(contractPath, "application/yaml; charset=utf-8")).ExcludeFromDescription();
        app.UseSwaggerUI(swagger =>
        {
            swagger.RoutePrefix = "swagger";
            swagger.DocumentTitle = "G1 Identity API · mock";
            swagger.SwaggerEndpoint("/openapi/v1.yaml", "G1 Identity API v1");
        });
        app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

        return app;
    }

    private static string[] GetClientOrigins(MockOptions options) =>
        options.Clients
            .SelectMany(client => client.RedirectUris.Concat(client.PostLogoutRedirectUris))
            .Select(uri => new Uri(uri).GetLeftPart(UriPartial.Authority))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex CorrelationIdRegex();
}
