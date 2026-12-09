namespace L2SLedger.Infrastructure.Services;

/// <summary>
/// Prepara um campo de texto para ser gravado em CSV.
/// Neutraliza fórmulas (CWE-1236) prefixando <c>'</c> quando o primeiro caractere
/// pode disparar uma fórmula no Excel, LibreOffice ou Google Sheets, e aplica o
/// quoting do RFC 4180 para campos com vírgula, aspas ou quebra de linha.
/// </summary>
public static class CsvSanitizer
{
    private static readonly char[] FormulaTriggers = ['=', '+', '-', '@', '\t', '\r'];
    private static readonly char[] QuotingTriggers = [',', '"', '\n', '\r'];

    /// <summary>
    /// Retorna o campo pronto para ser inserido numa linha CSV.
    /// </summary>
    public static string EscapeField(string field)
    {
        ArgumentNullException.ThrowIfNull(field);

        var value = field.Length > 0 && Array.IndexOf(FormulaTriggers, field[0]) >= 0
            ? "'" + field
            : field;

        if (value.IndexOfAny(QuotingTriggers) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
