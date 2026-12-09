using FluentAssertions;
using L2SLedger.Domain.Entities;
using L2SLedger.Infrastructure.Persistence;
using L2SLedger.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace L2SLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Testes do TransactionRepository com o provedor em memória do EF Core.
/// </summary>
public class TransactionRepositoryTests
{
    private static L2SLedgerDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<L2SLedgerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new L2SLedgerDbContext(options);
    }

    private static Transaction NewTransaction(
        Guid userId,
        DateTime date,
        decimal amount,
        TransactionType type = TransactionType.Expense)
    {
        return new Transaction("Lançamento de teste", amount, type, date, Guid.NewGuid(), userId);
    }

    [Fact]
    public async Task GetByFiltersAsync_WithEmptyUserId_ThrowsArgumentException()
    {
        await using var context = CreateContext();
        var sut = new TransactionRepository(context);

        var act = () => sut.GetByFiltersAsync(Guid.Empty, page: 1, pageSize: 10);

        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("userId");
    }

    [Fact]
    public async Task GetAllByPeriodAsync_ReturnsNonDeletedTransactionsOfAllUsersInsidePeriod()
    {
        await using var context = CreateContext();
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();

        var insideUserA = NewTransaction(userA, new DateTime(2026, 1, 10), 100m, TransactionType.Income);
        var lastDayUserB = NewTransaction(userB, new DateTime(2026, 1, 31), 40m);
        var dayBeforeUserB = NewTransaction(userB, new DateTime(2025, 12, 31), 5m);
        var dayAfterUserA = NewTransaction(userA, new DateTime(2026, 2, 1), 7m);
        var deletedUserB = NewTransaction(userB, new DateTime(2026, 1, 15), 9m);
        deletedUserB.MarkAsDeleted();

        context.Transactions.AddRange(
            insideUserA, lastDayUserB, dayBeforeUserB, dayAfterUserA, deletedUserB);
        await context.SaveChangesAsync();

        var sut = new TransactionRepository(context);
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 1, 31, 23, 59, 59, DateTimeKind.Utc);

        var result = await sut.GetAllByPeriodAsync(start, end);

        result.Select(t => t.Id).Should().BeEquivalentTo(new[] { insideUserA.Id, lastDayUserB.Id });
    }
}
