using System.Reflection;
using FluentAssertions;
using L2SLedger.API.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace L2SLedger.API.Tests.Authorization;

/// <summary>
/// Requirement 4.6: toda ação de escrita (POST, PUT, PATCH e DELETE) dos controllers da API declara role
/// no método ou na classe, ou consta na lista explícita de exceções. A lista é descoberta por reflexão
/// sobre o assembly da API, então uma ação nova sem role falha o teste sem precisar de edição aqui.
/// </summary>
public class AuthorizationCoverageTests
{
    /// <summary>
    /// Ações de escrita sem role por desenho: fluxo de login, renovação e logout, e o pedido de exportação,
    /// que só lê dados do próprio usuário.
    /// </summary>
    private static readonly string[] ExemptActions =
    [
        "AuthController.Login",
        "AuthController.Refresh",
        "AuthController.Logout",
        "AuthController.FirebaseLogin",
        "ExportsController.RequestExport"
    ];

    public static IEnumerable<object[]> WriteActionKeys() =>
        DiscoverWriteActions().Select(action => new object[] { ActionKey(action) });

    [Fact]
    public void DiscoverWriteActions_FindsTheWriteActionsOfTransactionsAndPeriods()
    {
        var keys = DiscoverWriteActions().Select(ActionKey).ToList();

        keys.Should().Contain("TransactionsController.CreateTransaction");
        keys.Should().Contain("TransactionsController.UpdateTransaction");
        keys.Should().Contain("TransactionsController.DeleteTransaction");
        keys.Should().Contain("PeriodsController.CreatePeriod");
    }

    [Fact]
    public void ExemptActions_AreAllWriteActionsOfTheApi()
    {
        var keys = DiscoverWriteActions().Select(ActionKey).ToList();

        keys.Should().Contain(ExemptActions);
    }

    [Theory]
    [MemberData(nameof(WriteActionKeys))]
    public void WriteAction_DeclaresRoleOrIsExempt(string actionKey)
    {
        var action = DiscoverWriteActions().Single(method => ActionKey(method) == actionKey);

        var declaresRole = DeclaresRole(action);
        var isExempt = ExemptActions.Contains(actionKey);

        (declaresRole || isExempt).Should().BeTrue(
            $"{actionKey} precisa de [Authorize(Roles = ...)] no método ou na classe, ou estar na lista de exceções");
    }

    private static IEnumerable<MethodInfo> DiscoverWriteActions() =>
        typeof(TransactionsController).Assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && typeof(ControllerBase).IsAssignableFrom(type))
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttributes(inherit: true).Any(IsWriteAttribute));

    private static bool IsWriteAttribute(object attribute) =>
        attribute is HttpPostAttribute or HttpPutAttribute or HttpPatchAttribute or HttpDeleteAttribute;

    private static bool DeclaresRole(MethodInfo action) =>
        action.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Concat(action.DeclaringType!.GetCustomAttributes<AuthorizeAttribute>(inherit: true))
            .Any(attribute => !string.IsNullOrWhiteSpace(attribute.Roles));

    private static string ActionKey(MethodInfo action) => $"{action.DeclaringType!.Name}.{action.Name}";
}
