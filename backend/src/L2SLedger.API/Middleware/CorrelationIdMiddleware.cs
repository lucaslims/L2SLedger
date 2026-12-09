using System.Text.RegularExpressions;
using Serilog.Context;

namespace L2SLedger.API.Middleware;

/// <summary>
/// Middleware para gerenciar Correlation ID em requisições.
/// Conforme ADR-006: Correlação de requisições via Correlation ID.
/// Requirement 13.1 e 13.2: só aceita o valor recebido quando ele casa com <c>^[A-Za-z0-9-]{1,64}$</c>;
/// caso contrário gera um novo identificador.
/// 
/// NOTA: Este middleware fica na camada API pois depende de HttpContext,
/// que é um conceito da camada de apresentação (Clean Architecture).
/// </summary>
public class CorrelationIdMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;
    private const string CorrelationIdHeader = "X-Correlation-Id";

    private static readonly Regex ValidCorrelationIdPattern = new(
        "^[A-Za-z0-9-]{1,64}$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    public CorrelationIdMiddleware(
        RequestDelegate next,
        ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = GetOrCreateCorrelationId(context);
        context.Response.Headers[CorrelationIdHeader] = correlationId;

        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            _logger.LogDebug("Request iniciado com CorrelationId: {CorrelationId}", correlationId);
            await _next(context);
        }
    }

    private static string GetOrCreateCorrelationId(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(CorrelationIdHeader, out var existingId)
            && IsValidCorrelationId(existingId.ToString()))
        {
            return existingId.ToString();
        }

        return Guid.NewGuid().ToString("N");
    }

    private static bool IsValidCorrelationId(string candidate)
    {
        if (string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        try
        {
            return ValidCorrelationIdPattern.IsMatch(candidate);
        }
        catch (RegexMatchTimeoutException)
        {
            // Entrada que estoura o timeout não é aceita; o middleware gera um novo valor.
            return false;
        }
    }
}

/// <summary>
/// Extension methods para registrar o middleware.
/// </summary>
public static class CorrelationIdMiddlewareExtensions
{
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<CorrelationIdMiddleware>();
    }
}
