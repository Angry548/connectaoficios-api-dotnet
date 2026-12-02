using System.Text.Json;
using Serilog.Events;
using Serilog.Formatting;

namespace ConnectaOficios.Api.Observability;

internal sealed class SafeJsonLogFormatter(string environment) : ITextFormatter
{
    public const string Application = "ConnectaOficios.Api";

    public void Format(LogEvent log, TextWriter output)
    {
        var kind = Text(log, "Event") switch
        {
            "HttpRequest" => "HttpRequest",
            "Startup" => "Startup",
            "Started" => "Started",
            "Stopped" => "Stopped",
            "StartupFailure" => "StartupFailure",
            _ => "Framework"
        };

        var fields = new Dictionary<string, object?>
        {
            ["Timestamp"] = log.Timestamp.ToUniversalTime(),
            ["Level"] = log.Level.ToString(),
            ["Application"] = Application,
            ["Environment"] = environment,
            ["Event"] = kind
        };

        CopySymbol(log, fields, "TraceId");
        CopySymbol(log, fields, "SourceContext");
        CopySymbol(log, fields, "StartupStage");
        var exceptionType = Text(log, "ExceptionType") ?? log.Exception?.GetType().FullName;
        if (exceptionType is not null) fields["ExceptionType"] = exceptionType;
        var exceptionOrigin = Text(log, "ExceptionOrigin") ?? Origin(log.Exception);
        if (exceptionOrigin is not null) fields["ExceptionOrigin"] = exceptionOrigin;

        if (kind == "HttpRequest")
        {
            fields["RequestMethod"] = Text(log, "RequestMethod");
            fields["RequestPath"] = Text(log, "RequestPath");
            fields["StatusCode"] = Scalar(log, "StatusCode");
            fields["ElapsedMs"] = Scalar(log, "ElapsedMs");
        }
        if (log.Properties.TryGetValue("EventId", out var eventId) && eventId is StructureValue structure)
        {
            var id = structure.Properties.FirstOrDefault(property => property.Name == "Id")?.Value;
            if (id is ScalarValue { Value: int number }) fields["EventId"] = number;
        }

        // No incluir mensajes renderizados, excepciones completas, objetos ni propiedades de terceros.
        output.WriteLine(JsonSerializer.Serialize(fields));
    }

    internal static string? Origin(Exception? error)
    {
        var method = error?.TargetSite;
        return method?.DeclaringType?.FullName is { } type ? type + "." + method.Name : null;
    }

    internal static string? Text(LogEvent log, string key) => Scalar(log, key) as string;

    private static object? Scalar(LogEvent log, string key) =>
        log.Properties.TryGetValue(key, out var property) && property is ScalarValue scalar ? scalar.Value : null;

    private static void CopySymbol(LogEvent log, Dictionary<string, object?> fields, string key)
    {
        if (Text(log, key) is { Length: > 0 and <= 200 } value &&
            value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '-'))
            fields[key] = value;
    }
}
