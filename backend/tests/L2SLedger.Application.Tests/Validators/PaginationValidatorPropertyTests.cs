using FsCheck;
using FsCheck.Xunit;
using L2SLedger.Application.DTOs.Exports;
using L2SLedger.Application.DTOs.Periods;
using L2SLedger.Application.DTOs.Users;
using L2SLedger.Application.Validators.Exports;
using L2SLedger.Application.Validators.Periods;
using L2SLedger.Application.Validators.Users;

namespace L2SLedger.Application.Tests.Validators;

/// <summary>
/// Teste de propriedade dos validadores de paginação (Page e PageSize) contra a regra bicondicional:
/// o validador aceita se e somente se Page &gt;= 1 e 1 &lt;= PageSize &lt;= 100 (Requirement 12.1).
/// </summary>
public class PaginationValidatorPropertyTests
{
    private const int MaxPageSize = 100;

    // Feature: security-vulnerabilities-remediation, Property 6: Validação de paginação
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(PaginationArbitraries) })]
    public void Pagination_validators_accept_exactly_the_valid_pairs(int page, int pageSize)
    {
        var expected = IsValidPagination(page, pageSize);

        var usersResult = new GetUsersRequestValidator()
            .ValidateAsync(new GetUsersRequest { Page = page, PageSize = pageSize })
            .GetAwaiter()
            .GetResult();

        var exportsResult = new GetExportsRequestValidator()
            .ValidateAsync(new GetExportsRequest { Page = page, PageSize = pageSize })
            .GetAwaiter()
            .GetResult();

        var periodsResult = new GetPeriodsRequestValidator()
            .ValidateAsync(new GetPeriodsRequest(Page: page, PageSize: pageSize))
            .GetAwaiter()
            .GetResult();

        Assert.Equal(expected, usersResult.IsValid);
        Assert.Equal(expected, exportsResult.IsValid);
        Assert.Equal(expected, periodsResult.IsValid);
    }

    private static bool IsValidPagination(int page, int pageSize) =>
        page >= 1 && pageSize >= 1 && pageSize <= MaxPageSize;
}

/// <summary>
/// Gerador de inteiros de todo o domínio de <see cref="int"/>, com metade dos casos em valores de
/// borda (int.MinValue, 0, 1, 100, 101, int.MaxValue) e metade distribuída uniformemente.
/// </summary>
public static class PaginationArbitraries
{
    private static readonly int[] Boundaries =
    [
        int.MinValue, int.MinValue + 1, -1, 0, 1, 2, 99, 100, 101, int.MaxValue - 1, int.MaxValue,
    ];

    // Gen.Choose(int.MinValue, int.MaxValue) estoura o cálculo de intervalo interno do FsCheck.
    // Montar os 32 bits a partir de duas metades de 16 bits cobre todo o domínio de int sem estouro.
    private static readonly Gen<int> UniformInt32Gen =
        from high in Gen.Choose(0, ushort.MaxValue)
        from low in Gen.Choose(0, ushort.MaxValue)
        select unchecked((int)(((uint)high << 16) | (uint)low));

    private static readonly Gen<int> Int32Gen = Gen.Frequency(
        Tuple.Create(1, Gen.Elements(Boundaries)),
        Tuple.Create(1, UniformInt32Gen));

    public static Arbitrary<int> Int32Domain() => Arb.From(Int32Gen);
}
