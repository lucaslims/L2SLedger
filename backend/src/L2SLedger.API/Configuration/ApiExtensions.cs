using Microsoft.AspNetCore.RateLimiting;
using L2SLedger.API.Middleware;
using L2SLedger.API.Security;

namespace L2SLedger.API.Configuration;

/// <summary>
/// Configurações de API (CORS, Swagger, Controllers, Exception Handling).
/// Conforme ADR-018 (CORS), ADR-021 (Modelo de erros).
/// </summary>
public static class ApiExtensions
{
    /// <summary>
    /// Configura CORS para permitir frontend.
    /// </summary>
    public static IServiceCollection AddCorsConfiguration(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var allowedOrigins = CorsOriginsProvider.Get(configuration).ToArray();

        services.AddCors(options =>
        {
            options.AddPolicy("AllowFrontend", policy =>
            {
                policy.WithOrigins(allowedOrigins)
                    .AllowAnyMethod()
                    .AllowAnyHeader()
                    .AllowCredentials();  // Necessário para cookies
            });
        });

        return services;
    }

    /// <summary>
    /// Configura Swagger/OpenAPI.
    /// </summary>
    public static IServiceCollection AddSwaggerConfiguration(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen();

        return services;
    }

    /// <summary>
    /// Configura Controllers e exception handling global.
    /// </summary>
    public static IServiceCollection AddControllersConfiguration(this IServiceCollection services)
    {
        services.AddControllers();
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();

        return services;
    }

    /// <summary>
    /// Configura pipeline de middleware da API.
    /// </summary>
    public static WebApplication UseApiConfiguration(this WebApplication app)
    {
        // Cabeçalhos encaminhados devem vir antes de qualquer middleware que leia IP, esquema ou host
        app.UseForwardedHeaders();

        // Exception handler deve vir primeiro
        app.UseExceptionHandler();

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        // Status code pages para retornar erros padronizados em JSON
        app.UseStatusCodePages(async context =>
        {
            var response = context.HttpContext.Response;
            if (response.StatusCode == 401)
            {
                response.ContentType = "application/json";
                await response.WriteAsJsonAsync(new
                {
                    error = new
                    {
                        code = "AUTH_UNAUTHORIZED",
                        message = "Usuário não autenticado",
                        timestamp = DateTime.UtcNow,
                        traceId = context.HttpContext.TraceIdentifier
                    }
                });
            }
            else if (response.StatusCode == 403)
            {
                await AuthForbiddenResponse.WriteAsync(context.HttpContext);
            }
        });

        // HTTPS é terminado pelo proxy reverso (Caddy) — não usar HttpsRedirection no container
        // Configurar CORS
        app.UseCors("AllowFrontend");

        // Origin_Guard depois do CORS e antes da autenticação: bloqueia CSRF por origem cruzada (Requirement 14)
        app.UseMiddleware<OriginGuardMiddleware>();

        // Usar autenticação nativa do ASP.NET Core (ADR-002, ADR-004)
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        app.MapControllers();

        return app;
    }
}
