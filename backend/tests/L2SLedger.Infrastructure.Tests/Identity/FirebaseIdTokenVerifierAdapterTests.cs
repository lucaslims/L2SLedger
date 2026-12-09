using L2SLedger.Infrastructure.Identity;
using Xunit;

namespace L2SLedger.Infrastructure.Tests.Identity;

/// <summary>
/// Testes do <see cref="FirebaseIdTokenVerifierAdapter"/> sem Firebase real.
/// </summary>
public class FirebaseIdTokenVerifierAdapterTests
{
    [Fact]
    public async Task VerifyIdTokenAsync_WhenSdkNotInitialized_ThrowsInvalidOperationException()
    {
        // Arrange: sem AbstractFirebaseAuth (SDK não inicializado)
        var adapter = new FirebaseIdTokenVerifierAdapter(null);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => adapter.VerifyIdTokenAsync("token-de-teste", true, CancellationToken.None));
    }
}
