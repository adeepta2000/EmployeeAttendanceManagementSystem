namespace Attendance.Domain.Leave;

/// <summary>
/// The checks a leave application must pass on submit that depend only on its leave type and dates
/// (FR-6.1, FR-6.4): half days allowed and on a working day, at least one working day, the size of one
/// application, notice and the attachment. Balance, overlap and locked periods need the database and are
/// checked by the submit handler. Pure, so the submit preview lists every problem the submit would find.
/// </summary>
public static class LeavePolicy
{
    public static class Codes
    {
        public const string HalfDayNotAllowed = "leave.half_day_not_allowed";
        public const string HalfDayOnDayOff = "leave.half_day_on_day_off";
        public const string NoWorkingDays = "leave.no_working_days";
        public const string BelowMinimum = "leave.below_minimum";
        public const string AboveMaximum = "leave.above_maximum";
        public const string NoticeRequired = "leave.notice_required";
        public const string AttachmentRequired = "leave.attachment_required";
    }

    /// <param name="today">The Asia/Dhaka date of submission, from the server clock.</param>
    /// <param name="hasAttachment">Whether a document is attached; null to skip the check (a preview, before choosing a file).</param>
    public static IReadOnlyList<LeaveProblem> FindProblems(
        LeaveType leaveType,
        LeaveDayCount count,
        bool isHalfDayStart,
        bool isHalfDayEnd,
        DateOnly today,
        bool? hasAttachment)
    {
        var problems = new List<LeaveProblem>();

        if ((isHalfDayStart || isHalfDayEnd) && !leaveType.AllowHalfDay)
        {
            problems.Add(new(Codes.HalfDayNotAllowed, $"{leaveType.Name} is taken in whole days only."));
        }
        else if ((isHalfDayStart && count.FirstDayExcluded) || (isHalfDayEnd && count.LastDayExcluded))
        {
            problems.Add(new(
                Codes.HalfDayOnDayOff,
                "A half day must be on a working day, and that day is a weekly off or holiday. Untick the half day or move the date."));
        }

        var total = count.TotalDays;
        if (total == 0)
        {
            problems.Add(new(
                Codes.NoWorkingDays,
                "Every day in that range is a weekly off or holiday, so there is nothing to apply for."));
        }
        else
        {
            if (leaveType.MinDaysPerApplication is { } min && total < min)
            {
                problems.Add(new(Codes.BelowMinimum, $"{leaveType.Name} is taken {min:0.##} days or more at a time; this is {total:0.##}."));
            }

            if (leaveType.MaxDaysPerApplication is { } max && total > max)
            {
                problems.Add(new(Codes.AboveMaximum, $"{leaveType.Name} is taken {max:0.##} days or fewer at a time; this is {total:0.##}."));
            }
        }

        if (leaveType.NoticeDays > 0 && count.FromDate.DayNumber - today.DayNumber < leaveType.NoticeDays)
        {
            var earliest = today.AddDays(leaveType.NoticeDays);
            problems.Add(new(
                Codes.NoticeRequired,
                $"{leaveType.Name} needs {leaveType.NoticeDays} days' notice, so the earliest first day is {earliest:d MMM yyyy}."));
        }

        if (hasAttachment == false && total > 0 && leaveType.IsAttachmentRequiredFor(total))
        {
            problems.Add(new(
                Codes.AttachmentRequired,
                leaveType.AttachmentRequiredAfterDays is { } after
                    ? $"{leaveType.Name} over {after} days needs a supporting document. Attach one."
                    : $"{leaveType.Name} needs a supporting document. Attach one."));
        }

        return problems;
    }
}

/// <summary>A reason an application can't be submitted as it is.</summary>
/// <param name="Code">Stable, for the client to branch on: one of <see cref="LeavePolicy.Codes"/> or a submit-time code.</param>
/// <param name="Message">A sentence saying what is wrong and what to do.</param>
public sealed record LeaveProblem(string Code, string Message);
