// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FFmpegDotnetWrapper.Constants;
using FFmpegDotnetWrapper.Exceptions;

namespace FFmpegDotnetWrapper.Models;

/// <summary>
/// Output image format for extracted thumbnails.
/// </summary>
public enum ThumbnailFormat
{
    /// <summary>JPEG format — smaller file size, configurable quality.</summary>
    Jpeg,
    /// <summary>PNG format — lossless, larger file size.</summary>
    Png
}

/// <summary>
/// Configuration settings for extracting thumbnail images from a video file.
/// Supports extracting frames at specific timestamps or evenly distributed across the video.
/// </summary>
public class ThumbnailSettings
{
    private int _count = FFmpegConstants.ThumbnailDefaults.DefaultCount;
    private int _jpegQuality = FFmpegConstants.ThumbnailDefaults.DefaultJpegQuality;
    private List<TimeSpan> _times = [];
    private int? _width;
    private int? _height;

    /// <summary>
    /// Explicit list of timestamps at which to capture frames.
    /// When non-empty, takes precedence over <see cref="Count"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public List<TimeSpan> Times
    {
        get => _times;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _times = value;
        }
    }

    /// <summary>
    /// Number of thumbnails to extract when <see cref="Times"/> is empty.
    /// The frames are distributed evenly across the video duration.
    /// Must be between <see cref="FFmpegConstants.ThumbnailDefaults.MinCount"/> and <see cref="FFmpegConstants.ThumbnailDefaults.MaxCount"/>.
    /// </summary>
    public int Count
    {
        get => _count;
        set
        {
            if (value < FFmpegConstants.ThumbnailDefaults.MinCount || value > FFmpegConstants.ThumbnailDefaults.MaxCount)
                throw new InvalidOperationConfigurationException(
                    $"Count must be between {FFmpegConstants.ThumbnailDefaults.MinCount} and {FFmpegConstants.ThumbnailDefaults.MaxCount}");
            _count = value;
        }
    }

    /// <summary>
    /// Output image format. Defaults to <see cref="ThumbnailFormat.Jpeg"/>.
    /// </summary>
    public ThumbnailFormat Format { get; set; } = ThumbnailFormat.Jpeg;

    /// <summary>
    /// Output width in pixels. Set to <c>-1</c> to derive from <see cref="Height"/> while
    /// preserving the aspect ratio. Leave <c>null</c> to use the source width.
    /// </summary>
    /// <exception cref="InvalidOperationConfigurationException">The value is zero or a negative number other than <c>-1</c>.</exception>
    public int? Width
    {
        get => _width;
        set
        {
            ValidateDimension(value, nameof(Width));
            _width = value;
        }
    }

    /// <summary>
    /// Output height in pixels. Set to <c>-1</c> to derive from <see cref="Width"/> while
    /// preserving the aspect ratio. Leave <c>null</c> to use the source height.
    /// </summary>
    /// <exception cref="InvalidOperationConfigurationException">The value is zero or a negative number other than <c>-1</c>.</exception>
    public int? Height
    {
        get => _height;
        set
        {
            ValidateDimension(value, nameof(Height));
            _height = value;
        }
    }

    /// <summary>
    /// JPEG quality factor (1 = best quality / largest file, 31 = worst quality / smallest file).
    /// Defaults to <c>2</c> (near-lossless). Only applies when <see cref="Format"/> is
    /// <see cref="ThumbnailFormat.Jpeg"/>.
    /// </summary>
    public int? JpegQuality
    {
        get => _jpegQuality;
        set
        {
            if (value.HasValue && (value < FFmpegConstants.ThumbnailDefaults.MinJpegQuality || value > FFmpegConstants.ThumbnailDefaults.MaxJpegQuality))
                throw new InvalidOperationConfigurationException(
                    $"JpegQuality must be between {FFmpegConstants.ThumbnailDefaults.MinJpegQuality} and {FFmpegConstants.ThumbnailDefaults.MaxJpegQuality}");
            _jpegQuality = value ?? FFmpegConstants.ThumbnailDefaults.DefaultJpegQuality;
        }
    }

    public override string ToString() => $"ThumbnailSettings {{ Times = [{string.Join(", ", Times)}], Format = {Format}, Width = {Width}, Height = {Height} }}";

    /// <summary>
    /// Validates the settings against the source video before an operation is executed.
    /// </summary>
    /// <param name="inputMedia">The video file that thumbnails will be extracted from.</param>
    /// <exception cref="ArgumentNullException"><paramref name="inputMedia"/> is <see langword="null"/>.</exception>
    public void Validate(MediaFile inputMedia)
    {
        ArgumentNullException.ThrowIfNull(inputMedia);

        if (Times.Count == 0 && _count < FFmpegConstants.ThumbnailDefaults.MinCount)
            throw new InvalidOperationConfigurationException("Count must be at least 1 when no explicit timestamps are provided");

        if (inputMedia.Duration.HasValue)
        {
            foreach (var t in Times)
            {
                if (t < TimeSpan.Zero)
                    throw new InvalidOperationConfigurationException($"Timestamp {t} cannot be negative");

                if (t > inputMedia.Duration.Value)
                    throw new InvalidOperationConfigurationException(
                        $"Timestamp {t} exceeds video duration {inputMedia.Duration.Value}");
            }
        }

        if (Width.HasValue && Width.Value != FFmpegConstants.ThumbnailDefaults.AutoDimension && Width.Value < 1)
            throw new InvalidOperationConfigurationException($"Width must be greater than 0 (or {FFmpegConstants.ThumbnailDefaults.AutoDimension} for auto)");

        if (Height.HasValue && Height.Value != FFmpegConstants.ThumbnailDefaults.AutoDimension && Height.Value < 1)
            throw new InvalidOperationConfigurationException($"Height must be greater than 0 (or {FFmpegConstants.ThumbnailDefaults.AutoDimension} for auto)");
    }

    private static void ValidateDimension(int? value, string propertyName)
    {
        if (value.HasValue && value != FFmpegConstants.ThumbnailDefaults.AutoDimension && value < 1)
            throw new InvalidOperationConfigurationException(
                $"{propertyName} must be greater than 0 (or {FFmpegConstants.ThumbnailDefaults.AutoDimension} for auto)");
    }

    /// <summary>
    /// Creates a deep copy of the current settings.
    /// </summary>
    public ThumbnailSettings Clone() =>
        new()
        {
            Times = new List<TimeSpan>(Times),
            _count = _count,
            Format = Format,
            Width = Width,
            Height = Height,
            _jpegQuality = _jpegQuality
        };
}
