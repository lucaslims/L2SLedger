using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using L2SLedger.API.Configuration;
using L2SLedger.API.Controllers;
using L2SLedger.Application.Interfaces;
using L2SLedger.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace L2SLedger.API.Tests.Authorization;

/// <summary>
/// Host de teste com o pipeline real de <c>ApiExtensions.UseApiConfiguration</c>, os controllers reais
/// de Transactions e Periods e o <c>UseAuthorization</c> real. A identidade vem de cabeçalhos
/// (<see cref="UserHeader"/> e <see cref="RolesHeader"/>), no mesmo papel do usuário de teste do
/// <c>ExportsRateLimitingTests</c>. Somente os repositórios são dublês, porque não há banco nos testes.
/// </summary>
internal sealed class RoleAuthorizationTestHost : IAsyncDisposable
{
    public const string UserHeader = "X-Test-User";
    public const string RolesHeader = "X-Test-Roles";
    public const string SchemeName = "RoleTestUser";
    public const string AllowedOrigin = "https://app.l2sledger.test";

    public static readonly Guid OwnerId = Guid.Parse("7d0c3c0e-2a7b-4a52-9d4e-1f3c5b6a7e01");
    public static readonly Guid CategoryId = Guid.Parse("3a1f6b2c-8d4e-4f5a-9b6c-7d8e9f0a1b2c");
    public static readonly Guid TransactionId = Guid.Parse("b2c3d4e5-f6a7-4b8c-9d0e-1f2a3b4c5d6e");

    private readonly WebApplication _app;
    private readonly HttpClient _client;

    private RoleAuthorizationTestHost(
        WebApplication app,
        HttpClient client,
        Mock<ITransactionRepository> transactions,
        Mock<ICategoryRepository> categories,
        Mock<IFinancialPeriodRepository> periods)
    {
        _app = app;
        _client = client;
        Transactions = transactions;
        Categories = categories;
        Periods = periods;
    }

    public Mock<ITransactionRepository> Transactions { get; }

    public Mock<ICategoryRepository> Categories { get; }

    public Mock<IFinancialPeriodRepository> Periods { get; }

    public static async Task<RoleAuthorizationTestHost> StartAsync()
    {
        var transactions = CreateTransactionRepository();
        var categories = CreateCategoryRepository();
        var periods = CreatePeriodRepository();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing"
        });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{CorsOriginsProvider.ConfigKey}:0"] = AllowedOrigin
        });

        var services = builder.Services;
        services.AddControllersConfiguration();
        services.AddControllers().AddApplicationPart(typeof(TransactionsController).Assembly);
        services.AddCorsConfiguration(builder.Configuration);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddExportsPolicy();
        });
        services.AddHttpContextAccessor();
        services.AddMappingConfiguration();
        services.AddValidators();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddTransactionUseCases();
        services.AddPeriodUseCases();
        services.AddScoped<ITransactionRepository>(_ => transactions.Object);
        services.AddScoped<ICategoryRepository>(_ => categories.Object);
        services.AddScoped<IFinancialPeriodRepository>(_ => periods.Object);

        services.AddAuthentication(SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestUserAuthHandler>(SchemeName, _ => { });
        services.AddAuthorization();

        var app = builder.Build();
        app.UseApiConfiguration();
        await app.StartAsync();

        return new RoleAuthorizationTestHost(app, app.GetTestClient(), transactions, categories, periods);
    }

    /// <summary>
    /// Envia uma requisição autenticada como <see cref="OwnerId"/>. Sem <paramref name="roles"/> não há cabeçalho de roles.
    /// </summary>
    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? roles, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(UserHeader, OwnerId.ToString());

        if (!string.IsNullOrEmpty(roles))
        {
            request.Headers.Add(RolesHeader, roles);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
        }

        return _client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private static Mock<ITransactionRepository> CreateTransactionRepository()
    {
        var repository = new Mock<ITransactionRepository>();

        // Cada leitura devolve uma transação nova do dono da sessão de teste, para que o caso de uso
        // passe na checagem de propriedade (UserId) e a mutação não vaze entre requisições.
        repository
            .Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new L2SLedger.Domain.Entities.Transaction(
                description: "Mercado",
                amount: 25.50m,
                type: L2SLedger.Domain.Entities.TransactionType.Expense,
                transactionDate: new DateTime(2026, 3, 10),
                categoryId: CategoryId,
                userId: OwnerId));

        repository
            .Setup(r => r.GetByFiltersAsync(
                It.IsAny<Guid>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<Guid?>(),
                It.IsAny<L2SLedger.Domain.Entities.TransactionType?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<L2SLedger.Domain.Entities.Transaction>(), 0));

        return repository;
    }

    private static Mock<ICategoryRepository> CreateCategoryRepository()
    {
        var repository = new Mock<ICategoryRepository>();
        repository
            .Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new L2SLedger.Domain.Entities.Category("Alimentação", L2SLedger.Domain.Enums.CategoryType.Expense));
        return repository;
    }

    private static Mock<IFinancialPeriodRepository> CreatePeriodRepository()
    {
        var repository = new Mock<IFinancialPeriodRepository>();

        // Sem período existente: o caso de uso cria o período do mês da transação e o devolve aberto.
        repository
            .Setup(r => r.GetPeriodForDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((L2SLedger.Domain.Entities.FinancialPeriod?)null);

        repository
            .Setup(r => r.ExistsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        repository
            .Setup(r => r.AddAsync(It.IsAny<L2SLedger.Domain.Entities.FinancialPeriod>(), It.IsAny<CancellationToken>()))
            .Returns((L2SLedger.Domain.Entities.FinancialPeriod period, CancellationToken _) => Task.FromResult(period));

        return repository;
    }

    /// <summary>
    /// Autenticação de teste: a claim NameIdentifier e as claims Role vêm dos cabeçalhos.
    /// Sem cabeçalho de usuário a requisição não é autenticada.
    /// </summary>
    internal sealed class TestUserAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public TestUserAuthHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var userId) || string.IsNullOrWhiteSpace(userId))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };

            if (Request.Headers.TryGetValue(RolesHeader, out var roles))
            {
                claims.AddRange(roles.ToString()
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(role => new Claim(ClaimTypes.Role, role)));
            }

            var identity = new ClaimsIdentity(claims, SchemeName, ClaimTypes.Name, ClaimTypes.Role);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);

            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
