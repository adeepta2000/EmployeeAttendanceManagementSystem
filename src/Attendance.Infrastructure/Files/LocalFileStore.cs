using Attendance.Application.Common.Files;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Attendance.Infrastructure.Files;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>
    /// Where uploaded documents are kept. A relative path is under the API's content root. Outside the web root
    /// and gitignored (App_Data): files are served only through an authorized, data-scoped endpoint.
    /// </summary>
    public string RootDirectory { get; set; } = "App_Data/uploads";

    internal bool IsValid => !string.IsNullOrWhiteSpace(RootDirectory);

    internal const string ValidationMessage = "Storage:RootDirectory must not be empty.";
}

/// <summary>
/// Stores files on the server's disk, as <c>{category}/{yyyy}/{MM}/{random}{extension}</c> under the root. The
/// name is generated, never taken from the upload, and a stored path is resolved only if it stays under the root.
/// </summary>
internal sealed class LocalFileStore(IOptions<StorageOptions> options, IHostEnvironment environment, TimeProvider timeProvider) : IFileStore
{
    private readonly string _root = Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.RootDirectory));

    public async Task<string> SaveAsync(string category, ReadOnlyMemory<byte> content, string extension, CancellationToken cancellationToken)
    {
        if (category.Length == 0 || !category.All(char.IsAsciiLetterLower))
        {
            throw new ArgumentException("The category is a fixed lower-case folder name.", nameof(category));
        }

        if (extension.Length is < 2 or > 6 || extension[0] != '.' || !extension[1..].All(char.IsAsciiLetterOrDigit))
        {
            throw new ArgumentException("The extension must be a dot and a few letters or digits.", nameof(extension));
        }

        var now = timeProvider.GetUtcNow();
        var relative = $"{category}/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        var fullPath = Resolve(relative)!;
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        // CreateNew: a generated name never overwrites anything.
        await using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        await stream.WriteAsync(content, cancellationToken);
        return relative;
    }

    public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken)
    {
        var fullPath = Resolve(path);
        Stream? stream = fullPath is not null && File.Exists(fullPath)
            ? new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string path, CancellationToken cancellationToken)
    {
        if (Resolve(path) is { } fullPath && File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }

        return Task.CompletedTask;
    }

    /// <summary>The full path of a stored file, or null if <paramref name="relative"/> would leave the root.</summary>
    private string? Resolve(string relative)
    {
        var fullPath = Path.GetFullPath(Path.Combine(_root, relative));
        return fullPath.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? fullPath : null;
    }
}
