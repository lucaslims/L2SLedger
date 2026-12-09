using FluentAssertions;
using L2SLedger.Infrastructure.Services;

namespace L2SLedger.Infrastructure.Tests.Services;

/// <summary>
/// Testes de exemplo de <see cref="CsvSanitizer.EscapeField"/>: prefixo contra fórmulas e quoting RFC 4180.
/// </summary>
public class CsvSanitizerTests
{
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+55 11 99999-9999", "'+55 11 99999-9999")]
    [InlineData("-10", "'-10")]
    [InlineData("@SUM(A1:A2)", "'@SUM(A1:A2)")]
    [InlineData("\tcmd", "'\tcmd")]
    public void EscapeField_PrefixesQuoteWhenFirstCharacterIsFormulaTrigger(string input, string expected)
    {
        CsvSanitizer.EscapeField(input).Should().Be(expected);
    }

    [Fact]
    public void EscapeField_QuotesValueWhenCarriageReturnFollowsPrefix()
    {
        // O retorno de carro dispara o prefixo e também o quoting do RFC 4180.
        CsvSanitizer.EscapeField("\rx").Should().Be("\"'\rx\"");
    }

    [Theory]
    [InlineData("Almoço 2026", "Almoço 2026")]
    [InlineData("valor=10", "valor=10")]
    [InlineData("", "")]
    public void EscapeField_LeavesSafeTextUnchanged(string input, string expected)
    {
        CsvSanitizer.EscapeField(input).Should().Be(expected);
    }

    [Theory]
    [InlineData("pão, leite", "\"pão, leite\"")]
    [InlineData("disse \"oi\"", "\"disse \"\"oi\"\"\"")]
    [InlineData("linha1\nlinha2", "\"linha1\nlinha2\"")]
    [InlineData("a\r\nb", "\"a\r\nb\"")]
    public void EscapeField_QuotesFieldsWithSeparatorQuoteOrLineBreakAndDoublesQuotes(string input, string expected)
    {
        CsvSanitizer.EscapeField(input).Should().Be(expected);
    }

    [Fact]
    public void EscapeField_ThrowsWhenFieldIsNull()
    {
        var act = () => CsvSanitizer.EscapeField(null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
