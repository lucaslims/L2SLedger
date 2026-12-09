using AutoMapper;
using FluentAssertions;
using L2SLedger.Application.Mappers;
using L2SLedger.Application.Services;
using L2SLedger.Application.UseCases.Periods;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Enums;
using L2SLedger.Infrastructure.Persistence;
using L2SLedger.Infrastructure.Persistence.Repositories;
using L2SLedger.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace L2SLedger.Infrastructure.Tests.Persistence;

/// <summary>
/// Teste de integração do fechamento de período (Requirements 6.1 e 6.5).
/// Percorre o caminho de produção do fechamento: <see cref="ClosePeriodUseCase"/>,
/// <see cref="PeriodBalanceService"/>, <see cref="TransactionRepository"/>,
/// <see cref="CategoryRepository"/> e <see cref="FinancialPeriodRepository"/>,
/// sobre o provedor em memória do EF Core.
/// </summary>
public class PeriodCloseIntegrationTests
{
    private static L2SLedgerDbContext CreateContext(string databaseName, InMemoryDatabaseRoot root)
    {
        var options = new DbContextOptionsBuilder<L2SLedgerDbContext>()
            .UseInMemoryDatabase(databaseName, root)
            .Options;

        return new L2SLedgerDbContext(options);
    }

    private static IMapper CreateMapper()
    {
        var config = new MapperConfiguration(
            cfg => cfg.AddProfile<FinancialPeriodMappingProfile>(),
            NullLoggerFactory.Instance);

        return config.CreateMapper();
    }

    [Fact]
    public async Task ClosePeriod_WithTransactionsFromTwoUsers_StoresTotalsEqualToSumsOfCountedTransactions()
    {
        // Arrange: banco compartilhado entre os contextos de semeadura, fechamento e leitura.
        var databaseName = Guid.NewGuid().ToString();
        var root = new InMemoryDatabaseRoot();
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var closingUserId = Guid.NewGuid();

        var salary = new Category("Salário", CategoryType.Income);
        var groceries = new Category("Mercado", CategoryType.Expense);
        var period = new FinancialPeriod(2026, 1);

        // Lançamentos dentro do período e não excluídos: somam no snapshot.
        var incomeUserA = new Transaction("Salário A", 1000.00m, TransactionType.Income,
            new DateTime(2026, 1, 5), salary.Id, userA);
        var expenseUserA = new Transaction("Mercado A", 300.00m, TransactionType.Expense,
            new DateTime(2026, 1, 10), groceries.Id, userA);
        var incomeUserB = new Transaction("Freelance B", 250.50m, TransactionType.Income,
            new DateTime(2026, 1, 20), salary.Id, userB);
        var expenseUserB = new Transaction("Mercado B", 120.25m, TransactionType.Expense,
            new DateTime(2026, 1, 31), groceries.Id, userB);

        // Lançamento excluído logicamente dentro do período: não pode somar.
        var deletedExpenseUserB = new Transaction("Mercado B excluído", 999.00m, TransactionType.Expense,
            new DateTime(2026, 1, 15), groceries.Id, userB);
        deletedExpenseUserB.MarkAsDeleted();

        await using (var seedContext = CreateContext(databaseName, root))
        {
            seedContext.Categories.AddRange(salary, groceries);
            seedContext.FinancialPeriods.Add(period);
            seedContext.Transactions.AddRange(
                incomeUserA, expenseUserA, incomeUserB, expenseUserB, deletedExpenseUserB);
            await seedContext.SaveChangesAsync();
        }

        var countedTransactions = new[] { incomeUserA, expenseUserA, incomeUserB, expenseUserB };
        var expectedIncome = countedTransactions
            .Where(t => t.Type == TransactionType.Income)
            .Sum(t => t.Amount);
        var expectedExpense = countedTransactions
            .Where(t => t.Type == TransactionType.Expense)
            .Sum(t => t.Amount);

        // Guarda contra semeadura vazia ou incorreta: os valores das somas são conhecidos.
        expectedIncome.Should().Be(1250.50m);
        expectedExpense.Should().Be(420.25m);

        // Act: fechamento com o caminho de produção, em um contexto separado como no escopo de requisição.
        await using (var closeContext = CreateContext(databaseName, root))
        {
            var useCase = new ClosePeriodUseCase(
                new FinancialPeriodRepository(closeContext),
                new PeriodBalanceService(
                    new TransactionRepository(closeContext),
                    new CategoryRepository(closeContext)),
                CreateMapper(),
                NullLogger<ClosePeriodUseCase>.Instance);

            await useCase.ExecuteAsync(period.Id, closingUserId);
        }

        // Assert: leitura do valor gravado em outro contexto, sem rastreamento.
        await using var verifyContext = CreateContext(databaseName, root);
        var stored = await verifyContext.FinancialPeriods
            .AsNoTracking()
            .SingleAsync(p => p.Id == period.Id);

        stored.IsClosed().Should().BeTrue();
        stored.TotalIncome.Should().NotBe(0m);
        stored.TotalExpense.Should().NotBe(0m);
        stored.TotalIncome.Should().Be(expectedIncome);
        stored.TotalExpense.Should().Be(expectedExpense);
        stored.NetBalance.Should().Be(expectedIncome - expectedExpense);
    }
}
