using L2SLedger.Domain.Constants;

namespace L2SLedger.Domain.Exceptions;

/// <summary>
/// Exceção lançada quando o usuário já tem o número máximo de exportações pendentes ou em processamento.
/// O GlobalExceptionHandler mapeia esta exceção para HTTP 429.
/// </summary>
public class ExportLimitExceededException : DomainException
{
    public ExportLimitExceededException(int limit)
        : base(
            ErrorCodes.EXPORT_LIMIT_EXCEEDED,
            $"Limite de {limit} exportações pendentes ou em processamento atingido. Aguarde a conclusão das exportações em andamento.")
    {
    }
}
