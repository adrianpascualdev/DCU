using System.Threading.RateLimiting;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;

namespace G1.Identity.Mock.Accounts
{
    /// <summary>Registro de las cuentas locales con ASP.NET Core Identity (ADR-0001).</summary>
    internal static class LocalAccountsExtensions
    {
        internal const string RateLimitPolicy = @"g1-local-accounts";

        /// <summary>Lee la configuración de cuentas locales.</summary>
        internal static LocalAccountsOptions GetLocalAccounts(this IConfiguration configuration) =>
            configuration.GetSection(LocalAccountsOptions.SectionName).Get<LocalAccountsOptions>() ?? new();

        /// <summary>Registra los servicios si las cuentas locales están activadas.</summary>
        internal static IServiceCollection AddLocalAccounts(this IServiceCollection services, IConfiguration configuration)
        {
            var settings = configuration.GetLocalAccounts();
            if (!settings.Enabled)
            {
                return services;
            }

            services.AddOptionsWithValidateOnStart<LocalAccountsOptions>()
                .Bind(configuration.GetSection(LocalAccountsOptions.SectionName))
                .ValidateDataAnnotations()
                .Validate(
                    options => !string.IsNullOrWhiteSpace(options.MessageDirectory),
                    "Configura Identity:LocalAccounts:MessageDirectory para los correos simulados.")
                .Validate(
                    options => options.LockoutDuration > TimeSpan.Zero && options.LinkLifetime > TimeSpan.Zero,
                    "LockoutDuration y LinkLifetime deben ser positivos.");

            services.AddHttpContextAccessor();
            services.AddDataProtection();
            services
                .AddIdentityCore<LocalAccount>(options =>
                {
                    options.User.RequireUniqueEmail = true;
                    options.Password.RequiredLength = settings.PasswordMinimumLength;
                    // Longitud en lugar de reglas de composición.
                    options.Password.RequireDigit = false;
                    options.Password.RequireLowercase = false;
                    options.Password.RequireUppercase = false;
                    options.Password.RequireNonAlphanumeric = false;
                    options.Lockout.MaxFailedAccessAttempts = settings.MaximumFailedAttempts;
                    options.Lockout.DefaultLockoutTimeSpan = settings.LockoutDuration;
                })
                .AddPasswordValidator<CommonPasswordValidator>()
                .AddErrorDescriber<SpanishIdentityErrorDescriber>()
                .AddUserStore<UserOnlyStore<LocalAccount, G1IdentityDbContext>>()
                .AddDefaultTokenProviders();
            services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = settings.LinkLifetime);

            services.AddScoped<LocalAccountService>();
            services.AddSingleton<IAccountMessageSender, LocalFolderMessageSender>();
            services.Configure<RateLimiterOptions>(limiter => limiter.AddPolicy(
                RateLimitPolicy,
                context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? @"local",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = settings.SubmissionsPerMinute,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    })));

            // Tras un cambio de contraseña, la cookie SSO emitida antes deja de valer.
            services.Configure<CookieAuthenticationOptions>(
                CookieAuthenticationDefaults.AuthenticationScheme,
                options => options.Events.OnValidatePrincipal = ValidateSecurityStampAsync);
            return services;
        }

        private static async Task ValidateSecurityStampAsync(CookieValidatePrincipalContext context)
        {
            var stamp = context.Principal?.FindFirst(LocalAccountService.SecurityStampClaim)?.Value;
            if (stamp is null)
            {
                return;
            }

            var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<LocalAccount>>();
            var account = await users.FindByIdAsync(
                context.Principal!.FindFirst(Constants.Claims.Subject)?.Value ?? string.Empty);
            if (account is null
                || !string.Equals(await users.GetSecurityStampAsync(account), stamp, StringComparison.Ordinal))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        }
    }

    /// <summary>Mensajes de contraseña en castellano.</summary>
    internal sealed class SpanishIdentityErrorDescriber : IdentityErrorDescriber
    {
        /// <inheritdoc />
        public override IdentityError PasswordTooShort(int length) => new()
        {
            Code = nameof(PasswordTooShort),
            Description = $"La contraseña debe tener al menos {length} caracteres.",
        };

        /// <inheritdoc />
        public override IdentityError DefaultError() => new()
        {
            Code = nameof(DefaultError),
            Description = "No se ha podido completar la operación. Inténtalo de nuevo.",
        };
    }
}
