using L2SLedger.API.Contracts;
using L2SLedger.API.Controllers;
using L2SLedger.Application.DTOs.Auth;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.UseCases.Auth;
using L2SLedger.Domain.Constants;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Exceptions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using System.Security.Claims;
using Xunit;
using AppAuth = L2SLedger.Application.Interfaces.IAuthenticationService;
using AspNetAuth = Microsoft.AspNetCore.Authentication.IAuthenticationService;

namespace L2SLedger.API.Tests.Controllers;

public class AuthControllerFirebaseLoginTests
{
    private readonly Mock<AppAuth> _authServiceMock;
    private readonly Mock<ILogger<AuthController>> _loggerMock;
    private readonly Mock<IWebHostEnvironment> _envMock;
    private readonly Mock<IFirebaseAuthenticationService> _firebaseAuthenticationServiceMock;
    private readonly Mock<FluentValidation.IValidator<FirebaseLoginRequest>> _firebaseLoginValidatorMock;
    private readonly Mock<ILogger<L2SLedger.Application.UseCases.Auth.FirebaseLoginUseCase>> _firebaseLoginUseCaseLoggerMock;
    private readonly AuthController _controller;

    public AuthControllerFirebaseLoginTests()
    {
        _authServiceMock = new Mock<AppAuth>();
        _loggerMock = new Mock<ILogger<AuthController>>();
        _envMock = new Mock<IWebHostEnvironment>();
        _firebaseAuthenticationServiceMock = new Mock<IFirebaseAuthenticationService>();
        _firebaseLoginValidatorMock = new Mock<FluentValidation.IValidator<FirebaseLoginRequest>>();
        _firebaseLoginUseCaseLoggerMock = new Mock<ILogger<L2SLedger.Application.UseCases.Auth.FirebaseLoginUseCase>>();

        _controller = new AuthController(_authServiceMock.Object, _loggerMock.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
    }

    [Fact]
    public async Task FirebaseLogin_InProduction_ReturnsNotFound()
    {
        // Arrange
        var request = new FirebaseLoginRequest("teste@exemplo.com", "senha123");
        var useCase = CreateFirebaseLoginUseCase();

        _envMock.Setup(e => e.EnvironmentName).Returns("Production");

        // Act
        var result = await _controller.FirebaseLogin(
            request,
            useCase,
            _envMock.Object,
            CancellationToken.None);

        // Assert
        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task FirebaseLogin_InDevelopment_ReturnsPublicResponseWithoutRefreshToken()
    {
        // Arrange
        _envMock.Setup(e => e.EnvironmentName).Returns("Development");

        var request = new FirebaseLoginRequest("teste@exemplo.com", "senha123");
        var expectedResponse = new FirebaseLoginResponse(
            "idToken123",
            "refreshToken123",
            3600,
            "localId123",
            "teste@exemplo.com",
            true);

        _firebaseLoginValidatorMock
            .Setup(v => v.ValidateAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FluentValidation.Results.ValidationResult());

        _firebaseAuthenticationServiceMock
            .Setup(s => s.SignInWithEmailPasswordAsync(
                request.Email,
                request.Password,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedResponse);

        var useCase = CreateFirebaseLoginUseCase();

        // Act
        var result = await _controller.FirebaseLogin(
            request,
            useCase,
            _envMock.Object,
            CancellationToken.None);

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<FirebaseLoginPublicResponse>(ok.Value);
        Assert.Equal(expectedResponse.IdToken, body.IdToken);
        Assert.Equal(expectedResponse.LocalId, body.LocalId);
        Assert.Equal(expectedResponse.Email, body.Email);
        Assert.Equal(expectedResponse.Registered, body.Registered);
        Assert.DoesNotContain(body.GetType().GetProperties(), property => property.Name == "RefreshToken");
    }

    [Fact]
    public void FirebaseLogin_HasRateLimitingAndApiExplorerAttributes()
    {
        // Arrange & Act
        var method = typeof(AuthController).GetMethod("FirebaseLogin");
        var attributes = method?.GetCustomAttributes(false) ?? [];

        // Assert
        Assert.NotNull(method);
        Assert.Contains(attributes, attr => attr.GetType().Name == "HttpPostAttribute");
        Assert.Contains(attributes, attr => attr.GetType().Name == "AllowAnonymousAttribute");
        Assert.Contains(attributes, attr => attr.GetType().Name == "EnableRateLimitingAttribute");
        Assert.Contains(attributes, attr => attr.GetType().Name == "ApiExplorerSettingsAttribute");
    }

    [Fact]
    public void AuthEndpoints_HaveRateLimitingAttributes()
    {
        var loginAttributes = typeof(AuthController).GetMethod("Login")?.GetCustomAttributes(false) ?? [];
        var refreshAttributes = typeof(AuthController).GetMethod("Refresh")?.GetCustomAttributes(false) ?? [];

        Assert.Contains(loginAttributes, attr => attr.GetType().Name == "EnableRateLimitingAttribute");
        Assert.Contains(refreshAttributes, attr => attr.GetType().Name == "EnableRateLimitingAttribute");
    }

    private L2SLedger.Application.UseCases.Auth.FirebaseLoginUseCase CreateFirebaseLoginUseCase()
    {
        return new L2SLedger.Application.UseCases.Auth.FirebaseLoginUseCase(
            _firebaseAuthenticationServiceMock.Object,
            _firebaseLoginValidatorMock.Object,
            _firebaseLoginUseCaseLoggerMock.Object);
    }
}

/// <summary>
/// Testes para o endpoint POST /auth/refresh (ADR-045).
/// </summary>
public class AuthControllerRefreshTests
{
    private const string SessionExpiredMessage = "Sessão expirada. Realize login novamente.";

    private readonly Mock<AppAuth> _authServiceMock;
    private readonly Mock<ILogger<AuthController>> _loggerMock;
    private readonly Mock<IFirebaseAuthService> _firebaseAuthServiceMock;
    private readonly Mock<IUserRepository> _userRepositoryMock;
    private readonly Mock<AspNetAuth> _aspNetAuthMock;
    private readonly RefreshSessionUseCase _refreshSessionUseCase;
    private ClaimsPrincipal? _signedInPrincipal;

    public AuthControllerRefreshTests()
    {
        _authServiceMock = new Mock<AppAuth>();
        _loggerMock = new Mock<ILogger<AuthController>>();
        _firebaseAuthServiceMock = new Mock<IFirebaseAuthService>();
        _userRepositoryMock = new Mock<IUserRepository>();
        _aspNetAuthMock = new Mock<AspNetAuth>();
        _refreshSessionUseCase = new RefreshSessionUseCase(_userRepositoryMock.Object);
    }

    private AuthController CreateController(
        string? authorizationHeader = null,
        ClaimsPrincipal? user = null)
    {
        var httpContext = new DefaultHttpContext();

        // Configurar header Authorization
        if (authorizationHeader != null)
            httpContext.Request.Headers.Authorization = authorizationHeader;

        // Configurar ClaimsPrincipal (uso backend session)
        if (user != null)
            httpContext.User = user;

        // Configurar IAuthenticationService no ServiceProvider para SignInAsync
        var authServiceMockHttp = new Mock<AspNetAuth>(MockBehavior.Strict);
        authServiceMockHttp
            .Setup(s => s.SignInAsync(
                It.IsAny<HttpContext>(),
                It.IsAny<string>(),
                It.IsAny<ClaimsPrincipal>(),
                It.IsAny<AuthenticationProperties>()))
            .Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        services.AddSingleton<IAuthenticationHandler>(Mock.Of<IAuthenticationHandler>());

        // Mock do IAuthenticationService do ASP.NET (diferente do Application) que captura o principal emitido
        _aspNetAuthMock
            .Setup(s => s.SignInAsync(
                It.IsAny<HttpContext>(),
                It.IsAny<string>(),
                It.IsAny<ClaimsPrincipal>(),
                It.IsAny<AuthenticationProperties>()))
            .Callback<HttpContext, string, ClaimsPrincipal, AuthenticationProperties>(
                (_, _, principal, _) => _signedInPrincipal = principal)
            .Returns(Task.CompletedTask);
        services.AddSingleton(_aspNetAuthMock.Object);

        httpContext.RequestServices = services.BuildServiceProvider();

        var controller = new AuthController(_authServiceMock.Object, _loggerMock.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        return controller;
    }

    private static ClaimsPrincipal CreateSessionPrincipal(Guid userId, string email, string name, params string[] roles)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Name, name)
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        return new ClaimsPrincipal(identity);
    }

    private static User CreateUserWithStatus(UserStatus status, string firebaseUid = "firebase-uid")
    {
        var user = new User(firebaseUid, "usuario@teste.com", "Usuário Teste", emailVerified: true);

        switch (status)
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
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        return user;
    }

    private void SetupFirebaseToken(string idToken, string uid)
    {
        _firebaseAuthServiceMock
            .Setup(f => f.ValidateTokenAsync(idToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FirebaseUserData
            {
                Uid = uid,
                Email = "usuario@teste.com",
                EmailVerified = true,
                DisplayName = "Usuário Teste"
            });
    }

    private void SetupUserInRepository(User user)
    {
        _userRepositoryMock
            .Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
    }

    private void VerifyCookieNotReissued()
    {
        _aspNetAuthMock.Verify(
            s => s.SignInAsync(
                It.IsAny<HttpContext>(),
                It.IsAny<string>(),
                It.IsAny<ClaimsPrincipal>(),
                It.IsAny<AuthenticationProperties>()),
            Times.Never);
    }

    private static void AssertUnauthorizedWithCode(IActionResult result, string expectedCode, string? expectedMessage = null)
    {
        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result);
        var body = Assert.IsType<ErrorResponse>(unauthorized.Value);
        Assert.Equal(expectedCode, body.Error.Code);
        if (expectedMessage is not null)
            Assert.Equal(expectedMessage, body.Error.Message);
    }

    // ── Testes de Atributos (ADR-045) ────────────────────────────────

    [Fact]
    public void Refresh_Method_HasHttpPostAttribute()
    {
        var method = typeof(AuthController).GetMethod("Refresh");
        var attributes = method?.GetCustomAttributes(false) ?? [];
        Assert.Contains(attributes, attr => attr.GetType().Name == "HttpPostAttribute");
    }

    [Fact]
    public void Refresh_Method_HasAllowAnonymousAttribute()
    {
        // Endpoint requer Bearer token, não cookie — logo AllowAnonymous é correto
        var method = typeof(AuthController).GetMethod("Refresh");
        var attributes = method?.GetCustomAttributes(false) ?? [];
        Assert.Contains(attributes, attr => attr.GetType().Name == "AllowAnonymousAttribute");
    }

    [Fact]
    public void AuthController_CookieExpiration_IsOneHour()
    {
        // Validar que TTL do cookie é 1 hora conforme ADR-045
        var field = typeof(AuthController)
            .GetField("CookieExpiration", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        Assert.NotNull(field);
        var value = (TimeSpan)field!.GetValue(null)!;
        Assert.Equal(TimeSpan.FromHours(1), value);
    }

    // ── Testes de Comportamento ───────────────────────────────────────

    [Fact]
    public async Task Refresh_WithoutAuthorizationHeader_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(authorizationHeader: null);

        // Act
        var result = await controller.Refresh(_firebaseAuthServiceMock.Object, _refreshSessionUseCase, CancellationToken.None);

        // Assert
        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result);
        var body = Assert.IsType<ErrorResponse>(unauthorized.Value);
        Assert.Equal(ErrorCodes.AUTH_INVALID_TOKEN, body.Error.Code);
    }

    [Fact]
    public async Task Refresh_WithNonBearerAuthorizationHeader_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(authorizationHeader: "Basic dXNlcjpwYXNz");

        // Act
        var result = await controller.Refresh(_firebaseAuthServiceMock.Object, _refreshSessionUseCase, CancellationToken.None);

        // Assert
        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result);
        var body = Assert.IsType<ErrorResponse>(unauthorized.Value);
        Assert.Equal(ErrorCodes.AUTH_INVALID_TOKEN, body.Error.Code);
    }

    [Fact]
    public async Task Refresh_WithInvalidFirebaseToken_ReturnsUnauthorized()
    {
        // Arrange
        _firebaseAuthServiceMock
            .Setup(f => f.ValidateTokenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AuthenticationException(ErrorCodes.AUTH_INVALID_TOKEN, "Token Firebase inválido"));

        var controller = CreateController(authorizationHeader: "Bearer token-invalido");

        // Act
        var result = await controller.Refresh(_firebaseAuthServiceMock.Object, _refreshSessionUseCase, CancellationToken.None);

        // Assert
        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result);
        var body = Assert.IsType<ErrorResponse>(unauthorized.Value);
        Assert.Equal(ErrorCodes.AUTH_INVALID_TOKEN, body.Error.Code);
    }

    [Fact]
    public async Task Refresh_WithValidTokenButNoBackendSession_ReturnsUnauthorized()
    {
        // Arrange — Firebase token válido mas sem sessão backend (sem NameIdentifier claim)
        _firebaseAuthServiceMock
            .Setup(f => f.ValidateTokenAsync("bearer-token-valido", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FirebaseUserData
            {
                Uid = "firebase-uid",
                Email = "user@test.com",
                EmailVerified = true,
                DisplayName = "Teste"
            });

        // Usuário sem claims de sessão backend (sem cookie válido)
        var controller = CreateController(authorizationHeader: "Bearer bearer-token-valido");

        // Act
        var result = await controller.Refresh(_firebaseAuthServiceMock.Object, _refreshSessionUseCase, CancellationToken.None);

        // Assert
        AssertUnauthorizedWithCode(result, ErrorCodes.AUTH_INVALID_TOKEN, SessionExpiredMessage);
        _userRepositoryMock.Verify(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        VerifyCookieNotReissued();
    }

    [Fact]
    public async Task Refresh_WithValidTokenAndActiveBackendSession_ReturnsOkWithClaimsFromDatabase()
    {
        // Arrange — usuário real, Active, com o mesmo Firebase UID do token e roles Financeiro + Leitura
        var user = CreateUserWithStatus(UserStatus.Active);
        user.AddRole("Financeiro");
        SetupUserInRepository(user);
        SetupFirebaseToken("valid-firebase-token", user.FirebaseUid);

        // Cookie com e-mail e nome antigos; as roles coincidem com o banco
        var controller = CreateController(
            authorizationHeader: "Bearer valid-firebase-token",
            user: CreateSessionPrincipal(user.Id, "antigo@teste.com", "Nome Antigo", "Financeiro", "Leitura"));

        // Act
        var result = await controller.Refresh(_firebaseAuthServiceMock.Object, _refreshSessionUseCase, CancellationToken.None);

        // Assert
        Assert.IsType<OkResult>(result);
        Assert.NotNull(_signedInPrincipal);
        Assert.Equal(user.Id.ToString(), _signedInPrincipal!.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        Assert.Equal(user.Email, _signedInPrincipal.FindFirst(ClaimTypes.Email)?.Value);
        Assert.Equal(user.DisplayName, _signedInPrincipal.FindFirst(ClaimTypes.Name)?.Value);
        Assert.Equal(
            new[] { "Financeiro", "Leitura" },
            _signedInPrincipal.FindAll(ClaimTypes.Role).Select(claim => claim.Value).OrderBy(role => role, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Refresh_WhenFirebaseUidDiffersFromSessionOwner_ReturnsUnauthorizedWithoutReissuingCookie()
    {
        // Arrange — o cookie pertence ao usuário com UID "firebase-uid-dono", mas o token é de outra conta
        var user = CreateUserWithStatus(UserStatus.Active, firebaseUid: "firebase-uid-dono");
        SetupUserInRepository(user);
        SetupFirebaseToken("token-de-outra-conta", "firebase-uid-outro");

        var controller = CreateController(
            authorizationHeader: "Bearer token-de-outra-conta",
            user: CreateSessionPrincipal(user.Id, user.Email, user.DisplayName, "Leitura"));

        // Act
        var result = await controller.Refresh(_firebaseAuthServiceMock.Object, _refreshSessionUseCase, CancellationToken.None);

        // Assert
        AssertUnauthorizedWithCode(result, ErrorCodes.AUTH_INVALID_TOKEN, SessionExpiredMessage);
        VerifyCookieNotReissued();
    }

    [Theory]
    [InlineData(UserStatus.Pending)]
    [InlineData(UserStatus.Suspended)]
    [InlineData(UserStatus.Rejected)]
    public async Task Refresh_WhenSessionUserIsNotActive_ReturnsUnauthorizedWithoutReissuingCookie(UserStatus status)
    {
        // Arrange — Firebase UID confere, mas o status do usuário não é Active
        var user = CreateUserWithStatus(status);
        SetupUserInRepository(user);
        SetupFirebaseToken("token-valido", user.FirebaseUid);

        var controller = CreateController(
            authorizationHeader: "Bearer token-valido",
            user: CreateSessionPrincipal(user.Id, user.Email, user.DisplayName, "Leitura"));

        // Act
        var result = await controller.Refresh(_firebaseAuthServiceMock.Object, _refreshSessionUseCase, CancellationToken.None);

        // Assert
        AssertUnauthorizedWithCode(result, ErrorCodes.AUTH_INVALID_TOKEN, SessionExpiredMessage);
        VerifyCookieNotReissued();
    }

    [Fact]
    public async Task Refresh_WithRevokedFirebaseToken_ReturnsInvalidTokenWithoutTouchingSession()
    {
        // Arrange — a camada Firebase rejeita o token revogado com AUTH_INVALID_TOKEN (o mapeamento real
        // acontece em FirebaseAuthService; aqui o dublê reproduz o resultado dessa validação)
        _firebaseAuthServiceMock
            .Setup(f => f.ValidateTokenAsync("token-revogado", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AuthenticationException(
                ErrorCodes.AUTH_INVALID_TOKEN,
                "Token de autenticação inválido ou expirado"));

        var user = CreateUserWithStatus(UserStatus.Active);
        SetupUserInRepository(user);

        var controller = CreateController(
            authorizationHeader: "Bearer token-revogado",
            user: CreateSessionPrincipal(user.Id, user.Email, user.DisplayName, "Leitura"));

        // Act
        var result = await controller.Refresh(_firebaseAuthServiceMock.Object, _refreshSessionUseCase, CancellationToken.None);

        // Assert
        AssertUnauthorizedWithCode(result, ErrorCodes.AUTH_INVALID_TOKEN);
        _userRepositoryMock.Verify(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        VerifyCookieNotReissued();
    }
}
