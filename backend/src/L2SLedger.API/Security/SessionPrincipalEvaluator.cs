using System.Security.Claims;
using L2SLedger.Domain.Entities;

namespace L2SLedger.API.Security;

/// <summary>
/// Resultado da revalidação de uma sessão de cookie contra o estado do usuário no banco.
/// </summary>
public enum SessionDecision
{
    /// <summary>Principal válido: usuário existe, está Active e mantém as mesmas roles.</summary>
    Accept,

    /// <summary>Claim NameIdentifier ausente ou que não é um GUID.</summary>
    RejectInvalidClaim,

    /// <summary>Usuário inexistente ou com Id diferente da claim.</summary>
    RejectUserNotFound,

    /// <summary>Status do usuário diferente de Active.</summary>
    RejectNotActive,

    /// <summary>Conjunto de roles do banco diferente do conjunto de claims Role do cookie.</summary>
    RejectRolesChanged
}

/// <summary>
/// Decisão de validade de sessão como função pura, sem I/O.
/// Usada por <see cref="SessionValidationEvents"/> a cada requisição autenticada.
/// </summary>
public static class SessionPrincipalEvaluator
{
    /// <summary>
    /// Lê a claim NameIdentifier do principal e a converte em GUID.
    /// </summary>
    public static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId)
    {
        var rawValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(rawValue, out userId);
    }

    /// <summary>
    /// Decide se o principal do cookie continua válido frente ao usuário carregado do banco.
    /// </summary>
    /// <param name="principal">Principal extraído do cookie.</param>
    /// <param name="user">Usuário com o Id da claim, ou null quando não foi encontrado.</param>
    public static SessionDecision Evaluate(ClaimsPrincipal principal, User? user)
    {
        if (!TryGetUserId(principal, out var claimUserId))
        {
            return SessionDecision.RejectInvalidClaim;
        }

        if (user is null || user.Id != claimUserId)
        {
            return SessionDecision.RejectUserNotFound;
        }

        if (user.Status != UserStatus.Active)
        {
            return SessionDecision.RejectNotActive;
        }

        var claimRoles = principal.FindAll(ClaimTypes.Role)
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.Ordinal);

        var userRoles = user.Roles.ToHashSet(StringComparer.Ordinal);

        if (!claimRoles.SetEquals(userRoles))
        {
            return SessionDecision.RejectRolesChanged;
        }

        return SessionDecision.Accept;
    }
}
