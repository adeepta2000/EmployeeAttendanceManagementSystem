namespace Attendance.Api.Setup;

/// <summary>
/// Command-line modes for running the API image as something other than the web server (spec §2.8):
/// <list type="bullet">
/// <item><c>--migrate-only</c>: apply pending migrations and run the seeders, then exit. docker-compose runs
/// it as the one-shot <c>migrate</c> service before the API starts.</item>
/// <item><c>--health-probe</c>: ask the running API in this container for <c>/health/ready</c> and exit 0
/// when it answers 2xx. The image's HEALTHCHECK uses it, because the runtime image has no curl.</item>
/// </list>
/// </summary>
internal static class ContainerCommands
{
    public const string MigrateOnly = "--migrate-only";
    public const string HealthProbe = "--health-probe";

    /// <summary>Exit code 0 when the API in this container is ready, 1 otherwise.</summary>
    public static async Task<int> ProbeHealthAsync(CancellationToken cancellationToken)
    {
        // The port the API listens on (ASPNETCORE_HTTP_PORTS, "8080" in the .NET images); the first one if several.
        var ports = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS");
        var port = ports?.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? "8080";

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var response = await client.GetAsync(new Uri($"http://127.0.0.1:{port}/health/ready"), cancellationToken);
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            return 1;
        }
        catch (TaskCanceledException)
        {
            return 1;
        }
    }
}
