namespace ImageResize.Core.Utilities;

/// <summary>
/// Hardened path resolution utilities preventing directory traversal, prefix-collision bypasses,
/// rooted-path escapes, and symlink escapes.
/// </summary>
public static class PathSecurity
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>
    /// Resolves <paramref name="relativePath"/> inside <paramref name="rootDirectory"/> and throws
    /// <see cref="UnauthorizedAccessException"/> if the resolved target escapes <paramref name="rootDirectory"/>.
    /// </summary>
    public static string ResolveSafePath(
        string rootDirectory,
        string relativePath,
        bool checkSymlinkEscape = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        if (relativePath.Contains('\0', StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Path contains invalid null characters.");

        // Normalize slashes and reject rooted / UNC / drive-relative inputs.
        var sanitized = relativePath.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(sanitized) || Path.IsPathRooted(sanitized))
            throw new UnauthorizedAccessException("Rooted or empty paths are not permitted.");

        // Reject Windows drive prefixes (e.g. "C:foo" or "C:/foo") even on non-Windows callers.
        if (sanitized.Length >= 2 && sanitized[1] == ':')
            throw new UnauthorizedAccessException("Drive-qualified paths are not permitted.");

        var rootFull = Path.GetFullPath(rootDirectory);
        var rootWithSep = EnsureTrailingSeparator(rootFull);

        var combinedFull = Path.GetFullPath(Path.Combine(rootFull, sanitized));
        if (!combinedFull.StartsWith(rootWithSep, PathComparison))
            throw new UnauthorizedAccessException("Path traversal attempt detected.");

        var relCheck = Path.GetRelativePath(rootFull, combinedFull);
        if (relCheck == ".." ||
            relCheck.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            relCheck.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relCheck))
        {
            throw new UnauthorizedAccessException("Path traversal attempt detected.");
        }

        if (checkSymlinkEscape && File.Exists(combinedFull))
        {
            var fi = new FileInfo(combinedFull);
            var target = fi.ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null)
            {
                var targetFull = Path.GetFullPath(target.FullName);
                if (!targetFull.StartsWith(rootWithSep, PathComparison))
                    throw new UnauthorizedAccessException("Symlink target escapes configured WebRoot.");
            }
        }

        return combinedFull;
    }

    private static string EnsureTrailingSeparator(string path)
    {
        if (path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar))
            return path;

        return path + Path.DirectorySeparatorChar;
    }
}
