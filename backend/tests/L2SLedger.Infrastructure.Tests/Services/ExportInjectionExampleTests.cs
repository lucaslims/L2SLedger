using System.Text;
using FluentAssertions;
using L2SLedger.Application.Interfaces;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Enums;
using L2SLedger.Infrastructure.Persistence;
using L2SLedger.Infrastructure.Persistence.Repositories;
using L2SLedger.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace L2SLedger.Infrastructure.Tests.Services;

/// <summary>
/// Testes de exemplo das exportações CSV e HTML com transações de conteúdo malicioso.
/// Usa o <see cref="TransactionRepository"/> real sobre o provedor em memória do EF Core.
/// </summary>
public class ExportInjectionExampleTests
{
    private const string FormulaDescription = "=HYPERLINK(\"http://evil.example\",\"clique aqui\")";
    private const string ScriptDescription = "<script>alert('x')</script>";
    private const string ScriptCategoryName = "=Servicos, <b>x</b>";

    [Fact]
    public async Task CsvExport_NeutralizesFormulaDescriptionAndQuotesIt()
    {
        var (databaseName, userId) = await SeedTransactionsAsync();

        var csv = await ExportCsvAsync(databaseName, userId);

        var lines = SplitLines(csv);
        lines[0].Should().Be("Date,Description,Category,Amount,Type");
        lines.Should().Contain(
            "2026-03-10,\"'=HYPERLINK(\"\"http://evil.example\"\",\"\"clique aqui\"\")\",Alimentacao,10.00,Expense");
    }

    [Fact]
    public async Task CsvExport_KeepsScriptDescriptionAsPlainTextAndNeutralizesCategory()
    {
        var (databaseName, userId) = await SeedTransactionsAsync();

        var csv = await ExportCsvAsync(databaseName, userId);

        // CSV não é HTML: a descrição com <script> segue sem alteração, sem aspas, pois não há gatilho de fórmula ou quoting.
        // A categoria começa com '=' e contém vírgula, então recebe prefixo e aspas.
        SplitLines(csv).Should().Contain(
            "2026-03-11,<script>alert('x')</script>,\"'=Servicos, <b>x</b>\",5.50,Income");
    }

    [Fact]
    public async Task HtmlReport_EncodesFormulaDescriptionQuotes()
    {
        var (databaseName, userId) = await SeedTransactionsAsync();

        var html = await ExportHtmlAsync(databaseName, userId);

        html.Should().Contain(
            "<td>=HYPERLINK(&quot;http://evil.example&quot;,&quot;clique aqui&quot;)</td>");
    }

    [Fact]
    public async Task HtmlReport_EncodesScriptDescriptionAndCategoryName()
    {
        var (databaseName, userId) = await SeedTransactionsAsync();

        var html = await ExportHtmlAsync(databaseName, userId);

        html.Should().Contain("<td>&lt;script&gt;alert(&#39;x&#39;)&lt;/script&gt;</td>");
        html.Should().Contain("<td>=Servicos, &lt;b&gt;x&lt;/b&gt;</td>");
        html.Should().NotContain("<script>");
        html.Should().NotContain("<b>x</b>");
    }

    private static async Task<(string DatabaseName, Guid UserId)> SeedTransactionsAsync()
    {
        var databaseName = Guid.NewGuid().ToString();
        var userId = Guid.NewGuid();
        var food = new Category("Alimentacao", CategoryType.Expense);
        var services = new Category(ScriptCategoryName, CategoryType.Income);

        await using var context = CreateContext(databaseName);
        context.Categories.AddRange(food, services);
        context.Transactions.AddRange(
            new Transaction(
                FormulaDescription, 10m, TransactionType.Expense,
                new DateTime(2026, 3, 10), food.Id, userId),
            new Transaction(
                ScriptDescription, 5.5m, TransactionType.Income,
                new DateTime(2026, 3, 11), services.Id, userId));
        await context.SaveChangesAsync();

        return (databaseName, userId);
    }

    private static async Task<string> ExportCsvAsync(string databaseName, Guid userId)
    {
        await using var context = CreateContext(databaseName);
        var repository = new TransactionRepository(context);
        var storage = new Mock<IFileStorageService>();
        byte[]? content = null;
        storage
            .Setup(s => s.SaveExportFileAsync(It.IsAny<byte[]>(), It.IsAny<string>()))
            .Callback<byte[], string>((bytes, _) => content = bytes)
            .ReturnsAsync("transactions.csv");

        var sut = new CsvExportService(repository, storage.Object, NullLogger<CsvExportService>.Instance);

        var (_, recordCount) = await sut.ExportTransactionsToCsvAsync(userId, null, null, null, null);

        recordCount.Should().Be(2);
        content.Should().NotBeNull();
        return Encoding.UTF8.GetString(content!);
    }

    private static async Task<string> ExportHtmlAsync(string databaseName, Guid userId)
    {
        await using var context = CreateContext(databaseName);
        var repository = new TransactionRepository(context);
        var storage = new Mock<IFileStorageService>();
        byte[]? content = null;
        storage
            .Setup(s => s.SaveExportFileAsync(It.IsAny<byte[]>(), It.IsAny<string>()))
            .Callback<byte[], string>((bytes, _) => content = bytes)
            .ReturnsAsync("transactions.html");

        var sut = new PdfExportService(repository, storage.Object, NullLogger<PdfExportService>.Instance);

        var (_, recordCount) = await sut.ExportTransactionsToPdfAsync(userId, null, null, null, null);

        recordCount.Should().Be(2);
        content.Should().NotBeNull();
        return Encoding.UTF8.GetString(content!);
    }

    private static L2SLedgerDbContext CreateContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<L2SLedgerDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new L2SLedgerDbContext(options);
    }

    private static string[] SplitLines(string text)
    {
        return text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToArray();
    }
}
