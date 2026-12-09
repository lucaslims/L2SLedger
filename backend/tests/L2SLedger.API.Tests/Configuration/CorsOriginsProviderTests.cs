using FluentAssertions;
using L2SLedger.API.Configuration;
using Microsoft.Extensions.Configuration;

namespace L2SLedger.API.Tests.Configuration;

/// <summary>
/// Testa a precedência entre a lista indexada (appsettings) e o valor escalar (variável de ambiente)
/// de Cors:AllowedOrigins, como o docker-compose.prod.yml a define.
/// </summary>
public class CorsOriginsProviderTests
{
    [Fact]
    public void Get_ScalarValue_OverridesInheritedIndexedOrigins()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = "http://localhost",
            ["Cors:AllowedOrigins"] = "https://app.example.com",
        });

        CorsOriginsProvider.Get(configuration).Should().Equal("https://app.example.com");
    }

    [Fact]
    public void Get_ScalarValueWithCommasAndTrailingSlash_IsSplitAndNormalized()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = "http://localhost",
            ["Cors:AllowedOrigins"] = "https://app.example.com/, https://admin.example.com",
        });

        CorsOriginsProvider.Get(configuration)
            .Should().Equal("https://app.example.com", "https://admin.example.com");
    }

    [Fact]
    public void Get_OnlyIndexedOrigins_ReturnsThemInOrder()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = "http://localhost",
            ["Cors:AllowedOrigins:1"] = "http://localhost:3000",
        });

        CorsOriginsProvider.Get(configuration).Should().Equal("http://localhost", "http://localhost:3000");
    }

    [Fact]
    public void Get_NoOrigins_ReturnsDefaultOrigin()
    {
        var configuration = Build(new Dictionary<string, string?>());

        CorsOriginsProvider.Get(configuration).Should().Equal(CorsOriginsProvider.DefaultOrigin);
    }

    private static IConfiguration Build(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
