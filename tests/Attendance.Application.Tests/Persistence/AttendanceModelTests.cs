using Attendance.Domain.Capture;
using Attendance.Domain.Common;
using Attendance.Domain.Identity;
using Attendance.Domain.Leave;
using Attendance.Domain.Organization;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Attendance.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Attendance.Application.Tests.Persistence;

/// <summary>Checks the SQL Server model. No database is needed: the connection is never opened.</summary>
public sealed class AttendanceModelTests
{
    [Fact]
    public void Model_matches_the_latest_migration()
    {
        using var context = CreateContext();

        context.Database.HasPendingModelChanges()
            .Should().BeFalse("every model change needs a migration (dotnet ef migrations add)");
    }

    [Fact]
    public void Employees_has_the_indexes_named_in_the_spec()
    {
        using var context = CreateContext();
        var indexes = context.Model.FindEntityType(typeof(Employee))!.GetIndexes()
            .ToDictionary(i => i.GetDatabaseName()!, i => i.Properties.Select(p => p.Name).ToArray());

        indexes.Should().ContainKey("IX_Employees_DepartmentId_IsActive")
            .WhoseValue.Should().Equal(nameof(Employee.DepartmentId), nameof(Employee.IsActive));
        indexes.Should().ContainKey("IX_Employees_ReportingManagerId")
            .WhoseValue.Should().Equal(nameof(Employee.ReportingManagerId));
    }

    [Theory]
    [InlineData(typeof(User), nameof(User.Email))]
    [InlineData(typeof(Role), nameof(Role.Name))]
    [InlineData(typeof(Permission), nameof(Permission.Code))]
    [InlineData(typeof(RefreshToken), nameof(RefreshToken.TokenHash))]
    [InlineData(typeof(Department), nameof(Department.Code))]
    [InlineData(typeof(Designation), nameof(Designation.Code))]
    [InlineData(typeof(WorkLocation), nameof(WorkLocation.Code))]
    [InlineData(typeof(Employee), nameof(Employee.EmployeeCode))]
    [InlineData(typeof(Shift), nameof(Shift.Code))]
    [InlineData(typeof(WeeklyOffPattern), nameof(WeeklyOffPattern.Name))]
    [InlineData(typeof(LeaveType), nameof(LeaveType.Code))]
    public void Business_keys_are_unique(Type entity, string property)
    {
        using var context = CreateContext();

        context.Model.FindEntityType(entity)!.GetIndexes()
            .Should().Contain(i => i.IsUnique && i.Properties.Count == 1 && i.Properties[0].Name == property);
    }

    [Fact]
    public void Every_public_entity_has_a_unique_code_generated_PublicId()
    {
        using var context = CreateContext();
        var publicEntities = context.Model.GetEntityTypes()
            .Where(t => typeof(IHasPublicId).IsAssignableFrom(t.ClrType))
            .ToList();

        publicEntities.Should().NotBeEmpty();
        foreach (var entityType in publicEntities)
        {
            var publicId = entityType.FindProperty(nameof(IHasPublicId.PublicId))!;

            publicId.ValueGenerated.Should().Be(ValueGenerated.Never, entityType.DisplayName());
            entityType.GetIndexes().Should().Contain(
                i => i.IsUnique && i.Properties.Count == 1 && i.Properties[0] == publicId,
                $"{entityType.DisplayName()} is looked up by PublicId");
        }
    }

    [Fact]
    public void A_roster_has_one_row_per_employee_and_date_and_the_spec_date_index()
    {
        using var context = CreateContext();
        var indexes = context.Model.FindEntityType(typeof(EmployeeShiftRoster))!.GetIndexes().ToList();

        indexes.Should().Contain(i => i.IsUnique && i.GetFilter() == null
            && i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(EmployeeShiftRoster.EmployeeId), nameof(EmployeeShiftRoster.RosterDate) }));
        indexes.Should().Contain(i => i.GetDatabaseName() == "IX_Roster_Date");
    }

    [Fact]
    public void A_weekly_off_day_is_unique_per_pattern_even_when_it_is_every_week()
    {
        using var context = CreateContext();

        // No IS NOT NULL filter: a null WeekOfMonth ("every week") must be unique too.
        context.Model.FindEntityType(typeof(WeeklyOffPatternDay))!.GetIndexes()
            .Should().Contain(i => i.IsUnique && i.Properties.Count == 3 && i.GetFilter() == null);
    }

    [Fact]
    public void Transactional_scheduling_tables_are_soft_deletable()
    {
        typeof(ISoftDeletable).IsAssignableFrom(typeof(EmployeeShiftRoster)).Should().BeTrue();
        typeof(ISoftDeletable).IsAssignableFrom(typeof(Holiday)).Should().BeTrue();
        typeof(ISoftDeletable).IsAssignableFrom(typeof(HolidayLocation)).Should().BeTrue();
    }

    [Fact]
    public void Punch_logs_have_the_spec_indexes_including_the_filtered_unique_import_key()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(PunchLog))!;
        var indexes = entity.GetIndexes().ToDictionary(i => i.GetDatabaseName()!);

        indexes["IX_PunchLogs_Employee_Time"].Properties.Select(p => p.Name)
            .Should().Equal(nameof(PunchLog.EmployeeId), nameof(PunchLog.PunchTimeLocal));

        var importKey = indexes["IX_PunchLogs_Employee_ExternalRef"];
        importKey.IsUnique.Should().BeTrue();
        importKey.GetFilter().Should().Be("[ExternalRef] IS NOT NULL");
        importKey.Properties.Select(p => p.Name).Should().Equal(nameof(PunchLog.EmployeeId), nameof(PunchLog.ExternalRef));
    }

    [Fact]
    public void Punch_logs_declare_their_immutability_trigger_and_have_no_soft_delete()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(PunchLog))!;

        // Without the declaration EF Core inserts with a bare OUTPUT clause, which SQL Server refuses on a table with a trigger.
        entity.GetDeclaredTriggers().Select(t => t.GetDatabaseName()).Should().Equal("TR_PunchLogs_Immutable");
        entity.FindProperty(nameof(ISoftDeletable.IsDeleted)).Should().BeNull();
        entity.GetDeclaredQueryFilters().Should().BeEmpty();
    }

    [Fact]
    public void Attendance_daily_is_unique_per_employee_and_date_including_removed_rows_and_has_the_spec_date_index()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(AttendanceDaily))!;
        var indexes = entity.GetIndexes().ToDictionary(i => i.GetDatabaseName()!);

        // The idempotency key of processing (FR-4.5). Unfiltered, so a removed row is restored, never duplicated.
        var key = indexes["UX_AttendanceDaily_Employee_Date"];
        key.IsUnique.Should().BeTrue();
        key.GetFilter().Should().BeNull();
        key.Properties.Select(p => p.Name).Should().Equal(nameof(AttendanceDaily.EmployeeId), nameof(AttendanceDaily.AttendanceDate));

        indexes["IX_AttendanceDaily_Date_Status"].Properties.Select(p => p.Name)
            .Should().Equal(nameof(AttendanceDaily.AttendanceDate), nameof(AttendanceDaily.Status));
        typeof(ISoftDeletable).IsAssignableFrom(typeof(AttendanceDaily)).Should().BeTrue();
    }

    [Fact]
    public void An_employee_has_at_most_one_pending_regularization_per_date()
    {
        using var context = CreateContext();
        var indexes = context.Model.FindEntityType(typeof(AttendanceRegularization))!.GetIndexes().ToList();

        indexes.Should().Contain(i => i.IsUnique
            && i.GetFilter() == "[Status] = 1 AND [IsDeleted] = 0"
            && i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(AttendanceRegularization.EmployeeId), nameof(AttendanceRegularization.AttendanceDate) }));
        typeof(ISoftDeletable).IsAssignableFrom(typeof(AttendanceRegularization)).Should().BeTrue();
    }

    [Fact]
    public void A_leave_balance_is_unique_per_employee_type_and_year_with_the_spec_computed_available_days()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(LeaveBalance))!;

        entity.GetIndexes().Should().Contain(i => i.IsUnique
            && i.GetDatabaseName() == "UX_LeaveBalances_Employee_Type_Year"
            && i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(LeaveBalance.EmployeeId), nameof(LeaveBalance.LeaveTypeId), nameof(LeaveBalance.Year) }));

        var available = entity.FindProperty(nameof(LeaveBalance.AvailableDays))!;
        available.GetComputedColumnSql().Should().Be(
            "[OpeningDays] + [AccruedDays] + [CarriedForwardDays] + [AdjustmentDays] - [TakenDays] - [PendingDays]");
        available.GetIsStored().Should().BeTrue();

        // BR-13: two requests moving days on the same balance can't both save.
        entity.FindProperty(nameof(LeaveBalance.PendingDays))!.IsConcurrencyToken.Should().BeTrue();
        entity.FindProperty(nameof(LeaveBalance.TakenDays))!.IsConcurrencyToken.Should().BeTrue();
        entity.FindProperty(nameof(LeaveBalance.OpeningDays))!.GetPrecision().Should().Be(5);
        entity.FindProperty(nameof(LeaveBalance.OpeningDays))!.GetScale().Should().Be(2);
    }

    [Fact]
    public void A_live_leave_day_is_unique_per_employee_and_date_and_released_days_dont_count()
    {
        using var context = CreateContext();
        var indexes = context.Model.FindEntityType(typeof(LeaveApplicationDay))!.GetIndexes().ToDictionary(i => i.GetDatabaseName()!);

        var key = indexes["UX_LeaveApplicationDays_Employee_Date"];
        key.IsUnique.Should().BeTrue();
        key.GetFilter().Should().Be("[IsDeleted] = 0");
        key.Properties.Select(p => p.Name).Should().Equal(nameof(LeaveApplicationDay.EmployeeId), nameof(LeaveApplicationDay.LeaveDate));
        typeof(ISoftDeletable).IsAssignableFrom(typeof(LeaveApplicationDay)).Should().BeTrue();
    }

    [Fact]
    public void Leave_applications_are_soft_deletable_with_a_status_concurrency_token_and_an_append_only_trail()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(LeaveApplication))!;

        entity.FindProperty(nameof(LeaveApplication.Status))!.IsConcurrencyToken.Should().BeTrue();
        entity.FindProperty(nameof(LeaveApplication.Reason))!.GetMaxLength().Should().Be(1000);
        typeof(ISoftDeletable).IsAssignableFrom(typeof(LeaveApplication)).Should().BeTrue();
        typeof(IAppendOnly).IsAssignableFrom(typeof(LeaveApproval)).Should().BeTrue();
        context.Model.FindEntityType(typeof(AttendanceDaily))!.FindProperty(nameof(AttendanceDaily.LeaveApplicationId))!
            .GetContainingForeignKeys().Should().ContainSingle(fk => fk.PrincipalEntityType.ClrType == typeof(LeaveApplication));
    }

    [Fact]
    public void No_foreign_key_cascades_deletes()
    {
        using var context = CreateContext();

        context.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys())
            .Should().OnlyContain(fk => fk.DeleteBehavior == DeleteBehavior.Restrict);
    }

    private static AttendanceDbContext CreateContext() => new(
        new DbContextOptionsBuilder<AttendanceDbContext>()
            .UseSqlServer("Server=model-only;Database=model-only")
            .Options);
}
