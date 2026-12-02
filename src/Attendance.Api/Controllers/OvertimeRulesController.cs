using Attendance.Api.Contracts.Overtime;
using Attendance.Application.Common.Messaging;
using Attendance.Application.Overtime;
using Attendance.Application.Overtime.Rules;
using Attendance.Domain.Identity;
using Attendance.Domain.Scheduling;
using Attendance.Shared.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Attendance.Api.Controllers;

/// <summary>
/// OT rules (FR-5.1 to FR-5.5): per day type, for a department or the whole company, effective-dated. Any
/// signed-in user can read them; changing them needs <c>overtime.configure</c>. History is never rewritten: a rule
/// that OT records were calculated with keeps its terms; to change them from a date, add a new rule from that date.
/// </summary>
[Route("api/overtime-rules")]
public sealed class OvertimeRulesController : ApiControllerBase
{
    /// <summary>Lists rules: company defaults first, then by department, day type and newest start.</summary>
    /// <param name="departmentId">Only this department's rules.</param>
    /// <param name="companyDefault">True for only the company-wide defaults, false for only department rules.</param>
    /// <param name="effectiveOn">Only rules whose range covers this date.</param>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<OvertimeRuleDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] Guid? departmentId,
        [FromQuery] bool? companyDefault,
        [FromQuery] DayType? dayType,
        [FromQuery] bool? isActive,
        [FromQuery] DateOnly? effectiveOn,
        [FromServices] IQueryHandler<ListOvertimeRulesQuery, IReadOnlyList<OvertimeRuleDto>> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListOvertimeRulesQuery(departmentId, companyDefault, dayType, isActive, effectiveOn), cancellationToken));

    /// <summary>
    /// The rule processing uses for each day type on a date: the department's own, else the company-wide default
    /// (null when neither exists, and then there is no OT).
    /// </summary>
    /// <param name="departmentId">Omit to see only the company defaults.</param>
    /// <response code="400">An unknown department, or an invalid date.</response>
    [HttpGet("effective")]
    [ProducesResponseType<IReadOnlyList<EffectiveOvertimeRuleDto>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Effective(
        [FromQuery] Guid? departmentId,
        [FromQuery] DateOnly date,
        [FromServices] IQueryHandler<GetEffectiveOvertimeRulesQuery, Result<IReadOnlyList<EffectiveOvertimeRuleDto>>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetEffectiveOvertimeRulesQuery(departmentId, date), cancellationToken));

    [HttpGet("{publicId:guid}")]
    [ProducesResponseType<OvertimeRuleDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Get(
        Guid publicId,
        [FromServices] IQueryHandler<GetOvertimeRuleQuery, Result<OvertimeRuleDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new GetOvertimeRuleQuery(publicId), cancellationToken));

    /// <summary>
    /// Adds a rule. If an open-ended rule of the same department and day type started earlier, it is ended the
    /// day before this one starts, unless OT on or after that date was already calculated with it.
    /// </summary>
    /// <response code="400">Invalid fields, or an unknown or retired department.</response>
    /// <response code="409">Another active rule applies to the same department, day type and dates, or the rule it replaces was already used on or after its start.</response>
    [HttpPost]
    [Authorize(Policy = Permissions.Overtime.Configure)]
    [ProducesResponseType<OvertimeRuleDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Create(
        OvertimeRuleRequest request,
        [FromServices] ICommandHandler<CreateOvertimeRuleCommand, Result<OvertimeRuleDto>> handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.ToCreateCommand(), cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { publicId = result.Value.PublicId }, result.Value)
            : Problem(result.Error);
    }

    /// <summary>
    /// Replaces a rule. A rule no OT record uses yet may change in every way; one in use only in its name and end
    /// date, and its end can't move before the last date it was used on.
    /// </summary>
    /// <response code="409">The change would rewrite history, or overlap another active rule.</response>
    [HttpPut("{publicId:guid}")]
    [Authorize(Policy = Permissions.Overtime.Configure)]
    [ProducesResponseType<OvertimeRuleDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Update(
        Guid publicId,
        OvertimeRuleRequest request,
        [FromServices] ICommandHandler<UpdateOvertimeRuleCommand, Result<OvertimeRuleDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(request.ToUpdateCommand(publicId), cancellationToken));

    /// <summary>Retires a rule: dates processed afterwards no longer use it; records calculated with it keep it.</summary>
    [HttpPost("{publicId:guid}/deactivate")]
    [Authorize(Policy = Permissions.Overtime.Configure)]
    [ProducesResponseType<OvertimeRuleDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Deactivate(
        Guid publicId,
        [FromServices] ICommandHandler<SetOvertimeRuleActiveCommand, Result<OvertimeRuleDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new SetOvertimeRuleActiveCommand(publicId, IsActive: false), cancellationToken));

    /// <response code="409">Another active rule now applies to the same department, day type and dates.</response>
    [HttpPost("{publicId:guid}/activate")]
    [Authorize(Policy = Permissions.Overtime.Configure)]
    [ProducesResponseType<OvertimeRuleDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Activate(
        Guid publicId,
        [FromServices] ICommandHandler<SetOvertimeRuleActiveCommand, Result<OvertimeRuleDto>> handler,
        CancellationToken cancellationToken) =>
        ToActionResult(await handler.HandleAsync(new SetOvertimeRuleActiveCommand(publicId, IsActive: true), cancellationToken));
}
