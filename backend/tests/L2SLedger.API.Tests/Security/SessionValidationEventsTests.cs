using System.Security.Claims;
using L2SLedger.API.Security;
using L2SLedger.Application.Interfaces;
using L2SLedger.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using AspNetAuth = Microsoft.AspNetCore.Authentication.IAuthenticationService;

namespace L2SLedger.API.Tests.Security;

public class SessionValidationEventsTests
{
    private const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;

    private readonly Mock<IUserRepository> _userRepositoryMock;
    private readonly Mock<AspNetAuth> _aspNetAuthMock;
    private readonly SessionValidationEvents _events;

    public SessionValidationEventsTests()
    {
        _userRepositoryMock = new Mock<IUserRepository>();
        _aspNetAuthMock = new Mock<AspNetAuth>();
        _aspNetAuthMock
            .Setup(s => s.SignOutAsync(
                It.IsAny<HttpContext>(),
                It.IsAny<string>(),
                It.IsAny<AuthenticationProperties>()))
            .Returns(Task.CompletedTask);

        _events = new SessionValidationEvents(_userRepositoryMock.Object);
    }

    [Fact]
    public async Task ValidatePrincipal_SuspendedUser_RejectsPrincipalAndRemovesCookie()
    {
        var user = CreateUser(UserStatus.Suspended);
        SetupUser(user);
        var principal = CreatePrincipal(user.Id.ToString(), user.Roles.ToArray());
        var (context, httpContext) = CreateValidateContext(principal);

        await _events.ValidatePrincipal(context);

        AssertSessionRejected(context, httpContext);
    }

    [Fact]
    public async Task ValidatePrincipal_RemovedUser_RejectsPrincipalAndRemovesCookie()
    {
        var userId = Guid.NewGuid();
        _userRepositoryMock
            .Setup(r => r.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        var principal = CreatePrincipal(userId.ToString(), "Leitura");
        var (context, httpContext) = CreateValidateContext(principal);

        await _events.ValidatePrincipal(context);

        AssertSessionRejected(context, httpContext);
    }

    [Fact]
    public async Task ValidatePrincipal_RoleRemovedInDatabase_RejectsPrincipalAndRemovesCookie()
    {
        // O banco perdeu a role Admin, mas o cookie ainda a carrega.
        var user = CreateUser(UserStatus.Active);
        SetupUser(user);
        var principal = CreatePrincipal(user.Id.ToString(), "Leitura", "Admin");
        var (context, httpContext) = CreateValidateContext(principal);

        await _events.ValidatePrincipal(context);

        AssertSessionRejected(context, httpContext);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nao-e-um-guid")]
    public async Task ValidatePrincipal_InvalidNameIdentifier_RejectsPrincipalWithoutQueryingRepository(
        string? nameIdentifier)
    {
        var principal = CreatePrincipal(nameIdentifier, "Leitura");
        var (context, httpContext) = CreateValidateContext(principal);

        await _events.ValidatePrincipal(context);

        AssertSessionRejected(context, httpContext);
        _userRepositoryMock.Verify(
            r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ValidatePrincipal_ActiveUserWithSameRoles_KeepsPrincipalUnchanged()
    {
        var user = CreateUser(UserStatus.Active, "Financeiro");
        SetupUser(user);
        var principal = CreatePrincipal(user.Id.ToString(), user.Roles.ToArray());
        var (context, httpContext) = CreateValidateContext(principal);

        await _events.ValidatePrincipal(context);

        Assert.Same(principal, context.Principal);
        _aspNetAuthMock.Verify(
            s => s.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<AuthenticationProperties>()),
            Times.Never);
        _userRepositoryMock.Verify(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RedirectToLogin_RespondsWith401WithoutRedirect()
    {
        var httpContext = new DefaultHttpContext();
        var context = CreateRedirectContext(httpContext);

        await _events.RedirectToLogin(context);

        Assert.Equal(StatusCodes.Status401Unauthorized, httpContext.Response.StatusCode);
        Assert.False(httpContext.Response.Headers.ContainsKey("Location"));
    }

    [Fact]
    public async Task RedirectToAccessDenied_RespondsWith403WithoutRedirect()
    {
        var httpContext = new DefaultHttpContext();
        var context = CreateRedirectContext(httpContext);

        await _events.RedirectToAccessDenied(context);

        Assert.Equal(StatusCodes.Status403Forbidden, httpContext.Response.StatusCode);
        Assert.False(httpContext.Response.Headers.ContainsKey("Location"));
    }

    private void SetupUser(User user)
    {
        _userRepositoryMock
            .Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
    }

    private (CookieValidatePrincipalContext Context, DefaultHttpContext HttpContext) CreateValidateContext(
        ClaimsPrincipal principal)
    {
        var httpContext = new DefaultHttpContext();
        var services = new ServiceCollection();
        services.AddSingleton<AspNetAuth>(_aspNetAuthMock.Object);
        httpContext.RequestServices = services.BuildServiceProvider();

        var scheme = new AuthenticationScheme(Scheme, null, typeof(CookieAuthenticationHandler));
        var ticket = new AuthenticationTicket(principal, Scheme);
        var context = new CookieValidatePrincipalContext(
            httpContext,
            scheme,
            new CookieAuthenticationOptions(),
            ticket);

        return (context, httpContext);
    }

    private static RedirectContext<CookieAuthenticationOptions> CreateRedirectContext(HttpContext httpContext)
    {
        var scheme = new AuthenticationScheme(Scheme, null, typeof(CookieAuthenticationHandler));
        return new RedirectContext<CookieAuthenticationOptions>(
            httpContext,
            scheme,
            new CookieAuthenticationOptions(),
            new AuthenticationProperties(),
            "/login");
    }

    private void AssertSessionRejected(CookieValidatePrincipalContext context, DefaultHttpContext httpContext)
    {
        Assert.Null(context.Principal);
        _aspNetAuthMock.Verify(
            s => s.SignOutAsync(httpContext, Scheme, It.IsAny<AuthenticationProperties>()),
            Times.Once);
    }

    private static ClaimsPrincipal CreatePrincipal(string? nameIdentifier, params string[] roles)
    {
        var claims = new List<Claim>();

        if (nameIdentifier is not null)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, nameIdentifier));
        }

        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
    }

    private static User CreateUser(UserStatus status, params string[] extraRoles)
    {
        var user = new User($"firebase-{Guid.NewGuid():N}", "usuario@teste.com", "Usuário Teste", emailVerified: true);

        foreach (var role in extraRoles)
        {
            user.AddRole(role);
        }

        switch (status)
        {
            case UserStatus.Active:
                user.Approve();
                break;
            case UserStatus.Suspended:
                user.Approve();
                user.Suspend();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        return user;
    }
}
