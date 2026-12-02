# Sesiones renovables

El access token conserva `Jwt:ExpirationMinutes` (120 minutos por defecto). Configure `Jwt:RefreshTokenExpirationDays` para la vigencia deslizante del refresh token (30 días por defecto). Cada renovación consume el token anterior; el cliente debe guardar ambos tokens nuevos de forma segura. El cierre de sesión revoca el refresh token proporcionado. Cambiar o restablecer la contraseña revoca las sesiones renovables activas.

La migración `AddRefreshTokens` crea la tabla `RefreshTokens`, sus índices y una clave foránea a `Usuarios`. Antes de desplegar, genere y revise el SQL con `dotnet ef migrations script --project ConnectaOficios.Domain --startup-project ConnectaOficios.Api` y aplique la migración mediante el procedimiento de cambios de la base de datos correspondiente. La configuración JWT y la conexión deben proporcionarse en el entorno; no se aplica ninguna migración automáticamente desde estas instrucciones.

Para limitar el crecimiento, programe una tarea de mantenimiento de base de datos que elimine por lotes los registros cuya `FechaExpiracion` sea anterior al período de retención decidido por el equipo, incluidos los revocados antiguos. Conserve los registros que se necesiten para auditoría y pruebe primero el procedimiento en un entorno no productivo. No se incluye borrado automático en esta modificación.
