using FsCheck;
using FsCheck.Xunit;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.Services;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Enums;

namespace L2SLedger.Application.Tests.Services;

/// <summary>
/// Teste de propriedade do snapshot de período contra um modelo de referência independente
/// (Requirements 6.1, 6.3 e 6.5).
/// </summary>
public class PeriodBalanceSnapshotPropertyTests
{
    // Feature: security-vulnerabilities-remediation, Property 5: Snapshot igual ao modelo de referência
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(PeriodSnapshotArbitraries) })]
    public void Snapshot_matches_reference_model(PeriodScenario scenario)
    {
        var userIds = Enumerable.Range(0, PeriodSnapshotArbitraries.UserCount)
            .Select(_ => Guid.NewGuid())
            .ToArray();

        var categories = Enumerable.Range(0, PeriodSnapshotArbitraries.CategoryCount)
            .Select(i => new Category($"Categoria {i}", CategoryType.Expense))
            .ToArray();

        var monthStart = new DateTime(scenario.Year, scenario.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        var transactions = scenario.Transactions
            .Select(spec =>
            {
                var transaction = new Transaction(
                    description: "Lançamento de teste",
                    amount: spec.AmountCents / 100m,
                    type: spec.IsIncome ? TransactionType.Income : TransactionType.Expense,
                    transactionDate: monthStart.AddDays(spec.DayOffset),
                    categoryId: categories[spec.CategoryIndex].Id,
                    userId: userIds[spec.UserIndex]);

                if (spec.IsDeleted)
                {
                    transaction.MarkAsDeleted();
                }

                return transaction;
            })
            .ToList();

        var transactionRepository = new InMemoryTransactionRepository(transactions);
        var categoryRepository = new InMemoryCategoryRepository(categories);
        var sut = new PeriodBalanceService(transactionRepository, categoryRepository);

        var snapshot = sut.CalculateBalanceSnapshotAsync(scenario.Year, scenario.Month).GetAwaiter().GetResult();

        var expected = ReferenceTotals(scenario);
        Assert.Equal(expected.Income, snapshot.TotalIncome);
        Assert.Equal(expected.Expense, snapshot.TotalExpense);
        Assert.Equal(expected.Income - expected.Expense, snapshot.NetBalance);
    }

    /// <summary>
    /// Modelo de referência: soma direta das transações não excluídas cuja data cai no mês,
    /// de todos os usuários. Não usa o repositório dublê nem o serviço testado.
    /// </summary>
    private static (decimal Income, decimal Expense) ReferenceTotals(PeriodScenario scenario)
    {
        decimal income = 0m;
        decimal expense = 0m;

        foreach (var spec in scenario.Transactions)
        {
            if (spec.IsDeleted)
            {
                continue;
            }

            var date = new DateTime(scenario.Year, scenario.Month, 1).AddDays(spec.DayOffset);
            if (date.Year != scenario.Year || date.Month != scenario.Month)
            {
                continue;
            }

            var amount = spec.AmountCents / 100m;
            if (spec.IsIncome)
            {
                income += amount;
            }
            else
            {
                expense += amount;
            }
        }

        return (income, expense);
    }

    /// <summary>
    /// Repositório de transações em memória. Segue a regra de <c>GetAllByPeriodAsync</c> do
    /// <c>TransactionRepository</c> de produção. <c>GetByFiltersAsync</c> falha com
    /// <see cref="ArgumentException"/> para <see cref="Guid.Empty"/>, como em produção, e
    /// com <see cref="NotSupportedException"/> para qualquer outro dono, porque o snapshot
    /// não deve chamá-lo.
    /// </summary>
    private sealed class InMemoryTransactionRepository : ITransactionRepository
    {
        private const string NotUsedMessage = "Não usado pelo snapshot de período.";

        private readonly IReadOnlyList<Transaction> _transactions;

        public InMemoryTransactionRepository(IReadOnlyList<Transaction> transactions)
        {
            _transactions = transactions;
        }

        public Task<List<Transaction>> GetAllByPeriodAsync(
            DateTime start,
            DateTime end,
            CancellationToken cancellationToken = default)
        {
            var startDate = ToUtcDate(start);
            var endDate = ToUtcDate(end);

            var result = _transactions
                .Where(t => !t.IsDeleted && t.TransactionDate >= startDate && t.TransactionDate <= endDate)
                .ToList();

            return Task.FromResult(result);
        }

        public Task<(List<Transaction> transactions, int totalCount)> GetByFiltersAsync(
            Guid userId,
            int page,
            int pageSize,
            Guid? categoryId = null,
            TransactionType? type = null,
            DateTime? startDate = null,
            DateTime? endDate = null,
            CancellationToken cancellationToken = default)
        {
            if (userId == Guid.Empty)
            {
                throw new ArgumentException(
                    "userId não pode ser Guid.Empty. Use GetAllByPeriodAsync para ler transações de todos os usuários.",
                    nameof(userId));
            }

            throw new NotSupportedException(NotUsedMessage);
        }

        public Task AddAsync(Transaction transaction, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task UpdateAsync(Transaction transaction, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<Dictionary<(Guid CategoryId, TransactionType Type), decimal>> GetBalanceByCategoryAsync(
            Guid userId,
            DateTime startDate,
            DateTime endDate,
            Guid? categoryId = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<decimal> GetBalanceBeforeDateAsync(
            Guid userId,
            DateTime beforeDate,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<Dictionary<DateTime, (decimal Income, decimal Expense)>> GetDailyBalancesAsync(
            Guid userId,
            DateTime startDate,
            DateTime endDate,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<List<Transaction>> GetTransactionsWithCategoryAsync(
            Guid userId,
            DateTime startDate,
            DateTime endDate,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        private static DateTime ToUtcDate(DateTime value) =>
            DateTime.SpecifyKind(value.Date, DateTimeKind.Utc);
    }

    /// <summary>
    /// Repositório de categorias em memória. Devolve as categorias informadas pelo id.
    /// </summary>
    private sealed class InMemoryCategoryRepository : ICategoryRepository
    {
        private const string NotUsedMessage = "Não usado pelo snapshot de período.";

        private readonly Dictionary<Guid, Category> _categories;

        public InMemoryCategoryRepository(IEnumerable<Category> categories)
        {
            _categories = categories.ToDictionary(c => c.Id);
        }

        public Task<Category?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_categories.TryGetValue(id, out var category) ? category : null);

        public Task<IReadOnlyList<Category>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<IReadOnlyList<Category>> GetByParentIdAsync(Guid? parentId, bool includeInactive = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<IReadOnlyList<Category>> GetRootCategoriesAsync(bool includeInactive = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<IReadOnlyList<Category>> GetByTypeAsync(CategoryType type, bool includeInactive = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<bool> ExistsAsync(string name, Guid? parentCategoryId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<Category> AddAsync(Category category, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task UpdateAsync(Category category, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);

        public Task<int> CountSubCategoriesAsync(Guid parentId, bool activeOnly = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(NotUsedMessage);
    }
}

/// <summary>
/// Lançamento gerado para o teste do snapshot. <c>DayOffset</c> é contado a partir do dia 1 do mês.
/// </summary>
public sealed record TransactionSpec(
    int UserIndex,
    int DayOffset,
    int AmountCents,
    bool IsIncome,
    bool IsDeleted,
    int CategoryIndex);

/// <summary>
/// Período consultado e os lançamentos gerados para ele.
/// </summary>
public sealed record PeriodScenario(int Year, int Month, IReadOnlyList<TransactionSpec> Transactions);

/// <summary>
/// Geradores do cenário de snapshot. Os dias ficam em torno do mês (dentro e fora do período),
/// com peso extra nas bordas do mês, e a flag <c>IsDeleted</c> aparece em uma fração dos casos.
/// </summary>
public static class PeriodSnapshotArbitraries
{
    public const int UserCount = 4;
    public const int CategoryCount = 3;

    private static readonly int[] BoundaryOffsets = [-1, 0, 27, 28, 29, 30, 31];

    private static readonly Gen<TransactionSpec> TransactionGen =
        from userIndex in Gen.Choose(0, UserCount - 1)
        from dayOffset in Gen.Frequency(
            Tuple.Create(3, Gen.Elements(BoundaryOffsets)),
            Tuple.Create(7, Gen.Choose(-40, 75)))
        from amountCents in Gen.Choose(1, 1_000_000)
        from isIncome in Gen.Elements(new[] { true, false })
        from isDeleted in Gen.Frequency(
            Tuple.Create(3, Gen.Constant(false)),
            Tuple.Create(1, Gen.Constant(true)))
        from categoryIndex in Gen.Choose(0, CategoryCount - 1)
        select new TransactionSpec(userIndex, dayOffset, amountCents, isIncome, isDeleted, categoryIndex);

    private static readonly Gen<PeriodScenario> ScenarioGen =
        from year in Gen.Choose(2020, 2030)
        from month in Gen.Choose(1, 12)
        from transactions in TransactionGen.ListOf()
        select new PeriodScenario(year, month, transactions.ToList());

    public static Arbitrary<PeriodScenario> Scenarios() => Arb.From(ScenarioGen);
}
