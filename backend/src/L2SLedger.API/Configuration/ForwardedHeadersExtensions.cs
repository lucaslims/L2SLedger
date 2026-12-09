using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = Microsoft.AspNetCore.HttpOverrides.IPNetwork;

namespace L2SLedger.API.Configuration;

/// <summary>
/// Configura os cabeçalhos encaminhados (X-Forwarded-For e X-Forwarded-Proto) aceitos somente
/// de conexões vindas da rede do proxy reverso (Caddy). Requirements 3.1, 3.2, 3.3 e 3.6.
/// </summary>
public static class ForwardedHeadersExtensions
{
    /// <summary>Chave de configuração com a lista de redes confiáveis (CIDR).</summary>
    public const string KnownNetworksConfigKey = "ForwardedHeaders:KnownNetworks";

    /// <summary>Faixa usada quando <see cref="KnownNetworksConfigKey"/> não está configurada.</summary>
    public const string DefaultKnownNetwork = "172.16.0.0/12";

    /// <summary>
    /// Registra as opções de <see cref="ForwardedHeadersOptions"/>. A lista de redes confiáveis
    /// é validada na inicialização, então uma faixa inválida impede a subida da API.
    /// </summary>
    public static IServiceCollection AddForwardedHeadersConfiguration(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var knownNetworks = ReadKnownNetworks(configuration);

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;

            foreach (var network in knownNetworks)
            {
                options.KnownNetworks.Add(network);
            }
        });

        return services;
    }

    /// <summary>
    /// Lê as redes confiáveis da configuração. Entradas vazias são ignoradas. Sem entradas
    /// válidas, usa <see cref="DefaultKnownNetwork"/>.
    /// </summary>
    public static IReadOnlyList<IPNetwork> ReadKnownNetworks(IConfiguration configuration)
    {
        var values = configuration.GetSection(KnownNetworksConfigKey).Get<string[]>()?
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();

        if (values is null || values.Length == 0)
        {
            values = [DefaultKnownNetwork];
        }

        return values.Select(ParseCidr).ToList();
    }

    /// <summary>
    /// Converte uma faixa em notação CIDR (por exemplo <c>172.16.0.0/12</c>) em <see cref="IPNetwork"/>.
    /// Lança <see cref="FormatException"/> quando o endereço ou o prefixo são inválidos.
    /// </summary>
    public static IPNetwork ParseCidr(string cidr)
    {
        var parts = cidr.Trim().Split('/');

        if (parts.Length != 2
            || !IPAddress.TryParse(parts[0], out var address)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefixLength)
            || prefixLength < 0
            || prefixLength > MaxPrefixLength(address))
        {
            throw new FormatException($"Faixa CIDR inválida em {KnownNetworksConfigKey}: '{cidr}'.");
        }

        return new IPNetwork(address, prefixLength);
    }

    private static int MaxPrefixLength(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetworkV6 ? 128 : 32;
}
