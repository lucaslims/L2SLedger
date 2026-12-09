using FluentAssertions;
using L2SLedger.API.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Net;
using System.Threading.RateLimiting;

namespace L2SLedger.API.Tests.Security;

/// <summary>
/// Testa o rate limiting da política "auth" atrás do proxy reverso: cabeçalhos
/// X-Forwarded-For são aceitos somente da rede confiável. Requirements 3.3, 3.4 e 3.5.
/// </summary>
/// <remarks>
/// O host mínimo replica a política "auth" de Program.cs, porque ela está inline em Program.cs
/// e não é extraída para um método reutilizável.
/// </remarks>
public class ForwardedHeaderRateLimitTests
{
    private const string TrustedProxyPeer = "172.17.0.2";
    private const string ExternalPeer = "203.0.113.10";
    private const string ClientA = "198.51.100.1";
    private const string ClientB = "198.51.100.2";
    private const string ProbePath = "/probe";
    private const string ResolvedIpHeader = "X-Resolved-Ip";
    private const int AuthPermitLimit = 10;

    [Fact]
    public async Task TrustedProxy_DistinctForwardedFor_UseSeparatePartitions()
    {
        using var host = await CreateHostAsync();
        var server = host.GetTestServer();

        for (var i = 0; i < AuthPermitLimit; i++)
        {
            var response = await SendAsync(server, TrustedProxyPeer, ClientA);
            response.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        }

        var blocked = await SendAsync(server, TrustedProxyPeer, ClientA);
        blocked.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);

        var otherClient = await SendAsync(server, TrustedProxyPeer, ClientB);
        otherClient.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        otherClient.Response.Headers[ResolvedIpHeader].ToString().Should().Be(ClientB);
    }

    [Fact]
    public async Task ExternalPeer_ForwardedFor_IsIgnored_AndConnectionIpIsUsedForPartition()
    {
        using var host = await CreateHostAsync();
        var server = host.GetTestServer();

        for (var i = 0; i < AuthPermitLimit; i++)
        {
            var response = await SendAsync(server, ExternalPeer, ClientA);
            response.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
            response.Response.Headers[ResolvedIpHeader].ToString().Should().Be(ExternalPeer);
        }

        // Outro X-Forwarded-For vindo do mesmo peer externo cai no mesmo balde do IP da conexão.
        var rotated = await SendAsync(server, ExternalPeer, ClientB);
        rotated.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
    }

    [Fact]
    public void KnownNetworks_WhenConfigurationIsAbsent_DefaultsToDockerBridgeRange()
    {
        var services = new ServiceCollection();
        services.AddForwardedHeadersConfiguration(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

        // O loopback padrão do framework permanece; a faixa do Caddy é acrescentada.
        options.KnownNetworks.Should().ContainSingle(network =>
            network.Prefix.Equals(IPAddress.Parse("172.16.0.0")) && network.PrefixLength == 12);
        options.ForwardLimit.Should().Be(1);
    }

    private static async Task<IHost> CreateHostAsync()
    {
        var host = new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddForwardedHeadersConfiguration(new ConfigurationBuilder().Build());
                    services.AddRateLimiter(options =>
                    {
                        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                        options.AddPolicy("auth", context =>
                        {
                            var partitionKey = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                            return RateLimitPartition.GetFixedWindowLimiter(
                                partitionKey,
                                _ => new FixedWindowRateLimiterOptions
                                {
                                    PermitLimit = AuthPermitLimit,
                                    Window = TimeSpan.FromMinutes(1),
                                    QueueLimit = 0,
                                    AutoReplenishment = true
                                });
                        });
                    });
                })
                .Configure(app =>
                {
                    app.UseForwardedHeaders();
                    app.UseRouting();
                    app.UseRateLimiter();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapGet(ProbePath, (HttpContext context) =>
                        {
                            context.Response.Headers[ResolvedIpHeader] = context.Connection.RemoteIpAddress?.ToString();
                            return Results.Ok();
                        }).RequireRateLimiting("auth");
                    });
                }))
            .Build();

        await host.StartAsync();
        return host;
    }

    private static Task<HttpContext> SendAsync(TestServer server, string peerIp, string forwardedFor) =>
        server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(peerIp);
            context.Request.Method = HttpMethods.Get;
            context.Request.Path = ProbePath;
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        });
}
