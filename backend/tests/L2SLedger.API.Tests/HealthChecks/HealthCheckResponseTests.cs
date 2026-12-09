using System.Net;
using System.Text.Json;
using FluentAssertions;
using L2SLedger.API.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;

namespace L2SLedger.API.Tests.HealthChecks;

/// <summary>
/// Testes de exemplo para o Requirement 11.3: a resposta de /health e /health/ready não inclui
/// mensagens de exceção. Usa um host mínimo com TestServer e um check que falha com detalhe interno.
/// </summary>
public class HealthCheckResponseTests
{
    private const string InternalDetail = "Host=db-internal;Password=s3cr3t";

    [Fact]
    public async Task ReadyEndpoint_CheckThatThrows_ResponseHasNoExceptionField()
    {
        // Arrange
        await using var app = await BuildAppAsync();
        var client = app.GetTestClient();

        // Act
        var response = await client.GetAsync("/health/ready");
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        var check = FindCheck(body, "throwing");
        check.GetProperty("status").GetString().Should().Be("Unhealthy");
        check.TryGetProperty("exception", out _).Should().BeFalse();
    }

    [Fact]
    public async Task ReadyEndpoint_CuratedDescriptionIsKept_ButExceptionMessageIsOmitted()
    {
        // Arrange
        await using var app = await BuildAppAsync();
        var client = app.GetTestClient();

        // Act
        var body = await (await client.GetAsync("/health/ready")).Content.ReadAsStringAsync();
        var check = FindCheck(body, "curated");

        // Assert
        check.GetProperty("description").GetString().Should().Be("Banco indisponível");
        body.Should().NotContain(InternalDetail);
    }

    [Fact]
    public async Task ReadyEndpoint_CheckThatThrows_ResponseDoesNotContainExceptionMessage()
    {
        // Arrange
        await using var app = await BuildAppAsync();
        var client = app.GetTestClient();

        // Act
        var body = await (await client.GetAsync("/health/ready")).Content.ReadAsStringAsync();

        // Assert
        body.Should().NotContain(InternalDetail);
    }

    [Fact]
    public async Task HealthEndpoint_ReturnsJsonWithStatusAndNoChecks()
    {
        // Arrange
        await using var app = await BuildAppAsync();
        var client = app.GetTestClient();

        // Act
        var response = await client.GetAsync("/health");
        var root = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        root.GetProperty("status").GetString().Should().Be("Healthy");
        root.GetProperty("checks").GetArrayLength().Should().Be(0);
    }

    private static async Task<WebApplication> BuildAppAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddHealthChecks()
            .AddCheck<ThrowingCheck>("throwing", tags: ["ready"])
            .AddCheck<CuratedUnhealthyCheck>("curated", tags: ["ready"]);

        var app = builder.Build();
        app.MapHealthCheckEndpoints();
        await app.StartAsync();
        return app;
    }

    private static JsonElement FindCheck(string body, string name)
    {
        return JsonDocument.Parse(body).RootElement
            .GetProperty("checks")
            .EnumerateArray()
            .Single(c => c.GetProperty("name").GetString() == name);
    }

    /// <summary>Check que lança exceção; o HealthCheckService usa a mensagem como descrição.</summary>
    private sealed class ThrowingCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException(InternalDetail);
        }
    }

    /// <summary>Check que devolve Unhealthy com descrição própria e exceção com detalhe interno.</summary>
    private sealed class CuratedUnhealthyCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy(
                "Banco indisponível",
                new InvalidOperationException(InternalDetail)));
        }
    }
}
