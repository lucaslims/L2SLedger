using AutoMapper;
using FluentAssertions;
using FluentValidation;
using L2SLedger.Application.DTOs.Users;
using L2SLedger.Application.Interfaces;
using L2SLedger.Application.UseCases.Users;
using L2SLedger.Application.Validators.Users;
using L2SLedger.Domain.Entities;
using Moq;
using FluentValidationException = FluentValidation.ValidationException;

namespace L2SLedger.Application.Tests.UseCases.Users;

public class GetUsersUseCaseTests
{
    private readonly Mock<IUserRepository> _userRepositoryMock;
    private readonly Mock<IMapper> _mapperMock;
    private readonly GetUsersUseCase _sut;

    public GetUsersUseCaseTests()
    {
        _userRepositoryMock = new Mock<IUserRepository>();
        _mapperMock = new Mock<IMapper>();

        _sut = new GetUsersUseCase(
            _userRepositoryMock.Object,
            new GetUsersRequestValidator(),
            _mapperMock.Object);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task ExecuteAsync_WithPageOrPageSizeOutOfRange_ThrowsValidationExceptionWithoutQuerying(
        int page,
        int pageSize)
    {
        // Arrange
        var request = new GetUsersRequest { Page = page, PageSize = pageSize };

        // Act
        var act = () => _sut.ExecuteAsync(request);

        // Assert
        await act.Should().ThrowAsync<FluentValidationException>();
        _userRepositoryMock.Verify(
            r => r.GetAllAsync(
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<UserStatus?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 100)]
    [InlineData(4, 50)]
    public async Task ExecuteAsync_WithPageAndPageSizeWithinRange_Succeeds(int page, int pageSize)
    {
        // Arrange
        var request = new GetUsersRequest { Page = page, PageSize = pageSize };
        var user = new User("firebase-uid", "test@example.com", "Test User", true);

        _userRepositoryMock
            .Setup(r => r.GetAllAsync(page, pageSize, null, null, null, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<User> { user }, 1));

        _mapperMock
            .Setup(m => m.Map<IReadOnlyList<UserSummaryDto>>(It.IsAny<object>()))
            .Returns(new List<UserSummaryDto>());

        // Act
        var result = await _sut.ExecuteAsync(request);

        // Assert
        result.Page.Should().Be(page);
        result.PageSize.Should().Be(pageSize);
        result.TotalCount.Should().Be(1);
    }
}
