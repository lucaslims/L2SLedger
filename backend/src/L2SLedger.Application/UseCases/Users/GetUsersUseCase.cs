using AutoMapper;
using FluentValidation;
using L2SLedger.Application.DTOs.Users;
using L2SLedger.Application.Interfaces;
using L2SLedger.Domain.Entities;

namespace L2SLedger.Application.UseCases.Users;

/// <summary>
/// Caso de uso para listar usuários com paginação e filtros.
/// Conforme ADR-016: Apenas Admin pode executar.
/// </summary>
public class GetUsersUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IValidator<GetUsersRequest> _validator;
    private readonly IMapper _mapper;

    public GetUsersUseCase(
        IUserRepository userRepository,
        IValidator<GetUsersRequest> validator,
        IMapper mapper)
    {
        _userRepository = userRepository;
        _validator = validator;
        _mapper = mapper;
    }

    /// <summary>
    /// Executa a listagem de usuários com paginação e filtros.
    /// </summary>
    /// <param name="request">Parâmetros de paginação e filtros.</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <returns>Response paginado com usuários.</returns>
    /// <exception cref="ValidationException">Quando Page, PageSize ou filtros são inválidos.</exception>
    public async Task<GetUsersResponse> ExecuteAsync(
        GetUsersRequest request,
        CancellationToken cancellationToken = default)
    {
        // Validação
        var validationResult = await _validator.ValidateAsync(request, cancellationToken);
        if (!validationResult.IsValid)
        {
            throw new ValidationException(validationResult.Errors);
        }

        // Validar e normalizar limites de paginação
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        // Parse status filter
        UserStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (Enum.TryParse<UserStatus>(request.Status, true, out var parsedStatus))
            {
                statusFilter = parsedStatus;
            }
        }

        var (users, totalCount) = await _userRepository.GetAllAsync(
            page,
            pageSize,
            request.Email,
            request.Role,
            statusFilter,
            request.IncludeInactive,
            cancellationToken);

        var userDtos = _mapper.Map<IReadOnlyList<UserSummaryDto>>(users);
        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);

        return new GetUsersResponse
        {
            Users = userDtos,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
            TotalPages = totalPages,
            HasNextPage = page < totalPages,
            HasPreviousPage = page > 1
        };
    }
}
