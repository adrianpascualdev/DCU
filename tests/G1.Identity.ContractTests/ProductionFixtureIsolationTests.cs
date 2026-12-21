using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace G1.Identity.ContractTests;

/// <summary>
/// Comprueba que los fixtures del mock no se exponen en Production y que los clientes
/// intergrupales configurados siguen registrándose.
/// </summary>
public sealed class ProductionFixtureIsolationTests
{
    private const string G3ServiceSecret = "production-g3-service-secret";

    private static readonly IReadOnlyDictionary<string, string?> Configuration =
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Identity:IntegrationClients:ServiceClients:0:ClientId"] = IntegrationClients.G3ServiceClientId,
            ["Identity:IntegrationClients:ServiceClients:0:Scopes:0"] = IntegrationClients.IdentityApiScope,
            ["Identity:IntegrationClients:ServiceClients:0:ClientSecret"] = G3ServiceSecret,
        };

    /// <summary>
    /// Development y Testing conservan el cliente mock y los fixtures; Production no.
    /// </summary>
    /// <param name="environmentName">Entorno del host.</param>
    /// <param name="expectsMockFixtures">Indica si se esperan cliente mock y personas sembradas.</param>
    [Theory]
    [InlineData("Development", true)]
    [InlineData("Testing", true)]
    [InlineData("Production", false)]
    public async Task MockFixturesAreOnlyAvailableInDevelopmentAndTesting(
        string environmentName,
        bool expectsMockFixtures)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await TokenValidationTests.OidcHost.CreateAsync(
            cancellationToken,
            configuration: Configuration,
            environmentName: environmentName);

        using var scope = host.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var mockClient = await applications.FindByClientIdAsync(MockClients.ClientId, cancellationToken);
        Assert.Equal(expectsMockFixtures, mockClient is not null);

        var database = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
        Assert.Equal(expectsMockFixtures, await database.MockPersonas.AnyAsync(cancellationToken));

        var serviceClient = await applications.FindByClientIdAsync(
            IntegrationClients.G3ServiceClientId,
            cancellationToken);
        Assert.NotNull(serviceClient);
        Assert.True(await applications.ValidateClientSecretAsync(
            serviceClient!,
            G3ServiceSecret,
            cancellationToken));
    }
}
