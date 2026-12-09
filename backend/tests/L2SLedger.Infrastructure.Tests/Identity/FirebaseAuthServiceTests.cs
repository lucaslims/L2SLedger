using L2SLedger.Domain.Constants;
using L2SLedger.Domain.Exceptions;
using L2SLedger.Infrastructure.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace L2SLedger.Infrastructure.Tests.Identity;

/// <summary>
/// Testes do <see cref="FirebaseAuthService"/> com um verificador dublê de <see cref="IFirebaseIdTokenVerifier"/>.
/// </summary>
public class FirebaseAuthServiceTests
{
    private const string IdToken = "id-token-de-teste";
    private const string InvalidTokenMessage = "Token de autenticação inválido ou expirado";

    [Fact]
    public async Task ValidateTokenAsync_CallsVerifierWithCheckRevokedTrue()
    {
        // Arrange: o dublê registra a chamada e interrompe a validação com uma exceção sentinela
        var verifier = new Mock<IFirebaseIdTokenVerifier>();
        verifier
            .Setup(v => v.VerifyIdTokenAsync(IdToken, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Interrompe a validação no dublê."));

        var service = new FirebaseAuthService(NullLogger<FirebaseAuthService>.Instance, verifier.Object);

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ValidateTokenAsync(IdToken, CancellationToken.None));

        // Assert
        verifier.Verify(v => v.VerifyIdTokenAsync(IdToken, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidateTokenAsync_WhenVerifierRejectsToken_ThrowsInvalidTokenCode(bool isRevoked)
    {
        // Arrange: o dublê rejeita o token com a exceção neutra, revogado (true) ou não (false)
        var rejection = new FirebaseTokenRejectedException("Rejeição de teste.", isRevoked);
        var verifier = new Mock<IFirebaseIdTokenVerifier>();
        verifier
            .Setup(v => v.VerifyIdTokenAsync(IdToken, true, It.IsAny<CancellationToken>()))
            .ThrowsAsync(rejection);

        var service = new FirebaseAuthService(NullLogger<FirebaseAuthService>.Instance, verifier.Object);

        // Act
        var exception = await Assert.ThrowsAsync<AuthenticationException>(
            () => service.ValidateTokenAsync(IdToken, CancellationToken.None));

        // Assert
        Assert.Equal(ErrorCodes.AUTH_INVALID_TOKEN, exception.Code);
        Assert.Equal(InvalidTokenMessage, exception.Message);
        Assert.Same(rejection, exception.InnerException);
    }
}
