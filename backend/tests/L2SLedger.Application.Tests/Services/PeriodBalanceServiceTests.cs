using FluentAssertions;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.Services;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Enums;
using Moq;

namespace L2SLedger.Application.Tests.Services;

/// <summary>
/// Testes do cálculo de snapshot de período (ADR-015, Requirement 6).
/// </summary>
public class PeriodBalanceServiceTests
{
    [Fact]
    public async Task CalculateBalanceSnapshotAsync_ReadsAllUsersForThePeriodWithoutUserFilter()
    {
        var transactionRepository = new Mock<ITransactionRepository>();
        var categoryRepository = new Mock<ICategoryRepository>();
        var category = new Category("Salário", CategoryType.Income);

        var expectedStart = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var expectedEnd = new DateTime(2026, 1, 31, 23, 59, 59, DateTimeKind.Utc);

        var transactions = new List<Transaction>
        {
            new("Pagamento", 300m, TransactionType.Income, new DateTime(2026, 1, 5), category.Id, Guid.NewGuid()),
            new("Mercado", 120m, TransactionType.Expense, new DateTime(2026, 1, 6), category.Id, Guid.NewGuid()),
        };

        transactionRepository
            .Setup(r => r.GetAllByPeriodAsync(
                It.Is<DateTime>(d => d == expectedStart),
                It.Is<DateTime>(d => d == expectedEnd),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(transactions);

        categoryRepository
            .Setup(r => r.GetByIdAsync(category.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(category);

        var sut = new PeriodBalanceService(transactionRepository.Object, categoryRepository.Object);

        var snapshot = await sut.CalculateBalanceSnapshotAsync(2026, 1);

        snapshot.TotalIncome.Should().Be(300m);
        snapshot.TotalExpense.Should().Be(120m);
        snapshot.NetBalance.Should().Be(180m);

        transactionRepository.Verify(
            r => r.GetByFiltersAsync(
                It.IsAny<Guid>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<Guid?>(),
                It.IsAny<TransactionType?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
