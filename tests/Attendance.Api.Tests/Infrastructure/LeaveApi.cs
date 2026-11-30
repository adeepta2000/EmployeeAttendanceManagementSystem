using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Attendance.Application.Leave;
using Attendance.Domain.Common;
using Attendance.Shared.Paging;

namespace Attendance.Api.Tests.Infrastructure;

/// <summary>Sets up leave types and balances and submits applications through the API.</summary>
internal static class LeaveApi
{
    /// <summary>A minimal valid PDF header: enough for the magic-byte check.</summary>
    public static readonly byte[] PdfBytes = "%PDF-1.4\n%test certificate\n"u8.ToArray();

    /// <summary>Today in Asia/Dhaka, as the server sees it.</summary>
    public static DateOnly Today => BusinessTime.Today(DateTime.UtcNow);

    /// <summary>A paid leave type with a code no other test uses, half days allowed, no notice and no HR step unless asked.</summary>
    public static async Task<LeaveTypeDto> CreateLeaveTypeAsync(
        this ApiSession hrManager,
        decimal annualEntitlementDays = 10,
        bool isPaid = true,
        bool requiresHrApproval = false,
        bool requiresAttachment = false,
        int? attachmentRequiredAfterDays = null,
        int noticeDays = 0,
        bool allowCarryForward = false,
        decimal maxCarryForwardDays = 0) =>
        await (await hrManager.PostAsync("/api/leave-types", LeaveTypeBody(
                AttendanceApiFactory.UniqueCode("LT"), annualEntitlementDays, isPaid, requiresHrApproval, requiresAttachment,
                attachmentRequiredAfterDays, noticeDays, allowCarryForward, maxCarryForwardDays)))
            .ReadAsync<LeaveTypeDto>(HttpStatusCode.Created);

    public static object LeaveTypeBody(
        string code,
        decimal annualEntitlementDays = 10,
        bool isPaid = true,
        bool requiresHrApproval = false,
        bool requiresAttachment = false,
        int? attachmentRequiredAfterDays = null,
        int noticeDays = 0,
        bool allowCarryForward = false,
        decimal maxCarryForwardDays = 0) => new
    {
        code,
        name = $"Leave {code}",
        annualEntitlementDays,
        isPaid,
        allowCarryForward,
        maxCarryForwardDays,
        requiresAttachment,
        attachmentRequiredAfterDays,
        minDaysPerApplication = (decimal?)null,
        maxDaysPerApplication = (decimal?)null,
        noticeDays,
        allowHalfDay = true,
        requiresHrApproval,
    };

    public static async Task<LeaveBalanceDto> SetBalanceAsync(
        this ApiSession hrManager, TestEmployee employee, LeaveTypeDto leaveType, int year, decimal openingDays) =>
        await (await hrManager.PutAsync("/api/leave-balances", new
        {
            employeeId = employee.PublicId,
            leaveTypeId = leaveType.PublicId,
            year,
            openingDays,
            accruedDays = 0m,
            carriedForwardDays = 0m,
            adjustmentDays = 0m,
        })).ReadAsync<LeaveBalanceDto>();

    /// <summary>Submits an application as multipart/form-data, the way the client sends it.</summary>
    public static Task<HttpResponseMessage> SubmitLeaveAsync(
        this ApiSession session,
        LeaveTypeDto leaveType,
        DateOnly from,
        DateOnly to,
        bool halfDayStart = false,
        bool halfDayEnd = false,
        string reason = "Family wedding",
        (byte[] Content, string FileName, string ContentType)? attachment = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(leaveType.PublicId.ToString()), "leaveTypeId" },
            { new StringContent(from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), "fromDate" },
            { new StringContent(to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), "toDate" },
            { new StringContent(halfDayStart ? "true" : "false"), "isHalfDayStart" },
            { new StringContent(halfDayEnd ? "true" : "false"), "isHalfDayEnd" },
            { new StringContent(reason), "reason" },
        };

        if (attachment is { } file)
        {
            var part = new ByteArrayContent(file.Content);
            part.Headers.ContentType = MediaTypeHeaderValue.Parse(file.ContentType);
            form.Add(part, "attachment", file.FileName);
        }

        return session.PostFormAsync("/api/leave-applications", form);
    }

    public static async Task<LeaveApplicationDto> ApplyAsync(
        this ApiSession session, LeaveTypeDto leaveType, DateOnly from, DateOnly to, bool halfDayStart = false, bool halfDayEnd = false) =>
        await (await session.SubmitLeaveAsync(leaveType, from, to, halfDayStart, halfDayEnd)).ReadAsync<LeaveApplicationDto>(HttpStatusCode.Created);

    /// <summary>The employee's balance of the leave type for the year, read through the API.</summary>
    public static async Task<LeaveBalanceDto> BalanceAsync(this ApiSession session, TestEmployee employee, LeaveTypeDto leaveType, int year)
    {
        var page = await (await session.GetAsync($"/api/leave-balances?year={year}&employeeId={employee.PublicId}&leaveTypeId={leaveType.PublicId}"))
            .ReadAsync<PagedResult<LeaveBalanceDto>>();
        return page.Items.Single();
    }
}
