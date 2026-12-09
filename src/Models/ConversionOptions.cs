// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FFmpegDotnetWrapper.Constants;

namespace FFmpegDotnetWrapper.Models;

/// <summary>
/// Options describing a single file conversion (input, output, encoding, and optional time range).
/// Call <see cref="Validate"/> before running the conversion.
/// </summary>
public class ConversionOptions
{
    /// <summary>
    /// Lowest accepted Constant Rate Factor (lossless for x264/x265).
    /// </summary>
    public const int MinCrf = 0;

    /// <summary>
    /// Highest accepted Constant Rate Factor (x264/x265 scale).
    /// </summary>
    public const int MaxCrf = 51;

    // Codec names accepted per output container, keyed by extension. Containers not listed here
    // (for example .avi or .mov) are not checked against codecs.
    private static readonly Dictionary<string, ContainerRules> KnownContainers = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = new(
            Names("h264", "libx264", "hevc", "libx265", "av1", "libaom-av1"),
            Names("aac", "libmp3lame", "ac3")),
        [".mkv"] = new(
            Names("h264", "libx264", "hevc", "libx265", "vp8", "libvpx", "vp9", "libvpx-vp9", "av1", "libaom-av1", "mpeg2video"),
            Names("aac", "libmp3lame", "ac3", "libopus", "libvorbis", "flac", "pcm_s16le")),
        [".webm"] = new(
            Names("vp8", "libvpx", "vp9", "libvpx-vp9", "av1", "libaom-av1"),
            Names("libopus", "libvorbis")),
    };

    /// <summary>
    /// Path to the existing input media file. Required.
    /// </summary>
    public string? InputPath { get; set; }

    /// <summary>
    /// Path of the output file. Required; its directory must exist or be creatable. The extension selects
    /// the container, which constrains <see cref="VideoCodec"/> and <see cref="AudioCodec"/>.
    /// </summary>
    public string? OutputPath { get; set; }

    /// <summary>
    /// Target video bitrate in kbps. Mutually exclusive with <see cref="Crf"/>.
    /// Must be between <see cref="FFmpegConstants.MinBitrate"/> and <see cref="FFmpegConstants.MaxBitrate"/>.
    /// </summary>
    public int? VideoBitrateKbps { get; set; }

    /// <summary>
    /// Constant Rate Factor for quality-based encoding. Mutually exclusive with <see cref="VideoBitrateKbps"/>.
    /// Must be between <see cref="MinCrf"/> and <see cref="MaxCrf"/>.
    /// </summary>
    public int? Crf { get; set; }

    /// <summary>
    /// Output width in pixels. Must be positive and even when set.
    /// </summary>
    public int? Width { get; set; }

    /// <summary>
    /// Output height in pixels. Must be positive and even when set.
    /// </summary>
    public int? Height { get; set; }

    /// <summary>
    /// Output frame rate in frames per second. Must be finite and greater than zero when set.
    /// </summary>
    public double? FrameRate { get; set; }

    /// <summary>
    /// Target audio bitrate in kbps. Must be positive when set.
    /// </summary>
    public int? AudioBitrateKbps { get; set; }

    /// <summary>
    /// Audio sample rate in Hz. Must be positive when set.
    /// </summary>
    public int? AudioSampleRate { get; set; }

    /// <summary>
    /// Number of output audio channels. Must be positive when set.
    /// </summary>
    public int? AudioChannels { get; set; }

    /// <summary>
    /// FFmpeg video codec name (for example <c>libx264</c>). Must not be empty when set, and must be
    /// supported by the <see cref="OutputPath"/> container when that container is known.
    /// </summary>
    public string? VideoCodec { get; set; }

    /// <summary>
    /// FFmpeg audio codec name (for example <c>aac</c>). Must not be empty when set, and must be
    /// supported by the <see cref="OutputPath"/> container when that container is known.
    /// </summary>
    public string? AudioCodec { get; set; }

    /// <summary>
    /// Start of the converted range. Defaults to the beginning of the input when unset; must not be negative.
    /// </summary>
    public TimeSpan? StartTime { get; set; }

    /// <summary>
    /// End of the converted range. Must be after the start time (zero when <see cref="StartTime"/> is unset).
    /// </summary>
    public TimeSpan? EndTime { get; set; }

    /// <summary>
    /// Known duration of the input media. When set, the time range must lie within it.
    /// </summary>
    public TimeSpan? SourceDuration { get; set; }

    /// <summary>
    /// Checks every rule in order and throws on the first violation. The exception's
    /// <see cref="ArgumentException.ParamName"/> names the offending property.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when a path, codec, or container/codec combination is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a numeric or time value is outside its allowed range.</exception>
    public void Validate()
    {
        var inputFullPath = ValidateInputPath();
        var outputFullPath = ValidateOutputPath();

        if (string.Equals(inputFullPath, outputFullPath, PathComparison))
            throw new ArgumentException($"OutputPath must differ from InputPath: {OutputPath}", nameof(OutputPath));

        ValidateVideo();
        ValidateAudio();
        ValidateCodecs(outputFullPath);
        ValidateTimeRange();
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static HashSet<string> Names(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

    private string ValidateInputPath()
    {
        if (string.IsNullOrWhiteSpace(InputPath))
            throw new ArgumentException("InputPath must be set.", nameof(InputPath));

        if (!File.Exists(InputPath))
            throw new ArgumentException($"InputPath does not exist: {InputPath}", nameof(InputPath));

        return Path.GetFullPath(InputPath);
    }

    private string ValidateOutputPath()
    {
        if (string.IsNullOrWhiteSpace(OutputPath))
            throw new ArgumentException("OutputPath must be set.", nameof(OutputPath));

        var fullPath = TryGetFullPath(OutputPath)
            ?? throw new ArgumentException($"OutputPath is not a valid path: {OutputPath}", nameof(OutputPath));

        if (Directory.Exists(fullPath))
            throw new ArgumentException($"OutputPath is an existing directory: {OutputPath}", nameof(OutputPath));

        var directory = Path.GetDirectoryName(fullPath);
        if (directory is null || !CanExistAsDirectory(directory))
        {
            throw new ArgumentException(
                $"Output directory does not exist and cannot be created: {directory}", nameof(OutputPath));
        }

        return fullPath;
    }

    private void ValidateVideo()
    {
        if (VideoBitrateKbps is not null && Crf is not null)
        {
            throw new ArgumentException(
                "VideoBitrateKbps and Crf are mutually exclusive; set only one.", nameof(VideoBitrateKbps));
        }

        if (VideoBitrateKbps is { } bitrate &&
            (bitrate < FFmpegConstants.MinBitrate || bitrate > FFmpegConstants.MaxBitrate))
        {
            throw new ArgumentOutOfRangeException(
                nameof(VideoBitrateKbps), bitrate,
                $"VideoBitrateKbps must be between {FFmpegConstants.MinBitrate} and {FFmpegConstants.MaxBitrate}.");
        }

        if (Crf is { } crf && (crf < MinCrf || crf > MaxCrf))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Crf), crf, $"Crf must be between {MinCrf} and {MaxCrf}.");
        }

        if (Width is { } width && (width <= 0 || width % 2 != 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Width), width, "Width must be a positive even number.");
        }

        if (Height is { } height && (height <= 0 || height % 2 != 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Height), height, "Height must be a positive even number.");
        }

        if (FrameRate is { } frameRate && (!double.IsFinite(frameRate) || frameRate <= 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(FrameRate), frameRate, "FrameRate must be a finite number greater than zero.");
        }
    }

    private void ValidateAudio()
    {
        if (AudioBitrateKbps is { } bitrate && bitrate <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AudioBitrateKbps), bitrate, "AudioBitrateKbps must be positive.");
        }

        if (AudioSampleRate is { } sampleRate && sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AudioSampleRate), sampleRate, "AudioSampleRate must be positive.");
        }

        if (AudioChannels is { } channels && channels <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AudioChannels), channels, "AudioChannels must be positive.");
        }
    }

    private void ValidateCodecs(string outputFullPath)
    {
        if (VideoCodec is not null && string.IsNullOrWhiteSpace(VideoCodec))
            throw new ArgumentException("VideoCodec must not be empty when specified.", nameof(VideoCodec));

        if (AudioCodec is not null && string.IsNullOrWhiteSpace(AudioCodec))
            throw new ArgumentException("AudioCodec must not be empty when specified.", nameof(AudioCodec));

        var extension = Path.GetExtension(outputFullPath);
        if (!KnownContainers.TryGetValue(extension, out var rules))
            return;

        if (VideoCodec is not null && !rules.VideoCodecs.Contains(VideoCodec))
        {
            throw new ArgumentException(
                $"VideoCodec '{VideoCodec}' is not supported in the {extension} container.", nameof(VideoCodec));
        }

        if (AudioCodec is not null && !rules.AudioCodecs.Contains(AudioCodec))
        {
            throw new ArgumentException(
                $"AudioCodec '{AudioCodec}' is not supported in the {extension} container.", nameof(AudioCodec));
        }
    }

    private void ValidateTimeRange()
    {
        if (StartTime is { } start && start < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(StartTime), start, "StartTime must not be negative.");
        }

        if (SourceDuration is { } duration && duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SourceDuration), duration, "SourceDuration must be greater than zero.");
        }

        var effectiveStart = StartTime ?? TimeSpan.Zero;
        if (EndTime is { } end && end <= effectiveStart)
        {
            throw new ArgumentOutOfRangeException(
                nameof(EndTime), end, $"EndTime ({end}) must be after StartTime ({effectiveStart}).");
        }

        if (SourceDuration is { } sourceDuration && sourceDuration > TimeSpan.Zero)
        {
            if (StartTime is { } s && s >= sourceDuration)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(StartTime), s, $"StartTime ({s}) exceeds the source duration ({sourceDuration}).");
            }

            if (EndTime is { } e && e > sourceDuration)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(EndTime), e, $"EndTime ({e}) exceeds the source duration ({sourceDuration}).");
            }
        }
    }

    private static string? TryGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    // Walks up to the nearest existing ancestor; the directory is creatable only if that ancestor is a directory.
    private static bool CanExistAsDirectory(string directory)
    {
        var existing = directory;
        while (existing is not null && !Directory.Exists(existing))
        {
            if (File.Exists(existing))
                return false;

            existing = Path.GetDirectoryName(existing);
        }

        return existing is not null;
    }

    private sealed record ContainerRules(HashSet<string> VideoCodecs, HashSet<string> AudioCodecs);
}
