using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using L2SLedger.API.Configuration;
using L2SLedger.API.Controllers;
using L2SLedger.Application.DTOs.Exports;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.Validators.Exports;
using L2SLedger.Domain.Constants;
using L2SLedger.Domain.Entities;
using L2SLedger.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace L2SLedger.API.Tests.RateLimiting;

/// <summary>
/// Testa a política "exports" (Requirement 12.5) com o ExportsController real, o pipeline de
/// autenticação e autorização real e a política registrada por RateLimitingExtensions.AddExportsPolicy.
/// Somente o repositório de exportações e o armazenamento de arquivos são substituídos por dublês,
/// porque não há banco nem armazenamento nos testes.
/// </summary>
public class ExportsRateLimitingTests
{
    private const string UserA = "7d0c3c0e-2a7b-4a52-9d4e-1f3c5b6a7e01";
    private const string UserB = "7d0c3c0e-2a7b-4a52-9d4e-1f3c5b6a7e02";
    private const string SharedPeerIp = "198.51.100.20";
    private const string ExportPath = "/api/v1/exports/transactions";
    private const string RequestBody = "{\"format\":1}";
    private const int ExportLimit = RateLimitingExtensions.ExportsPermitLimit;

    [Fact]
    public async Task SixthExportRequestFromSameUser_WithinOneMinute_IsRejectedWith429()
    {
        var repository = CreateRepositoryMock();
        using var host = await CreateHostAsync(repository);
        var server = host.GetTestServer();

        for (var i = 0; i < ExportLimit; i++)
        {
            var created = await SendExportAsync(server, UserA);
            created.Response.StatusCode.Should().Be(StatusCodes.Status201Created, $"o pedido {i + 1} está dentro do limite");
        }

        var rejected = await SendExportAsync(server, UserA);

        rejected.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
        repository.Verify(
            r => r.TryAddIfBelowActiveLimitAsync(It.IsAny<Export>(), It.IsAny<int>()),
            Times.Exactly(ExportLimit));
    }

    [Fact]
    public async Task RejectedExportRequest_ReturnsStandardErrorEnvelope()
    {
        var repository = CreateRepositoryMock();
        using var host = await CreateHostAsync(repository);
        var server = host.GetTestServer();

        for (var i = 0; i < ExportLimit; i++)
        {
            await SendExportAsync(server, UserA);
        }

        var rejected = await SendExportAsync(server, UserA);

        rejected.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
        rejected.Response.ContentType.Should().StartWith("application/json");

        using var document = await JsonDocument.ParseAsync(rejected.Response.Body);
        var error = document.RootElement.GetProperty("error");
        error.GetProperty("code").GetString().Should().Be(ErrorCodes.SYS_RATE_LIMIT_EXCEEDED);
        error.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task OtherUser_IsNotAffected_WhenAnotherUserHitsTheLimit()
    {
        var repository = CreateRepositoryMock();
        using var host = await CreateHostAsync(repository);
        var server = host.GetTestServer();

        for (var i = 0; i < ExportLimit; i++)
        {
            await SendExportAsync(server, UserA);
        }

        var blocked = await SendExportAsync(server, UserA);
        blocked.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);

        // Mesmo IP de origem: a partição é por usuário, então o usuário B não pode ser bloqueado pelo IP.
        var otherUser = await SendExportAsync(server, UserB);
        otherUser.Response.StatusCode.Should().Be(StatusCodes.Status201Created);
    }

    [Fact]
    public void ResolveExportsPartitionKey_AuthenticatedUser_UsesUserIdEvenWhenIpChanges()
    {
        var context = new DefaultHttpContext();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.NameIdentifier, UserA) }, "Test"));
        context.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.1");

        RateLimitingExtensions.ResolveExportsPartitionKey(context).Should().Be($"user:{UserA}");
    }

    [Fact]
    public void ResolveExportsPartitionKey_WithoutUserClaim_FallsBackToRemoteIp()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.1");

        RateLimitingExtensions.ResolveExportsPartitionKey(context).Should().Be("ip:198.51.100.1");
    }

    [Fact]
    public void ResolveExportsPartitionKey_WithoutUserClaimOrIp_UsesUnknownKey()
    {
        var context = new DefaultHttpContext();

        RateLimitingExtensions.ResolveExportsPartitionKey(context).Should().Be("unknown");
    }

    private static Mock<IExportRepository> CreateRepositoryMock()
    {
        var repository = new Mock<IExportRepository>();
        repository
            .Setup(r => r.TryAddIfBelowActiveLimitAsync(It.IsAny<Export>(), It.IsAny<int>()))
            .ReturnsAsync(true);
        return repository;
    }

    private static async Task<IHost> CreateHostAsync(Mock<IExportRepository> repository)
    {
        var host = new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddLogging();
                    services.AddHttpContextAccessor();
                    services.AddMappingConfiguration();
                    services.AddControllers().AddApplicationPart(typeof(ExportsController).Assembly);

                    services.AddAuthentication(TestUserAuthHandler.SchemeName)
                        .AddScheme<AuthenticationSchemeOptions, TestUserAuthHandler>(TestUserAuthHandler.SchemeName, _ => { });
                    services.AddAuthorization();

                    services.AddRateLimiter(options =>
                    {
                        options.AddStandardRejectionResponse();
                        options.AddExportsPolicy();
                    });

                    services.AddScoped<IExportRepository>(_ => repository.Object);
                    services.AddScoped<IFileStorageService>(_ => new Mock<IFileStorageService>().Object);
                    services.AddScoped<ICurrentUserService, CurrentUserService>();
                    services.AddScoped<IValidator<GetExportsRequest>, GetExportsRequestValidator>();
                    services.AddExportUseCases();
                })
                .Configure(app =>
                {
                    // Mesma ordem de ApiExtensions.UseApiConfiguration: autenticação e autorização antes do rate limiter.
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseRateLimiter();
                    app.UseEndpoints(endpoints => endpoints.MapControllers());
                }))
            .Build();

        await host.StartAsync();
        return host;
    }

    private static Task<HttpContext> SendExportAsync(TestServer server, string userId) =>
        server.SendAsync(context =>
        {
            var body = Encoding.UTF8.GetBytes(RequestBody);
            context.Connection.RemoteIpAddress = IPAddress.Parse(SharedPeerIp);
            context.Request.Method = HttpMethods.Post;
            context.Request.Path = ExportPath;
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = body.Length;
            context.Request.Body = new MemoryStream(body);
            context.Request.Headers[TestUserAuthHandler.UserHeader] = userId;
        });

    /// <summary>
    /// Autenticação de teste: cada requisição assume o usuário do cabeçalho X-Test-User,
    /// com a claim NameIdentifier que o cookie real carrega.
    /// </summary>
    internal sealed class TestUserAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public const string SchemeName = "TestUser";
        public const string UserHeader = "X-Test-User";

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
                return Task.FromResult(AuthenticateResult.Fail("Cabeçalho de usuário de teste ausente."));
            }

            var identity = new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) },
                SchemeName);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);

            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
