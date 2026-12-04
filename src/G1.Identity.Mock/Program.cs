using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Validation.AspNetCore;

namespace G1.Identity.Mock
{
    /// <summary>
    /// Punto de entrada del host del mock de identidad.
    /// </summary>
    public sealed class Program
    {
        /// <summary>
        /// Inicia el host ASP.NET Core del mock.
        /// </summary>
        /// <param name="args">Argumentos de línea de comandos.</param>
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);
            builder.Configure();
            builder.Services
                .AddAuthentication()
                .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddMockPersona();

            // Los endpoints de identidad usan RequireAuthorization sin scheme; conserva
            // cookie OIDC + Bearer OpenIddict validado en el servidor local.
            builder.Services.PostConfigure<AuthorizationOptions>(options =>
            {
                var schemes = new[]
                {
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme,
                };
                options.DefaultPolicy = new AuthorizationPolicyBuilder(schemes)
                    .RequireAuthenticatedUser()
                    .Build();
                foreach (var name in new[]
                {
                    Constants.Permissions.IdentityAdmin,
                    Constants.Permissions.UserSummaryRead,
                    Constants.Permissions.UserLookup,
                })
                {
                    var policy = options.GetPolicy(name);
                    if (policy is null)
                    {
                        continue;
                    }

                    var policyBuilder = new AuthorizationPolicyBuilder(
                        policy.AuthenticationSchemes.Concat(schemes).Distinct(StringComparer.Ordinal).ToArray());
                    policyBuilder.AddRequirements(policy.Requirements.ToArray());
                    options.AddPolicy(name, policyBuilder.Build());
                }
            });

            var app = builder.Build();
            (await app.UseMiddlewaresAsync()).UseRegisterEndpointDefinitions();
            app.MapIdentityEndpoints();
            app.MapMockPersonaEndpoints();

            try
            {
                app.Run();
            }
            catch (Exception exception)
            {
                app.Logger.LogCritical(exception, "Error al iniciar el host del mock de identidad");
                throw;
            }
        }
    }
}
