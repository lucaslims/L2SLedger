namespace L2SLedger.API.Security;

/// <summary>
/// Corpo JSON padrão da resposta 403 <c>AUTH_FORBIDDEN</c>. Compartilhado entre o
/// <c>UseStatusCodePages</c> e o Origin_Guard para que as duas respostas sejam idênticas.
/// </summary>
public static class AuthForbiddenResponse
{
    /// <summary>Código de erro devolvido no corpo.</summary>
    public const string ErrorCode = "AUTH_FORBIDDEN";

    /// <summary>Grava a resposta 403 com o corpo padrão.</summary>
    public static Task WriteAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";

        return context.Response.WriteAsJsonAsync(new
        {
            error = new
            {
                code = ErrorCode,
                message = "Acesso negado",
                timestamp = DateTime.UtcNow,
                traceId = context.TraceIdentifier
            }
        });
    }
}
