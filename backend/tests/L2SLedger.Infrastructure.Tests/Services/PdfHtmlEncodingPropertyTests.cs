using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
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
/// Teste de propriedade de <see cref="PdfExportService"/>: as células de descrição e de categoria do HTML gerado,
/// depois de <see cref="WebUtility.HtmlDecode(string)"/>, são iguais ao texto original e não contêm <c>&lt;</c> nem <c>&gt;</c>
/// vindos da entrada. Usa o <see cref="TransactionRepository"/> real sobre o provedor em memória do EF Core.
/// </summary>
public class PdfHtmlEncodingPropertyTests
{
    private static readonly Regex CellPattern = new(
        "<td[^>]*>(.*?)</td>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // Feature: security-vulnerabilities-remediation, Property 4: Ida e volta da codificação HTML do relatório
    /// <summary>
    /// **Validates: Requirements 5.4**
    /// </summary>
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(HtmlReportArbitraries) })]
    public void HtmlReportCells_DecodeToOriginalTextWithoutRawAngleBrackets(HtmlReportTexts texts)
    {
        var html = RunSync(() => ExportHtmlAsync(texts));

        var cells = CellPattern.Matches(html).Select(match => match.Groups[1].Value).ToList();

        // Uma transação gera uma linha com cinco células: Date, Description, Category, Amount e Type.
        cells.Should().HaveCount(5);

        var descriptionCell = cells[1];
        var categoryCell = cells[2];

        descriptionCell.Should().NotContain("<").And.NotContain(">");
        categoryCell.Should().NotContain("<").And.NotContain(">");

        WebUtility.HtmlDecode(descriptionCell).Should().Be(texts.Description);
        WebUtility.HtmlDecode(categoryCell).Should().Be(texts.CategoryName);
    }

    private static async Task<string> ExportHtmlAsync(HtmlReportTexts texts)
    {
        var databaseName = Guid.NewGuid().ToString();
        var userId = Guid.NewGuid();

        await using (var seedContext = CreateContext(databaseName))
        {
            var category = new Category(texts.CategoryName, CategoryType.Expense);
            seedContext.Categories.Add(category);
            seedContext.Transactions.Add(new Transaction(
                texts.Description, 10m, TransactionType.Expense,
                new DateTime(2026, 3, 10), category.Id, userId));
            await seedContext.SaveChangesAsync();
        }

        await using var exportContext = CreateContext(databaseName);
        var repository = new TransactionRepository(exportContext);
        var storage = new Mock<IFileStorageService>();
        byte[]? content = null;
        storage
            .Setup(s => s.SaveExportFileAsync(It.IsAny<byte[]>(), It.IsAny<string>()))
            .Callback<byte[], string>((bytes, _) => content = bytes)
            .ReturnsAsync("transactions.html");

        var sut = new PdfExportService(repository, storage.Object, NullLogger<PdfExportService>.Instance);

        var (_, recordCount) = await sut.ExportTransactionsToPdfAsync(userId, null, null, null, null);

        recordCount.Should().Be(1);
        content.Should().NotBeNull();
        return Encoding.UTF8.GetString(content!);
    }

    // O FsCheck gera cada caso de forma síncrona. Executar a exportação em pool de threads evita bloquear
    // o contexto de sincronização do xUnit enquanto a consulta assíncrona do EF Core conclui.
    private static T RunSync<T>(Func<Task<T>> work)
    {
        return Task.Run(work).GetAwaiter().GetResult();
    }

    private static L2SLedgerDbContext CreateContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<L2SLedgerDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new L2SLedgerDbContext(options);
    }
}

/// <summary>
/// Descrição e nome de categoria usados na transação de teste.
/// </summary>
public sealed record HtmlReportTexts(string Description, string CategoryName);

/// <summary>
/// Geradores para o teste de propriedade. Os textos misturam caracteres de HTML, aspas, ponto e vírgula, espaços,
/// Unicode fora do ASCII e pares substitutos, e respeitam as regras de domínio: descrição com até 200 caracteres
/// e nome de categoria sem espaços nas bordas e com até 100 caracteres.
/// </summary>
public static class HtmlReportArbitraries
{
    private const int MaxPieces = 40;

    private static readonly char[] HtmlSignificantChars =
        ['<', '>', '&', '"', '\'', ';', '#', '=', '+', '-', '@', ',', ' ', '\t', '\n', '\r'];

    public static Arbitrary<HtmlReportTexts> ReportTexts()
    {
        var descriptions = Text().Select(text => NonBlank(text, "d"));
        var categoryNames = Text().Select(text => NonBlank(text.Trim(), "c"));

        return descriptions
            .Zip(categoryNames)
            .Select(pair => new HtmlReportTexts(pair.Item1, pair.Item2))
            .ToArbitrary();
    }

    private static Gen<string> Text()
    {
        return Gen.ArrayOf(Piece()).Select(pieces => string.Concat(pieces.Take(MaxPieces)));
    }

    private static Gen<string> Piece()
    {
        return Gen.OneOf(
            Gen.Elements(HtmlSignificantChars).Select(c => c.ToString()),
            Gen.Choose(0x20, 0x7E).Select(code => ((char)code).ToString()),
            Gen.Choose(0xA0, 0xD7FF).Select(code => ((char)code).ToString()),
            Gen.Choose(0x10000, 0x10FFFF).Select(char.ConvertFromUtf32));
    }

    private static string NonBlank(string text, string fallback)
    {
        return text.Trim().Length == 0 ? fallback : text;
    }
}
