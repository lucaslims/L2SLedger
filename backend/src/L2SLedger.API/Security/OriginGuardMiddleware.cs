using L2SLedger.API.Configuration;
using Microsoft.Net.Http.Headers;

namespace L2SLedger.API.Security;

/// <summary>
/// Origin_Guard: recusa com 403 <c>AUTH_FORBIDDEN</c> os métodos que alteram estado quando
/// <c>Origin</c> (ou, na falta dele, <c>Referer</c>) não está em <c>Cors:AllowedOrigins</c>.
/// Deve ficar depois de <c>UseCors</c> e antes de <c>UseAuthentication</c>. Requirements 14.5 a 14.9.
/// </summary>
public sealed class OriginGuardMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IReadOnlyCollection<string> _allowedOrigins;

    /// <summary>
    /// A lista vem de <see cref="CorsOriginsProvider"/>, a mesma fonte da política "AllowFrontend".
    /// As dependências são resolvidas pelo DI, então o middleware é registrado sem argumentos.
    /// </summary>
    public OriginGuardMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        _allowedOrigins = CorsOriginsProvider.Get(configuration);
    }

    public async Task InvokeAsync(HttpContext context, ILogger<OriginGuardMiddleware> logger)
    {
        var method = context.Request.Method;
        var origin = context.Request.Headers[HeaderNames.Origin].ToString();
        var referer = context.Request.Headers[HeaderNames.Referer].ToString();

        if (OriginPolicy.IsAllowed(method, origin, referer, _allowedOrigins))
        {
            await _next(context);
            return;
        }

        logger.LogWarning(
            "Origin_Guard bloqueou {Method} vindo de origem fora de Cors:AllowedOrigins: {Origin}",
            method,
            string.IsNullOrEmpty(origin) ? referer : origin);

        await AuthForbiddenResponse.WriteAsync(context);
    }
}
