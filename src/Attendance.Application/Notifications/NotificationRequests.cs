using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Domain.Notifications;
using Attendance.Shared.Paging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Notifications;

public interface INotificationRepository
{
    void Add(Notification notification);

    /// <summary>The user's notifications, newest first. Not tracked.</summary>
    Task<PagedResult<Notification>> ListForUserAsync(long userId, bool unreadOnly, int page, int pageSize, CancellationToken cancellationToken);

    Task<int> CountUnreadAsync(long userId, CancellationToken cancellationToken);

    /// <summary>The user's own notification; null for anyone else's. Tracked.</summary>
    Task<Notification?> FindForUserAsync(Guid publicId, long userId, CancellationToken cancellationToken);

    /// <summary>Marks every unread notification of the user read, in one statement; returns how many.</summary>
    Task<int> MarkAllReadAsync(long userId, DateTime nowUtc, CancellationToken cancellationToken);
}

public sealed record NotificationDto(
    Guid Id, NotificationType Type, string Title, string Body, string? LinkUrl, bool IsRead, DateTime CreatedAtUtc);

public sealed record NotificationListDto(PagedResult<NotificationDto> Notifications, int UnreadCount);

/// <summary>The caller's notifications (FR-11.1), newest first, with how many are unread.</summary>
public sealed record ListMyNotificationsQuery(bool UnreadOnly = false, int Page = 1, int PageSize = 20) : IQuery<NotificationListDto>
{
    public const int MaxPageSize = 100;
}

public sealed record MarkNotificationReadCommand(Guid PublicId) : ICommand<Result<NotificationDto>>;

/// <summary>How many of the caller's notifications are unread: the bell's badge, polled often, so a count only.</summary>
public sealed record CountMyUnreadNotificationsQuery : IQuery<UnreadNotificationCountDto>;

public sealed record UnreadNotificationCountDto(int UnreadCount);

/// <summary>Marks all the caller's notifications read.</summary>
public sealed record MarkAllNotificationsReadCommand : ICommand<UnreadNotificationCountDto>;

public static class NotificationErrors
{
    /// <summary>Also returned for someone else's notification.</summary>
    public static readonly Error NotFound = new("notification.not_found", "The notification was not found.", ErrorType.NotFound);
}

internal sealed class ListMyNotificationsQueryValidator : AbstractValidator<ListMyNotificationsQuery>
{
    public ListMyNotificationsQueryValidator()
    {
        RuleFor(q => q.Page).InclusiveBetween(1, 10_000);
        RuleFor(q => q.PageSize).InclusiveBetween(1, ListMyNotificationsQuery.MaxPageSize);
    }
}

internal sealed class MarkNotificationReadCommandValidator : AbstractValidator<MarkNotificationReadCommand>
{
    public MarkNotificationReadCommandValidator()
    {
        RuleFor(c => c.PublicId).NotEmpty();
    }
}

internal sealed class MarkAllNotificationsReadCommandValidator : AbstractValidator<MarkAllNotificationsReadCommand>;

internal sealed class CountMyUnreadNotificationsQueryHandler(INotificationRepository notifications, IUserContextService userContext)
    : IQueryHandler<CountMyUnreadNotificationsQuery, UnreadNotificationCountDto>
{
    public async Task<UnreadNotificationCountDto> HandleAsync(CountMyUnreadNotificationsQuery query, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        return new UnreadNotificationCountDto(await notifications.CountUnreadAsync(current.UserId, cancellationToken));
    }
}

internal sealed class MarkAllNotificationsReadCommandHandler(
    INotificationRepository notifications, IUserContextService userContext, TimeProvider timeProvider)
    : ICommandHandler<MarkAllNotificationsReadCommand, UnreadNotificationCountDto>
{
    public async Task<UnreadNotificationCountDto> HandleAsync(MarkAllNotificationsReadCommand command, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        await notifications.MarkAllReadAsync(current.UserId, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        return new UnreadNotificationCountDto(0);
    }
}

internal sealed class ListMyNotificationsQueryHandler(INotificationRepository notifications, IUserContextService userContext)
    : IQueryHandler<ListMyNotificationsQuery, NotificationListDto>
{
    public async Task<NotificationListDto> HandleAsync(ListMyNotificationsQuery query, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        var page = await notifications.ListForUserAsync(current.UserId, query.UnreadOnly, query.Page, query.PageSize, cancellationToken);
        var unread = await notifications.CountUnreadAsync(current.UserId, cancellationToken);
        return new NotificationListDto(page.Map(ToDto), unread);
    }

    internal static NotificationDto ToDto(Notification n) => new(n.PublicId, n.Type, n.Title, n.Body, n.LinkUrl, n.IsRead, n.CreatedAtUtc);
}

internal sealed class MarkNotificationReadCommandHandler(
    INotificationRepository notifications, IUserContextService userContext, IUnitOfWork unitOfWork, TimeProvider timeProvider)
    : ICommandHandler<MarkNotificationReadCommand, Result<NotificationDto>>
{
    public async Task<Result<NotificationDto>> HandleAsync(MarkNotificationReadCommand command, CancellationToken cancellationToken)
    {
        var current = await userContext.GetCurrentAsync(cancellationToken);
        var notification = await notifications.FindForUserAsync(command.PublicId, current.UserId, cancellationToken);
        if (notification is null)
        {
            return NotificationErrors.NotFound;
        }

        if (notification.MarkRead(timeProvider.GetUtcNow().UtcDateTime))
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ListMyNotificationsQueryHandler.ToDto(notification);
    }
}
