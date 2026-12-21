using G1.Identity.Mock.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using G1.Identity.Mock.Fixtures;

namespace G1.Identity.Mock.Persistence
{
    /// <summary>
    /// Extensiones y utilidades para la persistencia del mock de identidad.
    /// </summary>
    public static class PersistenceExtensions
    {
        /// <summary>
        /// Registra el contexto de base de datos, el servicio de permisos directos de usuario
        /// y la configuración de OpenIddict relacionada con la persistencia.
        /// </summary>
        /// <param name="services">La colección de servicios.</param>
        /// <param name="databaseName">Nombre de la base de datos InMemory para aislamiento.</param>
        /// <param name="sqlitePath">Fichero SQLite; si se indica, sustituye a InMemory y los datos persisten.</param>
        /// <returns>La colección de servicios configurada.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="services"/> es nulo.
        /// </exception>
        public static IServiceCollection AddIdentityPersistence(
            this IServiceCollection services,
            string? databaseName = null,
            string? sqlitePath = null)
        {
            ArgumentNullException.ThrowIfNull(services);

            var resolvedDatabaseName = string.IsNullOrEmpty(databaseName)
                ? $"G1IdentityMock_{Guid.NewGuid():N}"
                : databaseName;

            services.AddDbContext<G1IdentityDbContext>(options =>
            {
                if (string.IsNullOrWhiteSpace(sqlitePath))
                {
                    options.UseInMemoryDatabase(resolvedDatabaseName);
                }
                else
                {
                    options.UseSqlite(new SqliteConnectionStringBuilder { DataSource = sqlitePath }.ConnectionString);
                }

                options.UseOpenIddict();
            });

            services.AddUserPermissionAssignments();

            // Configuración de OpenIddict Core para usar este DbContext y deshabilitar operaciones masivas
            // DisableBulkOperations() es obligatorio porque InMemory no soporta ExecuteUpdate/ExecuteDelete (ADR-0002).
            services.AddOpenIddict()
                .AddCore(options =>
                {
                    options.UseEntityFrameworkCore()
                           .UseDbContext<G1IdentityDbContext>()
                           .DisableBulkOperations();
                });

            return services;
        }

        /// <summary>
        /// Registra el servicio compartido <see cref="IUserPermissionAssignmentService"/> (D-018)
        /// de forma agnóstica al proveedor de base de datos configurado en <see cref="G1IdentityDbContext"/>.
        /// </summary>
        /// <param name="services">La colección de servicios.</param>
        /// <returns>La colección de servicios configurada.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="services"/> es nulo.
        /// </exception>
        public static IServiceCollection AddUserPermissionAssignments(this IServiceCollection services)
        {
            ArgumentNullException.ThrowIfNull(services);

            services.AddScoped<IUserPermissionAssignmentService>(provider =>
                new UserPermissionAssignmentService(
                    provider.GetRequiredService<G1IdentityDbContext>(),
                    provider.GetService<TimeProvider>() ?? TimeProvider.System,
                    provider.GetService<IAuditService>(),
                    provider.GetService<ILogger<UserPermissionAssignmentService>>()));

            return services;
        }

        /// <summary>
        /// Inicializa el esquema de la base de datos en memoria y registra advertencias de volatilidad.
        /// </summary>
        /// <param name="serviceProvider">El proveedor de servicios de la aplicación.</param>
        /// <exception cref="ArgumentNullException">Se produce cuando <paramref name="serviceProvider"/> es nulo.</exception>
        public static async Task InitializePersistenceAsync(
            IServiceProvider serviceProvider,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(serviceProvider);

            using var scope = serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            var logger = scope.ServiceProvider.GetRequiredService<ILogger<G1IdentityDbContext>>();

            // Asegurar la creación del esquema InMemory (no soporta migraciones)
            await context.Database.EnsureCreatedAsync(cancellationToken);
            if (!context.Database.IsInMemory())
            {
                return;
            }

            logger.LogWarning("PERSISTENCIA VOLÁTIL ACTIVADA: Se está utilizando EF Core InMemory. Los datos no se persistirán y se perderán al reiniciar la aplicación (ADR-0002).");
        }

        /// <summary>
        /// Inicializa de forma síncrona el esquema de la base de datos en memoria.
        /// </summary>
        /// <param name="serviceProvider">Proveedor de servicios de la aplicación.</param>
        /// <exception cref="ArgumentNullException">Se produce cuando <paramref name="serviceProvider"/> es nulo.</exception>
        public static void InitializePersistence(IServiceProvider serviceProvider)
        {
            ArgumentNullException.ThrowIfNull(serviceProvider);

            using var scope = serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            var logger = scope.ServiceProvider.GetRequiredService<ILogger<G1IdentityDbContext>>();

            context.Database.EnsureCreated();
            logger.LogWarning("PERSISTENCIA VOLÁTIL ACTIVADA: Se está utilizando EF Core InMemory. Los datos no se persistirán y se perderán al reiniciar la aplicación (ADR-0002).");
        }

        /// <summary>
        /// Carga los fixtures de identidad necesarios para el host del mock.
        /// </summary>
        /// <param name="serviceProvider">Proveedor de servicios de la aplicación.</param>
        /// <param name="cancellationToken">Token de cancelación de la inicialización.</param>
        /// <exception cref="ArgumentNullException">Se produce cuando <paramref name="serviceProvider"/> es nulo.</exception>
        public static Task InitializeSeedDataAsync(
            IServiceProvider serviceProvider,
            CancellationToken cancellationToken = default)
        {
            return InitializeSeedDataAsync(serviceProvider, environment: null, cancellationToken);
        }

        /// <summary>
        /// Carga los fixtures de identidad solo cuando el entorno es Development o Testing.
        /// </summary>
        /// <param name="serviceProvider">Proveedor de servicios de la aplicación.</param>
        /// <param name="environment">Entorno del host.</param>
        /// <param name="cancellationToken">Token de cancelación de la inicialización.</param>
        /// <returns>Una tarea que representa la operación asíncrona.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="serviceProvider"/> es nulo.
        /// </exception>
        public static async Task InitializeSeedDataAsync(
            IServiceProvider serviceProvider,
            IHostEnvironment? environment,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(serviceProvider);

            using var scope = serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            await SeedData.EnsureSeedDataAsync(context, environment, cancellationToken);
        }
    }
}
