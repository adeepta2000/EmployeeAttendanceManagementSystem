using Attendance.Application.Common.Exceptions;
using Attendance.Application.Common.Interfaces;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Identity.Abstractions;
using Attendance.Shared.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Attendance.Application.Identity.Login;

internal sealed class LoginCommandHandler(
    IUserRepository users,
    IPasswordHasher passwordHasher,
    AuthSessionService sessions,
    IUnitOfWork unitOfWork,
    IOptions<AuthOptions> options,
    TimeProvider timeProvider,
    ILogger<LoginCommandHandler> logger)
    : ICommandHandler<LoginCommand, Result<AuthTokens>>
{
    private const int MaxSaveAttempts = 3;

    public async Task<Result<AuthTokens>> HandleAsync(LoginCommand command, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await SignInAsync(command, cancellationToken);
            }
            catch (ConcurrencyConflictException)
            {
                // A concurrent sign-in to the same account changed its failure count between our read and a
                // successful sign-in's save (FailedLoginCount is a concurrency token). Start over from the database.
                // Failures are counted atomically and never conflict (security audit SA-10). If the conflicts don't
                // stop, answer with the same generic 401 as every other refusal, never a distinguishable 409.
                unitOfWork.DiscardChanges();
                if (attempt >= MaxSaveAttempts)
                {
                    logger.LogWarning("Sign-in from {ClientIp} rejected: the account kept changing concurrently", command.ClientIp);
                    return AuthErrors.InvalidCredentials;
                }
            }
        }
    }

    private async Task<Result<AuthTokens>> SignInAsync(LoginCommand command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var user = await users.FindByEmailAsync(command.Email, cancellationToken);

        // Every rejection below costs one password-hash check and returns the same error, so neither
        // the response nor its timing reveals whether the account exists, is inactive or is locked.
        if (user is null || !user.IsActive)
        {
            passwordHasher.SimulateVerify(command.Password);
            logger.LogWarning("Sign-in from {ClientIp} rejected: unknown or inactive account", command.ClientIp);
            return AuthErrors.InvalidCredentials;
        }

        if (user.IsLockedOut(now))
        {
            passwordHasher.SimulateVerify(command.Password);
            logger.LogWarning(
                "Sign-in for user {UserId} from {ClientIp} rejected: locked out until {LockoutEndUtc:o}",
                user.PublicId, command.ClientIp, user.LockoutEndUtc);
            return AuthErrors.InvalidCredentials;
        }

        var check = passwordHasher.Verify(user.PasswordHash, command.Password);
        if (check == PasswordCheck.Failed)
        {
            var policy = options.Value;
            var failure = await users.RegisterFailedLoginAsync(
                user, now, policy.MaxFailedLoginAttempts, policy.LockoutDuration, cancellationToken);

            if (failure.LockedOut)
            {
                logger.LogWarning(
                    "User {UserId} locked out until {LockoutEndUtc:o} after {FailedLoginCount} failed sign-ins, the last from {ClientIp}",
                    user.PublicId, failure.LockoutEndUtc, failure.FailedLoginCount, command.ClientIp);
            }
            else
            {
                logger.LogWarning(
                    "Sign-in for user {UserId} from {ClientIp} rejected: wrong password ({FailedLoginCount} of {MaxFailedLoginAttempts})",
                    user.PublicId, command.ClientIp, failure.FailedLoginCount, policy.MaxFailedLoginAttempts);
            }

            return AuthErrors.InvalidCredentials;
        }

        if (check == PasswordCheck.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.Hash(command.Password);
        }

        user.RegisterSuccessfulLogin(now);
        var session = await sessions.IssueAsync(
            user, familyId: Guid.NewGuid(), command.ClientIp, command.UserAgent, now, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        logger.LogInformation("User {UserId} signed in from {ClientIp}", user.PublicId, command.ClientIp);
        return Result<AuthTokens>.Success(session.Tokens);
    }
}
