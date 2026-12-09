using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.RegularExpressions;
using FluentAssertions;
using L2SLedger.API.Configuration;
using L2SLedger.API.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace L2SLedger.API.Tests.Middleware;

/// <summary>
/// Testes de exemplo do X-Correlation-Id e do log de requisição com UserId.
/// Requirements 13.1, 13.2 e 13.3.
/// </summary>
public class CorrelationIdRequestLogTests
{
    private const string HeaderName = "X-Correlation-Id";
    private const string ProbePath = "/probe";
    private static readonly Regex ExpectedFormat = new(
        "^[A-Za-z0-9-]{1,64}$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    [Theory]
    [InlineData("abc-123")]
    [InlineData("existing-id-12345")]
    [InlineData("A")]
    public async Task InvokeAsync_KeepsValidCorrelationId(string incoming)
    {
        var context = CreateContextWithHeader(incoming);

        await RunMiddlewareAsync(context);

        context.Response.Headers[HeaderName].ToString().Should().Be(incoming);
    }

    [Fact]
    public async Task InvokeAsync_KeepsCorrelationIdWithExactly64Characters()
    {
        var incoming = new string('a', 64);
        var context = CreateContextWithHeader(incoming);

        await RunMiddlewareAsync(context);

        context.Response.Headers[HeaderName].ToString().Should().Be(incoming);
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("under_score")]
    [InlineData("semi;colon")]
    [InlineData("dot.separated")]
    [InlineData("<script>")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task InvokeAsync_RegeneratesInvalidCorrelationId(string incoming)
    {
        var context = CreateContextWithHeader(incoming);

        await RunMiddlewareAsync(context);

        AssertRegeneratedId(context.Response.Headers[HeaderName].ToString(), incoming);
    }

    [Fact]
    public async Task InvokeAsync_RegeneratesCorrelationIdLongerThan64Characters()
    {
        var incoming = new string('a', 65);
        var context = CreateContextWithHeader(incoming);

        await RunMiddlewareAsync(context);

        AssertRegeneratedId(context.Response.Headers[HeaderName].ToString(), incoming);
    }

    [Fact]
    public async Task InvokeAsync_RegeneratesWhenHeaderIsRepeated()
    {
        // Dois valores no mesmo cabeçalho viram "abc,def" ao serem lidos como texto e não casam com a regra.
        var context = new DefaultHttpContext();
        context.Request.Headers[HeaderName] = new StringValues(new[] { "abc", "def" });

        await RunMiddlewareAsync(context);

        AssertRegeneratedId(context.Response.Headers[HeaderName].ToString(), "abc,def");
    }

    [Fact]
    public async Task RequestLog_IncludesUserIdFromNameIdentifierClaim()
    {
        var userId = Guid.NewGuid();
        var principal = CreatePrincipal(new Claim(ClaimTypes.NameIdentifier, userId.ToString()));

        var (app, sink) = await CreateAppAsync(principal);
        await using (app)
        using (var client = app.GetTestClient())
        {
            await client.GetAsync(ProbePath);
        }

        ScalarString(FindRequestLog(sink), "UserId").Should().Be(userId.ToString());
    }

    [Fact]
    public async Task RequestLog_OmitsUserId_WhenOnlySubClaimIsPresent()
    {
        var principal = CreatePrincipal(new Claim("sub", Guid.NewGuid().ToString()));

        var (app, sink) = await CreateAppAsync(principal);
        await using (app)
        using (var client = app.GetTestClient())
        {
            await client.GetAsync(ProbePath);
        }

        FindRequestLog(sink).Properties.ContainsKey("UserId").Should().BeFalse();
    }

    [Fact]
    public async Task RequestLog_OmitsUserId_ForAnonymousRequest()
    {
        var (app, sink) = await CreateAppAsync(principal: null);
        await using (app)
        using (var client = app.GetTestClient())
        {
            await client.GetAsync(ProbePath);
        }

        FindRequestLog(sink).Properties.ContainsKey("UserId").Should().BeFalse();
    }

    [Fact]
    public async Task RequestLog_UsesSameCorrelationIdAsResponse_WhenHeaderIsInvalid()
    {
        var (app, sink) = await CreateAppAsync(principal: null);
        await using (app)
        using (var client = app.GetTestClient())
        using (var request = new HttpRequestMessage(HttpMethod.Get, ProbePath))
        {
            request.Headers.TryAddWithoutValidation(HeaderName, "bad_value;drop");

            var response = await client.SendAsync(request);

            var responseId = response.Headers.GetValues(HeaderName).Single();
            AssertRegeneratedId(responseId, "bad_value;drop");
            ScalarString(FindRequestLog(sink), "CorrelationId").Should().Be(responseId);
        }
    }

    [Fact]
    public async Task RequestLog_UsesIncomingCorrelationId_WhenHeaderIsValid()
    {
        var (app, sink) = await CreateAppAsync(principal: null);
        await using (app)
        using (var client = app.GetTestClient())
        using (var request = new HttpRequestMessage(HttpMethod.Get, ProbePath))
        {
            request.Headers.TryAddWithoutValidation(HeaderName, "trace-abc-123");

            await client.SendAsync(request);

            ScalarString(FindRequestLog(sink), "CorrelationId").Should().Be("trace-abc-123");
        }
    }

    private static DefaultHttpContext CreateContextWithHeader(string value)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[HeaderName] = value;
        return context;
    }

    private static Task RunMiddlewareAsync(HttpContext context)
    {
        var middleware = new CorrelationIdMiddleware(
            _ => Task.CompletedTask,
            NullLogger<CorrelationIdMiddleware>.Instance);

        return middleware.InvokeAsync(context);
    }

    private static void AssertRegeneratedId(string responseId, string rejectedValue)
    {
        responseId.Should().NotBe(rejectedValue);
        ExpectedFormat.IsMatch(responseId).Should().BeTrue();
        responseId.Should().MatchRegex("^[0-9a-f]{32}$");
    }

    private static ClaimsPrincipal CreatePrincipal(params Claim[] claims) =>
        new(new ClaimsIdentity(claims, "Cookies"));

    /// <summary>
    /// Monta uma aplicação mínima com o pipeline real de observabilidade e um Serilog que grava em memória.
    /// O principal é definido antes do pipeline, assim o log de requisição lê a mesma identidade.
    /// </summary>
    private static async Task<(WebApplication App, CollectingSink Sink)> CreateAppAsync(ClaimsPrincipal? principal)
    {
        var sink = new CollectingSink();
        var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.FromLogContext() // Mesmo enriquecimento de ObservabilityExtensions.ConfigureSerilog
            .WriteTo.Sink(sink)
            .CreateLogger();

        // O evento de conclusão do UseSerilogRequestLogging é escrito pelo logger global (Log.Logger).
        // Sem essa atribuição ele vai para o logger silencioso padrão e não chega ao sink.
        Log.Logger = logger;

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Host.UseSerilog();

        var app = builder.Build();

        app.Use((context, next) =>
        {
            if (principal is not null)
            {
                context.User = principal;
            }

            return next(context);
        });
        app.UseObservabilityConfiguration();
        app.MapGet(ProbePath, () => Results.Ok());

        await app.StartAsync();
        return (app, sink);
    }

    /// <summary>
    /// Evento de conclusão do UseSerilogRequestLogging ("HTTP ... responded ..."), que carrega o
    /// diagnostic context com UserId. O evento "Request starting" do ASP.NET Core não é escolhido.
    /// </summary>
    private static LogEvent FindRequestLog(CollectingSink sink) =>
        sink.Events.Single(e => e.MessageTemplate.Text.Contains("responded", StringComparison.Ordinal));

    private static string? ScalarString(LogEvent logEvent, string name) =>
        logEvent.Properties.TryGetValue(name, out var value) && value is ScalarValue { Value: string text }
            ? text
            : null;

    private sealed class CollectingSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();

        public IReadOnlyCollection<LogEvent> Events => _events.ToArray();

        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
    }
}
