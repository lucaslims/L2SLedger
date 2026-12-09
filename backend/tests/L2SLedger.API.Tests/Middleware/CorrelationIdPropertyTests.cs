using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using L2SLedger.API.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Moq;

namespace L2SLedger.API.Tests.Middleware;

/// <summary>
/// Teste de propriedade do CorrelationIdMiddleware (Requirements 13.1 e 13.2).
/// Usa o mesmo host de teste de CorrelationIdMiddlewareTests: DefaultHttpContext e chamada direta de InvokeAsync.
///
/// Os valores gerados são conteúdo de cabeçalho HTTP válido e nunca contêm CR nem LF, porque o Kestrel
/// não entrega esses caracteres ao middleware. Sem eles, o <c>$</c> do regex (que também casa antes de
/// uma quebra de linha final) não muda o resultado. O critério de aceite é escrito como uma verificação
/// caractere a caractere, independente do regex do middleware.
/// </summary>
public class CorrelationIdPropertyTests
{
    private const string CorrelationIdHeader = "X-Correlation-Id";

    // Feature: security-vulnerabilities-remediation, Property 8: Correlation ID aceito ou regenerado
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CorrelationIdHeaderGenerators) })]
    public void Property_CorrelationId_IsAcceptedOrRegenerated(string headerValue)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdHeader] = headerValue;

        var loggerMock = new Mock<ILogger<CorrelationIdMiddleware>>();
        var middleware = new CorrelationIdMiddleware(_ => Task.CompletedTask, loggerMock.Object);

        middleware.InvokeAsync(context).GetAwaiter().GetResult();

        var responseId = context.Response.Headers[CorrelationIdHeader].ToString();

        if (MatchesSpecPattern(headerValue))
        {
            responseId.Should().Be(headerValue);
        }
        else
        {
            responseId.Should().NotBe(headerValue);
            MatchesSpecPattern(responseId).Should().BeTrue("o valor gerado deve casar com ^[A-Za-z0-9-]{1,64}$");
            responseId.Should().HaveLength(32);
            responseId.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')).Should().BeTrue(
                "Guid.NewGuid().ToString(\"N\") usa apenas dígitos e letras minúsculas hexadecimais");
        }
    }

    /// <summary>Critério de aceite de Requirement 13.1: 1 a 64 caracteres, todos em [A-Za-z0-9-].</summary>
    private static bool MatchesSpecPattern(string value) =>
        value.Length is >= 1 and <= 64
        && value.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}

/// <summary>
/// Geradores de valores de X-Correlation-Id. Misturam candidatos válidos, texto arbitrário de cabeçalho
/// e casos quase válidos (um caractere inválido inserido em um valor válido).
/// </summary>
public static class CorrelationIdHeaderGenerators
{
    private const string ValidChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-";

    // Caracteres permitidos em valor de cabeçalho HTTP: tab, ASCII imprimível e obs-text (0x80-0xFF). Sem CR nem LF.
    private static readonly char[] HeaderChars = BuildHeaderChars();

    public static Arbitrary<string> HeaderValue()
    {
        var validCandidate = StringOf(Gen.Elements(ValidChars.ToCharArray()), LengthGen());
        var headerText = StringOf(Gen.Elements(HeaderChars), LengthGen());
        var nearMiss = from s in validCandidate
                       from extra in Gen.Elements(HeaderChars)
                       from position in Gen.Choose(0, s.Length)
                       select s.Insert(position, extra.ToString());

        return Arb.From(Gen.OneOf(new[] { validCandidate, headerText, nearMiss }));
    }

    // Os tamanhos de fronteira (0, 1, 63, 64, 65) aparecem com frequência, além de comprimentos uniformes até 80.
    private static Gen<int> LengthGen() =>
        Gen.OneOf(new[] { Gen.Elements(new[] { 0, 1, 63, 64, 65, 66 }), Gen.Choose(0, 80) });

    private static Gen<string> StringOf(Gen<char> chars, Gen<int> length) =>
        from n in length
        from cs in chars.ArrayOf(n)
        select new string(cs);

    private static char[] BuildHeaderChars()
    {
        var list = new List<char> { '\t' };
        for (var c = ' '; c <= '~'; c++)
        {
            list.Add(c);
        }

        for (var c = '\u0080'; c <= '\u00FF'; c++)
        {
            list.Add(c);
        }

        return list.ToArray();
    }
}
