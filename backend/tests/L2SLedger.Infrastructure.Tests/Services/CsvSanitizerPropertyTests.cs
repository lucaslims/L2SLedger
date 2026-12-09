using System.Text;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using L2SLedger.Infrastructure.Services;

namespace L2SLedger.Infrastructure.Tests.Services;

/// <summary>
/// Teste de propriedade de <see cref="CsvSanitizer.EscapeField"/>: o valor neutralizado, lido de volta
/// por um parser RFC 4180, é o texto original ou o mesmo texto com prefixo <c>'</c>.
/// </summary>
public class CsvSanitizerPropertyTests
{
    private static readonly char[] FormulaTriggers = ['=', '+', '-', '@', '\t', '\r'];

    // Feature: security-vulnerabilities-remediation, Property 3: Ida e volta do campo CSV neutralizado
    /// <summary>
    /// **Validates: Requirements 5.1, 5.2**
    /// </summary>
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CsvFieldArbitraries) })]
    public void EscapedField_ReadsBackAsOriginalOrApostrophePrefixed(string value)
    {
        var escaped = CsvSanitizer.EscapeField(value);
        var line = escaped + ",sentinela\r\n";

        var records = Rfc4180Reader.Parse(line);

        records.Should().HaveCount(1, "o campo neutralizado não pode quebrar o registro");
        records[0].Should().HaveCount(2, "o campo neutralizado não pode criar colunas extras");
        records[0][1].Should().Be("sentinela");

        var field = records[0][0];
        var expected = StartsWithFormulaTrigger(value) ? "'" + value : value;
        field.Should().Be(expected);

        Assert.False(
            field.Length > 0 && FormulaTriggers.Contains(field[0]),
            "o valor lido nunca pode começar com gatilho de fórmula");
    }

    private static bool StartsWithFormulaTrigger(string value)
    {
        return value.Length > 0 && FormulaTriggers.Contains(value[0]);
    }
}

/// <summary>
/// Geradores de texto para o teste de propriedade. Metade dos caracteres vem dos gatilhos de
/// fórmula, do quoting e de caracteres de borda, para que os casos interessantes apareçam com frequência.
/// </summary>
public static class CsvFieldArbitraries
{
    private static readonly char[] SpecialChars =
        ['=', '+', '-', '@', '\t', '\r', '\n', ',', '"', '\'', ' ', 'á', '\u00A0'];

    public static Arbitrary<string> CsvField()
    {
        var anyChar = Gen.OneOf(
            Gen.Elements(SpecialChars),
            Gen.Choose(0x20, 0x7E).Select(code => (char)code));

        return Gen.ArrayOf(anyChar)
            .Select(chars => new string(chars))
            .ToArbitrary();
    }
}

/// <summary>
/// Parser de teste conforme à gramática do RFC 4180: registros terminados por CRLF, campos separados por vírgula
/// e campos entre aspas com <c>""</c> como aspa escapada. Dentro de campo sem aspas, o parser aceita qualquer
/// caractere exceto vírgula, aspa, CR e LF. Tab é aceito, embora a gramática estrita do RFC não o liste em TEXTDATA.
/// Lança <see cref="FormatException"/> para entrada malformada.
/// </summary>
internal static class Rfc4180Reader
{
    public static List<List<string>> Parse(string text)
    {
        var records = new List<List<string>>();
        var pos = 0;

        while (true)
        {
            var record = new List<string>();

            while (true)
            {
                var (value, next) = ParseField(text, pos);
                record.Add(value);
                pos = next;

                if (pos >= text.Length || text[pos] != ',')
                {
                    break;
                }

                pos++;
            }

            records.Add(record);

            if (pos == text.Length)
            {
                return records;
            }

            if (pos + 1 < text.Length && text[pos] == '\r' && text[pos + 1] == '\n')
            {
                pos += 2;

                if (pos == text.Length)
                {
                    return records;
                }

                continue;
            }

            throw new FormatException($"Caractere inesperado na posição {pos}.");
        }
    }

    private static (string Value, int Next) ParseField(string text, int start)
    {
        if (start < text.Length && text[start] == '"')
        {
            var builder = new StringBuilder();
            var pos = start + 1;

            while (true)
            {
                if (pos >= text.Length)
                {
                    throw new FormatException("Campo entre aspas sem aspa de fechamento.");
                }

                if (text[pos] != '"')
                {
                    builder.Append(text[pos]);
                    pos++;
                    continue;
                }

                if (pos + 1 < text.Length && text[pos + 1] == '"')
                {
                    builder.Append('"');
                    pos += 2;
                    continue;
                }

                return (builder.ToString(), pos + 1);
            }
        }

        var end = start;
        while (end < text.Length && text[end] is not (',' or '"' or '\r' or '\n'))
        {
            end++;
        }

        return (text[start..end], end);
    }
}
