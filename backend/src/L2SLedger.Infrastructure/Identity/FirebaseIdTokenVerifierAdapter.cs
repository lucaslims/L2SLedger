using FirebaseAdmin.Auth;

namespace L2SLedger.Infrastructure.Identity;

/// <summary>
/// Implementa <see cref="IFirebaseIdTokenVerifier"/> delegando para o Firebase Admin SDK.
/// Se o SDK não foi inicializado, <paramref name="firebaseAuth"/> é nulo e a validação falha
/// com <see cref="InvalidOperationException"/>.
/// Rejeições do SDK (<see cref="FirebaseAuthException"/>) viram <see cref="FirebaseTokenRejectedException"/>,
/// assim o restante da Infrastructure não depende do tipo de exceção do SDK.
/// </summary>
public sealed class FirebaseIdTokenVerifierAdapter(AbstractFirebaseAuth? firebaseAuth) : IFirebaseIdTokenVerifier
{
    public async Task<FirebaseToken> VerifyIdTokenAsync(string idToken, bool checkRevoked, CancellationToken cancellationToken)
    {
        var auth = firebaseAuth
            ?? throw new InvalidOperationException(
                "Firebase Admin SDK não foi inicializado. " +
                "Verifique se Firebase:CredentialPath está configurado e o arquivo de credenciais existe.");

        try
        {
            return await auth.VerifyIdTokenAsync(idToken, checkRevoked, cancellationToken);
        }
        catch (FirebaseAuthException ex)
        {
            throw new FirebaseTokenRejectedException(
                ex.Message,
                isRevoked: ex.AuthErrorCode == AuthErrorCode.RevokedIdToken,
                innerException: ex);
        }
    }
}
