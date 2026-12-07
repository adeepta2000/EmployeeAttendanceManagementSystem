using System.Net;
using System.Text.RegularExpressions;
using Attendance.Api.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Attendance.Api.Tests.Security;

/// <summary>
/// Security regression (audit test plan ST-01): every mapped endpoint that doesn't allow anonymous callers answers
/// 401 to a request without a token, whatever its method or route values. <c>EndpointAuthorizationTests</c> checks
/// the attributes; this calls the running pipeline, so a mis-ordered middleware or a route that escapes the
/// fallback policy fails here too.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed partial class AnonymousAccessSweepTests(AttendanceApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_endpoint_that_needs_a_user_answers_401_without_a_token()
    {
        using var client = api.CreateApiClient();
        var endpoints = api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .ToList();

        var calls = endpoints
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(method => (Method: method, Path: Concrete(e.RoutePattern.RawText ?? string.Empty))))
            .Distinct()
            .ToList();

        var answeredOtherwise = new List<string>();
        foreach (var (method, path) in calls)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            using var response = await client.SendAsync(request, Ct);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
            {
                answeredOtherwise.Add($"{method} {path} -> {(int)response.StatusCode}");
            }
        }

        calls.Should().HaveCountGreaterThan(150, "the sweep found the API's routes");
        answeredOtherwise.Should().BeEmpty("an anonymous request must never reach a handler");
    }

    /// <summary>A request path for a route template: plausible values for every route parameter.</summary>
    private static string Concrete(string template) =>
        "/" + RouteParameter().Replace(template.TrimStart('/'), m => m.Groups["name"].Value switch
        {
            "year" => "2025",
            "month" => "1",
            _ => Guid.NewGuid().ToString(),
        });

    [GeneratedRegex(@"\{\*?(?<name>\w+)(:[^}]*)?\??\}")]
    private static partial Regex RouteParameter();
}
