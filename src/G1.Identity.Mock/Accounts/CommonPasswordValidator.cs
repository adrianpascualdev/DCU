using Microsoft.AspNetCore.Identity;

namespace G1.Identity.Mock.Accounts
{
    /// <summary>
    /// Rechaza contraseñas excesivamente largas, muy comunes, repetitivas o que contienen el correo.
    /// </summary>
    internal sealed class CommonPasswordValidator : IPasswordValidator<LocalAccount>
    {
        internal const int MaximumLength = 128;

        private static readonly string[] CommonFragments =
        [
            @"password", @"contrasena", @"contraseña", @"123456789", @"qwertyuiop", @"abcdefghij", @"valenciarugby",
        ];

        /// <inheritdoc />
        public Task<IdentityResult> ValidateAsync(UserManager<LocalAccount> manager, LocalAccount user, string? password)
        {
            var value = password ?? string.Empty;
            if (value.Length > MaximumLength)
            {
                return Fail(@"PasswordTooLong", $"La contraseña no puede superar {MaximumLength} caracteres.");
            }

            var localPart = user.Email?.Split('@')[0];
            if (value.Distinct().Count() < 5
                || CommonFragments.Any(fragment => value.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                || (localPart is { Length: >= 4 } && value.Contains(localPart, StringComparison.OrdinalIgnoreCase)))
            {
                return Fail(@"PasswordTooCommon", "Elige una contraseña menos previsible, que no incluya tu correo.");
            }

            return Task.FromResult(IdentityResult.Success);
        }

        private static Task<IdentityResult> Fail(string code, string description) =>
            Task.FromResult(IdentityResult.Failed(new IdentityError { Code = code, Description = description }));
    }
}
