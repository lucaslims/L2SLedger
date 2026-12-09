using System.Numerics;
using FsCheck;
using FsCheck.Xunit;
using L2SLedger.Infrastructure.Persistence;

namespace L2SLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Teste de propriedade de <see cref="Pagination.Offset"/>: para qualquer página e qualquer tamanho de página
/// de 32 bits, o deslocamento nunca é negativo e coincide com o modelo de referência, calculado com
/// <see cref="BigInteger"/> e saturado em <see cref="int.MaxValue"/>.
/// </summary>
public class PaginationOffsetPropertyTests
{
    // Feature: security-vulnerabilities-remediation, Property 7: Deslocamento de paginação nunca negativo
    /// <summary>
    /// **Validates: Requirements 12.3**
    /// </summary>
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(PaginationOffsetArbitraries) })]
    public void Offset_IsNeverNegative_AndMatchesReferenceModel(int page, int pageSize)
    {
        var offset = Pagination.Offset(page, pageSize);

        Assert.True(offset >= 0, $"deslocamento negativo: {offset} (page={page}, pageSize={pageSize})");
        Assert.True(offset <= int.MaxValue, $"deslocamento acima de int.MaxValue (page={page}, pageSize={pageSize})");
        Assert.Equal(ReferenceOffset(page, pageSize), offset);

        if (page <= 1)
        {
            Assert.Equal(0, offset);
        }

        if (page >= 1 && pageSize >= 1 && (long)(page - 1) * pageSize <= int.MaxValue)
        {
            Assert.Equal((page - 1) * pageSize, offset);
        }
    }

    /// <summary>
    /// Modelo de referência: página abaixo de 1 vale 1, tamanho negativo vale 0, o produto é exato
    /// (sem estouro) e o resultado é limitado a <see cref="int.MaxValue"/>.
    /// </summary>
    private static int ReferenceOffset(int page, int pageSize)
    {
        BigInteger effectivePage = Math.Max(page, 1);
        BigInteger effectiveSize = Math.Max(pageSize, 0);
        BigInteger exact = (effectivePage - 1) * effectiveSize;

        return exact > int.MaxValue ? int.MaxValue : (int)exact;
    }
}

/// <summary>
/// Gerador de inteiros para o teste de deslocamento. Um terço dos casos cobre todo o domínio de 32 bits,
/// montado a partir de duas metades de 16 bits. Os demais casos são valores pequenos, que produzem
/// deslocamentos sem saturação, e valores de borda perto do limite em que o produto estoura <c>int</c>.
/// </summary>
public static class PaginationOffsetArbitraries
{
    private static readonly int[] Boundaries =
    [
        int.MinValue, int.MinValue + 1, -1, 0, 1, 2, 46340, 46341, 65536, int.MaxValue - 1, int.MaxValue,
    ];

    // Gen.Choose(int.MinValue, int.MaxValue) estoura o cálculo de intervalo interno do FsCheck 2.16.6.
    private static readonly Gen<int> UniformInt32Gen =
        from high in Gen.Choose(0, ushort.MaxValue)
        from low in Gen.Choose(0, ushort.MaxValue)
        select unchecked((int)(((uint)high << 16) | (uint)low));

    private static readonly Gen<int> Int32Gen = Gen.Frequency(
        Tuple.Create(2, UniformInt32Gen),
        Tuple.Create(1, Gen.Choose(-5, 1000)),
        Tuple.Create(1, Gen.Elements(Boundaries)));

    public static Arbitrary<int> Int32Domain() => Arb.From(Int32Gen);
}
