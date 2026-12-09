using FluentValidation;
using L2SLedger.Application.DTOs.Exports;

namespace L2SLedger.Application.Validators.Exports;

/// <summary>
/// Valida parâmetros de paginação de GetExportsRequest.
/// </summary>
public class GetExportsRequestValidator : AbstractValidator<GetExportsRequest>
{
    public GetExportsRequestValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1)
            .WithMessage("Página deve ser maior ou igual a 1.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100)
            .WithMessage("Tamanho da página deve estar entre 1 e 100.");
    }
}
