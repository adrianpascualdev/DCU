using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba el aislamiento de los hosts que usan la persistencia InMemory predeterminada.
    /// </summary>
    public sealed class PersistenceIsolationTests
    {
        /// <summary>
        /// Inicializa simultáneamente dos hosts y verifica que cada uno tiene su propia tienda de fixtures.
        /// </summary>
        [Fact]
        public async Task DefaultPersistenceIsIsolatedAcrossConcurrentHosts()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var first = await CreateHostAsync(cancellationToken);
            await using var second = await CreateHostAsync(cancellationToken);

            using var firstScope = first.Services.CreateScope();
            using var secondScope = second.Services.CreateScope();
            var firstContext = firstScope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            var secondContext = secondScope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();

            Assert.Equal(10, await firstContext.Roles.CountAsync(cancellationToken));
            Assert.Equal(10, await secondContext.Roles.CountAsync(cancellationToken));
            Assert.NotSame(firstContext, secondContext);
        }

        private static async Task<WebApplication> CreateHostAsync(CancellationToken cancellationToken)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = Array.Empty<string>(),
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = "Testing",
            });
            builder.Configuration.AddJsonFile(
                Path.Combine(AppContext.BaseDirectory, "appsettings.mock.json"),
                optional: false);
            builder.Configure().ConfigureIdentityHost();

            var app = builder.Build();
            await app.UseMiddlewaresAsync(cancellationToken);
            return app;
        }
    }
}
