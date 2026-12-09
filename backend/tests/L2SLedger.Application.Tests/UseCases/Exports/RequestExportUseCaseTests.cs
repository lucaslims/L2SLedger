using FluentAssertions;
using L2SLedger.Application.DTOs.Exports;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.UseCases.Exports;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Exceptions;
using Microsoft.Extensions.Logging;
using Moq;

namespace L2SLedger.Application.Tests.UseCases.Exports;

public class RequestExportUseCaseTests
{
    private readonly Mock<IExportRepository> _mockRepository;
    private readonly Mock<ICurrentUserService> _mockCurrentUserService;
    private readonly Mock<ILogger<RequestExportUseCase>> _mockLogger;
    private readonly RequestExportUseCase _useCase;

    public RequestExportUseCaseTests()
    {
        _mockRepository = new Mock<IExportRepository>();
        _mockCurrentUserService = new Mock<ICurrentUserService>();
        _mockLogger = new Mock<ILogger<RequestExportUseCase>>();

        _useCase = new RequestExportUseCase(
            _mockRepository.Object,
            _mockCurrentUserService.Object,
            _mockLogger.Object,
            maxActivePerUser: 3);
    }

    private Export? _admittedExport;

    /// <summary>
    /// Configura o repositório para admitir a exportação e guarda a entidade recebida,
    /// para que as asserções usem o Id que o caso de uso de fato criou.
    /// </summary>
    private void SetupAdmission()
    {
        _mockRepository
            .Setup(r => r.TryAddIfBelowActiveLimitAsync(It.IsAny<Export>(), 3))
            .Callback<Export, int>((export, _) => _admittedExport = export)
            .ReturnsAsync(true);
    }

    [Fact]
    public async Task ExecuteAsync_ValidRequest_CreatesExportWithPendingStatus()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var request = new RequestExportRequest
        {
            Format = 1, // CSV
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 1, 31),
            CategoryId = null,
            TransactionType = null
        };

        _mockCurrentUserService
            .Setup(s => s.GetUserId())
            .Returns(userId);

        SetupAdmission();

        // Act
        var result = await _useCase.ExecuteAsync(request);

        // Assert
        result.Should().NotBeNull();
        result.Id.Should().Be(_admittedExport!.Id);
        result.ExportType.Should().Be("Transactions");
        result.Format.Should().Be("Csv");
        result.Status.Should().Be("Pending");
        result.RequestedByUserId.Should().Be(userId);

        _mockRepository.Verify(r => r.TryAddIfBelowActiveLimitAsync(It.IsAny<Export>(), 3), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WithCategoryFilter_CreatesExportWithParameters()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var request = new RequestExportRequest
        {
            Format = 2, // PDF
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 1, 31),
            CategoryId = categoryId,
            TransactionType = 1
        };

        _mockCurrentUserService
            .Setup(s => s.GetUserId())
            .Returns(userId);

        SetupAdmission();

        // Act
        var result = await _useCase.ExecuteAsync(request);

        // Assert
        result.Should().NotBeNull();
        result.Format.Should().Be("Pdf");
        result.ParametersJson.Should().Contain(categoryId.ToString());
        result.ParametersJson.Should().Contain("\"TransactionType\":1");

        _mockRepository.Verify(r => r.TryAddIfBelowActiveLimitAsync(It.IsAny<Export>(), 3), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_LogsExportCreation()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var request = new RequestExportRequest
        {
            Format = 1,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 1, 31),
            CategoryId = null,
            TransactionType = null
        };

        _mockCurrentUserService
            .Setup(s => s.GetUserId())
            .Returns(userId);

        SetupAdmission();

        // Act
        await _useCase.ExecuteAsync(request);

        // Assert
        _mockLogger.Verify(
            x => x.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains($"Exportação {_admittedExport!.Id} solicitada pelo usuário {userId}")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsAllRequiredDtoFields()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var request = new RequestExportRequest
        {
            Format = 1,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 1, 31),
            CategoryId = null,
            TransactionType = null
        };

        _mockCurrentUserService
            .Setup(s => s.GetUserId())
            .Returns(userId);

        SetupAdmission();

        // Act
        var result = await _useCase.ExecuteAsync(request);

        // Assert
        result.Id.Should().NotBeEmpty();
        result.ExportType.Should().NotBeNullOrEmpty();
        result.Format.Should().NotBeNullOrEmpty();
        result.Status.Should().NotBeNullOrEmpty();
        result.RequestedByUserId.Should().NotBeEmpty();
        result.RequestedAt.Should().BeAfter(DateTime.MinValue);
        result.CreatedAt.Should().BeAfter(DateTime.MinValue);
    }
}
