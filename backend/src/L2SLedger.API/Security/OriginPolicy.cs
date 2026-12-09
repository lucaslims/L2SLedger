namespace L2SLedger.API.Security;

/// <summary>
/// Decisão do Origin_Guard como função pura, sem I/O. Requirements 14.5, 14.6, 14.7 e 14.8.
/// </summary>
public static class OriginPolicy
{
    /// <summary>
    /// Decide se uma requisição pode seguir para o pipeline.
    /// </summary>
    /// <param name="method">Método HTTP, comparado de forma ordinal (case-sensitive).</param>
    /// <param name="origin">Valor do cabeçalho <c>Origin</c>, ou null/vazio quando ausente.</param>
    /// <param name="referer">Valor do cabeçalho <c>Referer</c>, ou null/vazio quando ausente.</param>
    /// <param name="allowed">Origens permitidas, no formato <c>esquema://host[:porta]</c> sem barra final.</param>
    /// <returns>
    /// <c>true</c> para <c>GET</c>, <c>HEAD</c> e <c>OPTIONS</c>; para os demais métodos, <c>true</c>
    /// quando não há <c>Origin</c> nem <c>Referer</c>, ou quando a origem presente está em <paramref name="allowed"/>.
    /// Um <c>Referer</c> sem origem absoluta http(s) é recusado.
    /// </returns>
    public static bool IsAllowed(string method, string? origin, string? referer, IReadOnlyCollection<string> allowed)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(allowed);

        if (IsSafeMethod(method))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(origin))
        {
            return IsListed(origin, allowed);
        }

        if (!string.IsNullOrEmpty(referer))
        {
            var refererOrigin = ExtractOrigin(referer);
            return refererOrigin is not null && IsListed(refererOrigin, allowed);
        }

        return true;
    }

    private static bool IsSafeMethod(string method) =>
        method is "GET" or "HEAD" or "OPTIONS";

    private static bool IsListed(string origin, IReadOnlyCollection<string> allowed) =>
        allowed.Contains(origin, StringComparer.Ordinal);

    /// <summary>
    /// Extrai <c>esquema://host[:porta]</c> de uma URL absoluta http(s). A porta padrão é omitida.
    /// </summary>
    private static string? ExtractOrigin(string referer)
    {
        if (!Uri.TryCreate(referer, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        return uri.IsDefaultPort
            ? $"{uri.Scheme}://{uri.Host}"
            : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
    }
}
