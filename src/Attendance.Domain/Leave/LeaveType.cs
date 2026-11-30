using Attendance.Domain.Common;

namespace Attendance.Domain.Leave;

/// <summary>
/// A kind of leave and its policy (FR-6.1): entitlement, paid or not, carry-forward, attachment, the size of
/// one application, notice, half days and whether HR approves after the manager (FR-6.5). Master data:
/// retired with <see cref="IsActive"/> = false, never deleted, so past applications keep pointing at it.
/// </summary>
/// <remarks>
/// A policy change applies to applications submitted afterwards; applications already submitted keep the
/// days and approval path they were submitted with.
/// </remarks>
public sealed class LeaveType : BaseEntity, IMasterData
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;

    /// <summary>The largest day count a DECIMAL(5,2) day column holds.</summary>
    public const decimal MaxDays = 999.99m;

    public const int MaxNoticeDays = 365;

    public Guid PublicId { get; private set; } = Guid.NewGuid();

    public required string Code { get; set; }

    public required string Name { get; set; }

    /// <summary>Days granted per year; the opening balance when a year's balances are set up.</summary>
    public decimal AnnualEntitlementDays { get; set; }

    /// <summary>
    /// Paid leave needs a sufficient balance on submit (FR-6.4). Unpaid leave is still recorded against a
    /// balance, so the ledger shows it, but may take it below zero.
    /// </summary>
    public bool IsPaid { get; set; } = true;

    public bool AllowCarryForward { get; set; }

    /// <summary>The most unused days carried into the next year; 0 unless <see cref="AllowCarryForward"/>.</summary>
    public decimal MaxCarryForwardDays { get; set; }

    /// <summary>A supporting document, e.g. a medical certificate, is needed (see <see cref="AttachmentRequiredAfterDays"/>).</summary>
    public bool RequiresAttachment { get; set; }

    /// <summary>
    /// With <see cref="RequiresAttachment"/>: an application of more than this many days needs the attachment;
    /// null means every application does.
    /// </summary>
    public int? AttachmentRequiredAfterDays { get; set; }

    /// <summary>The fewest days one application may count; null for no minimum.</summary>
    public decimal? MinDaysPerApplication { get; set; }

    /// <summary>The most days one application may count; null for no maximum.</summary>
    public decimal? MaxDaysPerApplication { get; set; }

    /// <summary>
    /// Calendar days between applying and the first day of leave. 0 allows applying on the day, or after
    /// it (sick leave taken before it could be applied for).
    /// </summary>
    public int NoticeDays { get; set; }

    /// <summary>Whether the first and last days may be half days (FR-6.3).</summary>
    public bool AllowHalfDay { get; set; } = true;

    /// <summary>After the reporting manager approves, HR approves too (FR-6.5).</summary>
    public bool RequiresHrApproval { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Whether an application counting <paramref name="totalDays"/> days must carry an attachment.</summary>
    public bool IsAttachmentRequiredFor(decimal totalDays) =>
        RequiresAttachment && (AttachmentRequiredAfterDays is not { } after || totalDays > after);
}
