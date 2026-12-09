namespace L2SLedger.Infrastructure.Identity;

/// <summary>
/// Rejeição de um Firebase ID Token expressa sem tipos do Firebase Admin SDK.
/// <see cref="FirebaseIdTokenVerifierAdapter"/> converte <c>FirebaseAuthException</c> nesta exceção,
/// e <see cref="FirebaseAuthService"/> a mapeia para <c>AUTH_INVALID_TOKEN</c>.
/// </summary>
public sealed class FirebaseTokenRejectedException : Exception
{
    /// <param name="message">Motivo da rejeição, copiado da exceção original do SDK.</param>
    /// <param name="isRevoked">Verdadeiro quando o token foi revogado (<c>AuthErrorCode.RevokedIdToken</c>).</param>
    /// <param name="innerException">Exceção original do SDK, mantida para diagnóstico.</param>
    public FirebaseTokenRejectedException(string message, bool isRevoked, Exception? innerException = null)
        : base(message, innerException)
    {
        IsRevoked = isRevoked;
    }

    /// <summary>Verdadeiro quando o Firebase rejeitou o token por revogação.</summary>
    public bool IsRevoked { get; }
}
