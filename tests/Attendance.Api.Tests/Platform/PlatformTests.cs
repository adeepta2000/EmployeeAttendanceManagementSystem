using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Attendance.Api.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;

namespace Attendance.Api.Tests.Platform;

/// <summary>Health checks, correlation IDs, error responses and the API document.</summary>
[Collection(ApiCollection.Name)]
public sealed class PlatformTests(AttendanceApiFactory api)
{
    private const string CorrelationHeader = "X-Correlation-ID";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_are_public_and_healthy(string path)
    {
        using var client = api.CreateApiClient();

        var response = await client.GetAsync(path, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Be("Healthy");
    }

    [Theory]
    [InlineData("GET", "/health/live", HttpStatusCode.OK)]
    [InlineData("GET", "/api/employees", HttpStatusCode.Unauthorized)]
    [InlineData("POST", "/api/auth/refresh", HttpStatusCode.Unauthorized)]
    [InlineData("GET", "/api/no-such-route", HttpStatusCode.Unauthorized)]
    public async Task Every_response_carries_the_security_headers_including_errors(string method, string path, HttpStatusCode expected)
    {
        using var client = api.CreateApiClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "POST" ? JsonContent.Create(new { refreshToken = "unknown" }) : null,
        };

        var response = await client.SendAsync(request, Ct);

        response.StatusCode.Should().Be(expected);
        response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().Equal("DENY");
        response.Headers.GetValues("Referrer-Policy").Should().Equal("no-referrer");
        response.Headers.GetValues("Content-Security-Policy").Single().Should().StartWith("default-src 'none'").And.Contain("frame-ancestors 'none'");
    }

    [Fact]
    public async Task A_host_name_not_in_AllowedHosts_is_refused()
    {
        using var client = api.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Host = "attacker.example";

        (await client.SendAsync(request, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_supplied_correlation_id_is_echoed_and_included_in_problem_details()
    {
        using var client = api.CreateApiClient();
        client.DefaultRequestHeaders.Add(CorrelationHeader, "bff-req-42");

        var response = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = "unknown" }, Ct);

        response.Headers.GetValues(CorrelationHeader).Should().Equal("bff-req-42");
        var problem = await response.ReadProblemAsync(HttpStatusCode.Unauthorized);
        problem.Extensions["correlationId"]!.ToString().Should().Be("bff-req-42");
    }

    [Fact]
    public void The_OpenAPI_document_generates_and_lists_the_organization_and_scheduling_endpoints()
    {
        var document = api.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

        document.Paths.Keys.Should().Contain(
        [
            "/api/departments", "/api/departments/{publicId}", "/api/designations", "/api/work-locations",
            "/api/employees", "/api/employees/{publicId}", "/api/employees/{publicId}/deactivate", "/api/employees/import",
            "/api/shifts", "/api/weekly-off-patterns", "/api/holidays", "/api/rosters", "/api/rosters/{publicId}", "/api/rosters/bulk",
            "/api/employees/{publicId}/schedule", "/api/employees/{publicId}/calendar",
        ]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("has spaces; {braces} & 'quotes'")]
    public async Task A_missing_or_malformed_correlation_id_is_replaced(string? supplied)
    {
        using var client = api.CreateApiClient();
        if (supplied is not null)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(CorrelationHeader, supplied);
        }

        var response = await client.GetAsync("/health/live", Ct);

        var correlationId = response.Headers.GetValues(CorrelationHeader).Single();
        correlationId.Should().MatchRegex("^[0-9a-f]{32}$");
    }

    // A query cancelled because the client went away surfaces as a SqlException, which has no public
    // constructor; any DbException takes the same path.
    [Theory]
    [InlineData(true, 499)]
    [InlineData(false, 500)]
    public async Task A_database_error_is_a_client_closed_request_only_if_the_client_went_away(bool aborted, int expectedStatus)
    {
        using var scope = api.Services.CreateScope();
        var handler = scope.ServiceProvider.GetServices<IExceptionHandler>().Single();
        using var abort = new CancellationTokenSource();
        if (aborted)
        {
            await abort.CancelAsync();
        }

        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = abort.Token };

        var handled = await handler.TryHandleAsync(context, new CancelledCommandException(), Ct);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(expectedStatus);
    }

    private sealed class CancelledCommandException() : DbException("Operation cancelled by user.");
}
