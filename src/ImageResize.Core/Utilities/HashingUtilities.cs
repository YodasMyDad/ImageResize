using System.IO.Hashing;
using System.Text;

namespace ImageResize.Core.Utilities;

/// <summary>
/// Shared XxHash128 hashing helpers for cache keys and HTTP ETags.
/// Non-cryptographic; do not use for security-sensitive digests.
/// </summary>
public static class HashingUtilities
{
    /// <summary>Computes a lowercase hex XxHash128 of the UTF-8 bytes of <paramref name="input"/>.</summary>
    public static string HashStringToHex(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var bytes = Encoding.UTF8.GetBytes(input);
        var hash = XxHash128.Hash(bytes);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Computes a lowercase hex XxHash128 of a stream read to completion.</summary>
    public static async Task<string> HashStreamToHexAsync(Stream stream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var hasher = new XxHash128();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            hasher.Append(buffer.AsSpan(0, read));
        }

        return Convert.ToHexStringLower(hasher.GetCurrentHash());
    }

    /// <summary>
    /// Computes a quoted ETag derived from file path, byte length, and last-write timestamp.
    /// </summary>
    public static string ComputeFileETag(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var fi = new FileInfo(filePath);
        var key = $"{filePath}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
        return $"\"{HashStringToHex(key)}\"";
    }
}
