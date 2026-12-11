// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

#nullable enable

using System.Globalization;
using FFmpegDotnetWrapper.Constants;
using FFmpegDotnetWrapper.Exceptions;
using FFmpegDotnetWrapper.Models;
using FFmpegDotnetWrapper.Policies;
using FFmpegDotnetWrapper.Repository;
using Microsoft.Extensions.Logging;

namespace FFmpegDotnetWrapper.Services;

/// <summary>
/// Main implementation of <see cref="IFFmpegService"/> orchestrating all media operations.
/// </summary>
public class FFmpegService : IFFmpegService
{
    private readonly IMediaRepository _mediaRepository;
    private readonly IOperationRepository _operationRepository;
    private readonly ILogger<FFmpegService> _logger;
    private readonly string _ffmpegPath;
    private readonly string _ffprobePath;
    private readonly TimeSpan _defaultTimeout;
    private readonly IRetryPolicy _retryPolicy;
    private readonly IFFmpegProcessRunner _processRunner;

    private static readonly TimeSpan DefaultProbeTimeout = TimeSpan.FromSeconds(60);
    private const int DefaultSubtitleFontSize = 24;
    private const string FrameNumberPattern = "%03d";

    /// <summary>
    /// Initializes a new instance of <see cref="FFmpegService"/>, resolving the <c>ffmpeg</c>
    /// and <c>ffprobe</c> executable paths and configuring the default operation timeout.
    /// </summary>
    /// <param name="mediaRepository">Repository used to persist analyzed media file metadata.</param>
    /// <param name="operationRepository">Repository used to persist FFmpeg operation records.</param>
    /// <param name="logger">Logger for operation lifecycle and error reporting.</param>
    /// <param name="retryPolicy">Retry policy applied around failed operations; defaults to no retry.</param>
    /// <param name="processRunner">
    /// Runner used to execute the <c>ffmpeg</c> process; defaults to <see cref="FFmpegProcessRunner"/>.
    /// Substitute <see cref="FakeFFmpegProcessRunner"/> in tests to avoid spawning a real process.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="mediaRepository"/>, <paramref name="operationRepository"/>, or
    /// <paramref name="logger"/> is null.
    /// </exception>
    public FFmpegService(
        IMediaRepository mediaRepository,
        IOperationRepository operationRepository,
        ILogger<FFmpegService> logger,
        IRetryPolicy? retryPolicy = null,
        IFFmpegProcessRunner? processRunner = null)
    {
        _mediaRepository = mediaRepository ?? throw new ArgumentNullException(nameof(mediaRepository));
        _operationRepository = operationRepository ?? throw new ArgumentNullException(nameof(operationRepository));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _retryPolicy = retryPolicy ?? new ExponentialBackoffRetryPolicy(maxAttempts: 1); // No retry by default
        _processRunner = processRunner ?? new FFmpegProcessRunner();

        _ffmpegPath = ResolveExecutablePath(FFmpegConstants.FFmpegExecutableName);
        _ffprobePath = ResolveExecutablePath(FFmpegConstants.FFprobeExecutableName);
        _defaultTimeout = TimeSpan.FromSeconds(FFmpegConstants.DefaultTimeoutSeconds);
    }

    /// <inheritdoc/>
    public async Task<ConversionResult> TranscodeAsync(
        MediaFile inputMedia,
        string outputPath,
        TranscodeSettings settings,
        CancellationToken cancellationToken = default)
    {
        var operation = new FFmpegOperation
        {
            Name = $"Transcode {inputMedia.Name}",
            Type = FFmpegOperationType.Transcode,
            OutputFile = outputPath,
            Timeout = _defaultTimeout
        };

        operation.AddInputFile(inputMedia.FilePath);

        return await RunOperationAsync(
            operation,
            inputMedia.Name,
            () =>
            {
                inputMedia.ValidateAsVideo();
                settings.Validate();

                // Build transcoding arguments
                BuildTranscodeArguments(operation, settings);

            },
            async result =>
            {
                var outputMedia = await AnalyzeMediaAsync(outputPath, cancellationToken);
                result.OutputMedia = outputMedia;
                result.SetMetric("InputSize", inputMedia.FileSize);
                result.SetMetric("OutputSize", outputMedia.FileSize);
                result.SetMetric("SizeReduction", result.GetSizeReductionPercentage(inputMedia.FileSize));
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<ConversionResult> TranscodeAsync(
        MediaFile inputMedia,
        string outputPath,
        TranscodeSettings settings,
        IProgress<FFmpegProgressUpdate> progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputMedia);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(progress);

        var operation = new FFmpegOperation
        {
            Name = $"Transcode {inputMedia.Name}",
            Type = FFmpegOperationType.Transcode,
            OutputFile = outputPath,
            Timeout = _defaultTimeout
        };

        operation.AddInputFile(inputMedia.FilePath);

        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operation.Type);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operation.Type, inputMedia.Name, outputPath);

        try
        {
            inputMedia.ValidateAsVideo();
            settings.Validate();

            BuildTranscodeArguments(operation, settings);

            var result = await ExecuteFFmpegWithProgressAsync(operation, inputMedia.Duration, progress, cancellationToken);

            if (result.IsSuccess)
            {
                var outputMedia = await AnalyzeMediaAsync(outputPath, cancellationToken);
                result.OutputMedia = outputMedia;
                result.SetMetric("InputSize", inputMedia.FileSize);
                result.SetMetric("OutputSize", outputMedia.FileSize);
                result.SetMetric("SizeReduction", result.GetSizeReductionPercentage(inputMedia.FileSize));
            }

            _logger.LogInformation(
                "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
                operation.Type, inputMedia.Name, outputPath, stopwatch.ElapsedMilliseconds, result.IsSuccess);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operation.Type, inputMedia.Name, outputPath, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<ConversionResult> TrimAsync(
        MediaFile inputMedia,
        string outputPath,
        TrimSettings settings,
        CancellationToken cancellationToken = default)
    {
        var operation = new FFmpegOperation
        {
            Name = $"Trim {inputMedia.Name}",
            Type = FFmpegOperationType.Trim,
            OutputFile = outputPath,
            Timeout = _defaultTimeout
        };

        operation.AddInputFile(inputMedia.FilePath);

        return await RunOperationAsync(
            operation,
            inputMedia.Name,
            () =>
            {
                settings.Validate(inputMedia);

                // Build trim arguments
                BuildTrimArguments(operation, settings);

            },
            async result =>
            {
                var outputMedia = await AnalyzeMediaAsync(outputPath, cancellationToken);
                result.OutputMedia = outputMedia;
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<ConversionResult> MergeAsync(
        IEnumerable<string> inputFiles,
        string outputPath,
        MergeSettings settings,
        CancellationToken cancellationToken = default)
    {
        var operation = new FFmpegOperation
        {
            Name = "Merge media files",
            Type = FFmpegOperationType.Merge,
            OutputFile = outputPath,
            Timeout = TimeSpan.FromSeconds(FFmpegConstants.DefaultTimeoutSeconds * 2)
        };

        foreach (var file in inputFiles)
            operation.AddInputFile(file);

        const string operationType = "Merge";
        var inputFileName = string.Join(", ", operation.InputFiles.Select(Path.GetFileName));
        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operationType);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operationType, inputFileName, outputPath);

        try
        {
            settings.InputFiles = operation.InputFiles;
            settings.Validate();

            if (settings.Crossfade)
                throw new NotSupportedException("Crossfade merging is not implemented; set MergeSettings.Crossfade to false.");

            var result = settings.TranscodeOnMerge
                ? await MergeWithConcatFilterAsync(operation, settings, cancellationToken)
                : await MergeWithConcatDemuxerAsync(operation, settings, cancellationToken);

            if (result.IsSuccess)
            {
                var outputMedia = await AnalyzeMediaAsync(outputPath, cancellationToken);
                result.OutputMedia = outputMedia;
            }

            _logger.LogInformation(
                "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
                operationType, inputFileName, outputPath, stopwatch.ElapsedMilliseconds, result.IsSuccess);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operationType, inputFileName, outputPath, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<ConversionResult> AddWatermarkAsync(
        MediaFile inputMedia,
        string outputPath,
        WatermarkSettings settings,
        CancellationToken cancellationToken = default)
    {
        var operation = new FFmpegOperation
        {
            Name = $"Add watermark to {inputMedia.Name}",
            Type = FFmpegOperationType.Watermark,
            OutputFile = outputPath,
            Timeout = _defaultTimeout
        };

        operation.AddInputFile(inputMedia.FilePath);

        return await RunOperationAsync(
            operation,
            inputMedia.Name,
            () =>
            {
                settings.Validate(inputMedia);

                // Build watermark arguments
                BuildWatermarkArguments(operation, settings, inputMedia);

            },
            async result =>
            {
                var outputMedia = await AnalyzeMediaAsync(outputPath, cancellationToken);
                result.OutputMedia = outputMedia;
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<MediaFile> AnalyzeMediaAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
            throw new InvalidMediaFileException($"File does not exist: {filePath}", filePath);

        var mediaFile = new MediaFile(filePath);
        const string operationType = "AnalyzeMedia";
        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operationType);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operationType, Path.GetFileName(filePath), filePath);

        Process? process = null;
        try
        {
            var ffprobeArgs = $"-v quiet -print_format json -show_format -show_streams \"{filePath}\"";

            process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = _ffprobePath,
                    Arguments = ffprobeArgs,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };

            cancellationToken.ThrowIfCancellationRequested();
            process.Start();

            // Read stdout and stderr concurrently to prevent deadlocks
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

            await process.WaitForExitAsync(cancellationToken);

            var output = await outputTask;
            var error = await errorTask;

            if (process.ExitCode != 0)
            {
                throw new FFmpegProcessException($"ffprobe failed with exit code {process.ExitCode}. Error: {error}", process.ExitCode);
            }

            using var ffprobeResult = System.Text.Json.JsonDocument.Parse(output);
            var root = ffprobeResult.RootElement;

            if (root.TryGetProperty("format", out var format))
            {
                if (format.TryGetProperty("format_name", out var formatName))
                    mediaFile.FormatName = formatName.GetString();

                if (format.TryGetProperty("duration", out var durationProp))
                {
                    var durationStr = durationProp.GetString();
                    if (double.TryParse(durationStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var durationSec))
                        mediaFile.Duration = TimeSpan.FromSeconds(durationSec);
                }

                if (format.TryGetProperty("size", out var sizeProp))
                {
                    var sizeStr = sizeProp.GetString();
                    if (long.TryParse(sizeStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var size))
                        mediaFile.FileSize = size;
                }

                if (format.TryGetProperty("bit_rate", out var bitrateProp))
                {
                    var bitrateStr = bitrateProp.GetString();
                    if (long.TryParse(bitrateStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var bitrate))
                        mediaFile.BitRate = bitrate;
                }
            }

            if (root.TryGetProperty("streams", out var streamsElement))
            {
                foreach (var streamElement in streamsElement.EnumerateArray())
                {
                    var codecType = streamElement.TryGetProperty("codec_type", out var ct) ? ct.GetString() : null;
                    if (codecType == "video")
                    {
                        if (streamElement.TryGetProperty("width", out var w))
                            mediaFile.Width = w.GetInt32();

                        if (streamElement.TryGetProperty("height", out var h))
                            mediaFile.Height = h.GetInt32();

                        if (streamElement.TryGetProperty("r_frame_rate", out var rfr))
                        {
                            var rfrStr = rfr.GetString();
                            mediaFile.FrameRate = rfrStr.ParseFractionDouble();
                        }

                        if (streamElement.TryGetProperty("codec_name", out var vcn))
                            mediaFile.VideoCodec = vcn.GetString();
                    }
                    else if (codecType == "audio")
                    {
                        if (streamElement.TryGetProperty("codec_name", out var acn))
                            mediaFile.AudioCodec = acn.GetString();

                        if (streamElement.TryGetProperty("sample_rate", out var sr))
                        {
                            var srStr = sr.GetString();
                            if (int.TryParse(srStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var sampleRate))
                                mediaFile.AudioSampleRate = sampleRate;
                        }

                        if (streamElement.TryGetProperty("channels", out var ch))
                            mediaFile.AudioChannels = ch.GetInt32();
                    }
                }
            }

            // Save the media file to the repository
            await _mediaRepository.AddAsync(mediaFile, cancellationToken);
            _logger.LogInformation(
                "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
                operationType, Path.GetFileName(filePath), filePath, stopwatch.ElapsedMilliseconds, true);
            return mediaFile;
        }
        catch (OperationCanceledException)
        {
            // Kill the ffprobe process tree on cancellation to avoid orphaned processes
            if (process != null && !process.HasExited)
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    // Best effort - process may have already exited
                }
            }
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operationType, Path.GetFileName(filePath), filePath, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<ConversionResult> ExecuteCustomOperationAsync(
        FFmpegOperation operation,
        CancellationToken cancellationToken = default)
    {
        const string operationType = "Custom";
        var inputFileName = operation.InputFiles.FirstOrDefault() is { } inputFile
            ? Path.GetFileName(inputFile)
            : operation.Name;
        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operationType);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operationType, inputFileName, operation.OutputFile);
        try
        {
            operation.Validate();

            var result = await ExecuteFFmpegAsync(operation, cancellationToken);
            _logger.LogInformation(
                "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
                operationType, inputFileName, operation.OutputFile, stopwatch.ElapsedMilliseconds, result.IsSuccess);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operationType, inputFileName, operation.OutputFile, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<string> GetFFmpegVersionAsync(CancellationToken cancellationToken = default)
    {
        const string operationType = "GetFFmpegVersion";
        const string outputPath = "None";
        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operationType);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operationType, Path.GetFileName(_ffmpegPath), outputPath);
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = _ffmpegPath,
                    Arguments = "-version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
            RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };

            cancellationToken.ThrowIfCancellationRequested();
        process.Start();

        // Read both stdout and stderr to prevent deadlocks
        var versionOutputTask = process.StandardOutput.ReadLineAsync(cancellationToken);
        var errorOutputTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);

        var versionOutput = await versionOutputTask;
        await errorOutputTask; // Ensure stderr is drained

        var version = versionOutput ?? "Unknown";
        _logger.LogInformation(
            "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
            operationType, Path.GetFileName(_ffmpegPath), outputPath, stopwatch.ElapsedMilliseconds, true);
        return version;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operationType, Path.GetFileName(_ffmpegPath), outputPath, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    /// <inheritdoc/>
    public Task<bool> IsFFmpegAvailableAsync(CancellationToken cancellationToken = default)
    {
        const string operationType = "CheckFFmpegAvailability";
        const string outputPath = "None";
        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operationType);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operationType, Path.GetFileName(_ffmpegPath), outputPath);
        bool available = File.Exists(_ffmpegPath) && File.Exists(_ffprobePath);
        _logger.LogInformation(
            "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
            operationType, Path.GetFileName(_ffmpegPath), outputPath, stopwatch.ElapsedMilliseconds, available);
        return Task.FromResult(available);
    }

    /// <inheritdoc/>
    public async Task<ConversionResult> ExtractAudioAsync(
        MediaFile inputMedia,
        string outputPath,
        AudioCodec audioCodec = AudioCodec.MP3,
        int audioBitrate = DefaultAudioBitrateKbps,
        CancellationToken cancellationToken = default)
    {
        var operation = new FFmpegOperation
        {
            Name = $"Extract audio from {inputMedia.Name}",
            Type = FFmpegOperationType.Demux,
            OutputFile = outputPath,
            Timeout = _defaultTimeout
        };

        operation.AddInputFile(inputMedia.FilePath);

        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operation.Type);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operation.Type, inputMedia.Name, outputPath);

        try
        {
            var audioCodecName = GetAudioCodecName(audioCodec);
            operation.AddArgument("-vn"); // discard video stream
            operation.AddArgument($"-c:a {audioCodecName}");
            operation.AddArgument($"-b:a {audioBitrate}k");

            var result = await ExecuteFFmpegAsync(operation, cancellationToken);

            if (result.IsSuccess)
            {
                var outputMedia = await AnalyzeMediaAsync(outputPath, cancellationToken);
                result.OutputMedia = outputMedia;
            }

            _logger.LogInformation(
                "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
                operation.Type, inputMedia.Name, outputPath, stopwatch.ElapsedMilliseconds, result.IsSuccess);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operation.Type, inputMedia.Name, outputPath, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<List<ConversionResult>> BatchTranscodeAsync(
        IEnumerable<MediaFile> inputFiles,
        string outputDirectory,
        TranscodeSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (inputFiles == null)
            throw new ArgumentNullException(nameof(inputFiles));

        Directory.CreateDirectory(outputDirectory);

        var extension = settings.Container switch
        {
            ContainerFormat.MP4 => ".mp4",
            ContainerFormat.WebM => ".webm",
            ContainerFormat.Matroska => ".mkv",
            _ => ".mp4"
        };

        var results = new List<ConversionResult>();
        const string operationType = "BatchTranscode";
        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operationType);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operationType, "Multiple files", outputDirectory);

        try
        {
            foreach (var inputMedia in inputFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var fileName = Path.GetFileNameWithoutExtension(inputMedia.FilePath) + extension;
                var outputPath = Path.Combine(outputDirectory, fileName);

                var result = await TranscodeAsync(inputMedia, outputPath, settings, cancellationToken);
                results.Add(result);
            }

            var success = results.All(result => result.IsSuccess);
            _logger.LogInformation(
                "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
                operationType, "Multiple files", outputDirectory, stopwatch.ElapsedMilliseconds, success);
            return results;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operationType, "Multiple files", outputDirectory, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    /// <summary>
    /// Encodes a media file into an HTTP Live Streaming (HLS) playlist with segmented
    /// output, using the codec, bitrate, segmentation, and playlist options in <paramref name="settings"/>.
    /// </summary>
    /// <param name="inputMedia">The source media file with pre-analyzed metadata.</param>
    /// <param name="playlistPath">Destination file path for the generated <c>.m3u8</c> playlist; segment files are written alongside it.</param>
    /// <param name="settings">HLS settings including codecs, bitrates, segment duration, and playlist type.</param>
    /// <param name="cancellationToken">Token to cancel the FFmpeg process.</param>
    /// <returns>A <see cref="ConversionResult"/> describing the outcome of the HLS encode.</returns>
    public async Task<ConversionResult> CreateHlsAsync(
        MediaFile inputMedia,
        string playlistPath,
        HlsSettings settings,
        CancellationToken cancellationToken = default)
    {
        var playlistDir = Path.GetDirectoryName(playlistPath);
        if (!string.IsNullOrEmpty(playlistDir))
            Directory.CreateDirectory(playlistDir);

        // Segment files live alongside the playlist
        var segmentPattern = string.IsNullOrEmpty(playlistDir)
            ? settings.SegmentFilePattern
            : Path.Combine(playlistDir, settings.SegmentFilePattern);

        var operation = new FFmpegOperation
        {
            Name = $"HLS encode {inputMedia.Name}",
            Type = FFmpegOperationType.Transcode,
            OutputFile = playlistPath,
            Timeout = TimeSpan.FromSeconds(FFmpegConstants.DefaultTimeoutSeconds * 2)
        };

        operation.AddInputFile(inputMedia.FilePath);

        const string operationType = "CreateHls";
        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operationType);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operationType, inputMedia.Name, playlistPath);

        try
        {
            settings.Validate();

            var videoCodecName = GetVideoCodecName(settings.VideoCodec);
            var audioCodecName = GetAudioCodecName(settings.AudioCodec);

            operation.AddArgument($"-c:v {videoCodecName}");
            operation.AddArgument($"-b:v {settings.VideoBitrate}k");
            operation.AddArgument($"-c:a {audioCodecName}");
            operation.AddArgument($"-b:a {settings.AudioBitrate}k");

            if (settings.Width.HasValue || settings.Height.HasValue)
            {
                var w = settings.Width ?? -1;
                var h = settings.Height ?? -1;
                operation.AddArgument($"-vf \"scale={w}:{h}\"");
            }

            operation.AddArgument("-f hls");
            operation.AddArgument($"-hls_time {settings.SegmentDuration}");

            var playlistTypeArg = settings.PlaylistType == HlsPlaylistType.Vod ? "vod" : "event";
            operation.AddArgument($"-hls_playlist_type {playlistTypeArg}");

            if (settings.MaxSegments > 0)
                operation.AddArgument($"-hls_list_size {settings.MaxSegments}");

            if (settings.IndependentSegments)
                operation.AddArgument("-hls_flags independent_segments");

            operation.AddArgument($"-hls_segment_filename \"{segmentPattern}\"");

            var result = await ExecuteFFmpegAsync(operation, cancellationToken);
            _logger.LogInformation(
                "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
                operationType, inputMedia.Name, playlistPath, stopwatch.ElapsedMilliseconds, result.IsSuccess);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operationType, inputMedia.Name, playlistPath, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    /// <summary>
    /// Merges the inputs by stream copy through the concat demuxer. The input list is written to a
    /// temporary file that is removed once FFmpeg has exited, whether or not the merge succeeded.
    /// </summary>
    private async Task<ConversionResult> MergeWithConcatDemuxerAsync(
        FFmpegOperation operation,
        MergeSettings settings,
        CancellationToken cancellationToken)
    {
        var listPath = Path.Combine(Path.GetTempPath(), $"ffmpeg-concat-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(listPath, BuildConcatListContent(operation.InputFiles));

            operation.InputFiles = new List<string> { listPath };
            operation.AddInputArgument("-f concat");
            operation.AddInputArgument("-safe 0");
            operation.AddArgument("-c copy");
            AddStreamSelectionArguments(operation, settings);

            return await ExecuteFFmpegAsync(operation, cancellationToken);
        }
        finally
        {
            DeleteTempFile(listPath);
        }
    }

    /// <summary>
    /// Merges the inputs by decoding and re-encoding them through the concat filter, using the
    /// codecs and bitrates from <see cref="MergeSettings.TranscodeSettings"/>.
    /// </summary>
    private async Task<ConversionResult> MergeWithConcatFilterAsync(
        FFmpegOperation operation,
        MergeSettings settings,
        CancellationToken cancellationToken)
    {
        var transcode = settings.TranscodeSettings!; // Validate() guarantees it when TranscodeOnMerge is set
        var inputCount = operation.InputFiles.Count;

        var streamSelectors = Enumerable.Range(0, inputCount).Select(i => string.Concat(
            settings.PreserveVideo ? $"[{i}:v:0]" : string.Empty,
            settings.PreserveAudio ? $"[{i}:a:0]" : string.Empty));
        var outputLabels = string.Concat(
            settings.PreserveVideo ? "[outv]" : string.Empty,
            settings.PreserveAudio ? "[outa]" : string.Empty);
        var filter = $"{string.Concat(streamSelectors)}concat=n={inputCount}" +
                     $":v={(settings.PreserveVideo ? 1 : 0)}:a={(settings.PreserveAudio ? 1 : 0)}{outputLabels}";

        operation.AddArgument($"-filter_complex \"{filter}\"");

        if (settings.PreserveVideo)
        {
            operation.AddArgument("-map \"[outv]\"");
            operation.AddArgument($"-c:v {GetVideoCodecName(transcode.VideoCodec)}");
            operation.AddArgument($"-b:v {transcode.VideoBitrate}k");
        }

        if (settings.PreserveAudio)
        {
            operation.AddArgument("-map \"[outa]\"");
            operation.AddArgument($"-c:a {GetAudioCodecName(transcode.AudioCodec)}");
            operation.AddArgument($"-b:a {transcode.AudioBitrate}k");
        }

        AddStreamSelectionArguments(operation, settings);

        return await ExecuteFFmpegAsync(operation, cancellationToken);
    }

    /// <summary>
    /// Appends <c>-an</c> or <c>-vn</c> when audio or video is not to be preserved in the merged output.
    /// </summary>
    private static void AddStreamSelectionArguments(FFmpegOperation operation, MergeSettings settings)
    {
        if (!settings.PreserveAudio)
            operation.AddArgument("-an");

        if (!settings.PreserveVideo)
            operation.AddArgument("-vn");
    }

    /// <summary>
    /// Builds the body of a concat demuxer list file: one <c>file '...'</c> line per input, with
    /// absolute paths (the demuxer resolves relative entries against the list file's directory)
    /// and single quotes escaped as <c>'\''</c>.
    /// </summary>
    private static string BuildConcatListContent(IEnumerable<string> inputFiles) =>
        string.Concat(inputFiles.Select(file =>
            $"file '{Path.GetFullPath(file).Replace("'", "'\\''", StringComparison.Ordinal)}'\n"));

    private void DeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Failed to delete temporary file {Path}", path);
        }
    }

    private async Task<ConversionResult> RunOperationAsync(
        FFmpegOperation operation,
        string inputFileName,
        Action buildArguments,
        Func<ConversionResult, Task>? onSuccess,
        CancellationToken cancellationToken)
    {
        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operation.Type);
        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operation.Type, inputFileName, operation.OutputFile);
        try
        {
            buildArguments();

            var result = await ExecuteFFmpegAsync(operation, cancellationToken);

            if (result.IsSuccess && onSuccess is not null)
                await onSuccess(result);

            _logger.LogInformation(
                "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
                operation.Type, inputFileName, operation.OutputFile, stopwatch.ElapsedMilliseconds, result.IsSuccess);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operation.Type, inputFileName, operation.OutputFile, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    private async Task<ConversionResult> ExecuteFFmpegAsync(
        FFmpegOperation operation,
        CancellationToken cancellationToken)
    {
        var result = new ConversionResult
        {
            Duration = operation.Timeout ?? _defaultTimeout
        };

        var sw = Stopwatch.StartNew();

        try
        {
            await _operationRepository.AddAsync(operation, cancellationToken);

            var arguments = operation.BuildCommandLine();
            _logger.LogDebug("Executing FFmpeg command: {Command}", arguments);

            var timeout = operation.Timeout ?? _defaultTimeout;
            var request = new FFmpegProcessRequest
            {
                FileName = _ffmpegPath,
                Arguments = arguments,
                Timeout = timeout,
                OperationId = operation.Id
            };

            var runResult = await _processRunner.RunAsync(request, progress: null, cancellationToken);

            sw.Stop();
            result.Duration = sw.Elapsed;

            if (runResult.TimedOut)
            {
                throw new FFmpegProcessException(
                    $"FFmpeg process timed out after {timeout.TotalSeconds} seconds",
                    timeout);
            }

            if (runResult.WasCancelled)
                cancellationToken.ThrowIfCancellationRequested();

            if (runResult.Success)
            {
                result.MarkAsSuccess(operation.OutputFile, runResult.ExitCode);
                _logger.LogInformation("FFmpeg operation completed successfully: {Name}", operation.Name);
            }
            else
            {
                // Extract the tail of stderr (last 10 lines) for diagnostic purposes
                var errorOutputTail = ExtractErrorOutputTail(runResult.StdErrTail);
                result.MarkAsFailed($"FFmpeg exited with code {runResult.ExitCode}", runResult.ExitCode, errorOutputTail);
                result.FFmpegOutput = runResult.StdErrTail;
                _logger.LogError(
                    "{Operation} operation failed with exit code {ExitCode}: {Error}",
                    operation.Type, runResult.ExitCode, errorOutputTail);
            }

            operation.ExecutedAt = DateTime.UtcNow;
            await _operationRepository.UpdateAsync(operation, cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
            result.MarkAsFailed(ex.Message);
            _logger.LogError(ex, "{Operation} operation execution error", operation.Type);
            throw;
        }
    }



    /// <summary>
    /// Maximum number of characters of ffmpeg stderr retained for diagnostic purposes while
    /// streaming progress. Bounds memory usage on multi-hour transcodes that would otherwise
    /// accumulate unbounded stderr text.
    /// </summary>
    private const int MaxRetainedStderrChars = 64 * 1024;

    /// <summary>
    /// Default width used when video file width is null for watermark positioning.
    /// </summary>
    private const int DefaultWatermarkFallbackWidth = 1920;

    /// <summary>
    /// Default height used when video file height is null for watermark positioning.
    /// </summary>
    private const int DefaultWatermarkFallbackHeight = 1080;

    /// <summary>
    /// Default audio bitrate in kbps used when extracting audio.
    /// </summary>
    private const int DefaultAudioBitrateKbps = 192;

    /// <summary>
    /// Number of lines from the end of FFmpeg stderr to include in error diagnostics.
    /// </summary>
    private const int ErrorOutputTailLineCount = 10;

    /// <summary>
    /// Executes an FFmpeg operation while streaming incremental <see cref="FFmpegProgressUpdate"/>
    /// snapshots parsed from FFmpeg's <c>-progress pipe:1</c> stdout stream. Each stdout line is
    /// parsed and discarded immediately (no accumulation of the full output), and stderr is kept
    /// bounded to the last <see cref="MaxRetainedStderrChars"/> characters for error reporting.
    /// </summary>
    /// <param name="operation">The operation to execute; <c>-progress pipe:1 -nostats</c> is appended to its arguments.</param>
    /// <param name="totalDuration">Total media duration used to compute percentage completion; pass <see cref="TimeSpan.Zero"/> if unknown.</param>
    /// <param name="progress">Receiver of incremental progress snapshots.</param>
    /// <param name="cancellationToken">Token used to cancel the running process.</param>
    /// <returns>A <see cref="ConversionResult"/> describing the outcome of the operation.</returns>
    private async Task<ConversionResult> ExecuteFFmpegWithProgressAsync(
        FFmpegOperation operation,
        TimeSpan totalDuration,
        IProgress<FFmpegProgressUpdate> progress,
        CancellationToken cancellationToken)
    {
        var result = new ConversionResult
        {
            Duration = operation.Timeout ?? _defaultTimeout
        };

        var sw = Stopwatch.StartNew();

        try
        {
            await _operationRepository.AddAsync(operation, cancellationToken);

            // Machine-readable progress on stdout; -nostats stops the human-readable
            // progress banner from also being written to stderr on every frame.
            operation.AddArgument("-progress pipe:1");
            operation.AddArgument("-nostats");

            var timeout = operation.Timeout ?? _defaultTimeout;
            var request = new FFmpegProcessRequest
            {
                FileName = _ffmpegPath,
                Arguments = operation.BuildCommandLine(),
                Timeout = timeout,
                OperationId = operation.Id,
                TotalDuration = totalDuration,
                ParseProgressFromStdOut = true
            };

            var observer = new LastProgressObserver(progress);
            var runResult = await _processRunner.RunAsync(request, observer, cancellationToken);

            sw.Stop();
            result.Duration = sw.Elapsed;
            result.ProgressPercentage = totalDuration > TimeSpan.Zero ? observer.LastPercentage : null;

            if (runResult.TimedOut)
            {
                throw new FFmpegProcessException(
                    $"FFmpeg process timed out after {timeout.TotalSeconds} seconds",
                    timeout);
            }

            if (runResult.WasCancelled)
                cancellationToken.ThrowIfCancellationRequested();

            if (runResult.Success)
            {
                result.MarkAsSuccess(operation.OutputFile, runResult.ExitCode);
                _logger.LogInformation("FFmpeg operation completed successfully: {Name}", operation.Name);
            }
            else
            {
                var errorOutputTail = ExtractErrorOutputTail(runResult.StdErrTail);
                result.MarkAsFailed($"FFmpeg exited with code {runResult.ExitCode}", runResult.ExitCode, errorOutputTail);
                result.FFmpegOutput = runResult.StdErrTail;
                _logger.LogError(
                    "{Operation} operation failed with exit code {ExitCode}: {Error}",
                    operation.Type, runResult.ExitCode, errorOutputTail);
            }

            operation.ExecutedAt = DateTime.UtcNow;
            await _operationRepository.UpdateAsync(operation, cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
            result.MarkAsFailed(ex.Message);
            _logger.LogError(ex, "{Operation} operation execution error", operation.Type);
            throw;
        }
    }

    /// <summary>
    /// Forwards each progress snapshot to the caller while remembering the most recent percentage,
    /// so the final value can be recorded on the <see cref="ConversionResult"/>.
    /// </summary>
    private sealed class LastProgressObserver : IProgress<FFmpegProgressUpdate>
    {
        private readonly IProgress<FFmpegProgressUpdate> _inner;

        /// <summary>
        /// Creates an observer that forwards updates to <paramref name="inner"/>.
        /// </summary>
        /// <param name="inner">Receiver of every progress snapshot.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="inner"/> is <c>null</c>.</exception>
        public LastProgressObserver(IProgress<FFmpegProgressUpdate> inner)
        {
            ArgumentNullException.ThrowIfNull(inner);
            _inner = inner;
        }

        /// <summary>
        /// Percentage (0-100) from the most recent snapshot, or <c>null</c> if none was reported.
        /// </summary>
        public double? LastPercentage { get; private set; }

        /// <inheritdoc/>
        public void Report(FFmpegProgressUpdate value)
        {
            LastPercentage = value.ProgressPercentage;
            _inner.Report(value);
        }
    }

    private void BuildTranscodeArguments(FFmpegOperation operation, TranscodeSettings settings)
    {
        // Hardware acceleration must be specified before codec selection
        if (settings.HardwareAcceleration != HwAccel.None)
        {
            var hwAccelName = GetHwAccelName(settings.HardwareAcceleration);
            operation.AddInputArgument($"-hwaccel {hwAccelName}");
        }

        var videoCodec = GetVideoCodecName(settings.VideoCodec, settings.HardwareAcceleration);
        var audioCodec = GetAudioCodecName(settings.AudioCodec);

        operation.AddArgument($"-c:v {videoCodec}");
        operation.AddArgument($"-c:a {audioCodec}");
        operation.AddArgument($"-b:v {settings.VideoBitrate}k");
        operation.AddArgument($"-b:a {settings.AudioBitrate}k");
        operation.AddArgument($"-r {settings.FrameRate}");
        operation.AddArgument($"-preset {GetPresetName(settings.Quality)}");

        if (settings.Width.HasValue || settings.Height.HasValue)
        {
            var width = settings.Width ?? -1;
            var height = settings.Height ?? -1;
            operation.AddArgument($"-vf \"scale={width}:{height}\"");
        }

        if (!string.IsNullOrEmpty(settings.CustomFFmpegArgs))
            operation.AddArgument(settings.CustomFFmpegArgs);
    }

    private void BuildTrimArguments(FFmpegOperation operation, TrimSettings settings)
    {
        operation.AddArgument($"-ss {settings.StartTime.TotalSeconds.ToString(CultureInfo.InvariantCulture)}");

        if (settings.Duration.HasValue)
            operation.AddArgument($"-t {settings.Duration.Value.TotalSeconds.ToString(CultureInfo.InvariantCulture)}");
        else if (settings.EndTime.HasValue)
            operation.AddArgument($"-to {settings.EndTime.Value.TotalSeconds.ToString(CultureInfo.InvariantCulture)}");

        operation.AddArgument("-c copy"); // Copy without re-encoding
    }

    private void BuildWatermarkArguments(
        FFmpegOperation operation,
        WatermarkSettings settings,
        MediaFile videoFile)
    {
        var filter = $"overlay=";
        var (x, y) = settings.CalculatePosition(videoFile.Width ?? DefaultWatermarkFallbackWidth, videoFile.Height ?? DefaultWatermarkFallbackHeight);
        filter += $"{x}:{y}";

        operation.AddArgument($"-i \"{settings.WatermarkPath}\"");
        operation.AddArgument($"-filter_complex \"{filter}\"");
        operation.AddArgument($"-c:a copy");
    }

    private string GetVideoCodecName(VideoCodec codec) =>
        GetVideoCodecName(codec, HwAccel.None);

    private string GetVideoCodecName(VideoCodec codec, HwAccel hwAccel) =>
        hwAccel switch
        {
            HwAccel.NVENC => codec switch
            {
                VideoCodec.H264 => "h264_nvenc",
                VideoCodec.H265 => "hevc_nvenc",
                VideoCodec.AV1  => "av1_nvenc",
                _               => GetVideoCodecName(codec, HwAccel.None)
            },
            HwAccel.VAAPI => codec switch
            {
                VideoCodec.H264 => "h264_vaapi",
                VideoCodec.H265 => "hevc_vaapi",
                VideoCodec.VP9  => "vp9_vaapi",
                VideoCodec.AV1  => "av1_vaapi",
                _               => GetVideoCodecName(codec, HwAccel.None)
            },
            HwAccel.QSV => codec switch
            {
                VideoCodec.H264 => "h264_qsv",
                VideoCodec.H265 => "hevc_qsv",
                VideoCodec.VP9  => "vp9_qsv",
                VideoCodec.AV1  => "av1_qsv",
                _               => GetVideoCodecName(codec, HwAccel.None)
            },
            // Auto and None fall through to software codec names
            _ => codec switch
            {
                VideoCodec.H264 => FFmpegConstants.VideoCodecNames.H264,
                VideoCodec.H265 => FFmpegConstants.VideoCodecNames.H265,
                VideoCodec.VP9  => FFmpegConstants.VideoCodecNames.VP9,
                VideoCodec.AV1  => FFmpegConstants.VideoCodecNames.AV1,
                _               => FFmpegConstants.VideoCodecNames.H264
            }
        };

    private static string GetHwAccelName(HwAccel hwAccel) =>
        hwAccel switch
        {
            HwAccel.NVENC => "cuda",
            HwAccel.VAAPI => "vaapi",
            HwAccel.QSV   => "qsv",
            HwAccel.Auto  => "auto",
            _             => "none"
        };

    private string GetAudioCodecName(AudioCodec codec) =>
        codec switch
        {
            AudioCodec.AAC => FFmpegConstants.AudioCodecNames.AAC,
            AudioCodec.MP3 => FFmpegConstants.AudioCodecNames.MP3,
            AudioCodec.OPUS => FFmpegConstants.AudioCodecNames.OPUS,
            AudioCodec.FLAC => FFmpegConstants.AudioCodecNames.FLAC,
            _ => FFmpegConstants.AudioCodecNames.AAC
        };

    private string GetPresetName(QualityPreset preset) =>
        preset switch
        {
            QualityPreset.Ultrafast => FFmpegConstants.PresetLevels.Ultrafast,
            QualityPreset.Slow => FFmpegConstants.PresetLevels.Slow,
            QualityPreset.Medium => FFmpegConstants.PresetLevels.Medium,
            _ => FFmpegConstants.PresetLevels.Medium
        };

    private string ResolveExecutablePath(string executableName)
    {
        // Check in PATH
        var paths = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator) ?? Array.Empty<string>();

        foreach (var path in paths)
        {
            var fullPath = Path.Combine(path, executableName);
            if (File.Exists(fullPath))
                return fullPath;
        }

        // Return the executable name as fallback (assume it's in PATH)
        return executableName;
    }

    /// <inheritdoc/>
    public async Task<ConversionResult> EmbedSubtitlesAsync(
        MediaFile inputMedia,
        string outputPath,
        SubtitleSettings settings,
        CancellationToken cancellationToken = default)
    {
        var operation = new FFmpegOperation
        {
            Name = $"Embed subtitles into {inputMedia.Name}",
            Type = FFmpegOperationType.Filter,
            OutputFile = outputPath,
            Timeout = _defaultTimeout
        };

        operation.AddInputFile(inputMedia.FilePath);

        return await RunOperationAsync(
            operation,
            inputMedia.Name,
            () =>
            {
                settings.Validate();
                BuildSubtitleArguments(operation, settings);
            },
            async result =>
            {
                var outputMedia = await AnalyzeMediaAsync(outputPath, cancellationToken);
                result.OutputMedia = outputMedia;
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<ThumbnailResult> ExtractThumbnailsAsync(
        MediaFile inputMedia,
        string outputPattern,
        ThumbnailSettings settings,
        CancellationToken cancellationToken = default)
    {
        var result = new ThumbnailResult();
        var sw = Stopwatch.StartNew();
        const string operationType = "ExtractThumbnails";
        using var scope = _logger.BeginScope("FFmpeg operation {Operation}", operationType);
        _logger.LogInformation(
            "Starting {Operation} operation for {File} with output {OutputPath}",
            operationType, inputMedia.Name, outputPattern);

        try
        {
            settings.Validate(inputMedia);

            var outputDir = Path.GetDirectoryName(outputPattern);
            if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
                Directory.CreateDirectory(outputDir);

            if (settings.Times.Count > 0)
            {
                // Extract one thumbnail per explicit timestamp
                for (var i = 0; i < settings.Times.Count; i++)
                {
                    var timestamp = settings.Times[i];
                    var singleOutput = settings.Times.Count == 1
                        ? outputPattern
                        : outputPattern.Replace(FrameNumberPattern, (i + 1).ToString("D3"));

                    var operation = BuildThumbnailOperation(inputMedia, singleOutput, settings, timestamp);
                    var opResult = await ExecuteFFmpegAsync(operation, cancellationToken);

                    if (opResult.IsSuccess && File.Exists(singleOutput))
                        result.Thumbnails.Add(singleOutput);
                }
            }
            else
            {
                // Extract evenly spaced thumbnails
                var operation = BuildThumbnailOperation(inputMedia, outputPattern, settings, null);
                await ExecuteFFmpegAsync(operation, cancellationToken);

                // Collect all generated files matching the pattern
                var directory = Path.GetDirectoryName(outputPattern) ?? ".";
                var fileNameTemplate = Path.GetFileName(outputPattern);
                var ext = Path.GetExtension(fileNameTemplate);
                var searchPattern = "*" + ext;

                var prefix = Path.GetFileNameWithoutExtension(fileNameTemplate).Replace(FrameNumberPattern, "").TrimEnd('_');

                var generatedFiles = Directory.GetFiles(directory, searchPattern)
                    .Where(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f)
                    .ToList();

                result.Thumbnails.AddRange(generatedFiles);
            }

            sw.Stop();
            result.Duration = sw.Elapsed;
            result.IsSuccess = result.Thumbnails.Count > 0;

            _logger.LogInformation(
                "Completed {Operation} operation for {File} with output {OutputPath} in {DurationMs}ms; success: {Success}",
                operationType, inputMedia.Name, outputPattern, sw.ElapsedMilliseconds, result.IsSuccess);
        }
        catch (Exception ex)
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
            result.IsSuccess = false;
            result.ErrorMessage = ex.Message;
            _logger.LogError(ex,
                "{Operation} operation failed for {File} with output {OutputPath} after {DurationMs}ms",
                operationType, inputMedia.Name, outputPattern, sw.ElapsedMilliseconds);
            throw;
        }

        return result;
    }

    private FFmpegOperation BuildThumbnailOperation(
        MediaFile inputMedia,
        string outputPath,
        ThumbnailSettings settings,
        TimeSpan? timestamp)
    {
        var operation = new FFmpegOperation
        {
            Name = $"Extract thumbnail from {inputMedia.Name}",
            Type = FFmpegOperationType.Filter,
            OutputFile = outputPath,
            Timeout = DefaultProbeTimeout
        };

        operation.AddInputFile(inputMedia.FilePath);

        if (timestamp.HasValue)
            operation.AddArgument($"-ss {timestamp.Value.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture)}");

        var filters = new List<string>();

        if (settings.Width.HasValue || settings.Height.HasValue)
        {
            var w = settings.Width ?? -1;
            var h = settings.Height ?? -1;
            filters.Add($"scale={w}:{h}");
        }

        if (filters.Count > 0)
            operation.AddArgument($"-vf \"{string.Join(",", filters)}\"");

        operation.AddArgument("-vframes 1");

        if (settings.Format == ThumbnailFormat.Jpeg && settings.JpegQuality.HasValue)
            operation.AddArgument($"-q:v {settings.JpegQuality.Value}");

        return operation;
    }

    private void BuildSubtitleArguments(FFmpegOperation operation, SubtitleSettings settings)
    {
        if (settings.HardEmbed)
        {
            // Burn subtitles into video frames via the subtitles filter
            var subtitlePath = settings.SubtitlePath.Replace("\\", "/");
            if (subtitlePath.Contains('"'))
                throw new ValidationException("Subtitle path cannot contain a double quote because it is embedded in the -vf argument.");

            var subtitlesFilter = $"subtitles={EscapeFilterValue(subtitlePath)}";
            var fontName = settings.FontName ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(fontName) || settings.FontSize != DefaultSubtitleFontSize)
            {
                // force_style separates styles with ',' and cannot escape it, so a comma in the font name is rejected.
                if (fontName.Contains(',') || fontName.Contains('"'))
                    throw new ValidationException("FontName cannot contain ',' or '\"' because it is part of the subtitles force_style argument.");

                var forceStyle = EscapeFilterValue($"FontName={fontName},FontSize={settings.FontSize}");
                subtitlesFilter = $"{subtitlesFilter}:force_style={forceStyle}";
            }

            operation.AddArgument($"-vf \"{subtitlesFilter}\"");
            operation.AddArgument("-c:a copy");
        }
        else
        {
            // Soft-embed: map original streams + subtitle file
            operation.AddInputFile(settings.SubtitlePath);
            operation.AddArgument("-c:v copy");
            operation.AddArgument("-c:a copy");
            operation.AddArgument("-c:s mov_text");
            operation.AddArgument("-map 0:v");
            operation.AddArgument("-map 0:a");
            operation.AddArgument("-map 1:0");

            if (!string.IsNullOrEmpty(settings.Language))
                operation.AddArgument($"-metadata:s:s:0 language={settings.Language}");
        }
    }

    /// <summary>
    /// Escapes a literal value so it survives both FFmpeg filtergraph parsing passes and can be
    /// used as a filter option value. The option level runs first (<c>:</c> separates options;
    /// <c>\</c> and <c>'</c> quote), then the filtergraph level (<c>,</c> and <c>;</c> separate
    /// filters; <c>[</c> and <c>]</c> name links; <c>\</c> and <c>'</c> quote again).
    /// Each special character therefore gets one backslash per level.
    /// </summary>
    private static string EscapeFilterValue(string value)
    {
        var optionLevel = EscapeFilterChars(value, ":\\'");
        return EscapeFilterChars(optionLevel, ",;[]\\'");
    }

    private static string EscapeFilterChars(string value, string specialChars) =>
        string.Concat(value.Select(c => specialChars.Contains(c) ? $"\\{c}" : c.ToString()));

    /// <summary>
    /// Extracts the tail (last 10 lines) of FFmpeg error output for diagnostic purposes.
    /// This prevents overwhelming callers with full FFmpeg output while providing the most
    /// relevant error information.
    /// </summary>
    /// <param name="errorOutput">Full error output from FFmpeg.</param>
    /// <returns>Tail of error output (last 10 lines), or the full output if shorter.</returns>
    private string ExtractErrorOutputTail(string errorOutput)
    {
        if (string.IsNullOrWhiteSpace(errorOutput))
            return errorOutput;

        var lines = errorOutput.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);

        // Return last ErrorOutputTailLineCount lines, or all lines if fewer than that
        var startIndex = Math.Max(0, lines.Length - ErrorOutputTailLineCount);
        return string.Join(Environment.NewLine, lines.Skip(startIndex));
    }
}
