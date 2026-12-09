namespace L2SLedger.Infrastructure.Persistence;

/// <summary>
/// Cálculo de deslocamento (Skip) para paginação nos repositórios.
/// </summary>
public static class Pagination
{
    /// <summary>
    /// Calcula quantos registros pular antes da página informada.
    /// </summary>
    /// <param name="page">Número da página. Valores menores que 1 são tratados como 1.</param>
    /// <param name="pageSize">Tamanho da página. Valores menores que 0 são tratados como 0.</param>
    /// <returns>Deslocamento entre 0 e <see cref="int.MaxValue"/>, nunca negativo.</returns>
    public static int Offset(int page, int pageSize)
    {
        // A multiplicação é feita em long para não estourar int quando pageSize é grande.
        var skip = (long)(Math.Max(page, 1) - 1) * Math.Max(pageSize, 0);
        return (int)Math.Min(skip, int.MaxValue);
    }
}
