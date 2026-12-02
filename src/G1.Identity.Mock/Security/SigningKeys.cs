using System.Security.Cryptography;
using G1.Identity.Mock.State;
using Microsoft.IdentityModel.Tokens;

namespace G1.Identity.Mock.Security;

/// <summary>
/// Clave RSA de desarrollo generada al arrancar. Nunca se persiste ni se compromete en el repositorio.
/// </summary>
internal sealed class SigningKeys : IDisposable
{
    private readonly RSA rsa = RSA.Create(2048);

    public SigningKeys()
    {
        var parameters = rsa.ExportParameters(includePrivateParameters: false);
        Modulus = MockStore.Base64UrlEncode(parameters.Modulus!);
        Exponent = MockStore.Base64UrlEncode(parameters.Exponent!);
        KeyId = "dev-" + MockStore.Base64UrlEncode(SHA256.HashData(parameters.Modulus!))[..12];

        SecurityKey = new RsaSecurityKey(rsa) { KeyId = KeyId };
        ValidationKey = new RsaSecurityKey(RSA.Create(parameters)) { KeyId = KeyId };
        SigningCredentials = new SigningCredentials(SecurityKey, SecurityAlgorithms.RsaSha256);
    }

    public string KeyId { get; }

    public string Modulus { get; }

    public string Exponent { get; }

    public RsaSecurityKey SecurityKey { get; }

    /// <summary>Clave pública para validar; no contiene la parte privada.</summary>
    public RsaSecurityKey ValidationKey { get; }

    public SigningCredentials SigningCredentials { get; }

    public object ToJwks() => new
    {
        keys = new[]
        {
            new { kty = "RSA", use = "sig", kid = KeyId, alg = SecurityAlgorithms.RsaSha256, n = Modulus, e = Exponent },
        },
    };

    public void Dispose() => rsa.Dispose();
}
