using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Serilog;

namespace ConnectaOficios.Api.Observability;

internal static class ApiHealthEndpoints
{
    private const string ReadyTag = "ready";
    private const string LiveTag = "live";

    public static IServiceCollection AddApiHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck("process", () => HealthCheckResult.Healthy(), tags: [LiveTag, ReadyTag])
            .AddCheck<SqlServerHealthCheck>("sql-server", tags: [ReadyTag], timeout: TimeSpan.FromSeconds(3));
        return services;
    }

    public static void MapApiHealthChecks(this WebApplication app)
    {
        app.MapHealthChecks(RequestObservation.ReadyPath, Options(ReadyTag)).AllowAnonymous().ShortCircuit();
        app.MapHealthChecks(RequestObservation.LivePath, Options(LiveTag)).AllowAnonymous().ShortCircuit();
    }

    private static HealthCheckOptions Options(string tag) => new()
    {
        Predicate = registration => registration.Tags.Contains(tag),
        AllowCachingResponses = false,
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status503ServiceUnavailable,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
        },
        ResponseWriter = (context, report) =>
        {
            if (report.Status != HealthStatus.Healthy)
            {
                var exceptionType = report.Entries.Values
                    .Select(entry => entry.Exception?.GetType().FullName
                        ?? entry.Data.GetValueOrDefault("ExceptionType") as string)
                    .FirstOrDefault(type => type is not null);
                if (exceptionType is not null)
                    context.RequestServices.GetRequiredService<IDiagnosticContext>().Set("ExceptionType", exceptionType);
            }
            return context.Response.WriteAsJsonAsync(new
            {
                status = report.Status == HealthStatus.Healthy ? "Healthy" : "Unhealthy"
            }, context.RequestAborted);
        }
    };
}
