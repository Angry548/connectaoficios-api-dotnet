# Observabilidad de la API .NET

La API escribe un objeto JSON por línea en la salida estándar. `Serilog.AspNetCore` 8.0.3 integra `ILogger`, el logger de arranque y el middleware de solicitudes en .NET 8. El mismo destino recoge los eventos de inicio, parada y fallos críticos de arranque.

- Las solicitudes normales usan `Information`, los 4xx usan `Warning` y los 5xx inesperados usan `Error`. Las solicitudes canceladas se registran en `Debug` cuando el servidor puede identificarlas.
- Las comprobaciones de salud correctas usan `Debug` y las fallidas usan `Warning`.
- Configura el nivel en `Serilog:MinimumLevel` en `appsettings.json`, en el archivo del entorno o con una variable como `Serilog__MinimumLevel__Default=Debug`.

Cada petición comparte el valor de `X-Trace-Id` con su evento `HttpRequest` en los logs. Se usa la traza W3C de ASP.NET Core cuando está disponible y el identificador del servidor en los demás casos. Las excepciones inesperadas devuelven HTTP 500 y `application/problem+json` con `title`, `status`, un `detail` genérico y `traceId`. Las validaciones y la autorización conservan sus respuestas.

Los logs contienen exclusivamente campos permitidos, como la plantilla de ruta, el estado, la duración y el tipo de excepción cuando corresponde. Se omiten cuerpos, URL sin normalizar, parámetros, cabeceras de entrada, mensajes internos de excepción y datos de credenciales. Para diagnosticar un fallo, busca el valor de `X-Trace-Id` en la salida JSON.

## Comprobaciones locales

Desde la raíz de `Api.net`, restaura, compila y arranca con la configuración local existente.

```powershell
dotnet restore .\ConnectaOficios.Api\ConnectaOficios.Api.csproj
dotnet build .\ConnectaOficios.Api\ConnectaOficios.Api.csproj --no-restore
.\reports\local\Start-DotNetDev.ps1
```

Desde otra terminal:

```powershell
curl.exe -i http://localhost:8080/health
curl.exe -i http://localhost:8080/health/live
curl.exe -i http://localhost:8080/api/users/me
```

- `/health` realiza una consulta ligera contra SQL Server. Devuelve `200 {"status":"Healthy"}` o `503 {"status":"Unhealthy"}`. Un estado degradado también se representa como `503`.
- Las comprobaciones existentes que esperen `status: "OK"` o el campo `api` deberán adoptar el nuevo contrato cuando vuelvan a utilizarse.
- `/health/live` solo comprueba que el proceso responde. Ambos endpoints son anónimos, devuelven JSON sin caché y se atienden antes de la redirección a HTTPS.
- `/api/users/me` devuelve `401` sin JWT. Busca su `X-Trace-Id` en la consola. Si quieres ver también los eventos de salud correctos, activa el nivel `Debug`.
- Para comprobar un fallo de SQL Server, arranca una instancia aislada en otro puerto, sin inicialización y con `ConnectionStrings__DefaultConnection` de ese proceso apuntando a un puerto de loopback cerrado. Consulta ambos endpoints de salud en esa instancia.
- Al detener la API con Ctrl+C, la consola registra el evento `Stopped`.

## Integración futura con AWS

En ECS, el contenedor puede enviar stdout a CloudWatch Logs y usar `/health/live` para la comprobación del proceso. El balanceador puede usar `/health` y exigir HTTP 200 para dirigir tráfico únicamente a instancias con acceso a SQL Server. Los niveles de log se pueden inyectar mediante variables del entorno.
