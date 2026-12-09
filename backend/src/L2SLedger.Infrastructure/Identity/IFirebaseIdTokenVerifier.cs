using FirebaseAdmin.Auth;

namespace L2SLedger.Infrastructure.Identity;

/// <summary>
/// Costura para a verificação de Firebase ID Tokens.
/// <see cref="AbstractFirebaseAuth"/> não tem métodos virtuais, então os testes de
/// <see cref="FirebaseAuthService"/> usam um dublê desta interface.
/// </summary>
public interface IFirebaseIdTokenVerifier
{
    /// <summary>
    /// Valida o ID Token. Com <paramref name="checkRevoked"/> verdadeiro, tokens revogados são rejeitados.
    /// Rejeições são lançadas como <see cref="FirebaseTokenRejectedException"/>; revogação tem
    /// <see cref="FirebaseTokenRejectedException.IsRevoked"/> verdadeiro (<see cref="AuthErrorCode.RevokedIdToken"/> no SDK).
    /// </summary>
    Task<FirebaseToken> VerifyIdTokenAsync(string idToken, bool checkRevoked, CancellationToken cancellationToken);
}
