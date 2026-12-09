using FluentAssertions;
using L2SLedger.Infrastructure.Persistence;

namespace L2SLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Exemplos de <see cref="Pagination.Offset"/> para páginas inválidas, normais e valores grandes.
/// </summary>
public class PaginationTests
{
    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(int.MinValue, 10)]
    public void Offset_PageBelowOne_TreatsPageAsOne(int page, int pageSize)
    {
        Pagination.Offset(page, pageSize).Should().Be(0);
    }

    [Fact]
    public void Offset_NormalPage_SkipsPreviousPages()
    {
        Pagination.Offset(1, 10).Should().Be(0);
        Pagination.Offset(2, 10).Should().Be(10);
        Pagination.Offset(3, 25).Should().Be(50);
    }

    [Fact]
    public void Offset_PageSizeIntMaxValueOnFirstPage_ReturnsZero()
    {
        Pagination.Offset(1, int.MaxValue).Should().Be(0);
    }

    [Fact]
    public void Offset_SecondPageWithIntMaxValue_ReturnsIntMaxValueWithoutOverflow()
    {
        Pagination.Offset(2, int.MaxValue).Should().Be(int.MaxValue);
    }

    [Fact]
    public void Offset_LargePageAndPageSize_ClampsToIntMaxValue()
    {
        Pagination.Offset(3, int.MaxValue).Should().Be(int.MaxValue);
        Pagination.Offset(int.MaxValue, int.MaxValue).Should().Be(int.MaxValue);
    }

    [Fact]
    public void Offset_NonPositivePageSize_ReturnsZero()
    {
        Pagination.Offset(5, 0).Should().Be(0);
        Pagination.Offset(5, -10).Should().Be(0);
    }
}
