namespace ImageResize.Core.Models;

/// <summary>
/// Exception thrown when the configured codec cannot decode or encode the requested image format.
/// </summary>
public sealed class UnsupportedImageFormatException : NotSupportedException
{
    /// <summary>Creates a new <see cref="UnsupportedImageFormatException"/>.</summary>
    public UnsupportedImageFormatException(string message) : base(message) { }

    /// <summary>Creates a new <see cref="UnsupportedImageFormatException"/> with an inner exception.</summary>
    public UnsupportedImageFormatException(string message, Exception innerException)
        : base(message, innerException) { }
}

/// <summary>
/// Exception thrown when a source image exceeds configured byte or pixel safety limits.
/// </summary>
public sealed class ImageTooLargeException : InvalidOperationException
{
    /// <summary>Creates a new <see cref="ImageTooLargeException"/>.</summary>
    public ImageTooLargeException(string message) : base(message) { }
}
