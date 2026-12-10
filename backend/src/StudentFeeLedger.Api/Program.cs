using Dapper;
using Npgsql;
using StudentFeeLedger.Api.Data;
using StudentFeeLedger.Api.Endpoints;
using StudentFeeLedger.Api.Infrastructure;
using StudentFeeLedger.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ---- Configuration (all overridable with environment variables) ----
//   POSTGRES_CONNECTION  Npgsql connection string        (or ConnectionStrings__Postgres)
//   REDIS_CONNECTION     StackExchange.Redis config      (or ConnectionStrings__Redis); empty = run without cache
//   CORS_ORIGINS         comma separated origins, or *   (default: the local Vite dev/preview origins)
//   ASPNETCORE_URLS      listen address                  (default: http://localhost:8080)
var postgres = builder.Configuration["POSTGRES_CONNECTION"]
               ?? builder.Configuration.GetConnectionString("Postgres")
               ?? "Host=localhost;Port=5432;Database=student_fee_ledger;Username=postgres;Password=postgres";
var redis = builder.Configuration["REDIS_CONNECTION"]
            ?? builder.Configuration.GetConnectionString("Redis")
            ?? "localhost:6379";

if (string.IsNullOrWhiteSpace(builder.Configuration["ASPNETCORE_URLS"]) && string.IsNullOrWhiteSpace(builder.Configuration["URLS"]))
    builder.WebHost.UseUrls("http://localhost:8080");

DefaultTypeMap.MatchNamesWithUnderscores = true;

var dataSource = new NpgsqlDataSourceBuilder(postgres).Build();
builder.Services.AddSingleton(dataSource);
builder.Services.AddSingleton(new PostgresSettings(postgres));

if (string.IsNullOrWhiteSpace(redis))
    builder.Services.AddSingleton<ICacheService, NoCacheService>();
else
    builder.Services.AddSingleton<ICacheService>(sp =>
        new RedisCacheService(redis, sp.GetRequiredService<ILogger<RedisCacheService>>()));

builder.Services.AddSingleton<CatalogService>();
builder.Services.AddSingleton<StudentService>();
builder.Services.AddSingleton<PaymentService>();
builder.Services.AddSingleton<ReportService>();
builder.Services.AddHostedService<SchemaMigrator>();

// Swagger / OpenAPI: interactive API documentation at /swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o => o.SwaggerDoc("v1", new() { Title = "Student Fee & Due Ledger API", Version = "v1" }));

builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddProblemDetails();

var origins = (builder.Configuration["CORS_ORIGINS"] ?? "http://localhost:5173,http://127.0.0.1:5173,http://localhost:4173,http://localhost:3000")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    if (origins.Contains("*")) p.AllowAnyOrigin();
    else p.WithOrigins(origins);
    p.AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("X-Total-Count");
}));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages(); // plain problem+json for 404/405 etc.
app.UseCors();
app.UseSwagger();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "Student Fee & Due Ledger API v1"));

app.MapGet("/", () => Results.Ok(new { service = "Student Fee & Due Ledger API", status = "ok", docs = "/swagger" }));
app.MapGet("/health", async (NpgsqlDataSource ds, ICacheService cache) =>
{
    var dbOk = false;
    try
    {
        await using var conn = await ds.OpenConnectionAsync();
        dbOk = await conn.ExecuteScalarAsync<int>("SELECT 1") == 1;
    }
    catch { /* reported below */ }

    var cacheOk = await cache.PingAsync();
    var body = new { status = dbOk ? "ok" : "unavailable", database = dbOk, cache = cache.Enabled ? (cacheOk ? "up" : "down (degraded, still serving)") : "disabled" };
    return dbOk ? Results.Ok(body) : Results.Json(body, statusCode: 503);
});
app.MapLedgerApi();

app.Run();

public partial class Program;
