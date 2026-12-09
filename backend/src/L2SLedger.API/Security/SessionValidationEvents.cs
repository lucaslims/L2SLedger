using L2SLedger.Application.Interfaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

namespace L2SLedger.API.Security;

/// <summary>
/// Eventos do cookie de autenticação. Revalida o principal a cada requisição contra o banco,
/// para que suspensão, remoção e mudança de role tenham efeito imediato.
/// Registrado como <c>EventsType</c>, o que faz o ASP.NET Core ignorar <c>options.Events</c>;
/// por isso os redirecionamentos 401 e 403 ficam aqui.
/// </summary>
public sealed class SessionValidationEvents : CookieAuthenticationEvents
{
    private readonly IUserRepository _userRepository;

    public SessionValidationEvents(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    /// <summary>
    /// Carrega o usuário da claim NameIdentifier e rejeita o principal, encerrando o cookie,
    /// em qualquer decisão diferente de <see cref="SessionDecision.Accept"/>.
    /// </summary>
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var decision = SessionDecision.RejectInvalidClaim;

        if (principal is not null && SessionPrincipalEvaluator.TryGetUserId(principal, out var userId))
        {
            var user = await _userRepository.GetByIdAsync(userId, context.HttpContext.RequestAborted);
            decision = SessionPrincipalEvaluator.Evaluate(principal, user);
        }

        if (decision == SessionDecision.Accept)
        {
            return;
        }

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// Responde 401 em vez de redirecionar para a tela de login.
    /// </summary>
    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Responde 403 em vez de redirecionar para a página de acesso negado.
    /// </summary>
    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
