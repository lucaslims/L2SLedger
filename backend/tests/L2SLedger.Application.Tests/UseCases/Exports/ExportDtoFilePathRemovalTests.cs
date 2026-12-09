using System.Text.Json;
using AutoMapper;
using FluentAssertions;
using L2SLedger.Application.DTOs.Exports;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.UseCases.Exports;
using L2SLedger.Application.Validators.Exports;
using L2SLedger.Domain.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace L2SLedger.Application.Tests.UseCases.Exports;

/// <summary>
/// Testes de exemplo para o Requirement 11.1: as respostas de exportação não expõem o caminho interno do arquivo.
/// </summary>
public class ExportDtoFilePathRemovalTests
{
    private const string InternalPath = "/app/exports/transactions_b1f3_secret.csv";

    private static readonly JsonSerializerOptions CamelCase = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [Fact]
    public void ExportDto_DoesNotDeclareFilePathProperty()
    {
        typeof(ExportDto).GetProperty("FilePath").Should().BeNull();
    }

    [Fact]
    public async Task GetExportByIdUseCase_SerializedResponse_OmitsStoredFilePath()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var export = CreateCompletedExport(userId);

        var exportRepository = new Mock<IExportRepository>();
        exportRepository.Setup(r => r.GetByIdAsync(export.Id)).ReturnsAsync(export);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(u => u.GetUserId()).Returns(userId);

        var useCase = new GetExportByIdUseCase(
            exportRepository.Object,
            currentUser.Object,
            Mock.Of<IMapper>(),
            NullLogger<GetExportByIdUseCase>.Instance);

        // Act
        var dto = await useCase.ExecuteAsync(export.Id);
        var json = JsonSerializer.Serialize(dto, CamelCase);

        // Assert
        json.Should().NotContain("filePath");
        json.Should().NotContain(InternalPath);
        json.Should().Contain("\"fileSizeBytes\":2048");
    }

    [Fact]
    public async Task GetExportsUseCase_SerializedListItems_OmitStoredFilePath()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var export = CreateCompletedExport(userId);

        var exportRepository = new Mock<IExportRepository>();
        exportRepository
            .Setup(r => r.GetByFiltersAsync(userId, null, null, 1, 20))
            .ReturnsAsync(new List<Export> { export });
        exportRepository
            .Setup(r => r.CountByFiltersAsync(userId, null, null))
            .ReturnsAsync(1);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(u => u.GetUserId()).Returns(userId);

        var useCase = new GetExportsUseCase(
            exportRepository.Object,
            new GetExportsRequestValidator(),
            currentUser.Object,
            NullLogger<GetExportsUseCase>.Instance);

        // Act
        var response = await useCase.ExecuteAsync(new GetExportsRequest());
        var json = JsonSerializer.Serialize(response, CamelCase);

        // Assert
        response.Exports.Should().ContainSingle();
        json.Should().NotContain("filePath");
        json.Should().NotContain(InternalPath);
    }

    private static Export CreateCompletedExport(Guid userId)
    {
        var export = new Export("Transactions", ExportFormat.Csv, "{}", userId);
        export.MarkAsProcessing();
        export.MarkAsCompleted(InternalPath, 2048, 5);
        return export;
    }
}
