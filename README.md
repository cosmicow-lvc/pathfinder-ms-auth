# pathfinder-ms-auth

Microservicio de autenticación desarrollado con ASP.NET Core, gRPC y Entity Framework Core.

## Requisitos

- .NET SDK 11
- PostgreSQL
- EF Core CLI

Instala la herramienta de migraciones si todavía no está disponible:

```powershell
dotnet tool install --global dotnet-ef --version 11.0.0
```

## Configuración de PostgreSQL

La cadena de conexión se obtiene de la variable de entorno `ConnectionStrings__AuthDatabase`. Los nombres de variables de entorno usan doble guion bajo (`__`) para representar niveles JSON.

```powershell
$env:ConnectionStrings__AuthDatabase = "Host=localhost;Port=5432;Database=pathfinder_auth;Username=postgres;Password=<password>"
$bytes = New-Object byte[] 32
[Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$env:Jwt__SigningKey = [Convert]::ToBase64String($bytes)
dotnet run --project .\ms-auth\ms-auth.csproj
```

`Jwt__SigningKey` es obligatorio y debe tener al menos 32 bytes UTF-8. Genéralo y guárdalo en un gestor de secretos para entornos persistentes; no lo agregues al repositorio. El emisor y la audiencia se pueden configurar con `Jwt__Issuer` y `Jwt__Audience` (por defecto, `pathfinder-ms-auth` y `pathfinder-bff`).

## Entidades

El contexto `AuthDbContext` administra las siguientes tablas:

| Entidad | Tabla | Relación |
|---|---|---|
| `User` | `users` | Tiene sesiones y roles |
| `UserSession` | `sessions` | Pertenece a un usuario |
| `Role` | `roles` | Tiene usuarios asociados |
| `UserRole` | `roles_users` | Tabla intermedia de muchos a muchos |

La migración inicial crea las tablas, sus claves foráneas e índices. También agrega los roles iniciales `admin` y `user`.

## Credenciales y sesiones

Las contraseñas se guardan usando BCrypt (factor de trabajo 12); se aceptan contraseñas de al menos 8 caracteres y hasta 72 bytes UTF-8. Los emails se validan, recortan y normalizan a minúsculas antes de guardarse; el índice único de PostgreSQL evita duplicados para los registros del servicio.

Los usuarios y las sesiones se persisten en PostgreSQL. El access token es un JWT HS256 con una vigencia de 15 minutos; en la base de datos se guarda su hash SHA-256, nunca el token en texto plano. El refresh token también se guarda como hash y tiene una vigencia independiente de 7 días; al refrescar, se revoca y rota por uno nuevo. Después de desplegar una versión con cambios de esquema, aplica las migraciones pendientes antes de iniciar el servicio.

## Migraciones

Crear una nueva migración después de modificar el modelo:

```powershell
dotnet ef migrations add NombreDeLaMigracion --project .\ms-auth\ms-auth.csproj --startup-project .\ms-auth\ms-auth.csproj --context AuthDbContext
```

Aplicar las migraciones pendientes:

```powershell
dotnet ef database update --project .\ms-auth\ms-auth.csproj --startup-project .\ms-auth\ms-auth.csproj --context AuthDbContext
```

Revertir a una migración específica:

```powershell
dotnet ef database update NombreDeLaMigracion --project .\ms-auth\ms-auth.csproj --startup-project .\ms-auth\ms-auth.csproj --context AuthDbContext
```

Eliminar la última migración que todavía no fue aplicada:

```powershell
dotnet ef migrations remove --project .\ms-auth\ms-auth.csproj --startup-project .\ms-auth\ms-auth.csproj --context AuthDbContext
```

## Ejecutar el servicio

```powershell
dotnet run --project .\ms-auth\ms-auth.csproj
```

## Ejecutar con Docker

Construye la imagen desde la raíz del repositorio:

```powershell
docker build -f Dockerfile-ms-auth -t pathfinder-ms-auth .
```

Ejecuta el contenedor; los secretos y la conexión a PostgreSQL se pasan por variables de entorno:

```powershell
docker run --rm -p 8080:8080 `
  -e ConnectionStrings__AuthDatabase="Host=host.docker.internal;Port=55432;Database=pathfinder_auth;Username=postgres;Password=postgres" `
  -e Jwt__SigningKey="<clave-base64-de-al-menos-32-bytes>" `
  pathfinder-ms-auth
```

## Pruebas unitarias y cobertura

Las pruebas de `AuthService` usan xUnit, Moq y una base SQLite en memoria aislada por prueba. Ejecuta las pruebas desde la raíz del repositorio:

```powershell
dotnet test .\ms-auth.Tests\ms-auth.Tests.csproj
```

Para generar el reporte de cobertura Cobertura con Coverlet:

```powershell
dotnet test .\ms-auth.Tests\ms-auth.Tests.csproj --collect:"XPlat Code Coverage"
```

El archivo `coverage.cobertura.xml` se genera en una carpeta GUID dentro de `ms-auth.Tests\TestResults`. Los resultados de cobertura son reportes generados y no se guardan en el repositorio.
