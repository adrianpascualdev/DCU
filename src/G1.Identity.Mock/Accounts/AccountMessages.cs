using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;

namespace G1.Identity.Mock.Accounts
{
    /// <summary>Envía correos de cuenta. Punto de sustitución por un proveedor real (D-010).</summary>
    internal interface IAccountMessageSender
    {
        /// <summary>Envía un correo.</summary>
        Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken);
    }

    /// <summary>Simula el envío escribiendo cada correo en un fichero local.</summary>
    internal sealed class LocalFolderMessageSender(IOptions<LocalAccountsOptions> options, TimeProvider time) : IAccountMessageSender
    {
        /// <inheritdoc />
        public async Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
        {
            var directory = Directory.CreateDirectory(options.Value.MessageDirectory!);
            var name = string.Create(
                CultureInfo.InvariantCulture,
                $"{time.GetUtcNow():yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.txt");
            await File.WriteAllTextAsync(
                Path.Combine(directory.FullName, name),
                $"Para: {recipient}\nAsunto: {subject}\n\n{body}\n",
                Encoding.UTF8,
                cancellationToken);
        }
    }
}
