using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;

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

            var app = builder.Build();
            (await app.UseMiddlewaresAsync()).UseRegisterEndpointDefinitions();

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
