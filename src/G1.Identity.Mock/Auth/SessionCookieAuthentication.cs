using System.Security.Claims;

using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.Mock.Auth
{
    /// <summary>
    /// Cookie de sesión dedicada de la API. Es independiente de la cookie SSO del
    /// selector, viaja con <c>sid</c> y <c>sub</c> y se valida contra el almacén real
    /// de sesiones en cada petición.
    /// </summary>
    internal static class SessionCookieAuthentication
    {
        /// <summary>
        /// Registra el esquema de cookie de sesión dedicada.
        /// </summary>
        /// <param name="builder">Constructor de autenticación.</param>
        /// <returns>El constructor de autenticación configurado.</returns>
        internal static AuthenticationBuilder AddSessionCookie(this AuthenticationBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);

            return builder.AddCookie(Constants.SessionCookie.Scheme, options =>
            {
                options.Cookie.Name = Constants.SessionCookie.Name;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.Path = "/";
                options.Cookie.IsEssential = true;
                // La sesión del servidor es la autoridad de expiración. La cookie no se
                // renueva en cada petición ni desliza su vigencia: se emite con la
                // expiración absoluta de la sesión y se valida contra el almacén real.
                options.ExpireTimeSpan = TimeSpan.FromHours(12);
                options.SlidingExpiration = false;
                options.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = ValidatePrincipalAsync,
                };
            });
        }

        /// <summary>
        /// Emite la cookie dedicada para una sesión ya creada en el almacén.
        /// </summary>
        /// <param name="context">Contexto HTTP de la respuesta de autorización.</param>
        /// <param name="session">Sesión activa creada por el servidor.</param>
        /// <returns>Una tarea que completa la emisión.</returns>
        internal static async Task SignInAsync(HttpContext context, SessionSnapshot session)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(session);

            var schemes = context.RequestServices.GetService<IAuthenticationSchemeProvider>();
            if (schemes is null
                || await schemes.GetSchemeAsync(Constants.SessionCookie.Scheme).ConfigureAwait(false) is null)
            {
                return;
            }

            var identity = new ClaimsIdentity(Constants.SessionCookie.Scheme);
            identity.AddClaim(new Claim(Constants.Claims.Subject, session.UserId));
            identity.AddClaim(new Claim(Constants.Claims.SessionId, session.SessionId));
            if (!string.IsNullOrWhiteSpace(session.BrowserId))
            {
                identity.AddClaim(new Claim(Constants.SessionCookie.BrowserIdClaim, session.BrowserId));
            }

            var properties = new AuthenticationProperties
            {
                IsPersistent = false,
                IssuedUtc = session.CreatedAt,
                ExpiresUtc = session.AbsoluteExpiresAt,
            };

            await context.SignInAsync(
                Constants.SessionCookie.Scheme,
                new ClaimsPrincipal(identity),
                properties).ConfigureAwait(false);
        }

        /// <summary>
        /// Elimina la cookie dedicada solo cuando su sesión ya no está activa. Si la
        /// cookie apunta a otra sesión concurrente que sigue viva, se conserva.
        /// </summary>
        /// <param name="context">Contexto HTTP.</param>
        /// <returns>Una tarea que completa la comprobación y, si procede, el cierre.</returns>
        internal static async Task SignOutIfInactiveAsync(HttpContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            if (!context.Request.Cookies.ContainsKey(Constants.SessionCookie.Name))
            {
                return;
            }

            var schemes = context.RequestServices.GetService<IAuthenticationSchemeProvider>();
            if (schemes is null
                || await schemes.GetSchemeAsync(Constants.SessionCookie.Scheme).ConfigureAwait(false) is null)
            {
                return;
            }

            var authentication = await context.AuthenticateAsync(Constants.SessionCookie.Scheme)
                .ConfigureAwait(false);
            if (!authentication.Succeeded || authentication.Principal is null)
            {
                // La cookie no se pudo descifrar, había caducado o su sesión ya fue
                // rechazada. Borrarla es idempotente y no reutiliza ninguna sesión revocada.
                await SignOutAsync(context).ConfigureAwait(false);
                return;
            }

            var userId = authentication.Principal.FindFirst(Constants.Claims.Subject)?.Value;
            var sessionId = authentication.Principal.FindFirst(Constants.Claims.SessionId)?.Value;
            var sessions = context.RequestServices.GetService<ISessionService>();
            // La autenticación del esquema puede venir cacheada de esta misma petición;
            // se consulta de nuevo el almacén para no conservar una sesión ya revocada.
            if (sessions is null
                || string.IsNullOrWhiteSpace(userId)
                || string.IsNullOrWhiteSpace(sessionId)
                || !sessions.ListActive(userId).Any(session =>
                    string.Equals(session.SessionId, sessionId, StringComparison.Ordinal)))
            {
                await SignOutAsync(context).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Elimina la cookie dedicada de la respuesta sin fallar si el esquema no está registrado.
        /// </summary>
        /// <param name="context">Contexto HTTP.</param>
        /// <returns>Una tarea que completa el cierre.</returns>
        internal static async Task SignOutAsync(HttpContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            var schemes = context.RequestServices.GetService<IAuthenticationSchemeProvider>();
            if (schemes is not null
                && await schemes.GetSchemeAsync(Constants.SessionCookie.Scheme).ConfigureAwait(false) is not null)
            {
                await context.SignOutAsync(Constants.SessionCookie.Scheme).ConfigureAwait(false);
            }
        }

        private static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
        {
            var principal = context.Principal;
            var userId = principal?.FindFirst(Constants.Claims.Subject)?.Value;
            var sessionId = principal?.FindFirst(Constants.Claims.SessionId)?.Value;
            if (string.IsNullOrWhiteSpace(userId)
                || string.IsNullOrWhiteSpace(sessionId)
                || !sessionId.StartsWith(Constants.SessionCookie.SessionIdPrefix, StringComparison.Ordinal))
            {
                await RejectAsync(context).ConfigureAwait(false);
                return;
            }

            var sessions = context.HttpContext.RequestServices.GetService<ISessionService>();
            if (sessions is null)
            {
                await RejectAsync(context).ConfigureAwait(false);
                return;
            }

            var active = sessions.ListActive(userId)
                .FirstOrDefault(session => string.Equals(session.SessionId, sessionId, StringComparison.Ordinal));
            if (active is null || !IsBoundToBrowser(active, principal!))
            {
                await RejectAsync(context).ConfigureAwait(false);
                return;
            }
        }

        private static bool IsBoundToBrowser(SessionSnapshot session, ClaimsPrincipal principal)
        {
            if (session.BrowserId is null)
            {
                return true;
            }

            var claimedBrowserId = principal.FindFirst(Constants.SessionCookie.BrowserIdClaim)?.Value;
            return !string.IsNullOrWhiteSpace(claimedBrowserId)
                && string.Equals(session.BrowserId, claimedBrowserId, StringComparison.Ordinal);
        }

        private static async Task RejectAsync(CookieValidatePrincipalContext context)
        {
            context.RejectPrincipal();
            await SignOutAsync(context.HttpContext).ConfigureAwait(false);
        }
    }
}
