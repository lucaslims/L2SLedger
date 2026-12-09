using FluentValidation;
using L2SLedger.Application.DTOs.Periods;

namespace L2SLedger.Application.Validators.Periods;

/// <summary>
/// Valida parâmetros de paginação de GetPeriodsRequest.
/// </summary>
public class GetPeriodsRequestValidator : AbstractValidator<GetPeriodsRequest>
{
    public GetPeriodsRequestValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1)
            .WithMessage("Página deve ser maior ou igual a 1.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100)
            .WithMessage("Tamanho da página deve estar entre 1 e 100.");
    }
}
