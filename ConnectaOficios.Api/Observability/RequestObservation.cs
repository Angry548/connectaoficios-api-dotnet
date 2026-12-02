using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Serilog.AspNetCore;
using Serilog.Context;
using Serilog.Events;

namespace ConnectaOficios.Api.Observability;

internal static class RequestObservation
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health";
    private const string TraceHeader = "X-Trace-Id";
    private static readonly object TraceKey = new();

    public static async Task ApplyTraceAsync(HttpContext context, RequestDelegate next)
    {
        var activity = Activity.Current;
        var traceId = activity is { IdFormat: ActivityIdFormat.W3C } && activity.TraceId != default
            ? activity.TraceId.ToHexString()
            : context.TraceIdentifier;

        context.Items[TraceKey] = traceId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[TraceHeader] = traceId;
            return Task.CompletedTask;
        });
        using (LogContext.PushProperty("TraceId", traceId))
            await next(context);
    }

    public static string TraceId(HttpContext context) => (string)context.Items[TraceKey]!;

    public static void ConfigureLogging(RequestLoggingOptions options)
    {
        options.IncludeQueryInRequestPath = false;
        options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} {StatusCode} in {ElapsedMs} ms";
        options.GetLevel = (context, _, error) =>
        {
            if (error is not null) return LogEventLevel.Error;
            if (context.Response.StatusCode == StatusCodes.Status499ClientClosedRequest) return LogEventLevel.Debug;
            if (NormalizedPath(context) is ReadyPath or LivePath)
                return context.Response.StatusCode == StatusCodes.Status200OK ? LogEventLevel.Debug : LogEventLevel.Warning;
            return context.Response.StatusCode switch
            {
                >= 500 => LogEventLevel.Error,
                >= 400 => LogEventLevel.Warning,
                _ => LogEventLevel.Information
            };
        };
        options.GetMessageTemplateProperties = (context, _, elapsed, status) =>
        [
            new("Event", new ScalarValue("HttpRequest")),
            new("RequestMethod", new ScalarValue(NormalizedMethod(context.Request.Method))),
            new("RequestPath", new ScalarValue(NormalizedPath(context))),
            new("StatusCode", new ScalarValue(status)),
            new("ElapsedMs", new ScalarValue(Math.Round(elapsed, 2)))
        ];
    }

    private static string NormalizedPath(HttpContext context)
    {
        var endpoint = context.Features.Get<IExceptionHandlerFeature>()?.Endpoint ?? context.GetEndpoint();
        return endpoint is RouteEndpoint { RoutePattern.RawText: { } template }
            ? "/" + template.TrimStart('/')
            : "(sin ruta)";
    }

    private static string NormalizedMethod(string method) => method switch
    {
        "GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "OPTIONS" or "HEAD" => method,
        _ => "OTHER"
    };
}
