using System.Net;
using System.Text;
using Attendance.Application.Capture;
using Microsoft.EntityFrameworkCore;

namespace Attendance.Api.Tests.Infrastructure;

/// <summary>Punches, imports and regularizations through the API, plus direct database setup for them.</summary>
internal static class CaptureApi
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<PunchDto> PunchAsync(this ApiSession session, string punchType = "In", decimal? latitude = null, decimal? longitude = null) =>
        await (await session.PostAsync("/api/punches", new { punchType, source = "Web", latitude, longitude }))
            .ReadAsync<PunchDto>(HttpStatusCode.Created);

    public static Task<HttpResponseMessage> ImportPunchesAsync(this ApiSession session, string fileName, string content, string? contentType = null) =>
        session.PostFileAsync(
            "/api/punches/import",
            Encoding.UTF8.GetBytes(content),
            fileName,
            contentType ?? (fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "application/json" : "text/csv"));

    public static async Task<RegularizationDto> RaiseRegularizationAsync(
        this ApiSession requester, DateOnly date, string? requestedIn = "09:00", string? requestedOut = null, string reason = "Forgot to punch") =>
        await (await requester.PostAsync("/api/regularizations", new
        {
            attendanceDate = date,
            requestedInLocal = requestedIn is null ? null : $"{date:yyyy-MM-dd}T{requestedIn}:00",
            requestedOutLocal = requestedOut,
            reason,
        })).ReadAsync<RegularizationDto>(HttpStatusCode.Created);

    /// <summary>Gives the org's work location a geofence (FR-3.2).</summary>
    public static Task SetGeofenceAsync(this AttendanceApiFactory api, TestOrg org, decimal latitude, decimal longitude, int radiusMeters) =>
        api.QueryDbAsync(db => db.WorkLocations
            .Where(l => l.Id == org.WorkLocation.Id)
            .ExecuteUpdateAsync(
                s => s.SetProperty(l => l.Latitude, latitude)
                    .SetProperty(l => l.Longitude, longitude)
                    .SetProperty(l => l.GeofenceRadiusMeters, radiusMeters),
                Ct));

    public static Task<int> CountPunchesAsync(this AttendanceApiFactory api, params TestEmployee[] employees)
    {
        var ids = employees.Select(e => e.Id).ToArray();
        return api.QueryDbAsync(db => db.PunchLogs.CountAsync(p => ids.Contains(p.EmployeeId), Ct));
    }
}
