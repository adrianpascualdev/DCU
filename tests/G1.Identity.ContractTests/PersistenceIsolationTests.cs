using System.Net.Http.Json;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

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

            var role = await firstContext.Roles.FirstAsync(cancellationToken);
            role.Label = "Etiqueta aislada";
            await firstContext.SaveChangesAsync(cancellationToken);
            using var nextScope = first.Services.CreateScope();
            var nextContext = nextScope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            Assert.Equal(role.Label, (await nextContext.Roles.FindAsync([role.Code], cancellationToken))!.Label);
            Assert.NotEqual(role.Label, (await secondContext.Roles.FindAsync([role.Code], cancellationToken))!.Label);

            first.MapGet("/test/role-label", async (G1IdentityDbContext database, CancellationToken ct) =>
                Microsoft.AspNetCore.Http.Results.Json(await database.Roles.Where(item => item.Code == role.Code)
                    .Select(item => item.Label).SingleAsync(ct)));
            await first.StartAsync(cancellationToken);
            using var client = new HttpClient { BaseAddress = new Uri(first.Urls.Single()) };
            Assert.Equal(role.Label, await client.GetFromJsonAsync<string>("/test/role-label", cancellationToken));
            Assert.Equal(role.Label, await client.GetFromJsonAsync<string>("/test/role-label", cancellationToken));
        }

        [Fact]
        public async Task EmptyPersistenceNamesAreUniqueAndExplicitNameIsPreserved()
        {
            var services = new ServiceCollection().AddIdentityPersistence("");
            await using var first = services.BuildServiceProvider();
            await using var second = new ServiceCollection().AddIdentityPersistence("").BuildServiceProvider();
            await using var named = new ServiceCollection().AddIdentityPersistence("IdentityNamedFixture").BuildServiceProvider();
            using var firstScope = first.CreateScope();
            using var secondScope = second.CreateScope();
            using var namedScope = named.CreateScope();
            var firstDatabase = firstScope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            var secondDatabase = secondScope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            var options = namedScope.ServiceProvider.GetRequiredService<DbContextOptions<G1IdentityDbContext>>();
            var expected = new DbContextOptionsBuilder<G1IdentityDbContext>().UseInMemoryDatabase("IdentityNamedFixture").Options;
            Assert.Equal(expected.Extensions.Single(extension => extension.Info.IsDatabaseProvider).Info.LogFragment,
                options.Extensions.Single(extension => extension.Info.IsDatabaseProvider).Info.LogFragment);

            firstDatabase.Roles.Add(new G1.Identity.Mock.Persistence.Entities.Role { Code = "test_role" });
            await firstDatabase.SaveChangesAsync(TestContext.Current.CancellationToken);
            Assert.Empty(await secondDatabase.Roles.ToListAsync(TestContext.Current.CancellationToken));
            Assert.Single(firstScope.ServiceProvider.GetServices<IUserPermissionAssignmentService>());
            Assert.Single(firstScope.ServiceProvider.GetServices<IOpenIddictApplicationManager>());
            Assert.Single(firstScope.ServiceProvider.GetServices<IOpenIddictTokenManager>());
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
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var app = builder.Build();
            await app.UseMiddlewaresAsync(cancellationToken);
            return app;
        }
    }
}
