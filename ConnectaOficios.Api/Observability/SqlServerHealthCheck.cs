using System.Data.Common;
using ConnectaOficios.Domain.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ConnectaOficios.Api.Observability;

internal sealed class SqlServerHealthCheck(ApplicationDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            command.CommandTimeout = 2;

            return await command.ExecuteScalarAsync(cancellationToken) is 1
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy();
        }
        catch (DbException error)
        {
            // Conservar el tipo para el registro HTTP y omitir el mensaje del proveedor.
            return HealthCheckResult.Unhealthy(data: new Dictionary<string, object>
            {
                ["ExceptionType"] = error.GetType().FullName!
            });
        }
    }
}
