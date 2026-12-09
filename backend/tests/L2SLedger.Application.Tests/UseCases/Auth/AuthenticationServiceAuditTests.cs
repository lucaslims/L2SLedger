using AutoMapper;
using FluentAssertions;
using L2SLedger.Application.DTOs.Auth;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.Mappers;
using L2SLedger.Application.UseCases.Auth;
using L2SLedger.Domain.Constants;
using L2SLedger.Domain.Entities;
using L2SLedger.Domain.Exceptions;
using Microsoft.Extensions.Logging;
using Moq;

namespace L2SLedger.Application.Tests.UseCases.Auth;

/// <summary>
/// Auditoria do login (Requirement 13.4): evento Access de sucesso e de recusa, sem senha nem token.
/// </summary>
public class AuthenticationServiceAuditTests
{
    private const string IdToken = "firebase-id-token-confidencial";
    private const string Email = "usuario@example.com";

    private readonly Mock<IFirebaseAuthService> _firebaseAuthServiceMock = new();
    private readonly Mock<IUserRepository> _userRepositoryMock = new();
    private readonly Mock<IAuditService> _auditServiceMock = new();
    private readonly AuthenticationService _sut;

    public AuthenticationServiceAuditTests()
    {
        var config = new MapperConfiguration(
            cfg => cfg.AddProfile<AuthProfile>(),
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        _sut = new AuthenticationService(
            _firebaseAuthServiceMock.Object,
            _userRepositoryMock.Object,
            config.CreateMapper(),
            _auditServiceMock.Object,
            new Mock<ILogger<AuthenticationService>>().Object);
    }

    private static FirebaseUserData FirebaseUser(bool emailVerified = true) => new()
    {
        Uid = "firebase-uid-audit",
        Email = Email,
        DisplayName = "Usuário Auditado",
        EmailVerified = emailVerified
    };

    private static LoginRequest Request() => new() { FirebaseIdToken = IdToken };

    [Fact]
    public async Task LoginAsync_WithActiveUser_ShouldAuditAccessSuccess()
    {
        // Arrange
        var user = new User("firebase-uid-audit", Email, "Usuário Auditado", true);
        user.Approve();

        _firebaseAuthServiceMock
            .Setup(x => x.ValidateTokenAsync(IdToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(FirebaseUser());
        _userRepositoryMock
            .Setup(x => x.GetByFirebaseUidAsync(user.FirebaseUid, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        // Act
        await _sut.LoginAsync(Request());

        // Assert
        _auditServiceMock.Verify(
            x => x.LogLoginAsync(user.Id, Email, null, null, It.IsAny<CancellationToken>()),
            Times.Once);
        _auditServiceMock.Verify(
            x => x.LogLoginFailedAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task LoginAsync_WithInvalidToken_ShouldAuditFailureWithoutEmailAndWithoutToken()
    {
        // Arrange
        _firebaseAuthServiceMock
            .Setup(x => x.ValidateTokenAsync(IdToken, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AuthenticationException(ErrorCodes.AUTH_INVALID_TOKEN, "Token de autenticação inválido ou expirado"));

        // Act
        var act = async () => await _sut.LoginAsync(Request());

        // Assert
        await act.Should().ThrowAsync<AuthenticationException>()
            .Where(ex => ex.Code == ErrorCodes.AUTH_INVALID_TOKEN);

        _auditServiceMock.Verify(
            x => x.LogLoginFailedAsync(null, null, ErrorCodes.AUTH_INVALID_TOKEN, It.IsAny<CancellationToken>()),
            Times.Once);
        _auditServiceMock.Verify(
            x => x.LogLoginAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _auditServiceMock.Invocations
            .SelectMany(invocation => invocation.Arguments)
            .OfType<string>()
            .Should().NotContain(argument => argument.Contains(IdToken));
    }

    [Fact]
    public async Task LoginAsync_WithUnverifiedEmail_ShouldAuditFailureWithFirebaseEmail()
    {
        // Arrange
        _firebaseAuthServiceMock
            .Setup(x => x.ValidateTokenAsync(IdToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(FirebaseUser(emailVerified: false));

        // Act
        var act = async () => await _sut.LoginAsync(Request());

        // Assert
        await act.Should().ThrowAsync<AuthenticationException>()
            .Where(ex => ex.Code == ErrorCodes.AUTH_EMAIL_NOT_VERIFIED);

        _auditServiceMock.Verify(
            x => x.LogLoginFailedAsync(Email, null, ErrorCodes.AUTH_EMAIL_NOT_VERIFIED, It.IsAny<CancellationToken>()),
            Times.Once);
        _auditServiceMock.Verify(
            x => x.LogLoginAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task LoginAsync_WithPendingUser_ShouldAuditFailureWithUserEmailAndStatusCode()
    {
        // Arrange
        var user = new User("firebase-uid-audit", Email, "Usuário Auditado", true);

        _firebaseAuthServiceMock
            .Setup(x => x.ValidateTokenAsync(IdToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(FirebaseUser());
        _userRepositoryMock
            .Setup(x => x.GetByFirebaseUidAsync(user.FirebaseUid, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        // Act
        var act = async () => await _sut.LoginAsync(Request());

        // Assert
        await act.Should().ThrowAsync<AuthenticationException>()
            .Where(ex => ex.Code == ErrorCodes.AUTH_USER_PENDING);

        _auditServiceMock.Verify(
            x => x.LogLoginFailedAsync(Email, null, ErrorCodes.AUTH_USER_PENDING, It.IsAny<CancellationToken>()),
            Times.Once);
        _auditServiceMock.Verify(
            x => x.LogLoginAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
