using System.Security.Claims;
using FsCheck;
using FsCheck.Xunit;
using L2SLedger.API.Contracts;
using L2SLedger.API.Controllers;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.UseCases.Auth;
using L2SLedger.Domain.Constants;
using L2SLedger.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using AppAuth = L2SLedger.Application.Interfaces.IAuthenticationService;
using AspNetAuth = Microsoft.AspNetCore.Authentication.IAuthenticationService;

namespace L2SLedger.API.Tests.Security;

/// <summary>
/// Propriedade 2 do design de remediação de segurança: decisão e claims do refresh.
/// Exercita <see cref="AuthController.Refresh"/> com o <see cref="RefreshSessionUseCase"/> real
/// e um <see cref="IUserRepository"/> dublê, porque as claims são montadas no controller.
/// </summary>
public class RefreshSessionPropertyTests
{
    private const string SessionExpiredCode = ErrorCodes.AUTH_INVALID_TOKEN;
    private const string UidAlphabet = "aAbB01-_";
    private static readonly string[] AllRoles = ["Admin", "Financeiro", "Leitura"];

    /// <summary>
    /// Cenário gerado: Uid do token, Uid armazenado, status, roles do banco e roles do cookie.
    /// </summary>
    public sealed record RefreshScenario(
        string FirebaseUid,
        string StoredFirebaseUid,
        UserStatus Status,
        int DatabaseRolesMask,
        int CookieRolesMask,
        bool CookieReferencesStoredUser);

    private sealed record RefreshOutcome(bool Accepted, string? ErrorCode, int SignInCalls, ClaimsPrincipal? SignedInPrincipal);

    private static Gen<string> UidOfLength(int length) =>
        length == 0
            ? Gen.Constant(string.Empty)
            : from c in Gen.Elements(UidAlphabet.ToCharArray())
              from rest in UidOfLength(length - 1)
              select c + rest;

    // Alfabeto pequeno de propósito: colisões entre uids (incluindo diferença de caixa) são frequentes.
    private static readonly Gen<string> FirebaseUidGen = Gen.Choose(1, 3).SelectMany(UidOfLength);

    private static readonly Gen<RefreshScenario> ScenarioGen =
        from firebaseUid in FirebaseUidGen
        from storedUid in Gen.OneOf(Gen.Constant(firebaseUid), FirebaseUidGen)
        from status in Gen.Elements(Enum.GetValues<UserStatus>())
        from databaseRoles in Gen.Choose(0, 7)
        from cookieRoles in Gen.Choose(0, 7)
        from cookieReferencesUser in Gen.Elements(new[] { true, true, true, false })
        select new RefreshScenario(firebaseUid, storedUid, status, databaseRoles, cookieRoles, cookieReferencesUser);

    // Feature: security-vulnerabilities-remediation, Property 2: Decisão e claims do refresh
    /// <summary>
    /// Para qualquer combinação de Uid do token, usuário armazenado e cookie, o refresh aceita se e somente se
    /// o usuário existe, o Uid confere e o status é Active. Quando aceita, as claims vêm do banco.
    /// </summary>
    /// **Validates: Requirements 2.2, 2.3, 2.4**
    [Property(MaxTest = 100)]
    public Property RefreshDecisionAndClaimsMatchReferenceModel() =>
        Prop.ForAll(Arb.From(ScenarioGen), (RefreshScenario scenario) =>
        {
            var stored = BuildStoredUser(scenario);
            var outcome = ExecuteRefreshAsync(scenario, stored).GetAwaiter().GetResult();

            var expectedAccepted = IsAcceptedByModel(scenario);
            Assert.Equal(expectedAccepted, outcome.Accepted);

            if (expectedAccepted)
            {
                Assert.Equal(1, outcome.SignInCalls);
                Assert.NotNull(outcome.SignedInPrincipal);
                AssertClaimsComeFromDatabase(outcome.SignedInPrincipal!, stored);
            }
            else
            {
                Assert.Equal(SessionExpiredCode, outcome.ErrorCode);
                Assert.Equal(0, outcome.SignInCalls);
            }

            return true.Classify(expectedAccepted, "refresh aceito").Classify(!expectedAccepted, "refresh recusado");
        });

    /// <summary>
    /// Modelo de referência: aceita somente quando o usuário existe, o Uid confere e o status é Active.
    /// </summary>
    private static bool IsAcceptedByModel(RefreshScenario scenario) =>
        scenario.CookieReferencesStoredUser
        && string.Equals(scenario.FirebaseUid, scenario.StoredFirebaseUid, StringComparison.Ordinal)
        && scenario.Status == UserStatus.Active;

    private static User BuildStoredUser(RefreshScenario scenario)
    {
        var user = new User(scenario.StoredFirebaseUid, "usuario@teste.com", "Usuário Teste", emailVerified: true);

        switch (scenario.Status)
        {
            case UserStatus.Pending:
                break;
            case UserStatus.Active:
                user.Approve();
                break;
            case UserStatus.Suspended:
                user.Approve();
                user.Suspend();
                break;
            case UserStatus.Rejected:
                user.Reject();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario), scenario.Status, null);
        }

        for (var i = 0; i < AllRoles.Length; i++)
        {
            if ((scenario.DatabaseRolesMask & (1 << i)) != 0)
                user.AddRole(AllRoles[i]);
            else
                user.RemoveRole(AllRoles[i]);
        }

        return user;
    }

    private static async Task<RefreshOutcome> ExecuteRefreshAsync(RefreshScenario scenario, User stored)
    {
        var cookieUserId = scenario.CookieReferencesStoredUser ? stored.Id : Guid.NewGuid();

        var userRepository = new Mock<IUserRepository>();
        userRepository
            .Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns((Guid id, CancellationToken _) => Task.FromResult<User?>(id == stored.Id ? stored : null));

        var firebaseAuth = new Mock<IFirebaseAuthService>();
        firebaseAuth
            .Setup(f => f.ValidateTokenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FirebaseUserData
            {
                Uid = scenario.FirebaseUid,
                Email = "usuario@teste.com",
                EmailVerified = true,
                DisplayName = "Usuário Teste"
            });

        var signedIn = new List<ClaimsPrincipal>();
        var aspNetAuth = new Mock<AspNetAuth>();
        aspNetAuth
            .Setup(s => s.SignInAsync(
                It.IsAny<HttpContext>(),
                It.IsAny<string>(),
                It.IsAny<ClaimsPrincipal>(),
                It.IsAny<AuthenticationProperties>()))
            .Callback<HttpContext, string, ClaimsPrincipal, AuthenticationProperties>(
                (_, _, principal, _) => signedIn.Add(principal))
            .Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        services.AddSingleton(aspNetAuth.Object);

        var httpContext = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
            User = BuildCookiePrincipal(cookieUserId, scenario.CookieRolesMask)
        };
        httpContext.Request.Headers.Authorization = "Bearer token-de-teste";

        var controller = new AuthController(new Mock<AppAuth>().Object, NullLogger<AuthController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var result = await controller.Refresh(
            firebaseAuth.Object,
            new RefreshSessionUseCase(userRepository.Object),
            CancellationToken.None);

        return result switch
        {
            OkResult => new RefreshOutcome(true, null, signedIn.Count, signedIn.LastOrDefault()),
            UnauthorizedObjectResult { Value: ErrorResponse body } => new RefreshOutcome(false, body.Error.Code, signedIn.Count, null),
            _ => throw new InvalidOperationException($"Resultado inesperado do refresh: {result.GetType().Name}")
        };
    }

    private static ClaimsPrincipal BuildCookiePrincipal(Guid userId, int rolesMask)
    {
        // E-mail e nome do cookie são diferentes dos do banco, para detectar cópia indevida.
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Email, "cookie-antigo@teste.com"),
            new(ClaimTypes.Name, "Nome do Cookie")
        };

        for (var i = 0; i < AllRoles.Length; i++)
        {
            if ((rolesMask & (1 << i)) != 0)
                claims.Add(new Claim(ClaimTypes.Role, AllRoles[i]));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    private static void AssertClaimsComeFromDatabase(ClaimsPrincipal principal, User stored)
    {
        var nameIdentifiers = principal.FindAll(ClaimTypes.NameIdentifier).ToList();
        Assert.Single(nameIdentifiers);
        Assert.Equal(stored.Id.ToString(), nameIdentifiers[0].Value);

        Assert.Equal(stored.Email, principal.FindFirst(ClaimTypes.Email)?.Value);
        Assert.Equal(stored.DisplayName, principal.FindFirst(ClaimTypes.Name)?.Value);

        var roleClaims = principal.FindAll(ClaimTypes.Role).Select(claim => claim.Value).OrderBy(role => role, StringComparer.Ordinal).ToList();
        var storedRoles = stored.Roles.OrderBy(role => role, StringComparer.Ordinal).ToList();
        Assert.Equal(storedRoles, roleClaims);
    }
}
