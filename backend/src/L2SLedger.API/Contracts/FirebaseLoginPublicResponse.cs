namespace L2SLedger.API.Contracts;

/// <summary>
/// Contrato de resposta do endpoint auxiliar de login Firebase.
/// Não expõe RefreshToken ao cliente.
/// </summary>
public record FirebaseLoginPublicResponse
{
    public required string IdToken { get; init; }

    public required int ExpiresIn { get; init; }

    public required string LocalId { get; init; }

    public required string Email { get; init; }

    public required bool Registered { get; init; }
}