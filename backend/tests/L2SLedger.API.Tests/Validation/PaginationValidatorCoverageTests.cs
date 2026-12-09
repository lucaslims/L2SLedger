using System.Reflection;
using FluentAssertions;
using FluentValidation;
using L2SLedger.API.Configuration;
using L2SLedger.Application.DTOs.Adjustments;
using L2SLedger.Application.DTOs.Audit;
using L2SLedger.Application.DTOs.Exports;
using L2SLedger.Application.DTOs.Periods;
using L2SLedger.Application.DTOs.Users;
using L2SLedger.Application.Validators.Exports;
using L2SLedger.Application.Validators.Periods;
using Microsoft.Extensions.DependencyInjection;

namespace L2SLedger.API.Tests.Validation;

/// <summary>
/// Garante que toda requisição *Request com Page e PageSize tem validador registrado em AddValidators.
/// Requirements: 12.1, 12.2
/// </summary>
public class PaginationValidatorCoverageTests
{
    /// <summary>
    /// Tipos *Request com Page e PageSize dispensados de validador. Deve permanecer vazia;
    /// incluir um tipo exige justificativa explícita na revisão.
    /// </summary>
    private static readonly HashSet<Type> ExemptRequestTypes = [];

    [Fact]
    public void Every_request_type_with_page_and_page_size_has_a_registered_validator()
    {
        var requestTypes = DiscoverPaginatedRequestTypes();

        // Sanidade: a descoberta por reflexão precisa encontrar os tipos conhecidos.
        requestTypes.Should().Contain(typeof(GetExportsRequest));
        requestTypes.Should().Contain(typeof(GetPeriodsRequest));
        requestTypes.Should().Contain(typeof(GetUsersRequest));
        requestTypes.Should().Contain(typeof(GetAuditEventsRequest));
        requestTypes.Should().Contain(typeof(GetAdjustmentsRequest));

        ExemptRequestTypes.Should().BeSubsetOf(requestTypes, "exceções devem apontar para tipos existentes");

        var services = new ServiceCollection().AddValidators();

        var missing = requestTypes
            .Where(type => !ExemptRequestTypes.Contains(type))
            .Where(type => !HasRegisteredValidator(services, type))
            .Select(type => type.FullName)
            .ToList();

        missing.Should().BeEmpty("cada requisição com Page e PageSize precisa de AbstractValidator<T> registrado em AddValidators");
    }

    [Theory]
    [InlineData(0, 20, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, true)]
    [InlineData(1, 100, true)]
    [InlineData(1, 101, false)]
    public void GetExportsRequestValidator_requires_page_at_least_one_and_page_size_from_1_to_100(
        int page,
        int pageSize,
        bool expectedValid)
    {
        var validator = new GetExportsRequestValidator();

        var result = validator.Validate(new GetExportsRequest { Page = page, PageSize = pageSize });

        result.IsValid.Should().Be(expectedValid);
    }

    [Theory]
    [InlineData(0, 12, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, true)]
    [InlineData(1, 100, true)]
    [InlineData(1, 101, false)]
    public void GetPeriodsRequestValidator_requires_page_at_least_one_and_page_size_from_1_to_100(
        int page,
        int pageSize,
        bool expectedValid)
    {
        var validator = new GetPeriodsRequestValidator();

        var result = validator.Validate(new GetPeriodsRequest(Page: page, PageSize: pageSize));

        result.IsValid.Should().Be(expectedValid);
    }

    private static HashSet<Type> DiscoverPaginatedRequestTypes()
    {
        var assemblies = new[]
        {
            typeof(L2SLedger.API.Configuration.DependencyInjectionExtensions).Assembly,
            typeof(GetExportsRequest).Assembly
        };

        return assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .Where(type => type.Name.EndsWith("Request", StringComparison.Ordinal))
            .Where(type => HasPublicProperty(type, "Page") && HasPublicProperty(type, "PageSize"))
            .ToHashSet();
    }

    private static bool HasPublicProperty(Type type, string name)
    {
        return type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) is not null;
    }

    private static bool HasRegisteredValidator(IServiceCollection services, Type requestType)
    {
        var validatorInterface = typeof(IValidator<>).MakeGenericType(requestType);
        var validatorBase = typeof(AbstractValidator<>).MakeGenericType(requestType);

        return services.Any(descriptor =>
            descriptor.ServiceType == validatorInterface
            && descriptor.ImplementationType is not null
            && validatorBase.IsAssignableFrom(descriptor.ImplementationType));
    }
}
