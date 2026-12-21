using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Persistence.Entities;
using G1.Identity.Mock.Settings;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G1.Identity.Mock.Accounts
{
    /// <summary>
    /// Casos de uso de las cuentas locales. Las respuestas no revelan si un correo está registrado.
    /// </summary>
    internal sealed class LocalAccountService(
        UserManager<LocalAccount> users,
        IPasswordHasher<LocalAccount> hasher,
        G1IdentityDbContext database,
        IAccountMessageSender messages,
        IAuditService audit,
        ISessionService sessions,
        IOptions<MockOptions> identity,
        TimeProvider time,
        IHttpContextAccessor http)
    {
        internal const string AuthenticationMethodClaim = @"g1_auth_method";
        internal const string SecurityStampClaim = @"g1_stamp";
        internal const string PasswordMethod = @"pwd";
        private const string UnknownActor = @"unknown";
        private static readonly LocalAccount TimingAccount = new();
        private static string? _timingHash;

        /// <summary>Registra una cuenta. Devuelve los errores del formulario; vacío si la petición se aceptó.</summary>
        internal async Task<IReadOnlyList<string>> RegisterAsync(
            string? displayName, string? email, string? password, bool isAdult, CancellationToken cancellationToken)
        {
            var errors = new List<string>();
            var name = displayName?.Trim() ?? string.Empty;
            var address = NormalizeAddress(email);
            if (name.Length is < 2 or > 100 || name.Any(char.IsControl))
            {
                errors.Add("El nombre debe tener entre 2 y 100 caracteres.");
            }

            if (address is null)
            {
                errors.Add("Introduce un correo válido.");
            }

            if (!isAdult)
            {
                errors.Add("El registro de menores de 18 años lo tramita el club con su tutor.");
            }

            var account = new LocalAccount
            {
                Id = $"usr_{Guid.NewGuid():N}",
                Email = address,
                CreatedAtUtc = time.GetUtcNow(),
                LockoutEnabled = true,
            };
            account.UserName = account.Id;
            foreach (var validator in users.PasswordValidators)
            {
                errors.AddRange((await validator.ValidateAsync(users, account, password)).Errors.Select(error => error.Description));
            }

            if (errors.Count > 0)
            {
                return errors;
            }

            if (await users.FindByEmailAsync(address!) is not null
                || await database.MockPersonas.AnyAsync(persona => persona.Email == address, cancellationToken))
            {
                await NotifyExistingAsync(address!, password!, cancellationToken);
                return errors;
            }

            // El perfil, el rol inicial y las credenciales se guardan juntos en el SaveChanges de CreateAsync.
            var profile = new MockPersona
            {
                Key = account.Id,
                UserId = account.Id,
                DisplayName = name,
                Email = address!,
                FixtureVersion = LocalAccount.ProfileMarker,
                AuthenticationMethods = [PasswordMethod],
            };
            // supporter no concede acceso ni permisos: los demás roles los asigna el administrador del club.
            var initialRole = new RoleAssignment
            {
                AssignmentId = $"asg_{Guid.NewGuid():N}",
                UserId = account.Id,
                RoleCode = Constants.Roles.Supporter,
                GrantedBy = @"system",
                GrantedAt = account.CreatedAtUtc,
                Reason = "Rol inicial del registro",
            };
            database.MockPersonas.Add(profile);
            database.RoleAssignments.Add(initialRole);
            try
            {
                var created = await users.CreateAsync(account, password!);
                if (!created.Succeeded)
                {
                    database.Entry(profile).State = EntityState.Detached;
                    database.Entry(initialRole).State = EntityState.Detached;
                    return created.Errors.Select(error => error.Description).ToArray();
                }
            }
            catch (DbUpdateException)
            {
                // Dos registros simultáneos del mismo correo: el índice único deja pasar solo uno.
                database.ChangeTracker.Clear();
                if (await users.FindByEmailAsync(address!) is null)
                {
                    throw;
                }

                return errors;
            }

            Audit(@"account_registered", account.Id, @"success");
            await SendConfirmationAsync(account, cancellationToken);
            return errors;
        }

        /// <summary>
        /// Comprueba las credenciales. Devuelve el principal de la cookie SSO o <see langword="null"/>, sin distinguir el motivo:
        /// quien registre el correo de otra persona no debe averiguar así si esa persona ya tenía cuenta.
        /// </summary>
        internal async Task<ClaimsPrincipal?> LoginAsync(string? email, string? password, CancellationToken cancellationToken)
        {
            var address = NormalizeAddress(email);
            var account = address is null ? null : await users.FindByEmailAsync(address);
            if (string.IsNullOrEmpty(password) || password.Length > CommonPasswordValidator.MaximumLength)
            {
                return null;
            }

            if (account is null || await users.IsLockedOutAsync(account))
            {
                SpendHashingTime(password);
                Audit(@"login", account?.Id, @"denied");
                return null;
            }

            if (!await users.CheckPasswordAsync(account, password))
            {
                await users.AccessFailedAsync(account);
                Audit(@"login", account.Id, @"denied");
                return null;
            }

            if (!account.EmailConfirmed)
            {
                // Solo lo sabe el titular del correo, que recibe un enlace nuevo.
                await SendConfirmationAsync(account, cancellationToken);
                Audit(@"login", account.Id, @"denied");
                return null;
            }

            var principal = await MockPersonaAuthenticationHandler.ResolvePrincipalAsync(
                database, account.Id, PasswordMethod, cancellationToken, allowLocalAccounts: true);
            if (principal is null)
            {
                Audit(@"login", account.Id, @"denied");
                return null;
            }

            await users.ResetAccessFailedCountAsync(account);
            ((ClaimsIdentity)principal.Identity!).AddClaims(
            [
                new Claim(AuthenticationMethodClaim, PasswordMethod),
                new Claim(SecurityStampClaim, await users.GetSecurityStampAsync(account)),
            ]);
            Audit(@"login", account.Id, @"success");
            return principal;
        }

        /// <summary>Confirma el correo con el código del enlace.</summary>
        internal async Task<bool> ConfirmEmailAsync(string? userId, string? code, CancellationToken cancellationToken)
        {
            var account = await FindAsync(userId);
            var token = Decode(code);
            if (account is null || token is null || account.EmailConfirmed
                || !await users.VerifyUserTokenAsync(
                    account,
                    users.Options.Tokens.EmailConfirmationTokenProvider,
                    UserManager<LocalAccount>.ConfirmEmailTokenPurpose,
                    token))
            {
                return false;
            }

            var profile = await database.MockPersonas.SingleAsync(persona => persona.UserId == account.Id, cancellationToken);
            profile.EmailVerified = true;
            var confirmed = (await users.ConfirmEmailAsync(account, token)).Succeeded;
            Audit(@"email_confirmed", account.Id, confirmed ? @"success" : @"error");
            return confirmed;
        }

        /// <summary>Envía el enlace de recuperación si la cuenta existe y tiene el correo confirmado.</summary>
        internal async Task RequestPasswordResetAsync(string? email, CancellationToken cancellationToken)
        {
            var address = NormalizeAddress(email);
            var account = address is null ? null : await users.FindByEmailAsync(address);
            if (account is not { EmailConfirmed: true })
            {
                return;
            }

            var link = BuildLink(AccountEndpoints.ResetPasswordPath, account.Id, await users.GeneratePasswordResetTokenAsync(account));
            await messages.SendAsync(
                account.Email!,
                "Cambia tu contraseña",
                $"Abre este enlace para elegir una contraseña nueva:\n{link}\n\nSi no lo has pedido, ignora este mensaje.",
                cancellationToken);
            Audit(@"password_reset_requested", account.Id, @"success");
        }

        /// <summary>Cambia la contraseña, levanta el bloqueo y cierra las sesiones abiertas.</summary>
        internal async Task<IReadOnlyList<string>> ResetPasswordAsync(string? userId, string? code, string? password)
        {
            var account = await FindAsync(userId);
            var token = Decode(code);
            var invalidLink = new[] { "El enlace no es válido o ha caducado. Pide uno nuevo." };
            if (account is null || token is null)
            {
                return invalidLink;
            }

            var result = await users.ResetPasswordAsync(account, token, password ?? string.Empty);
            if (!result.Succeeded)
            {
                return result.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.InvalidToken))
                    ? invalidLink
                    : result.Errors.Select(error => error.Description).ToArray();
            }

            await users.SetLockoutEndDateAsync(account, null);
            await users.ResetAccessFailedCountAsync(account);
            foreach (var session in sessions.ListActive(account.Id))
            {
                sessions.Revoke(account.Id, session.SessionId, @"password_reset");
            }

            Audit(@"password_reset", account.Id, @"success");
            return [];
        }

        private async Task NotifyExistingAsync(string address, string password, CancellationToken cancellationToken)
        {
            SpendHashingTime(password);
            var account = await users.FindByEmailAsync(address);
            if (account is null)
            {
                return;
            }

            await messages.SendAsync(
                address,
                "Ya tienes una cuenta en el club",
                "Alguien ha intentado registrarse con tu correo. Si has sido tú, inicia sesión o recupera tu contraseña. Si no, ignora este mensaje.",
                cancellationToken);
        }

        private async Task SendConfirmationAsync(LocalAccount account, CancellationToken cancellationToken)
        {
            var link = BuildLink(AccountEndpoints.ConfirmEmailPath, account.Id, await users.GenerateEmailConfirmationTokenAsync(account));
            await messages.SendAsync(
                account.Email!,
                "Confirma tu correo",
                $"Abre este enlace para activar tu cuenta del club:\n{link}\n\nSi no te has registrado, ignora este mensaje.",
                cancellationToken);
        }

        // La URL sale del emisor configurado, nunca de la cabecera Host de la petición.
        private string BuildLink(string path, string userId, string token) =>
            QueryHelpers.AddQueryString(
                identity.Value.Issuer.AbsoluteUri.TrimEnd('/') + path,
                new Dictionary<string, string?>
                {
                    [@"userId"] = userId,
                    [@"code"] = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token)),
                });

        private async Task<LocalAccount?> FindAsync(string? userId) =>
            string.IsNullOrWhiteSpace(userId) || userId.Length > 128 ? null : await users.FindByIdAsync(userId);

        private void SpendHashingTime(string password)
        {
            _timingHash ??= hasher.HashPassword(TimingAccount, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
            hasher.VerifyHashedPassword(TimingAccount, _timingHash, password);
        }

        private void Audit(string eventType, string? userId, string result)
        {
            var actor = userId ?? UnknownActor;
            var correlationId = http.HttpContext?.Items[Constants.HttpItems.CorrelationId] as string;
            audit.Record(eventType, actor, actor, result, correlationId ?? Guid.NewGuid().ToString(@"N"));
        }

        private static string? Decode(string? code)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Length > 4096)
            {
                return null;
            }

            try
            {
                return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private static string? NormalizeAddress(string? email)
        {
            var value = email?.Trim();
            return value is { Length: > 3 and <= 254 }
                && MailAddress.TryCreate(value, out var parsed)
                && string.Equals(parsed.Address, value, StringComparison.Ordinal)
                && parsed.Host.Contains('.', StringComparison.Ordinal)
                    ? value.ToLowerInvariant()
                    : null;
        }
    }
}
