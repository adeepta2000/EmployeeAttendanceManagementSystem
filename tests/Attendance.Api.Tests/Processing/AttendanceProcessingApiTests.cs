using System.Net;
using Attendance.Api.Tests.Infrastructure;
using Attendance.Application.Processing;
using Attendance.Domain.Capture;
using Attendance.Domain.Identity;
using Attendance.Domain.Processing;
using Attendance.Domain.Scheduling;
using Attendance.Infrastructure.Persistence.Seeding;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Processing;

/// <summary>
/// The processing engine against a real database (FR-4, spec §2.7): one AttendanceDaily row per employee-date,
/// the calculated values, idempotency (FR-4.5), the manual trigger (FR-4.4) and recalculation after an
/// approved regularization. Every test uses employees of its own; the dates are in October 2026, Monday 5th to
/// Friday 9th, which have no holidays.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AttendanceProcessingApiTests(AttendanceApiFactory api)
{
    private static readonly DateOnly Monday = new(2026, 10, 5);
    private static readonly DateOnly Friday = new(2026, 10, 9);

    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly Six = new(18, 0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Processing_a_week_stores_one_row_per_date_with_the_calculated_values()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        var shiftId = await api.AssignShiftAsync(Nine, Six, employee);
        await AddWorkWeekAsync(employee);

        var summary = await api.ProcessAsync(Monday, Friday, employee);

        summary.Should().Be(new AttendanceProcessingSummary(
            EmployeeCount: 1, DayCount: 5, Created: 5, Updated: 0, Unchanged: 0, Removed: 0, Anomalies: 1, Pending: 0));

        var rows = await api.DailyRowsAsync(employee);
        rows.Select(r => r.AttendanceDate).Should().Equal(Enumerable.Range(0, 5).Select(Monday.AddDays));
        rows.Should().AllSatisfy(r =>
        {
            r.ShiftId.Should().Be(shiftId);
            r.DayType.Should().Be(DayType.Working);
            r.ProcessedBy.Should().Be(AttendanceDaily.SystemActor);
            r.IsDeleted.Should().BeFalse();
        });

        var (monday, tuesday, wednesday, thursday, friday) = (rows[0], rows[1], rows[2], rows[3], rows[4]);

        monday.Status.Should().Be(AttendanceStatus.Present);
        monday.FirstInLocal.Should().Be(At(Monday, 8, 55));
        monday.LastOutLocal.Should().Be(At(Monday, 18, 5));
        monday.WorkedMinutes.Should().Be(490);

        tuesday.Status.Should().Be(AttendanceStatus.Present);
        tuesday.LateInMinutes.Should().Be(20);
        tuesday.OtMinutes.Should().Be(75, "the configured working-day rule: OT from 18:30, rounded down to 15 minutes");

        wednesday.Status.Should().Be(AttendanceStatus.Present);
        wednesday.HasAnomaly.Should().BeTrue();
        wednesday.AnomalyNote.Should().Contain("no out punch");

        thursday.Status.Should().Be(AttendanceStatus.Absent, "BR-01");
        thursday.WorkedMinutes.Should().Be(0);

        friday.Status.Should().Be(AttendanceStatus.HalfDay, "BR-04: 120 worked minutes is below the 240-minute threshold");
        friday.WorkedMinutes.Should().Be(120);
    }

    [Fact]
    public async Task Processing_the_same_dates_twice_leaves_every_row_exactly_as_it_was_FR_4_5()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        await api.AssignShiftAsync(Nine, Six, employee);
        await AddWorkWeekAsync(employee);

        await api.ProcessAsync(Monday, Friday, employee);
        var first = Snapshot(await api.DailyRowsAsync(employee));

        var second = await api.ProcessAsync(Monday, Friday, employee);

        second.Should().Be(new AttendanceProcessingSummary(
            EmployeeCount: 1, DayCount: 5, Created: 0, Updated: 0, Unchanged: 5, Removed: 0, Anomalies: 1, Pending: 0));
        Snapshot(await api.DailyRowsAsync(employee)).Should().Equal(first, "same ids, same values, same ProcessedAtUtc, never updated");
    }

    [Fact]
    public async Task A_changed_input_updates_only_the_row_it_affects_in_place()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        await api.AssignShiftAsync(Nine, Six, employee);
        await AddWorkWeekAsync(employee);
        await api.ProcessAsync(Monday, Friday, employee);
        var before = await api.DailyRowsAsync(employee);

        await api.AddPunchesAsync(employee, (At(Monday.AddDays(2), 18, 0), PunchType.Out)); // Wednesday's missing out

        var summary = await api.ProcessAsync(Monday, Friday, employee);

        summary.Updated.Should().Be(1);
        summary.Unchanged.Should().Be(4);
        var after = await api.DailyRowsAsync(employee);
        after.Should().HaveCount(5);
        var wednesday = after[2];
        wednesday.Id.Should().Be(before[2].Id, "the natural key (EmployeeId, AttendanceDate) is upserted, not re-inserted");
        wednesday.HasAnomaly.Should().BeFalse();
        wednesday.WorkedMinutes.Should().Be(480);
        wednesday.ProcessedAtUtc.Should().BeOnOrAfter(before[2].ProcessedAtUtc);
        wednesday.UpdatedAt.Should().NotBeNull();
        after.Where((_, i) => i != 2).Select(r => r.UpdatedAt).Should().AllSatisfy(u => u.Should().BeNull());
    }

    [Fact]
    public async Task A_night_shift_is_stored_on_the_date_it_started_BR_12()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        await api.AssignShiftAsync(new TimeOnly(22, 0), new TimeOnly(6, 0), employee);
        await api.AddPunchesAsync(
            employee,
            (At(Monday, 21, 58), PunchType.In),
            (At(Monday.AddDays(1), 6, 3), PunchType.Out));

        await api.ProcessAsync(Monday, Monday.AddDays(1), employee);

        var rows = await api.DailyRowsAsync(employee);
        rows[0].AttendanceDate.Should().Be(Monday);
        rows[0].Status.Should().Be(AttendanceStatus.Present);
        rows[0].LastOutLocal.Should().Be(At(Monday.AddDays(1), 6, 3));
        rows[0].WorkedMinutes.Should().Be(485 - 60);
        rows[1].Status.Should().Be(AttendanceStatus.Absent, "Tuesday's own night shift has no punches");
    }

    [Fact]
    public async Task Dates_before_an_employee_joined_get_no_row()
    {
        var org = await api.CreateOrgAsync();
        var joiner = await api.CreateEmployeeAsync(org, joiningDate: Monday.AddDays(3));
        await api.AssignShiftAsync(Nine, Six, joiner);

        var summary = await api.ProcessAsync(Monday, Friday, joiner);

        summary.DayCount.Should().Be(2);
        (await api.DailyRowsAsync(joiner)).Select(r => r.AttendanceDate).Should().Equal(Monday.AddDays(3), Friday);
    }

    [Fact]
    public async Task HR_runs_processing_by_hand_and_it_runs_in_the_background_FR_4_4()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        await api.AssignShiftAsync(Nine, Six, employee);
        await AddWorkWeekAsync(employee);
        var hr = await api.SignInAsync(SystemRoles.HROfficer);

        var queued = await (await hr.PostAsync("/api/attendance/processing", new
        {
            fromDate = Monday,
            toDate = Friday,
            employeeIds = new[] { employee.PublicId },
        })).ReadAsync<AttendanceProcessingQueuedDto>(HttpStatusCode.Accepted);
        await api.DrainBackgroundWorkAsync();

        queued.JobId.Should().NotBeNullOrWhiteSpace();
        queued.EmployeeCount.Should().Be(1);
        var rows = await api.DailyRowsAsync(employee);
        rows.Should().HaveCount(5);
        rows.Should().AllSatisfy(r => r.ProcessedBy.Should().Be(hr.User.PublicId.ToString()));
    }

    [Fact]
    public async Task The_manual_trigger_needs_attendance_process_and_refuses_future_dates()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        var body = new { fromDate = Monday, toDate = Friday, employeeIds = new[] { employee.PublicId } };

        var self = await api.SignInAsync(SystemRoles.Employee, employee);
        (await self.PostAsync("/api/attendance/processing", body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var hr = await api.SignInAsync(SystemRoles.HROfficer);
        var future = await hr.PostAsync("/api/attendance/processing", new
        {
            fromDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1),
            toDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2),
        });
        (await future.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be(ProcessingErrors.FutureDates.Code);
    }

    [Fact]
    public async Task The_manual_trigger_only_reaches_employees_in_the_callers_scope_FR_8_3()
    {
        var org = await api.CreateOrgAsync();
        var manager = await api.CreateEmployeeAsync(org);
        var report = await api.CreateEmployeeAsync(org, manager);
        var stranger = await api.CreateEmployeeAsync(await api.CreateOrgAsync());
        var role = await api.CreateRoleAsync(Permissions.Attendance.Process);
        var session = await api.SignInAsync(role, manager);

        var outside = await session.PostAsync("/api/attendance/processing", new
        {
            fromDate = Monday, toDate = Friday, employeeIds = new[] { report.PublicId, stranger.PublicId },
        });
        (await outside.ReadProblemCodeAsync(HttpStatusCode.BadRequest)).Should().Be(ProcessingErrors.EmployeeNotFound.Code);

        var everyone = await (await session.PostAsync("/api/attendance/processing", new { fromDate = Monday, toDate = Monday }))
            .ReadAsync<AttendanceProcessingQueuedDto>(HttpStatusCode.Accepted);
        everyone.EmployeeCount.Should().Be(2, "without a filter, a caller without company scope processes self plus reporting tree");
        await api.DrainBackgroundWorkAsync();
        (await api.DailyRowsAsync(stranger)).Should().BeEmpty();
    }

    [Fact]
    public async Task Approving_a_regularization_recalculates_the_date_without_touching_the_raw_punch_BR_10()
    {
        var org = await api.CreateOrgAsync();
        var managerRecord = await api.CreateEmployeeAsync(org);
        var employeeRecord = await api.CreateEmployeeAsync(org, managerRecord);
        await api.AssignShiftAsync(Nine, Six, employeeRecord);
        await api.AddPunchesAsync(employeeRecord, (At(Monday, 9, 0), PunchType.In));
        await api.ProcessAsync(Monday, Monday, employeeRecord);
        (await api.DailyRowsAsync(employeeRecord)).Single().HasAnomaly.Should().BeTrue();

        var employee = await api.SignInAsync(SystemRoles.Employee, employeeRecord);
        var manager = await api.SignInAsync(SystemRoles.Manager, managerRecord);
        var request = await employee.RaiseRegularizationAsync(Monday, requestedIn: null, requestedOut: "2026-10-05T18:00:00");
        (await manager.PostAsync($"/api/regularizations/{request.PublicId}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);
        await api.DrainBackgroundWorkAsync();

        var row = (await api.DailyRowsAsync(employeeRecord)).Single();
        row.Status.Should().Be(AttendanceStatus.Present);
        row.IsRegularized.Should().BeTrue();
        row.HasAnomaly.Should().BeFalse();
        row.WorkedMinutes.Should().Be(480);
        row.LastOutLocal.Should().Be(At(Monday, 18, 0));

        var stored = await api.QueryDbAsync(db => db.AttendanceRegularizations.AsNoTracking().SingleAsync(r => r.PublicId == request.PublicId, Ct));
        stored.AppliedToAttendance.Should().BeTrue();
        (await api.CountPunchesAsync(employeeRecord)).Should().Be(1, "the raw punch is never changed or joined by a fake one");
    }

    /// <summary>Monday normal, Tuesday late with OT, Wednesday missing out, Thursday nothing, Friday half a day.</summary>
    private Task AddWorkWeekAsync(TestEmployee employee) => api.AddPunchesAsync(
        employee,
        (At(Monday, 8, 55), PunchType.In),
        (At(Monday, 18, 5), PunchType.Out),
        (At(Monday.AddDays(1), 9, 20), PunchType.In),
        (At(Monday.AddDays(1), 19, 45), PunchType.Out),
        (At(Monday.AddDays(2), 9, 0), PunchType.In),
        (At(Friday, 9, 0), PunchType.In),
        (At(Friday, 12, 0), PunchType.Out));

    private static List<object> Snapshot(IEnumerable<AttendanceDaily> rows) =>
    [
        .. rows.Select(r => (object)new
        {
            r.Id, r.PublicId, r.AttendanceDate, r.ShiftId, r.DayType, r.Status, r.FirstInLocal, r.LastOutLocal,
            r.WorkedMinutes, r.LateInMinutes, r.EarlyOutMinutes, r.OtMinutes, r.IsRegularized, r.HasAnomaly,
            r.AnomalyNote, r.ProcessedAtUtc, r.ProcessedBy, r.IsDeleted, r.CreatedAt, r.UpdatedAt, r.UpdatedBy,
        }),
    ];

    private static DateTime At(DateOnly date, int hour, int minute) => date.ToDateTime(new TimeOnly(hour, minute));
}
