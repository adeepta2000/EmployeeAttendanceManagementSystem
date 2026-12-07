using Attendance.Application.Common.Messaging;
using Attendance.Shared.Results;
using FluentValidation;

namespace Attendance.Application.Identity.Logout;

/// <summary>
/// Ends the session the refresh token belongs to by revoking its whole family. Its access tokens stop
/// working at once: the API checks the token's session on every request (security audit SA-04).
/// </summary>
public sealed record LogoutCommand(string RefreshToken) : ICommand<Result>
{
    // Keeps the token out of logs and exception messages.
    public override string ToString() => nameof(LogoutCommand);
}

internal sealed class LogoutCommandValidator : AbstractValidator<LogoutCommand>
{
    public LogoutCommandValidator()
    {
        RuleFor(c => c.RefreshToken).NotEmpty().MaximumLength(AuthInputLimits.RefreshTokenMaxLength);
    }
}
