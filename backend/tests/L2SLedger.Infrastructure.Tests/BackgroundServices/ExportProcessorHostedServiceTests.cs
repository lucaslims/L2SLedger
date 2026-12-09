using System.Collections.Concurrent;
using FluentAssertions;
using L2SLedger.Application.Interfaces;
using L2SLedger.Domain.Entities;
using L2SLedger.Infrastructure.BackgroundServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace L2SLedger.Infrastructure.Tests.BackgroundServices;

/// <summary>
/// Testes de exemplo para o Requirement 11.2: a falha de exportação grava mensagem genérica
/// em <c>ErrorMessage</c> e registra a exceção completa apenas no log.
/// </summary>
public class ExportProcessorHostedServiceTests
{
    private const string InternalDetail = "Host=db-internal;Password=s3cr3t;File=/app/exports/private.csv";

    [Fact]
    public async Task ProcessingFailure_StoresGenericErrorMessage_WithoutInternalDetails()
    {
        // Arrange
        var exception = new InvalidOperationException(InternalDetail);
        var export = new Export("Transactions", ExportFormat.Csv, "{}", Guid.NewGuid());

        var exportRepository = new Mock<IExportRepository>();
        exportRepository
            .SetupSequence(r => r.GetPendingAsync(It.IsAny<int>()))
            .ReturnsAsync(new List<Export> { export })
            .ReturnsAsync(new List<Export>());

        var failedExport = new TaskCompletionSource<Export>(TaskCreationOptions.RunContinuationsAsynchronously);
        exportRepository
            .Setup(r => r.UpdateAsync(It.IsAny<Export>()))
            .Callback<Export>(e =>
            {
                if (e.Status == ExportStatus.Failed)
                    failedExport.TrySetResult(e);
            })
            .Returns(Task.CompletedTask);

        var csvService = new Mock<ICsvExportService>();
        csvService
            .Setup(s => s.ExportTransactionsToCsvAsync(
                It.IsAny<Guid>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<Guid?>(), It.IsAny<int?>()))
            .ThrowsAsync(exception);

        var storage = new Mock<IFileStorageService>();
        storage.Setup(s => s.CleanupOldExportsAsync(It.IsAny<DateTime>())).ReturnsAsync(0);

        var logger = new RecordingLogger<ExportProcessorHostedService>();
        var services = new ServiceCollection()
            .AddSingleton(exportRepository.Object)
            .AddSingleton(csvService.Object)
            .AddSingleton(Mock.Of<IPdfExportService>())
            .AddSingleton(storage.Object)
            .BuildServiceProvider();

        var service = new ExportProcessorHostedService(services, logger);

        // Act
        await service.StartAsync(CancellationToken.None);
        var updated = await failedExport.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        // Assert
        updated.Status.Should().Be(ExportStatus.Failed);
        updated.ErrorMessage.Should().Be("Falha ao processar a exportação");
        updated.ErrorMessage.Should().NotContain("s3cr3t");
        updated.ErrorMessage.Should().NotContain("/app/exports");

        logger.Entries.Should().Contain(entry =>
            entry.Level == LogLevel.Error && ReferenceEquals(entry.Exception, exception));
    }

    /// <summary>
    /// Logger de teste que guarda nível, exceção e mensagem formatada de cada chamada.
    /// </summary>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public ConcurrentQueue<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Enqueue((logLevel, exception, formatter(state, exception)));
        }
    }
}
