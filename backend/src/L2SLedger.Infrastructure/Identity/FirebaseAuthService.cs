using L2SLedger.Application.Interfaces;
using L2SLedger.Domain.Constants;
using L2SLedger.Domain.Exceptions;
using Microsoft.Extensions.Logging;

namespace L2SLedger.Infrastructure.Identity;

/// <summary>
/// Implementação do serviço de autenticação Firebase.
/// Conforme ADR-001, ADR-002 e ADR-007 (resiliência).
/// </summary>
public class FirebaseAuthService : IFirebaseAuthService
{
    private readonly ILogger<FirebaseAuthService> _logger;
    private readonly IFirebaseIdTokenVerifier _tokenVerifier;
    private readonly TimeSpan _tokenValidationTimeout = TimeSpan.FromSeconds(5);

    /// <param name="logger">Logger do serviço.</param>
    /// <param name="tokenVerifier">
    /// Verificador de ID Tokens. Em produção, o registro em DI passa <see cref="FirebaseIdTokenVerifierAdapter"/>
    /// sobre <c>FirebaseAuth.DefaultInstance</c>.
    /// </param>
    public FirebaseAuthService(ILogger<FirebaseAuthService> logger, IFirebaseIdTokenVerifier tokenVerifier)
    {
        _logger = logger;
        _tokenVerifier = tokenVerifier;
    }

    public async Task<FirebaseUserData> ValidateTokenAsync(string idToken, CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogInformation("Validando token Firebase");

            // Criar timeout para validação (ADR-007: resiliência)
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_tokenValidationTimeout);

            // checkRevoked: true consulta o usuário no Firebase e rejeita tokens emitidos antes
            // de uma revogação. O adaptador traduz essa rejeição para FirebaseTokenRejectedException
            // (IsRevoked = true), que o catch abaixo mapeia para AUTH_INVALID_TOKEN.
            var decodedToken = await _tokenVerifier
                .VerifyIdTokenAsync(idToken, checkRevoked: true, cts.Token);

            _logger.LogInformation("Token Firebase validado com sucesso para UID {Uid}", decodedToken.Uid);

            // Extrair email verified
            var emailVerified = decodedToken.Claims.TryGetValue("email_verified", out var emailVerifiedClaim)
                && emailVerifiedClaim is bool verified && verified;

            // Extrair nome (pode vir de diferentes claims)
            string? displayName = null;
            if (decodedToken.Claims.TryGetValue("name", out var nameClaim))
            {
                displayName = nameClaim?.ToString();
            }

            // Extrair email
            var email = decodedToken.Claims.TryGetValue("email", out var emailClaim)
                ? emailClaim?.ToString()
                : null;

            if (string.IsNullOrWhiteSpace(email))
            {
                throw new AuthenticationException(
                    ErrorCodes.AUTH_INVALID_TOKEN,
                    "Token Firebase não contém email válido");
            }

            return new FirebaseUserData
            {
                Uid = decodedToken.Uid,
                Email = email!,
                DisplayName = displayName,
                EmailVerified = emailVerified
            };
        }
        catch (FirebaseTokenRejectedException ex)
        {
            // Revogado (IsRevoked) e inválido ou expirado recebem o mesmo código AUTH_INVALID_TOKEN.
            _logger.LogWarning(ex, "Token Firebase inválido: {Reason}", ex.Message);

            throw new AuthenticationException(
                ErrorCodes.AUTH_INVALID_TOKEN,
                "Token de autenticação inválido ou expirado",
                ex);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError("Timeout ao validar token Firebase");

            throw new AuthenticationException(
                ErrorCodes.AUTH_INVALID_TOKEN,
                "Timeout ao validar token de autenticação");
        }
    }
}
