using System.Reflection;
using Attendance.Api.Controllers;
using Attendance.Domain.Identity;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Attendance.Api.Tests.Authorization;

/// <summary>
/// Every API action declares its authorization (spec §2.6, broken access control): a permission policy, or a
/// deliberate place on one of the two lists below. A new endpoint without a policy fails here until someone decides
/// it should only need a signed-in user (or no user at all) and says so in this file.
/// </summary>
public sealed class EndpointAuthorizationTests
{
    /// <summary>Public endpoints: signing in and recovering an account, which can't need a session.</summary>
    private static readonly HashSet<string> Anonymous =
    [
        "Auth.Login", "Auth.Refresh", "Auth.Logout", "Auth.ForgotPassword", "Auth.ResetPassword",
    ];

    /// <summary>
    /// Endpoints any signed-in user may call (the fallback policy): master data and configuration everyone reads,
    /// the caller's own notifications, and actions whose handler decides who may act (each with a test of its own).
    /// </summary>
    private static readonly HashSet<string> SignedInOnly =
    [
        "Auth.ChangePassword",
        "AttendancePeriods.List",
        "Departments.List", "Departments.Get",
        "Designations.List", "Designations.Get",
        "WorkLocations.List", "WorkLocations.Get",
        "Shifts.List", "Shifts.Get",
        "WeeklyOffPatterns.List", "WeeklyOffPatterns.Get",
        "Holidays.List", "Holidays.Get",
        "LeaveTypes.List", "LeaveTypes.Get",
        "OvertimeRules.List", "OvertimeRules.Effective", "OvertimeRules.Get",
        "Settings.Get",

        // Only the caller's own notifications (NotificationApiTests: someone else's is 404).
        "Notifications.List", "Notifications.UnreadCount", "Notifications.MarkAllRead", "Notifications.MarkRead",

        // The applicant, or an approver with the applicant in scope (LeaveWorkflowApiTests).
        "LeaveApplications.Cancel",
    ];

    public static TheoryData<string> Actions() => [.. AllActions().Select(a => a.Name)];

    [Theory]
    [MemberData(nameof(Actions))]
    public void Every_action_has_a_permission_policy_or_is_deliberately_open(string name)
    {
        var action = AllActions().Single(a => a.Name == name);
        var attributes = action.Method.GetCustomAttributes(inherit: true)
            .Concat(action.Controller.GetCustomAttributes(inherit: true))
            .ToList();
        var allowsAnonymous = attributes.OfType<IAllowAnonymous>().Any();
        var policies = attributes.OfType<IAuthorizeData>().Select(a => a.Policy).OfType<string>().ToList();

        if (Anonymous.Contains(name))
        {
            allowsAnonymous.Should().BeTrue($"{name} is listed as public");
            return;
        }

        allowsAnonymous.Should().BeFalse($"{name} isn't listed as public, so it mustn't allow anonymous callers");
        policies.Should().OnlyContain(
            policy => Permissions.All.Any(p => p.Code == policy), "a policy is a permission code (no role names, no typos)");

        if (SignedInOnly.Contains(name))
        {
            policies.Should().BeEmpty($"{name} is listed as signed-in only; take it off the list now that it has a policy");
        }
        else
        {
            policies.Should().NotBeEmpty(
                $"{name} needs [Authorize(Policy = Permissions.…)], or a deliberate place on a list in {nameof(EndpointAuthorizationTests)}");
        }
    }

    [Fact]
    public void The_lists_name_only_actions_that_exist()
    {
        var names = AllActions().Select(a => a.Name).ToHashSet();

        Anonymous.Concat(SignedInOnly).Should().OnlyContain(name => names.Contains(name));
        names.Should().HaveCountGreaterThan(150, "the scan found the controllers");
    }

    private static IEnumerable<(string Name, Type Controller, MethodInfo Method)> AllActions() =>
        typeof(ApiControllerBase).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(ControllerBase).IsAssignableFrom(type))
            .SelectMany(controller => controller
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Select(method => ($"{controller.Name[..^"Controller".Length]}.{method.Name}", controller, method)));
}
