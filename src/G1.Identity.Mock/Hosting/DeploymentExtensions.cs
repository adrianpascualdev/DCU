using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Settings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace G1.Identity.Mock.Hosting
{
    /// <summary>Claves persistentes y restricción de acceso para un entorno desplegado.</summary>
    internal static class DeploymentExtensions
    {
        private const string MockApiPath = @"/api/v1/identity/mock";

        /// <summary>Lee y valida los ajustes de despliegue.</summary>
        internal static DeploymentOptions GetDeployment(this IConfiguration configuration)
        {
            var options = configuration.GetSection(DeploymentOptions.SectionName).Get<DeploymentOptions>() ?? new();
            options.Validate();
            return options;
        }

        /// <summary>Conserva las claves de Data Protection entre reinicios si hay una carpeta configurada.</summary>
        internal static IServiceCollection AddPersistentDataProtection(this IServiceCollection services, DeploymentOptions options)
        {
            if (!string.IsNullOrWhiteSpace(options.DataProtectionDirectory))
            {
                services.AddDataProtection()
                    .SetApplicationName(@"G1.Identity")
                    .PersistKeysToFileSystem(new DirectoryInfo(options.DataProtectionDirectory));
            }

            return services;
        }

        /// <summary>Registra las claves configuradas o, si no las hay, claves efímeras de desarrollo.</summary>
        internal static OpenIddictServerBuilder AddServerKeys(this OpenIddictServerBuilder server, DeploymentOptions? options)
        {
            return options is { HasServerKeys: true }
                ? server
                    .AddEncryptionKey(ImportKey(options.EncryptionKey!, nameof(options.EncryptionKey)))
                    .AddSigningKey(ImportKey(options.SigningKey!, nameof(options.SigningKey)))
                : server.AddEphemeralEncryptionKey().AddEphemeralSigningKey();
        }

        /// <summary>
        /// Pide la contraseña de pruebas (HTTP Basic) para elegir persona y para los endpoints del mock.
        /// Discovery, JWKS, token y la API siguen accesibles para los otros grupos.
        /// </summary>
        internal static WebApplication UseTestAccess(this WebApplication app)
        {
            var password = app.Configuration.GetDeployment().TestAccessPassword;
            if (string.IsNullOrEmpty(password))
            {
                var issuer = app.Services.GetRequiredService<IOptions<MockOptions>>().Value.Issuer;
                if (!issuer.IsLoopback && SelectorEndpointDefinition.IsSelectorEnabled(app.Environment))
                {
                    app.Logger.LogWarning(
                        "El selector de personas está abierto en {Issuer}: cualquiera puede entrar como administrador ficticio. Configura {Setting}.",
                        issuer,
                        $"{DeploymentOptions.SectionName}:{nameof(DeploymentOptions.TestAccessPassword)}");
                }

                return app;
            }

            var expected = SHA256.HashData(Encoding.UTF8.GetBytes(password));
            app.Use(async (context, next) =>
            {
                var path = context.Request.Path;
                if (path.StartsWithSegments(Constants.Paths.Selector, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments(MockApiPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (!IsAuthorized(context.Request.Headers.Authorization.ToString(), expected))
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.Headers.WWWAuthenticate = "Basic realm=\"G1 pruebas\", charset=\"UTF-8\"";
                        context.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;
                        return;
                    }

                    // El resto del pipeline interpreta cualquier Authorization como un token Bearer.
                    context.Request.Headers.Remove("Authorization");
                }

                await next(context);
            });
            return app;
        }

        private static bool IsAuthorized(string header, byte[] expected)
        {
            if (!AuthenticationHeaderValue.TryParse(header, out var value)
                || !string.Equals(value.Scheme, "Basic", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(value.Parameter))
            {
                return false;
            }

            try
            {
                // Solo cuenta la contraseña; el usuario puede ser cualquiera.
                var credentials = Encoding.UTF8.GetString(Convert.FromBase64String(value.Parameter));
                var separator = credentials.IndexOf(':', StringComparison.Ordinal);
                return separator >= 0 && CryptographicOperations.FixedTimeEquals(
                    SHA256.HashData(Encoding.UTF8.GetBytes(credentials[(separator + 1)..])),
                    expected);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static RsaSecurityKey ImportKey(string value, string name)
        {
            var rsa = RSA.Create();
            try
            {
                rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(value), out _);
            }
            catch (Exception exception) when (exception is FormatException or CryptographicException)
            {
                rsa.Dispose();
                throw new InvalidOperationException(
                    $"{DeploymentOptions.SectionName}:{name} debe ser una clave RSA privada PKCS#8 en Base64.");
            }

            if (rsa.KeySize < 2048)
            {
                rsa.Dispose();
                throw new InvalidOperationException($"{DeploymentOptions.SectionName}:{name} debe tener al menos 2048 bits.");
            }

            // Identificador estable derivado de la clave pública: los consumidores conservan su caché de JWKS.
            var keyId = Convert.ToHexString(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo()))[..32];
            return new RsaSecurityKey(rsa) { KeyId = keyId };
        }
    }
}
