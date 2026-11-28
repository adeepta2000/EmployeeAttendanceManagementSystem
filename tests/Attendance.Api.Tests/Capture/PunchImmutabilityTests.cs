using Attendance.Api.Tests.Infrastructure;
using Attendance.Domain.Capture;
using Attendance.Infrastructure.Persistence.Seeding;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Capture;

/// <summary>
/// FR-3.4 and BR-10: a raw punch is immutable. The database trigger <c>TR_PunchLogs_Immutable</c> refuses
/// every UPDATE and DELETE on PunchLogs, however it is sent, and leaves the row exactly as it was. These
/// tests go straight to SQL Server, past the application, because that is what the trigger is for.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PunchImmutabilityTests(AttendanceApiFactory api)
{
    private const int TriggerError = 51010;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_trigger_refuses_an_UPDATE_sent_as_raw_SQL()
    {
        var (employee, punch) = await PunchedAsync();

        var update = () => api.QueryDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE PunchLogs SET PunchTimeUtc = DATEADD(hour, -2, PunchTimeUtc), PunchType = {(byte)PunchType.Out} WHERE PublicId = {punch.PublicId}",
            Ct));

        var error = (await update.Should().ThrowAsync<SqlException>()).Which;
        error.Number.Should().Be(TriggerError);
        error.Message.Should().Contain("PunchLogs is append-only");
        await ShouldBeUnchangedAsync(employee, punch);
    }

    [Fact]
    public async Task The_trigger_refuses_a_DELETE_sent_as_raw_SQL()
    {
        var (employee, punch) = await PunchedAsync();

        var delete = () => api.QueryDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM PunchLogs WHERE PublicId = {punch.PublicId}", Ct));

        (await delete.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(TriggerError);
        await ShouldBeUnchangedAsync(employee, punch);
    }

    [Fact]
    public async Task The_trigger_refuses_EF_Core_bulk_updates_and_deletes_which_bypass_the_change_tracker()
    {
        var (employee, punch) = await PunchedAsync();

        var update = () => api.QueryDbAsync(db => db.PunchLogs
            .Where(p => p.PublicId == punch.PublicId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsWithinGeofence, true), Ct));
        var delete = () => api.QueryDbAsync(db => db.PunchLogs
            .Where(p => p.EmployeeId == employee.Id)
            .ExecuteDeleteAsync(Ct));

        (await update.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(TriggerError);
        (await delete.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(TriggerError);
        await ShouldBeUnchangedAsync(employee, punch);
    }

    [Fact]
    public async Task An_update_inside_a_transaction_rolls_back_and_changes_nothing()
    {
        var (employee, punch) = await PunchedAsync();

        var update = () => api.QueryDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE PunchLogs SET DeviceId = N'tampered' WHERE PublicId = {punch.PublicId}", Ct);
            await transaction.CommitAsync(Ct);
            return 0;
        });

        (await update.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(TriggerError);
        await ShouldBeUnchangedAsync(employee, punch);
    }

    [Fact]
    public async Task The_application_refuses_to_save_a_change_to_a_tracked_punch_before_it_reaches_the_database()
    {
        var (employee, punch) = await PunchedAsync();

        var delete = () => api.QueryDbAsync(async db =>
        {
            db.PunchLogs.Remove(await db.PunchLogs.SingleAsync(p => p.PublicId == punch.PublicId, Ct));
            return await db.SaveChangesAsync(Ct);
        });

        await delete.Should().ThrowAsync<InvalidOperationException>().WithMessage("*append-only*");
        await ShouldBeUnchangedAsync(employee, punch);
    }

    [Fact]
    public async Task Inserting_still_works_with_the_trigger_in_place()
    {
        // EF Core must know about the trigger (HasTrigger), or its INSERT ... OUTPUT fails on this table.
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);

        await session.PunchAsync("In");
        await session.PunchAsync("Out");

        (await api.CountPunchesAsync(employee)).Should().Be(2);
        (await api.QueryDbAsync(db => db.Database
            .SqlQuery<string>($"SELECT name AS [Value] FROM sys.triggers WHERE parent_id = OBJECT_ID('PunchLogs') AND is_instead_of_trigger = 1 AND is_disabled = 0")
            .ToListAsync(Ct)))
            .Should().Equal("TR_PunchLogs_Immutable");
    }

    private async Task<(TestEmployee Employee, PunchSnapshot Punch)> PunchedAsync()
    {
        var org = await api.CreateOrgAsync();
        var employee = await api.CreateEmployeeAsync(org);
        using var session = await api.SignInAsync(SystemRoles.Employee, employee);
        var punch = await session.PunchAsync("In");
        return (employee, await SnapshotAsync(punch.PublicId));
    }

    private Task<PunchSnapshot> SnapshotAsync(Guid publicId) =>
        api.QueryDbAsync(db => db.PunchLogs.AsNoTracking()
            .Where(p => p.PublicId == publicId)
            .Select(p => new PunchSnapshot(p.PublicId, p.PunchTimeUtc, p.PunchTimeLocal, p.PunchType, p.Source, p.DeviceId, p.IsWithinGeofence, p.UpdatedAt))
            .SingleAsync(Ct));

    private async Task ShouldBeUnchangedAsync(TestEmployee employee, PunchSnapshot before)
    {
        (await SnapshotAsync(before.PublicId)).Should().Be(before);
        (await api.CountPunchesAsync(employee)).Should().Be(1);
    }

    private sealed record PunchSnapshot(
        Guid PublicId,
        DateTime PunchTimeUtc,
        DateTime PunchTimeLocal,
        PunchType PunchType,
        PunchSource Source,
        string? DeviceId,
        bool? IsWithinGeofence,
        DateTime? UpdatedAt);
}
