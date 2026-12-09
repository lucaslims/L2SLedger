using FluentAssertions;
using L2SLedger.Application.DTOs.Exports;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.UseCases.Exports;
using L2SLedger.Domain.Constants;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Exceptions;
using Microsoft.Extensions.Logging;
using Moq;

namespace L2SLedger.Application.Tests.UseCases.Exports;

/// <summary>
/// Exemplos do limite de exportações pendentes ou em processamento por usuário (Requirement 12.4).
/// O limite é 3, conforme Exports:MaxActivePerUser.
/// </summary>
public class RequestExportLimitTests
{
    private const int Limit = 3;

    private readonly Mock<IExportRepository> _mockRepository = new();
    private readonly Mock<ICurrentUserService> _mockCurrentUserService = new();
    private readonly Mock<ILogger<RequestExportUseCase>> _mockLogger = new();
    private readonly RequestExportUseCase _useCase;
    private readonly Guid _userId = Guid.NewGuid();

    public RequestExportLimitTests()
    {
        _mockCurrentUserService.Setup(s => s.GetUserId()).Returns(_userId);

        _useCase = new RequestExportUseCase(
            _mockRepository.Object,
            _mockCurrentUserService.Object,
            _mockLogger.Object,
            Limit);
    }

    private static RequestExportRequest CreateRequest() => new()
    {
        Format = 1,
        StartDate = new DateTime(2026, 1, 1),
        EndDate = new DateTime(2026, 1, 31),
        CategoryId = null,
        TransactionType = null
    };

    [Fact]
    public async Task ExecuteAsync_WhenActiveCountIsTwo_CreatesExport()
    {
        // Arrange
        _mockRepository.Setup(r => r.CountActiveByUserAsync(_userId)).ReturnsAsync(2);

        var createdExport = new Export(
            exportType: "Transactions",
            format: ExportFormat.Csv,
            parametersJson: "{}",
            requestedByUserId: _userId
        );

        _mockRepository
            .Setup(r => r.AddAsync(It.IsAny<Export>()))
            .ReturnsAsync(createdExport);

        // Act
        var result = await _useCase.ExecuteAsync(CreateRequest());

        // Assert
        result.Status.Should().Be("Pending");
        _mockRepository.Verify(r => r.CountActiveByUserAsync(_userId), Times.Once);
        _mockRepository.Verify(r => r.AddAsync(It.IsAny<Export>()), Times.Once);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ExecuteAsync_WhenActiveCountReachesLimit_ThrowsExportLimitExceeded(int activeCount)
    {
        // Arrange
        _mockRepository.Setup(r => r.CountActiveByUserAsync(_userId)).ReturnsAsync(activeCount);

        // Act
        Func<Task> act = () => _useCase.ExecuteAsync(CreateRequest());

        // Assert
        var exception = await act.Should().ThrowAsync<ExportLimitExceededException>();
        exception.Which.Code.Should().Be(ErrorCodes.EXPORT_LIMIT_EXCEEDED);
        _mockRepository.Verify(r => r.AddAsync(It.IsAny<Export>()), Times.Never);
    }
}
