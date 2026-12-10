// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.IO;
using FFmpegDotnetWrapper.Utilities;

namespace FFmpegDotnetWrapper.Api.Controllers;

/// <summary>
/// Confines client-supplied file paths to a media root directory for the REST controller.
/// Failures never expose the rejected or resolved path, so callers can return a generic message.
/// </summary>
/// <remarks>
/// Paths are resolved with <see cref="System.IO.Path.GetFullPath(string)"/>, so relative paths are resolved
/// against the process working directory. Symbolic links are not resolved: a link inside the root can still
/// point outside it.
/// </remarks>
internal static class MediaPathGuard
{
    /// <summary>
    /// Resolves a client-supplied path and checks that it stays inside <paramref name="mediaRoot"/>. The file does not need to exist.
    /// </summary>
    /// <param name="path">The client-supplied path. Null, empty, or whitespace values are rejected.</param>
    /// <param name="mediaRoot">The directory that the resolved path must be inside.</param>
    /// <param name="resolvedPath">The absolute path when the method returns <see langword="true"/>; otherwise an empty string.</param>
    /// <returns><see langword="true"/> when the path resolves inside <paramref name="mediaRoot"/>; otherwise <see langword="false"/>.</returns>
    public static bool TryResolve(string? path, string mediaRoot, out string resolvedPath)
    {
        resolvedPath = string.Empty;

        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            resolvedPath = PathValidation.ValidatePathWithinBaseDirectory(path, mediaRoot, nameof(path));
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            resolvedPath = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// Resolves a client-supplied path inside <paramref name="mediaRoot"/> and checks that it names an existing file.
    /// </summary>
    /// <param name="path">The client-supplied path. Null, empty, or whitespace values are rejected.</param>
    /// <param name="mediaRoot">The directory that the resolved path must be inside.</param>
    /// <param name="resolvedPath">The absolute path when the method returns <see langword="true"/>; otherwise an empty string.</param>
    /// <returns>
    /// <see langword="true"/> when the path resolves inside <paramref name="mediaRoot"/> and an existing file is found there;
    /// otherwise <see langword="false"/>. Outside-root and missing paths return the same result, so callers cannot
    /// use this check to find out whether files outside the root exist.
    /// </returns>
    public static bool TryResolveExistingFile(string? path, string mediaRoot, out string resolvedPath)
    {
        if (TryResolve(path, mediaRoot, out resolvedPath) && File.Exists(resolvedPath))
            return true;

        resolvedPath = string.Empty;
        return false;
    }
}
