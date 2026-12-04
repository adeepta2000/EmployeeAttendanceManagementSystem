using System.Text.Json.Serialization;
using Attendance.Api.Middleware;
using Attendance.Api.Services;
using Attendance.Api.Setup;
using Attendance.Application;
using Attendance.Application.Common.Interfaces;
using Attendance.Infrastructure;
using Attendance.Infrastructure.Jobs;
using Attendance.Infrastructure.Persistence;
using Hangfire;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

// The container image's HEALTHCHECK: probe the API running in this container, without building a host.
if (args.Contains(ContainerCommands.HealthProbe))
{
    return await ContainerCommands.ProbeHealthAsync(CancellationToken.None);
}

var builder = WebApplication.CreateBuilder(args);

// Levels come from the "Serilog" configuration section. Development gets readable console lines;
// everywhere else gets one JSON object per event for a log collector.
builder.Services.AddSerilog((services, logger) =>
{
    logger.ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext();

    if (builder.Environment.IsDevelopment())
    {
        logger.WriteTo.Console(
            outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {CorrelationId} {SourceContext}: {Message:lj}{NewLine}{Exception}");
    }
    else
    {
        logger.WriteTo.Console(new RenderedCompactJsonFormatter());
    }
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();
builder.Services.AddScoped<IRequestContext, HttpRequestContext>();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// Enums travel as their names ("Permanent", not 3). Numbers are refused, so a client can't send a
// value that isn't a defined member.
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)));
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Trust X-Forwarded-For only from loopback proxies (the default) plus the addresses listed in
// ForwardedHeaders:KnownProxies (the BFF's, when it runs on another host or container), so the client IP
// used for rate limiting and session metadata can't be spoofed.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
    {
        options.KnownProxies.Add(IPAddress.Parse(proxy));
    }
});

builder.Services.AddJwtAuthentication();
builder.Services.AddPermissionAuthorization();
builder.Services.AddAuthRateLimiting();
builder.Services.AddSwaggerWithJwt();

var app = builder.Build();

// Startup guard: apply pending migrations (unless Database:MigrateOnStartup is off) and seed reference data
// before serving any request. With --migrate-only that is all this process does (the compose "migrate" step).
await app.Services.InitializeDatabaseAsync(app.Lifetime.ApplicationStopping);
if (args.Contains(ContainerCommands.MigrateOnly))
{
    await app.DisposeAsync();
    return 0;
}

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<CorrelationIdMiddleware>();

// Container health probes hit /health every few seconds; keep them out of the request log.
app.UseSerilogRequestLogging(options => options.GetLevel = (context, _, exception) =>
    exception is not null || context.Response.StatusCode > 499 ? LogEventLevel.Error
    : context.Request.Path.StartsWithSegments("/health") ? LogEventLevel.Verbose
    : LogEventLevel.Information);
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.DocumentTitle = "Nordwin Attendance API");

    // The job dashboard, from this machine only (Hangfire's default filter). Not served outside Development yet.
    if (app.Configuration.GetSection(JobsOptions.SectionName).Get<JobsOptions>()?.Enabled ?? true)
    {
        app.UseHangfireDashboard("/hangfire");
    }
}
else
{
    // Development serves plain HTTP only (the "http" launch profile, which the BFF calls), so there is
    // no HTTPS port to redirect to.
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();

// Liveness runs no checks: it only shows the process is up. Readiness also checks the database.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(Attendance.Infrastructure.DependencyInjection.ReadinessTag),
}).AllowAnonymous();

await app.RunAsync();
return 0;
