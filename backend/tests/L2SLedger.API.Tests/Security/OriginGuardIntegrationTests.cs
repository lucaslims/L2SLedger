using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using L2SLedger.API.Configuration;
using L2SLedger.API.Controllers;
using L2SLedger.Application.DTOs.Auth;
using L2SLedger.Application.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using System.Threading.RateLimiting;
using AppAuthService = L2SLedger.Application.Interfaces.IAuthenticationService;

namespace L2SLedger.API.Tests.Security;

/// <summary>
/// Testes de integração do Origin_Guard (<c>OriginGuardMiddleware</c>) no pipeline real de
/// <c>ApiExtensions.UseApiConfiguration</c>, com <c>Cors:AllowedOrigins</c> configurado.
/// Requirements 14.5, 14.6, 14.7, 14.8 e 14.9.
/// </summary>
/// <remarks>
/// O login usa o <c>AuthController</c> real. Somente <c>IAuthenticationService</c> é dublê, porque o
/// serviço real valida o Firebase ID Token. Os demais testes usam um endpoint fictício no mesmo
/// pipeline e contam as chamadas, para provar que o guard encerra a requisição antes do endpoint.
/// </remarks>
public class OriginGuardIntegrationTests
{
    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task OriginGuard_ForeignOrigin_Returns403ForStateChangingMethods(string method)
    {
        await using var host = await OriginGuardTestHost.StartAsync();

        var response = await host.SendAsync(
            new HttpMethod(method),
            OriginGuardTestHost.ProbePath,
            origin: OriginGuardTestHost.ForeignOrigin);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await AssertAuthForbiddenBodyAsync(response);
        host.ProbeHits.Should().Be(0, "o guard deve encerrar a requisição antes do endpoint");
    }

    [Fact]
    public async Task OriginGuard_AllowedOrigin_PassesPost()
    {
        await using var host = await OriginGuardTestHost.StartAsync();

        var response = await host.SendAsync(
            HttpMethod.Post,
            OriginGuardTestHost.ProbePath,
            origin: OriginGuardTestHost.AllowedOrigin);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.ProbeHits.Should().Be(1);
    }

    [Fact]
    public async Task OriginGuard_ForeignOrigin_PassesGet()
    {
        await using var host = await OriginGuardTestHost.StartAsync();

        var response = await host.SendAsync(
            HttpMethod.Get,
            OriginGuardTestHost.ProbePath,
            origin: OriginGuardTestHost.ForeignOrigin);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.ProbeHits.Should().Be(1);
    }

    [Fact]
    public async Task OriginGuard_PostWithoutOriginAndReferer_Passes()
    {
        await using var host = await OriginGuardTestHost.StartAsync();

        var response = await host.SendAsync(HttpMethod.Post, OriginGuardTestHost.ProbePath);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.ProbeHits.Should().Be(1);
    }

    [Fact]
    public async Task OriginGuard_PostWithForeignReferer_Returns403()
    {
        await using var host = await OriginGuardTestHost.StartAsync();

        var response = await host.SendAsync(
            HttpMethod.Post,
            OriginGuardTestHost.ProbePath,
            referer: $"{OriginGuardTestHost.ForeignOrigin}/pagina-maliciosa");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await AssertAuthForbiddenBodyAsync(response);
        host.ProbeHits.Should().Be(0);
    }

    [Fact]
    public async Task OriginGuard_LoginFromFrontendOrigin_StillSucceedsAndSetsSessionCookie()
    {
        await using var host = await OriginGuardTestHost.StartAsync();

        var response = await host.SendAsync(
            HttpMethod.Post,
            OriginGuardTestHost.LoginPath,
            origin: OriginGuardTestHost.AllowedOrigin,
            body: new LoginRequest { FirebaseIdToken = "firebase-id-token-de-teste" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.TryGetValues("Set-Cookie", out var cookies).Should().BeTrue();
        cookies!.Any(cookie => cookie.StartsWith("l2sledger-auth=", StringComparison.Ordinal))
            .Should().BeTrue("o login aceito deve emitir o cookie de sessão");
        host.Auth.Verify(
            service => service.LoginAsync(It.IsAny<LoginRequest>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private static async Task AssertAuthForbiddenBodyAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        body.GetProperty("error").GetProperty("code").GetString().Should().Be("AUTH_FORBIDDEN");
    }

    /// <summary>
    /// Host com o pipeline real de <c>UseApiConfiguration</c>, o <c>AuthController</c> real e um endpoint
    /// fictício em <see cref="ProbePath"/> que aceita todos os métodos de teste.
    /// </summary>
    private sealed class OriginGuardTestHost : IAsyncDisposable
    {
        public const string AllowedOrigin = "https://app.l2sledger.test";
        public const string ForeignOrigin = "https://evil.example.com";
        public const string ProbePath = "/origin-guard/probe";
        public const string LoginPath = "/api/v1/auth/login";

        private static readonly Guid UserId = Guid.Parse("7d0c3c0e-2a7b-4a52-9d4e-1f3c5b6a7e01");

        private readonly WebApplication _app;
        private readonly HttpClient _client;
        private readonly ProbeCounter _probe;

        private OriginGuardTestHost(WebApplication app, HttpClient client, ProbeCounter probe, Mock<AppAuthService> auth)
        {
            _app = app;
            _client = client;
            _probe = probe;
            Auth = auth;
        }

        public Mock<AppAuthService> Auth { get; }

        public int ProbeHits => _probe.Count;

        public static async Task<OriginGuardTestHost> StartAsync()
        {
            var probe = new ProbeCounter();
            var auth = CreateAuthenticationService();

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Testing"
            });
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                // Mesma lista que Cors__AllowedOrigins em produção, na forma indexada.
                [$"{CorsOriginsProvider.ConfigKey}:0"] = AllowedOrigin
            });

            var services = builder.Services;
            services.AddControllersConfiguration();
            services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
            services.AddCorsConfiguration(builder.Configuration);
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                // Política de nome igual ao [EnableRateLimiting("auth")] do login, sem limite: o limite não é o alvo destes testes.
                options.AddPolicy("auth", _ => RateLimitPartition.GetNoLimiter("origin-guard-tests"));
            });
            services.AddScoped<AppAuthService>(_ => auth.Object);

            // Mesma configuração de cookie da produção (nome l2sledger-auth, HttpOnly, Secure). O
            // SessionValidationEvents exige IUserRepository ao inicializar o handler, mas nenhuma requisição
            // destes testes envia cookie, então o repositório não é consultado.
            services.AddScoped<IUserRepository>(_ => new Mock<IUserRepository>().Object);
            services.AddCookieAuthenticationConfiguration();

            var app = builder.Build();
            app.UseApiConfiguration();
            app.MapMethods(
                ProbePath,
                ["GET", "POST", "PUT", "PATCH", "DELETE"],
                () =>
                {
                    probe.Increment();
                    return Results.Ok();
                });
            await app.StartAsync();

            return new OriginGuardTestHost(app, app.GetTestClient(), probe, auth);
        }

        /// <summary>
        /// Envia uma requisição sem autenticação. <paramref name="origin"/> e <paramref name="referer"/>
        /// são enviados somente quando não são nulos.
        /// </summary>
        public Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string path,
            string? origin = null,
            string? referer = null,
            object? body = null)
        {
            var request = new HttpRequestMessage(method, path);

            if (origin is not null)
            {
                request.Headers.Add("Origin", origin);
            }

            if (referer is not null)
            {
                request.Headers.Referrer = new Uri(referer);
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

        private static Mock<AppAuthService> CreateAuthenticationService()
        {
            var auth = new Mock<AppAuthService>();
            auth.Setup(service => service.LoginAsync(It.IsAny<LoginRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new LoginResponse
                {
                    User = new UserDto
                    {
                        Id = UserId,
                        Email = "dono@l2sledger.test",
                        DisplayName = "Dono de Teste",
                        Status = "Active",
                        Roles = ["Leitura"],
                        CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                    }
                });

            return auth;
        }

        private sealed class ProbeCounter
        {
            private int _count;

            public int Count => Volatile.Read(ref _count);

            public void Increment() => Interlocked.Increment(ref _count);
        }
    }
}
