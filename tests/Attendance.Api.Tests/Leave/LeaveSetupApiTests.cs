using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Leave;
using Attendance.Domain.Identity;
using Attendance.Infrastructure.Persistence.Seeding;
using Attendance.Shared.Paging;
using FluentAssertions;

namespace Attendance.Api.Tests.Leave;

/// <summary>Leave types (FR-6.1) and balances (FR-6.2): configuration by HR, data-scoped reading.</summary>
[Collection(ApiCollection.Name)]
public sealed class LeaveSetupApiTests(AttendanceApiFactory api)
{
    [Fact]
    public async Task HR_defines_a_leave_type_with_its_whole_policy_and_retires_it()
    {
        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var code = AttendanceApiFactory.UniqueCode("sl");

        var created = await (await hr.PostAsync("/api/leave-types", new
        {
            code = $" {code.ToLowerInvariant()} ",
            name = " Sick Leave ",
            annualEntitlementDays = 14m,
            isPaid = true,
            allowCarryForward = true,
            maxCarryForwardDays = 5m,
            requiresAttachment = true,
            attachmentRequiredAfterDays = 2,
            minDaysPerApplication = 0.5m,
            maxDaysPerApplication = 10m,
            noticeDays = 0,
            allowHalfDay = true,
            requiresHrApproval = true,
        })).ReadAsync<LeaveTypeDto>(HttpStatusCode.Created);

        created.Should().BeEquivalentTo(new
        {
            Code = code,
            Name = "Sick Leave",
            AnnualEntitlementDays = 14m,
            IsPaid = true,
            AllowCarryForward = true,
            MaxCarryForwardDays = 5m,
            RequiresAttachment = true,
            AttachmentRequiredAfterDays = 2,
            MinDaysPerApplication = 0.5m,
            MaxDaysPerApplication = 10m,
            NoticeDays = 0,
            AllowHalfDay = true,
            RequiresHrApproval = true,
            IsActive = true,
        });

        (await (await hr.PostAsync("/api/leave-types", LeaveApi.LeaveTypeBody(code))).ReadProblemCodeAsync(HttpStatusCode.Conflict))
            .Should().Be("leave_type.code_taken");

        var retired = await (await hr.PostAsync($"/api/leave-types/{created.PublicId}/deactivate")).ReadAsync<LeaveTypeDto>();
        retired.IsActive.Should().BeFalse();
        (await (await hr.GetAsync("/api/leave-types?isActive=true")).ReadAsync<List<LeaveTypeDto>>())
            .Should().NotContain(t => t.PublicId == created.PublicId);
    }

    [Fact]
    public async Task A_leave_type_policy_must_be_consistent()
    {
        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var body = new
        {
            code = AttendanceApiFactory.UniqueCode("x"),
            name = "Broken",
            annualEntitlementDays = -1m,
            isPaid = true,
            allowCarryForward = false,
            maxCarryForwardDays = 3m,
            requiresAttachment = false,
            attachmentRequiredAfterDays = 2,
            minDaysPerApplication = 3m,
            maxDaysPerApplication = 2m,
            noticeDays = -1,
            allowHalfDay = true,
            requiresHrApproval = false,
        };

        (await (await hr.PostAsync("/api/leave-types", body)).ReadValidationErrorKeysAsync()).Should().Contain(
            ["annualEntitlementDays", "maxCarryForwardDays", "attachmentRequiredAfterDays", "maxDaysPerApplication", "noticeDays"]);
    }

    [Fact]
    public async Task Only_leave_configure_changes_leave_types_and_balances()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var officer = await api.SignInAsync(SystemRoles.HROfficer, await api.CreateEmployeeAsync(org));
        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var leaveType = await hr.CreateLeaveTypeAsync();

        (await officer.PostAsync("/api/leave-types", LeaveApi.LeaveTypeBody(AttendanceApiFactory.UniqueCode("LT"))))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await officer.PutAsync("/api/leave-balances", new { employeeId = employee.PublicId, leaveTypeId = leaveType.PublicId, year = 2041, openingDays = 5m }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await officer.GetAsync("/api/leave-types")).StatusCode.Should().Be(HttpStatusCode.OK, "every signed-in user reads leave types");
    }

    [Fact]
    public async Task Balances_are_set_by_HR_and_read_within_scope()
    {
        var team = await LeaveTeam.CreateAsync(api, 2041, balanceDays: 12);
        var outsider = await api.SignInAsync(SystemRoles.Manager, await api.CreateEmployeeAsync(await api.CreateOrgAsync()));

        var updated = await (await team.Hr.PutAsync("/api/leave-balances", new
        {
            employeeId = team.EmployeeRecord.PublicId,
            leaveTypeId = team.LeaveType.PublicId,
            year = 2041,
            openingDays = 12m,
            accruedDays = 1.5m,
            carriedForwardDays = 2m,
            adjustmentDays = -0.5m,
        })).ReadAsync<LeaveBalanceDto>();
        updated.AvailableDays.Should().Be(15m, "12 + 1.5 + 2 − 0.5");
        updated.LeaveType.PublicId.Should().Be(team.LeaveType.PublicId);

        var own = await (await team.Employee.GetAsync("/api/leave-balances?year=2041")).ReadAsync<PagedResult<LeaveBalanceDto>>();
        own.Items.Should().ContainSingle().Which.AvailableDays.Should().Be(15m);
        (await team.Manager.BalanceAsync(team.EmployeeRecord, team.LeaveType, 2041)).AvailableDays.Should().Be(15m);
        (await (await outsider.GetAsync($"/api/leave-balances?year=2041&employeeId={team.EmployeeRecord.PublicId}"))
            .ReadAsync<PagedResult<LeaveBalanceDto>>()).Items.Should().BeEmpty();

        // HR can't grant less than is already reserved.
        await team.Employee.ApplyAsync(team.LeaveType, new DateOnly(2041, 3, 4), new DateOnly(2041, 3, 8));
        (await (await team.Hr.PutAsync("/api/leave-balances", new
        {
            employeeId = team.EmployeeRecord.PublicId, leaveTypeId = team.LeaveType.PublicId, year = 2041,
            openingDays = 4m, accruedDays = 0m, carriedForwardDays = 0m, adjustmentDays = 0m,
        })).ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("leave_balance.invalid");
    }

    [Fact]
    public async Task Setting_a_balance_outside_the_callers_scope_is_refused_and_changes_nothing_IDOR()
    {
        // A team lead who may configure leave, but only for their own reporting tree (no company scope).
        var team = await LeaveTeam.CreateAsync(api, 2041, balanceDays: 12);
        var lead = await api.CreateEmployeeAsync(await api.CreateOrgAsync());
        using var leadSession = await api.SignInAsync(
            await api.CreateRoleAsync(Permissions.Leave.Configure, Permissions.Employee.Read), lead);

        var response = await leadSession.PutAsync("/api/leave-balances", new
        {
            employeeId = team.EmployeeRecord.PublicId, leaveTypeId = team.LeaveType.PublicId, year = 2041,
            openingDays = 99m, accruedDays = 0m, carriedForwardDays = 0m, adjustmentDays = 0m,
        });

        (await response.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be("leave_balance.employee_not_found");
        (await team.Hr.BalanceAsync(team.EmployeeRecord, team.LeaveType, 2041)).AvailableDays.Should().Be(12m, "nothing changed");
    }

    [Fact]
    public async Task Nobody_sets_their_own_balance_even_with_company_scope()
    {
        var org = await api.CreateOrgAsync();
        var officer = await api.CreateEmployeeAsync(org);
        var colleague = await api.CreateEmployeeAsync(org);
        using var hr = await api.SignInAsync(SystemRoles.HRManager, officer);
        var leaveType = await hr.CreateLeaveTypeAsync();
        object Body(TestEmployee employee) => new
        {
            employeeId = employee.PublicId, leaveTypeId = leaveType.PublicId, year = 2041,
            openingDays = 30m, accruedDays = 0m, carriedForwardDays = 0m, adjustmentDays = 0m,
        };

        (await (await hr.PutAsync("/api/leave-balances", Body(officer))).ReadProblemCodeAsync(HttpStatusCode.Forbidden))
            .Should().Be("leave_balance.self_change");
        (await hr.PutAsync("/api/leave-balances", Body(colleague))).StatusCode.Should().Be(HttpStatusCode.OK, "anyone else's is fine");
        (await (await hr.GetAsync($"/api/leave-balances?year=2041&employeeId={officer.PublicId}")).ReadAsync<PagedResult<LeaveBalanceDto>>())
            .Items.Should().BeEmpty("the refused balance was never opened");
    }

    [Fact]
    public async Task Initializing_a_year_opens_every_active_employees_balance_with_carry_forward_and_leaves_existing_ones()
    {
        // A department manager (no scope.company) initializes their own tree only.
        var org = await api.CreateOrgAsync();
        var boss = await api.CreateEmployeeAsync(org);
        var report = await api.CreateEmployeeAsync(org, boss);
        var leaver = await api.CreateEmployeeAsync(org, boss, isActive: false);
        var role = await api.CreateRoleAsync(
            Domain.Identity.Permissions.Leave.Configure, Domain.Identity.Permissions.Employee.Read);
        using var configurer = await api.SignInAsync(role, boss);
        using var hr = await api.SignInAsync(SystemRoles.HRManager);
        var leaveType = await hr.CreateLeaveTypeAsync(annualEntitlementDays: 10, allowCarryForward: true, maxCarryForwardDays: 3);
        await hr.SetBalanceAsync(report, leaveType, 2041, 10);

        var result = await (await configurer.PostAsync("/api/leave-balances/initialize", new { year = 2042, leaveTypeId = leaveType.PublicId }))
            .ReadAsync<LeaveBalanceInitializationResult>();
        result.Should().Be(new LeaveBalanceInitializationResult(2042, Created: 2, Existing: 0));

        var reportBalance = await hr.BalanceAsync(report, leaveType, 2042);
        (reportBalance.OpeningDays, reportBalance.CarriedForwardDays, reportBalance.AvailableDays).Should().Be((10m, 3m, 13m), "10 unused, capped at 3");
        (await hr.BalanceAsync(boss, leaveType, 2042)).CarriedForwardDays.Should().Be(0);
        (await (await hr.GetAsync($"/api/leave-balances?year=2042&employeeId={leaver.PublicId}")).ReadAsync<PagedResult<LeaveBalanceDto>>())
            .Items.Should().BeEmpty("inactive employees get no new balance");

        (await (await configurer.PostAsync("/api/leave-balances/initialize", new { year = 2042, leaveTypeId = leaveType.PublicId }))
            .ReadAsync<LeaveBalanceInitializationResult>()).Should().Be(new LeaveBalanceInitializationResult(2042, Created: 0, Existing: 2));
    }
}
