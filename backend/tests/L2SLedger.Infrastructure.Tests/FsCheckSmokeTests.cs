using FsCheck.Xunit;

namespace L2SLedger.Infrastructure.Tests;

/// <summary>
/// Teste de fumaça que confirma a integração do FsCheck.Xunit com xUnit 2.9.3 neste projeto.
/// </summary>
public class FsCheckSmokeTests
{
    [Property(MaxTest = 100)]
    public void Addition_is_commutative(int a, int b)
    {
        Assert.Equal(a + b, b + a);
    }
}
