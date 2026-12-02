using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace ConnectaOficios.Api.Observability;

internal sealed class ApiExceptionHandler(IProblemDetailsService problems, IDiagnosticContext diagnostics) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken cancellationToken)
    {
        if (context.RequestAborted.IsCancellationRequested &&
            error is OperationCanceledException or IOException)
        {
            context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        diagnostics.Set("ExceptionType", error.GetType().FullName);
        if (SafeJsonLogFormatter.Origin(error) is { } origin)
            diagnostics.Set("ExceptionOrigin", origin);

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        var problem = new ProblemDetails
        {
            Title = "Error interno del servidor",
            Status = StatusCodes.Status500InternalServerError,
            Detail = "No se pudo completar la solicitud."
        };
        problem.Extensions["traceId"] = RequestObservation.TraceId(context);

        if (!await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem }))
            await context.Response.WriteAsJsonAsync(problem, options: null,
                contentType: "application/problem+json", cancellationToken: cancellationToken);
        return true;
    }
}
