using L2SLedger.Application.Interfaces;
using L2SLedger.Domain.Constants;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Exceptions;

namespace L2SLedger.Application.UseCases.Auth;

/// <summary>
/// Valida que a renovação de sessão pertence ao dono do cookie.
/// Carrega o usuário pelo id do cookie e confere o Firebase UID do token e o status Active.
/// Conforme ADR-045 (refresh de sessão) e Requirement 2 da spec security-vulnerabilities-remediation.
/// </summary>
public sealed class RefreshSessionUseCase(IUserRepository users)
{
    private const string SessionExpiredMessage = "Sessão expirada. Realize login novamente.";

    /// <summary>
    /// Retorna o usuário do banco que pode ter a sessão renovada.
    /// </summary>
    /// <param name="firebaseUid">Uid do Firebase ID Token validado.</param>
    /// <param name="cookieUserId">Id do usuário presente na claim NameIdentifier do cookie.</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <exception cref="AuthenticationException">
    /// Lançada com AUTH_INVALID_TOKEN quando o usuário não existe, o Firebase UID diverge
    /// ou o status não é Active.
    /// </exception>
    public async Task<User> ExecuteAsync(string firebaseUid, Guid cookieUserId, CancellationToken cancellationToken = default)
    {
        var user = await users.GetByIdAsync(cookieUserId, cancellationToken);

        if (user is null)
        {
            throw new AuthenticationException(ErrorCodes.AUTH_INVALID_TOKEN, SessionExpiredMessage);
        }

        if (!string.Equals(user.FirebaseUid, firebaseUid, StringComparison.Ordinal))
        {
            throw new AuthenticationException(ErrorCodes.AUTH_INVALID_TOKEN, SessionExpiredMessage);
        }

        if (user.Status != UserStatus.Active)
        {
            throw new AuthenticationException(ErrorCodes.AUTH_INVALID_TOKEN, SessionExpiredMessage);
        }

        return user;
    }
}
