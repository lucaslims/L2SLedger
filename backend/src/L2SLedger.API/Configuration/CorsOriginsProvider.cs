namespace L2SLedger.API.Configuration;

/// <summary>
/// Fonte única da lista de origens permitidas, usada pela política de CORS "AllowFrontend"
/// e pelo Origin_Guard. Requirement 14.9.
/// </summary>
public static class CorsOriginsProvider
{
    /// <summary>Chave de configuração com as origens permitidas.</summary>
    public const string ConfigKey = "Cors:AllowedOrigins";

    /// <summary>Origem usada quando a configuração não traz nenhuma origem válida.</summary>
    public const string DefaultOrigin = "http://localhost:3000";

    /// <summary>
    /// Lê <see cref="ConfigKey"/> aceitando dois formatos: lista (<c>Cors:AllowedOrigins:0</c>,
    /// <c>Cors:AllowedOrigins:1</c>) e texto único separado por vírgula, que é o formato de
    /// <c>Cors__AllowedOrigins=${CORS_ALLOWED_ORIGINS}</c> no <c>docker-compose.prod.yml</c>.
    /// Espaços são removidos, barras finais são removidas e entradas vazias ou repetidas são descartadas.
    /// Sem nenhuma origem válida, devolve <see cref="DefaultOrigin"/>.
    /// </summary>
    public static IReadOnlyList<string> Get(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(ConfigKey);

        // Um valor escalar explícito (ex.: Cors__AllowedOrigins no ambiente) sobrescreve a lista
        // indexada herdada do appsettings. Sem valor escalar, usa a lista indexada.
        string?[] entries = section.Value is not null
            ? [section.Value]
            : section.GetChildren().Select(child => child.Value).ToArray();

        var origins = entries
            .SelectMany(entry => (entry ?? string.Empty).Split(','))
            .Select(Normalize)
            .Where(origin => origin.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return origins.Length > 0 ? origins : [DefaultOrigin];
    }

    private static string Normalize(string value) => value.Trim().TrimEnd('/');
}
