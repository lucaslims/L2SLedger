using System.Reflection;
using System.Security.Claims;
using FsCheck;
using FsCheck.Xunit;
using L2SLedger.API.Security;
using L2SLedger.Domain.Entities;

namespace L2SLedger.API.Tests.Security;

/// <summary>
/// Cenário gerado para a decisão de sessão: claim NameIdentifier do cookie, roles do cookie,
/// e o usuário do banco (ou a sua ausência) com Id, status e roles.
/// </summary>
public sealed record SessionScenario(
    string? ClaimValue,
    bool UserExists,
    Guid UserId,
    UserStatus Status,
    IReadOnlyList<string> ClaimRoles,
    IReadOnlyList<string> UserRoles);

/// <summary>
/// Geradores de cenários de sessão. Os pesos favorecem o caminho de aceitação
/// (GUID válido, usuário existente com o mesmo Id, status Active e mesmas roles),
/// porque combinações aleatórias quase nunca chegariam a ele.
/// </summary>
public static class SessionScenarioArbitraries
{
    private static readonly string[] GuidFormats = ["D", "N", "B", "P"];

    // "admin" em minúsculas garante que a comparação de roles seja ordinal (sensível a caixa).
    private static readonly string[] RolePool = ["Admin", "Financeiro", "Leitura", "admin"];

    public static Arbitrary<SessionScenario> Scenario() => Arb.From(ScenarioGen());

    private static Gen<SessionScenario> ScenarioGen() =>
        IdentityGen().Zip(UserGen(), RolesGen(), (identity, user, roles) => new SessionScenario(
            identity.ClaimValue,
            user.Exists,
            identity.UserId,
            user.Status,
            roles.ClaimRoles,
            roles.UserRoles));

    /// <summary>
    /// Claim NameIdentifier (ausente, GUID em formatos variados ou texto arbitrário) e o Id do usuário.
    /// Quando a claim é um GUID, o Id do usuário costuma ser o mesmo.
    /// </summary>
    private static Gen<(string? ClaimValue, Guid UserId)> IdentityGen()
    {
        var guid = Arb.Default.Guid().Generator;

        return ClaimValueGen(guid).Zip(guid, Weighted(3, 1), (claim, fresh, sameId) =>
            (claim, sameId && Guid.TryParse(claim, out var claimId) ? claimId : fresh));
    }

    private static Gen<string?> ClaimValueGen(Gen<Guid> guid) =>
        Gen.Frequency(new[]
        {
            Tuple.Create(1, Gen.Constant<string?>(null)),
            Tuple.Create(5, guid.Zip(Gen.Elements(GuidFormats), (value, format) => (string?)value.ToString(format))),
            Tuple.Create(1, Arb.Default.String().Generator.Select(text => (string?)text)),
        });

    private static Gen<(bool Exists, UserStatus Status)> UserGen() =>
        Weighted(9, 1).Zip(StatusGen(), (exists, status) => (exists, status));

    private static Gen<UserStatus> StatusGen() =>
        Gen.Frequency(new[]
        {
            Tuple.Create(3, Gen.Constant(UserStatus.Active)),
            Tuple.Create(1, Gen.Constant(UserStatus.Pending)),
            Tuple.Create(1, Gen.Constant(UserStatus.Suspended)),
            Tuple.Create(1, Gen.Constant(UserStatus.Rejected)),
        });

    /// <summary>
    /// Roles do cookie (com possíveis repetições) e roles do usuário. Na maioria dos casos o usuário
    /// tem o mesmo conjunto de roles, em ordem invertida; caso contrário, é um subconjunto independente.
    /// </summary>
    private static Gen<(string[] ClaimRoles, string[] UserRoles)> RolesGen() =>
        Gen.SubListOf(RolePool).Zip(Gen.SubListOf(RolePool), Weighted(2, 1), (first, second, sameAsClaim) =>
        {
            var claimRoles = first.Concat(second).ToArray();
            var userRoles = sameAsClaim
                ? claimRoles.Distinct().Reverse().ToArray()
                : second.ToArray();

            return (claimRoles, userRoles);
        });

    private static Gen<bool> Weighted(int whenTrue, int whenFalse) =>
        Gen.Frequency(new[]
        {
            Tuple.Create(whenTrue, Gen.Constant(true)),
            Tuple.Create(whenFalse, Gen.Constant(false)),
        });
}

/// <summary>
/// Propriedade de decisão de validade da sessão (<see cref="SessionPrincipalEvaluator.Evaluate"/>).
/// </summary>
public class SessionPrincipalEvaluatorPropertyTests
{
    /// <summary>
    /// **Validates: Requirements 1.2, 1.3, 1.4, 1.5, 1.6**
    /// </summary>
    // Feature: security-vulnerabilities-remediation, Property 1: Decisão de validade da sessão
    [Property(MaxTest = 100)]
    public Property Evaluate_accepts_exactly_when_session_is_valid()
    {
        return Prop.ForAll(SessionScenarioArbitraries.Scenario(), scenario =>
        {
            var principal = BuildPrincipal(scenario);
            var user = BuildUser(scenario);

            var accepted = SessionPrincipalEvaluator.Evaluate(principal, user) == SessionDecision.Accept;
            var expected = ExpectedAccept(scenario);

            return (accepted == expected).Classify(expected, "sessão aceita");
        });
    }

    /// <summary>
    /// Modelo de referência do bicondicional: aceita se e somente se a claim é um GUID, o usuário existe,
    /// o Id é igual à claim, o status é Active e o conjunto de roles é igual, sem considerar a ordem.
    /// </summary>
    private static bool ExpectedAccept(SessionScenario scenario)
    {
        if (!Guid.TryParse(scenario.ClaimValue, out var claimId))
        {
            return false;
        }

        return scenario.UserExists
            && scenario.UserId == claimId
            && scenario.Status == UserStatus.Active
            && SameRoleSet(scenario.ClaimRoles, scenario.UserRoles);
    }

    private static bool SameRoleSet(IEnumerable<string> left, IEnumerable<string> right) =>
        left.Distinct(StringComparer.Ordinal).OrderBy(role => role, StringComparer.Ordinal)
            .SequenceEqual(
                right.Distinct(StringComparer.Ordinal).OrderBy(role => role, StringComparer.Ordinal),
                StringComparer.Ordinal);

    private static ClaimsPrincipal BuildPrincipal(SessionScenario scenario)
    {
        var claims = new List<Claim>();

        if (scenario.ClaimValue is not null)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, scenario.ClaimValue));
        }

        claims.AddRange(scenario.ClaimRoles.Select(role => new Claim(ClaimTypes.Role, role)));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies"));
    }

    private static User? BuildUser(SessionScenario scenario)
    {
        if (!scenario.UserExists)
        {
            return null;
        }

        // Id e Status não têm setter público; a entidade só expõe transições de status
        // que não cobrem todos os valores, então os valores são definidos por reflexão.
        var user = new User("firebase-uid-propriedade", "usuario@example.com", "Usuário", true);
        SetNonPublicProperty(user, nameof(Entity.Id), scenario.UserId);
        SetNonPublicProperty(user, nameof(User.Status), scenario.Status);

        foreach (var role in user.Roles.ToArray())
        {
            user.RemoveRole(role);
        }

        foreach (var role in scenario.UserRoles)
        {
            user.AddRole(role);
        }

        return user;
    }

    private static void SetNonPublicProperty(object target, string propertyName, object value)
    {
        var property = target.GetType().GetProperty(
            propertyName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Propriedade {propertyName} não encontrada.");

        property.SetValue(target, value);
    }
}
