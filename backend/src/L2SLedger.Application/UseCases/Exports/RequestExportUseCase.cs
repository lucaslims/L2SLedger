using System.Text.Json;
using L2SLedger.Application.Common.Logging;
using L2SLedger.Application.DTOs.Exports;
using L2SLedger.Application.Interfaces;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Exceptions;
using Microsoft.Extensions.Logging;

namespace L2SLedger.Application.UseCases.Exports;

/// <summary>
/// Caso de uso para solicitar uma nova exportação.
/// </summary>
public class RequestExportUseCase
{
    /// <summary>
    /// Limite padrão de exportações pendentes ou em processamento por usuário (chave Exports:MaxActivePerUser).
    /// </summary>
    public const int DefaultMaxActivePerUser = 3;

    private readonly IExportRepository _exportRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILogger<RequestExportUseCase> _logger;
    private readonly int _maxActivePerUser;

    /// <summary>
    /// Construtor do caso de uso.
    /// </summary>
    /// <param name="exportRepository">Repositório de exportações.</param>
    /// <param name="currentUserService">Serviço para obter o usuário atual.</param>
    /// <param name="logger">Logger para registrar informações.</param>
    /// <param name="maxActivePerUser">Número máximo de exportações pendentes ou em processamento por usuário.</param>
    public RequestExportUseCase(
        IExportRepository exportRepository,
        ICurrentUserService currentUserService,
        ILogger<RequestExportUseCase> logger,
        int maxActivePerUser)
    {
        _exportRepository = exportRepository;
        _currentUserService = currentUserService;
        _logger = logger;
        _maxActivePerUser = maxActivePerUser;
    }

    /// <summary>
    /// Executa o caso de uso para solicitar uma exportação.
    /// </summary>
    /// <param name="request">Dados da solicitação de exportação.</param>
    /// <returns>Detalhes da exportação criada.</returns>
    public async Task<ExportDto> ExecuteAsync(RequestExportRequest request)
    {
        var userId = _currentUserService.GetUserId();

        // Serializar parâmetros
        var parametersJson = JsonSerializer.Serialize(new
        {
            request.StartDate,
            request.EndDate,
            request.CategoryId,
            request.TransactionType
        });

        // Criar exportação. A verificação do limite e a inserção são atômicas no repositório.
        var export = new Export(
            exportType: "Transactions",
            format: (ExportFormat)request.Format,
            parametersJson: parametersJson,
            requestedByUserId: userId
        );

        var admitted = await _exportRepository.TryAddIfBelowActiveLimitAsync(export, _maxActivePerUser);
        if (!admitted)
        {
            throw new ExportLimitExceededException(_maxActivePerUser);
        }

        _logger.LogInformation(
            "Exportação {ExportId} solicitada pelo usuário {UserId}. Formato: {Format}",
            export.Id,
            userId,
            LogSanitizer.Sanitize(((ExportFormat)request.Format).ToString())
        );

        return new ExportDto
        {
            Id = export.Id,
            ExportType = export.ExportType,
            Format = export.Format.ToString(),
            Status = export.Status.ToString(),
            ParametersJson = export.ParametersJson,
            RequestedByUserId = export.RequestedByUserId,
            RequestedAt = export.RequestedAt,
            CreatedAt = export.CreatedAt
        };
    }
}
