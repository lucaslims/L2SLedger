using System.Security.Claims;
using System.Threading.RateLimiting;
using L2SLedger.API.Contracts;
using L2SLedger.Domain.Constants;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;

namespace L2SLedger.API.Configuration;

/// <summary>
/// Políticas de rate limiting de exportações. Requirement 12.5.
/// </summary>
public static class RateLimitingExtensions
{
    /// <summary>
    /// Limite de pedidos de exportação por usuário em uma janela de um minuto.
    /// </summary>
    public const int ExportsPermitLimit = 5;

    /// <summary>
    /// Registra a política "exports": janela fixa de um minuto, sem fila, particionada pelo
    /// usuário autenticado. Sem usuário na requisição, a partição usa o IP da conexão.
    /// </summary>
    public static RateLimiterOptions AddExportsPolicy(this RateLimiterOptions options)
    {
        options.AddPolicy("exports", context => RateLimitPartition.GetFixedWindowLimiter(
            ResolveExportsPartitionKey(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = ExportsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

        return options;
    }

    /// <summary>
    /// Rejeições do rate limiter, de qualquer política, respondem 429 com o contrato ErrorResponse
    /// e o código SYS_RATE_LIMIT_EXCEEDED, no mesmo formato dos demais erros da API.
    /// </summary>
    public static RateLimiterOptions AddStandardRejectionResponse(this RateLimiterOptions options)
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = async (context, cancellationToken) =>
        {
            var httpContext = context.HttpContext;
            httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

            var error = ErrorResponse.Create(
                ErrorCodes.SYS_RATE_LIMIT_EXCEEDED,
                "Muitas requisições em pouco tempo. Tente novamente em instantes.",
                traceId: httpContext.TraceIdentifier);

            await httpContext.Response.WriteAsJsonAsync(error, cancellationToken);
        };

        return options;
    }

    /// <summary>
    /// Chave de partição: o id do usuário autenticado (claim NameIdentifier) ou, na falta dele,
    /// o IP remoto da conexão. Os prefixos separam os dois espaços de chave.
    /// </summary>
    public static string ResolveExportsPartitionKey(HttpContext context)
    {
        var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            return $"user:{userId}";
        }

        var remoteIp = context.Connection.RemoteIpAddress?.ToString();
        return remoteIp is not null ? $"ip:{remoteIp}" : "unknown";
    }
}
