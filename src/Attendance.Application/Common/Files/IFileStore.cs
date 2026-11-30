namespace Attendance.Application.Common.Files;

/// <summary>
/// Stores uploaded documents, such as a leave application's medical certificate, outside the web root under
/// generated names (spec §2.6). The caller checks the file (extension, MIME type, size, magic bytes) first.
/// </summary>
public interface IFileStore
{
    /// <summary>Stores the bytes under a new generated name and returns the path to keep (relative to the store).</summary>
    /// <param name="category">A fixed folder name chosen by the code, e.g. <c>leave</c>; never user input.</param>
    /// <param name="extension">The checked extension including the dot, e.g. <c>.pdf</c>.</param>
    Task<string> SaveAsync(string category, ReadOnlyMemory<byte> content, string extension, CancellationToken cancellationToken);

    /// <summary>Opens a stored file for reading, or returns null if it isn't there.</summary>
    Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>Removes a file stored by a request that then failed, so nothing points at it. Missing files are ignored.</summary>
    Task DeleteAsync(string path, CancellationToken cancellationToken);
}
