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
dotnet run --project .\ms-auth\ms-auth.csproj
```

## Entidades

El contexto `AuthDbContext` administra las siguientes tablas:

| Entidad | Tabla | Relación |
|---|---|---|
| `User` | `users` | Tiene sesiones y roles |
| `UserSession` | `sessions` | Pertenece a un usuario |
| `Role` | `roles` | Tiene usuarios asociados |
| `UserRole` | `roles_users` | Tabla intermedia de muchos a muchos |

La migración inicial crea las tablas, sus claves foráneas e índices. También agrega los roles iniciales `admin` y `user`.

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