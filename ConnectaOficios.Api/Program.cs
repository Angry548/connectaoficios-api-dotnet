using ConnectaOficios.Api.Bootstrap;
using ConnectaOficios.Api.Endpoints;
using ConnectaOficios.Api.Mappings;
using ConnectaOficios.Api.Observability;
using ConnectaOficios.Api.Security;
using ConnectaOficios.Api.Services.Admins;
using ConnectaOficios.Api.Services.Email;
using ConnectaOficios.Api.Services.Users;
using ConnectaOficios.Domain.Data;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

using Resend;
using Serilog;
using Serilog.Events;
using Log = Serilog.Log;

using System.Text;

var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
    ?? Environments.Production;
Log.Logger = new LoggerConfiguration()
    .Enrich.FromLogContext()
    .WriteTo.Console(new SafeJsonLogFormatter(environment))
    .CreateBootstrapLogger();

var stage = "Configuration";
WebApplication? application = null;
try
{
    Log.ForContext("Event", "Startup").Information("Starting API");

    var builder = WebApplication.CreateBuilder(args);

    builder.Logging.ClearProviders();
    builder.Host.UseSerilog((context, _, logger) => logger
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .Filter.ByExcluding(IsDuplicateDiagnostic)
        .WriteTo.Console(new SafeJsonLogFormatter(context.HostingEnvironment.EnvironmentName)));

    builder.Services.AddExceptionHandler<ApiExceptionHandler>();
    builder.Services.AddProblemDetails();
    builder.Services.AddApiHealthChecks();
    builder.Services.AddControllers();

    builder.Services.AddAutoMapper(cfg =>
    {
        cfg.AddProfile<MappingProfile>();
    });

    builder.Services.AddScoped<IUserServices, UserServices>();

    builder.Services.AddScoped<IAdminServices, AdminServices>();

    builder.Services.AddScoped<IJwtService, JwtService>();

    builder.Services.AddDbContext<ApplicationDbContext>(
        options =>
        {
            options.UseSqlServer(
                builder.Configuration.GetConnectionString(
                    "DefaultConnection"
                )
            );
        }
    );

    const string CorsPolicy =
        "ConnectaOficiosCors";

    builder.Services.AddCors(options =>
    {
        options.AddPolicy(
            CorsPolicy,
            policy =>
            {
                policy
                    .WithOrigins(
                        "http://localhost:5173",
                        "https://localhost:5173",
                        "http://127.0.0.1:5173",
                        "https://connectaoficios-portal-web.onrender.com"
                    )
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .WithExposedHeaders("X-Trace-Id");
            }
        );
    });

    builder.Services.AddEndpointsApiExplorer();

    builder.Services.AddSwaggerGen(options =>
    {
        options.AddSecurityDefinition(
            "Bearer",
            new OpenApiSecurityScheme
            {
                Type =
                    SecuritySchemeType.Http,

                Scheme =
                    "bearer",

                BearerFormat =
                    "JWT",

                Description =
                    "Ingrese el token JWT."
            }
        );

        options.AddSecurityRequirement(
            document =>
                new OpenApiSecurityRequirement
                {
                    [
                        new OpenApiSecuritySchemeReference(
                            "Bearer",
                            document
                        )
                    ] = []
                }
        );
    });

    var jwtKey =
        builder.Configuration[
            "Jwt:Key"
        ];

    if (
        string.IsNullOrWhiteSpace(
            jwtKey
        )
    )
    {
        throw new InvalidOperationException(
            "La clave JWT no está configurada."
        );
    }

    var jwtIssuer =
        builder.Configuration[
            "Jwt:Issuer"
        ];

    if (
        string.IsNullOrWhiteSpace(
            jwtIssuer
        )
    )
    {
        throw new InvalidOperationException(
            "El emisor JWT no está configurado."
        );
    }

    var jwtAudience =
        builder.Configuration[
            "Jwt:Audience"
        ];

    if (
        string.IsNullOrWhiteSpace(
            jwtAudience
        )
    )
    {
        throw new InvalidOperationException(
            "La audiencia JWT no está configurada."
        );
    }

    builder.Services
        .AddAuthentication(
            JwtBearerDefaults
                .AuthenticationScheme
        )
        .AddJwtBearer(options =>
        {
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    var id = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                    var role = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
                    var db = context.HttpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
                    if (!int.TryParse(id, out var userId) || !await db.Usuarios.AsNoTracking().AnyAsync(u =>
                        u.Id == userId && u.Estado == ConnectaOficios.Domain.Enums.EstadoUsuario.Activo && u.Rol.Nombre == role))
                        context.Fail("La cuenta ya no tiene acceso.");
                }
            };
            options.TokenValidationParameters =
                new TokenValidationParameters
                {
                    ValidateIssuer =
                        true,

                    ValidateAudience =
                        true,

                    ValidateLifetime =
                        true,

                    ValidateIssuerSigningKey =
                        true,

                    ValidIssuer =
                        jwtIssuer,

                    ValidAudience =
                        jwtAudience,

                    IssuerSigningKey =
                        new SymmetricSecurityKey(
                            Encoding.UTF8
                                .GetBytes(
                                    jwtKey
                                )
                        ),

                    ClockSkew =
                        TimeSpan.Zero
                };
        });

    builder.Services.AddAuthorization(
        options =>
        {
            options.AddPolicy(
                "Cliente",
                policy =>
                    policy.RequireRole(
                        "Cliente"
                    )
            );

            options.AddPolicy(
                "Trabajador",
                policy =>
                    policy.RequireRole(
                        "Trabajador"
                    )
            );

            options.AddPolicy(
                "Administrador",
                policy =>
                    policy.RequireRole(
                        "Administrador",
                        "AdministradorPrincipal"
                    )
            );

            options.AddPolicy(
                "AdministradorPrincipal",
                policy =>
                    policy.RequireRole(
                        "AdministradorPrincipal"
                    )
            );
        }
    );

    builder.Services.AddOptions();

    builder.Services.AddHttpClient<ResendClient>();

    builder.Services.Configure<ResendClientOptions>(
        options =>
        {
            options.ApiToken =
                builder.Configuration[
                    "Resend:ApiKey"
                ]
                ?? throw new InvalidOperationException(
                    "No se ha configurado Resend:ApiKey."
                );
        }
    );

    builder.Services.AddTransient<
        IResend,
        ResendClient
    >();

    builder.Services.AddScoped<
        IEmailService,
        EmailService
    >();

    if (builder.Configuration.GetValue<bool>("LocalTesting:EmailEnabled"))
    {
        if (!builder.Environment.IsEnvironment("Docker")) throw new InvalidOperationException("Correo local solo en Docker.");
        builder.Services.AddScoped<IEmailService, LocalEmailService>();
    }

    stage = "Build";
    var app = application = builder.Build();

    app.Lifetime.ApplicationStarted.Register(() =>
        Log.ForContext("Event", "Started").Information("API started"));
    app.Lifetime.ApplicationStopped.Register(() =>
        Log.ForContext("Event", "Stopped").Information("API stopped"));

    app.Use(RequestObservation.ApplyTraceAsync);
    app.UseSerilogRequestLogging(RequestObservation.ConfigureLogging);
    app.UseExceptionHandler();
    app.UseRouting();

    if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Docker"))
    {
        app.UseSwagger();

        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint(
                "/swagger/v1/swagger.json",
                "ConnectaOficios API .NET v1"
            );

            options.RoutePrefix =
                "swagger";
        });
    }

    app.UseHttpsRedirection();
    app.UseCors(CorsPolicy);
    app.UseAuthentication();
    app.UseAuthorization();

    app.MapApiHealthChecks();

    app.MapControllers();

    app.AddEndpoints();

    stage = "Bootstrap";
    await LocalTestSeed.RunAsync(app.Services, app.Configuration, app.Environment);

    await AdminBootstrapService
        .CreateInitialAdminAsync(
            app.Services,
            app.Configuration
        );

    stage = "Host";
    await app.StartAsync();
    await app.WaitForShutdownAsync();
}
catch (Exception error)
{
    Log.ForContext("Event", "StartupFailure")
        .ForContext("StartupStage", stage)
        .ForContext("ExceptionType", error.GetType().FullName)
        .ForContext("ExceptionOrigin", SafeJsonLogFormatter.Origin(error))
        .Fatal("API startup or host failed");
    Environment.ExitCode = 1;
}
finally
{
    try
    {
        if (application is not null)
            await application.DisposeAsync();
    }
    finally
    {
        Log.CloseAndFlush();
    }
}

static bool IsDuplicateDiagnostic(LogEvent log)
{
    var source = SafeJsonLogFormatter.Text(log, "SourceContext");
    if (source is "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware"
        or "Microsoft.Extensions.Diagnostics.HealthChecks.DefaultHealthCheckService")
        return true;

    if (log.Exception is null) return false;
    if (source == "Microsoft.Extensions.Hosting.Internal.Host") return true;

    // Las excepciones del proveedor durante una petición se registran en su evento HTTP.
    return SafeJsonLogFormatter.Text(log, "TraceId") is not null
        && (source?.StartsWith("Microsoft.EntityFrameworkCore.", StringComparison.Ordinal) == true
            || source == "Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerHandler");
}

public partial class Program { }
