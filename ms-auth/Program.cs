using ms_auth.Services;
using ms_auth.Data;
using Microsoft.EntityFrameworkCore;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

var signingKey = builder.Configuration["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32)
{
    throw new InvalidOperationException("Jwt:SigningKey debe tener al menos 32 bytes UTF-8.");
}

builder.Services.AddSingleton(new JwtTokenOptions(
    signingKey,
    builder.Configuration["Jwt:Issuer"] ?? "pathfinder-ms-auth",
    builder.Configuration["Jwt:Audience"] ?? "pathfinder-bff"));

// Add services to the container.
builder.Services.AddGrpc();
builder.Services.AddScoped<AuthService>();
builder.Services.AddDbContext<AuthDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("AuthDatabase"),
        npgsql => npgsql.MigrationsAssembly(typeof(AuthDbContext).Assembly.FullName)));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
    db.Database.Migrate();
}

// Configure the HTTP request pipeline.
app.MapGrpcService<GreeterService>();
app.MapGrpcService<AuthService>();
app.MapGet("/", () => "Communication with gRPC endpoints must be made through a gRPC client. To learn how to create a client, visit: https://go.microsoft.com/fwlink/?linkid=2086909");

app.Run();
