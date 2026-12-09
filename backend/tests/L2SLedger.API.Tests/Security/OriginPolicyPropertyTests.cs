using FsCheck;
using FsCheck.Xunit;
using L2SLedger.API.Security;

namespace L2SLedger.API.Tests.Security;

/// <summary>
/// Cenário gerado para a decisão do Origin_Guard: método, cabeçalho Origin, cabeçalho Referer
/// e lista de origens permitidas.
/// </summary>
public sealed record OriginScenario(
    string Method,
    string? Origin,
    RefererSample Referer,
    IReadOnlyList<string> Allowed);

/// <summary>
/// Valor de Referer gerado com a origem esperada. A origem esperada é calculada a partir dos
/// componentes usados na geração (esquema, host e porta), sem analisar a string novamente.
/// </summary>
public sealed record RefererSample(string? Text, string? ExpectedOrigin);

/// <summary>
/// Geradores de cenários do Origin_Guard. Hosts, portas e esquemas vêm de vocabulários pequenos
/// para que o Origin gerado coincida com as origens permitidas com frequência suficiente.
/// </summary>
public static class OriginArbitraries
{
    private static readonly string[] Methods =
    [
        "GET", "HEAD", "OPTIONS", "POST", "PUT", "PATCH", "DELETE",
        "get", "head", "options", "post", "Get", "TRACE", "CONNECT",
    ];

    private static readonly string[] Hosts =
        ["localhost", "127.0.0.1", "app.example.com.br", "pub.example.test", "api.example.dev"];

    private static readonly string[] Tlds = ["com", "br", "net", "org", "dev", "test"];

    private static readonly char[] Letters = "abcdefghijklmnopqrstuvwxyz".ToCharArray();

    private static readonly char[] LetterOrDigits = "abcdefghijklmnopqrstuvwxyz0123456789".ToCharArray();

    private static readonly string[] RawReferers =
    [
        "not a url",
        "/relativo/caminho",
        "ftp://files.example/x",
        "javascript:alert(1)",
        "https://",
        "http://",
        "mailto:alguem@example.com",
        "   ",
        "//host.example/x",
    ];

    private static readonly string[] UserInfos = ["", "", "usuario@", "usuario:x@"];

    private static readonly string[] Paths = ["", "/", "/caminho/x", "/a?b=c", "/p#fragmento"];

    private static readonly Func<string, string>[] Mutations =
    [
        origin => origin + "/",
        origin => origin.ToUpperInvariant(),
        origin => " " + origin,
        origin => origin + "?x=1",
        origin => origin.Replace("https", "http", StringComparison.Ordinal),
    ];

    public static Arbitrary<OriginScenario> Scenario() =>
        Arb.From(
            Method()
                .Zip(Origin(), Referer(), (method, origin, referer) => (method, origin, referer))
                .Zip(Allowed(), (head, allowed) => new OriginScenario(head.method, head.origin, head.referer, allowed)));

    /// <summary>
    /// Componentes de uma origem canônica: esquema, host e porta opcional.
    /// </summary>
    private sealed record OriginParts(string Scheme, string Host, int? Port);

    private static Gen<string> Method() => Gen.Elements(Methods);

    private static Gen<string?> Origin() =>
        Gen.Frequency(new[]
        {
            Tuple.Create(2, Gen.Constant<string?>(null)),
            Tuple.Create(1, Gen.Constant<string?>(string.Empty)),
            Tuple.Create(1, Gen.Constant<string?>("null")),
            Tuple.Create(4, Canonical().Select(origin => (string?)origin)),
            Tuple.Create(2, Canonical().Zip(Gen.Elements(Mutations), (origin, mutate) => (string?)mutate(origin))),
        });

    private static Gen<RefererSample> Referer() =>
        Gen.Frequency(new[]
        {
            Tuple.Create(1, Gen.Constant(new RefererSample(null, null))),
            Tuple.Create(1, Gen.Constant(new RefererSample(string.Empty, null))),
            Tuple.Create(2, Gen.Elements(RawReferers).Select(text => new RefererSample(text, null))),
            Tuple.Create(
                6,
                Parts().Zip(
                    Gen.Elements(UserInfos),
                    Gen.Elements(Paths),
                    (parts, userInfo, path) => Structured(parts, userInfo, path))),
        });

    private static Gen<IReadOnlyList<string>> Allowed() =>
        Canonical()
            .ListOf()
            .Select(origins => (IReadOnlyList<string>)origins.Take(5).ToList());

    private static Gen<string> Canonical() => Parts().Select(CanonicalOrigin);

    private static Gen<OriginParts> Parts() =>
        Scheme().Zip(Host(), Port(), (scheme, host, port) => new OriginParts(scheme, host, port));

    private static Gen<string> Scheme() =>
        Gen.Frequency(new[]
        {
            Tuple.Create(2, Gen.Constant("http")),
            Tuple.Create(3, Gen.Constant("https")),
            Tuple.Create(1, Gen.Constant("ftp")),
            Tuple.Create(1, Gen.Constant("ws")),
        });

    private static Gen<string> Host() =>
        Gen.Frequency(new[]
        {
            Tuple.Create(3, Gen.Elements(Hosts)),
            Tuple.Create(
                2,
                Gen.Elements(Letters)
                    .Zip(
                        Gen.Elements(LetterOrDigits).ListOf(),
                        (first, rest) => first.ToString() + new string(rest.Take(6).ToArray()))
                    .Zip(Gen.Elements(Tlds), (label, tld) => $"{label}.{tld}")),
        });

    private static Gen<int?> Port() =>
        Gen.Frequency(new[]
        {
            Tuple.Create(3, Gen.Constant<int?>(null)),
            Tuple.Create(2, Gen.Elements(new[] { 80, 443 }).Select(port => (int?)port)),
            Tuple.Create(2, Gen.Elements(new[] { 3000, 8080, 8443 }).Select(port => (int?)port)),
            Tuple.Create(1, Gen.Choose(1, 65535).Select(port => (int?)port)),
        });

    /// <summary>
    /// Modelo de referência de porta padrão: 80 para http e 443 para https. Outros esquemas não têm
    /// porta omitida na forma canônica.
    /// </summary>
    private static int? DefaultPort(string scheme) => scheme switch
    {
        "http" => 80,
        "https" => 443,
        _ => null,
    };

    private static bool IsWebScheme(string scheme) => scheme is "http" or "https";

    /// <summary>
    /// Forma canônica <c>esquema://host[:porta]</c>, sem barra final e sem a porta padrão do esquema.
    /// </summary>
    private static string CanonicalOrigin(OriginParts parts)
    {
        var omitPort = parts.Port is null || parts.Port == DefaultPort(parts.Scheme);
        var portSuffix = omitPort ? string.Empty : $":{parts.Port}";

        return $"{parts.Scheme}://{parts.Host}{portSuffix}";
    }

    /// <summary>
    /// Monta um Referer com userinfo e caminho opcionais. A porta explícita entra na string mesmo
    /// quando é a padrão, porque a origem esperada omite a porta padrão.
    /// </summary>
    private static RefererSample Structured(OriginParts parts, string userInfo, string path)
    {
        var portSuffix = parts.Port is { } port ? $":{port}" : string.Empty;
        var text = $"{parts.Scheme}://{userInfo}{parts.Host}{portSuffix}{path}";
        var expectedOrigin = IsWebScheme(parts.Scheme) ? CanonicalOrigin(parts) : null;

        return new RefererSample(text, expectedOrigin);
    }
}

/// <summary>
/// Propriedade de decisão do Origin_Guard (<see cref="OriginPolicy.IsAllowed"/>).
/// </summary>
public class OriginPolicyPropertyTests
{
    private static readonly string[] SafeMethods = ["GET", "HEAD", "OPTIONS"];

    /// <summary>
    /// **Validates: Requirements 14.5, 14.6, 14.7, 14.8**
    /// </summary>
    // Feature: security-vulnerabilities-remediation, Property 9: Decisão do Origin_Guard
    [Property(MaxTest = 100)]
    public Property IsAllowed_matches_the_reference_decision()
    {
        return Prop.ForAll(OriginArbitraries.Scenario(), scenario =>
        {
            var actual = OriginPolicy.IsAllowed(
                scenario.Method,
                scenario.Origin,
                scenario.Referer.Text,
                scenario.Allowed);

            var expected = ExpectedDecision(scenario);

            return (actual == expected)
                .Classify(expected, "permitido")
                .Classify(!expected, "bloqueado");
        });
    }

    /// <summary>
    /// Modelo de referência: métodos seguros passam; sem Origin, o Referer decide pela origem extraída;
    /// com Origin presente, só a própria Origin decide. Origin vazia conta como ausente.
    /// </summary>
    private static bool ExpectedDecision(OriginScenario scenario)
    {
        if (SafeMethods.Contains(scenario.Method, StringComparer.Ordinal))
        {
            return true;
        }

        if (IsAbsent(scenario.Origin))
        {
            if (IsAbsent(scenario.Referer.Text))
            {
                return true;
            }

            return scenario.Referer.ExpectedOrigin is { } refererOrigin
                && IsListed(refererOrigin, scenario.Allowed);
        }

        return IsListed(scenario.Origin!, scenario.Allowed);
    }

    private static bool IsAbsent(string? value) => string.IsNullOrEmpty(value);

    private static bool IsListed(string origin, IReadOnlyList<string> allowed) =>
        allowed.Any(entry => string.Equals(entry, origin, StringComparison.Ordinal));
}
