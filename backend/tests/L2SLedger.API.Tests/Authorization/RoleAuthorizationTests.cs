using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using L2SLedger.Application.DTOs.Periods;
using L2SLedger.Application.DTOs.Transaction;
using L2SLedger.Domain.Entities;
using Moq;

namespace L2SLedger.API.Tests.Authorization;

/// <summary>
/// Requirements 4.3, 4.4 e 4.5: as escritas de Transactions_API e Periods_API exigem Write_Role (Admin ou Financeiro),
/// a leitura de transações fica disponível a qualquer usuário autenticado e, com Write_Role, o comportamento
/// anterior permanece. As requisições passam pelo pipeline real de <see cref="RoleAuthorizationTestHost"/>.
/// </summary>
public class RoleAuthorizationTests
{
    private const string Admin = "Admin";
    private const string Financeiro = "Financeiro";
    private const string Leitura = "Leitura";

    private static readonly string[] AllRoles = [Admin, Financeiro, Leitura];

    public enum WriteAction
    {
        CreateTransaction,
        UpdateTransaction,
        DeleteTransaction,
        CreatePeriod
    }

    public static IEnumerable<object[]> ForbiddenWriteCases() =>
        RoleSubsets()
            .Where(roles => !HasWriteRole(roles))
            .SelectMany(roles => Enum.GetValues<WriteAction>(), (roles, action) => new object[] { roles, action });

    public static IEnumerable<object[]> AllowedWriteCases() =>
        RoleSubsets()
            .Where(HasWriteRole)
            .SelectMany(roles => Enum.GetValues<WriteAction>(), (roles, action) => new object[] { roles, action });

    [Fact]
    public void RoleSubsets_CoverAllEightCombinationsOfTheThreeRoles()
    {
        RoleSubsets().Should().HaveCount(8).And.OnlyHaveUniqueItems();
    }

    [Theory]
    [MemberData(nameof(ForbiddenWriteCases))]
    public async Task WriteAction_WithoutWriteRole_ReturnsForbiddenWithAuthForbiddenBody(string roles, WriteAction action)
    {
        await using var host = await RoleAuthorizationTestHost.StartAsync();
        var (method, path, body) = Describe(action);

        using var response = await host.SendAsync(method, path, roles, body);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/json");

        var error = await ReadErrorAsync(response);
        error.GetProperty("code").GetString().Should().Be("AUTH_FORBIDDEN");

        // O caso de uso não pode ser executado: nenhum repositório é chamado.
        host.Transactions.Invocations.Should().BeEmpty();
        host.Categories.Invocations.Should().BeEmpty();
        host.Periods.Invocations.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(AllowedWriteCases))]
    public async Task WriteAction_WithWriteRole_KeepsPreviousBehavior(string roles, WriteAction action)
    {
        await using var host = await RoleAuthorizationTestHost.StartAsync();
        var (method, path, body) = Describe(action);

        using var response = await host.SendAsync(method, path, roles, body);

        response.StatusCode.Should().Be(ExpectedStatus(action));
        AssertWritePerformed(host, action);
    }

    [Fact]
    public async Task GetTransactions_IsAllowedForLeitura()
    {
        await using var host = await RoleAuthorizationTestHost.StartAsync();

        using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/transactions", Leitura);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Transactions.Verify(
            r => r.GetByFiltersAsync(
                RoleAuthorizationTestHost.OwnerId,
                1,
                10,
                null,
                null,
                null,
                null,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// Os 8 subconjuntos de {Admin, Financeiro, Leitura} em ordem de máscara binária, incluindo o conjunto vazio.
    /// </summary>
    private static IEnumerable<string> RoleSubsets() =>
        Enumerable.Range(0, 1 << AllRoles.Length)
            .Select(mask => string.Join(",", AllRoles.Where((_, index) => (mask & (1 << index)) != 0)));

    private static bool HasWriteRole(string roles) =>
        roles.Split(',', StringSplitOptions.RemoveEmptyEntries).Any(role => role is Admin or Financeiro);

    private static (HttpMethod Method, string Path, object? Body) Describe(WriteAction action) => action switch
    {
        WriteAction.CreateTransaction => (
            HttpMethod.Post,
            "/api/v1/transactions",
            new CreateTransactionRequest
            {
                Description = "Mercado",
                Amount = 25.50m,
                Type = 2,
                TransactionDate = new DateTime(2026, 3, 10),
                CategoryId = RoleAuthorizationTestHost.CategoryId,
                IsRecurring = false
            }),
        WriteAction.UpdateTransaction => (
            HttpMethod.Put,
            $"/api/v1/transactions/{RoleAuthorizationTestHost.TransactionId}",
            new UpdateTransactionRequest
            {
                Description = "Mercado",
                Amount = 30m,
                Type = 2,
                TransactionDate = new DateTime(2026, 3, 10),
                CategoryId = RoleAuthorizationTestHost.CategoryId,
                IsRecurring = false
            }),
        WriteAction.DeleteTransaction => (
            HttpMethod.Delete,
            $"/api/v1/transactions/{RoleAuthorizationTestHost.TransactionId}",
            null),
        WriteAction.CreatePeriod => (
            HttpMethod.Post,
            "/api/v1/periods",
            new CreatePeriodRequest(2026, 3)),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
    };

    private static HttpStatusCode ExpectedStatus(WriteAction action) => action switch
    {
        WriteAction.CreateTransaction or WriteAction.CreatePeriod => HttpStatusCode.Created,
        _ => HttpStatusCode.NoContent
    };

    private static void AssertWritePerformed(RoleAuthorizationTestHost host, WriteAction action)
    {
        switch (action)
        {
            case WriteAction.CreateTransaction:
                host.Transactions.Verify(
                    r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()),
                    Times.Once);
                break;
            case WriteAction.UpdateTransaction:
            case WriteAction.DeleteTransaction:
                host.Transactions.Verify(
                    r => r.UpdateAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()),
                    Times.Once);
                break;
            case WriteAction.CreatePeriod:
                host.Periods.Verify(
                    r => r.AddAsync(It.IsAny<FinancialPeriod>(), It.IsAny<CancellationToken>()),
                    Times.Once);
                break;
        }
    }

    private static async Task<JsonElement> ReadErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("error");
    }
}
