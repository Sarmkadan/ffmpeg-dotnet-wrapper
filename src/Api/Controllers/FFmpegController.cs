// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FFmpegDotnetWrapper.Api.DTOs;
using FFmpegDotnetWrapper.Services;
using FFmpegDotnetWrapper.Models;
using FFmpegDotnetWrapper.Constants;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FFmpegDotnetWrapper.Api.Controllers
{
    /// <summary>
    /// REST API controller for FFmpeg transcoding, trimming, merging, and watermarking operations.
    /// Provides endpoints for video transformation workflows with request validation and error handling.
    /// </summary>
    public class FFmpegController
    {
        private const string ProbeRoute = "probe";
        private const string PathParameterRequired = "Path parameter is required";
        private const string FileNotFound = "File not found";
        private const string MediaFileProbedSuccessfully = "Media file probed successfully";
        private const int StatusCodeBadRequest = 400;
        private const int StatusCodeNotFound = 404;
        private const int StatusCodeInternalServerError = 500;

        private readonly IFFmpegService _ffmpegService;
        private readonly ILogger<FFmpegController> _logger;
        private readonly MediaProbeService _mediaProbeService;
        private readonly string _mediaRootDirectory;

        public FFmpegController(
            IFFmpegService ffmpegService,
            ILogger<FFmpegController> logger,
            MediaProbeService mediaProbeService,
            IOptions<FFmpegApiOptions>? apiOptions = null)
        {
            _ffmpegService = ffmpegService ?? throw new ArgumentNullException(nameof(ffmpegService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _mediaProbeService = mediaProbeService ?? throw new ArgumentNullException(nameof(mediaProbeService));
            _mediaRootDirectory = System.IO.Path.GetFullPath((apiOptions?.Value ?? new FFmpegApiOptions()).MediaRootDirectory);
        }

        /// <summary>
        /// Resolves a client-supplied input path inside the media root and checks that it is an existing file.
        /// Outside-root and missing paths give the same result and log message, so the response cannot be used to probe the file system.
        /// </summary>
        private bool TryResolveInputFile(string path, out string resolvedPath)
        {
            if (MediaPathGuard.TryResolveExistingFile(path, _mediaRootDirectory, out resolvedPath))
                return true;

            _logger.LogWarning("Input file rejected: outside media root or not found");
            return false;
        }

        /// <summary>
        /// Resolves a client-supplied output path inside the media root. The file does not need to exist.
        /// </summary>
        private bool TryResolveOutputPath(string path, out string resolvedPath)
        {
            if (MediaPathGuard.TryResolve(path, _mediaRootDirectory, out resolvedPath))
                return true;

            _logger.LogWarning("Output path rejected: outside media root");
            return false;
        }

        /// <summary>
        /// Transcodes a video file to a different format or codec.
        /// Supports quality, bitrate, and codec selection through the fluent API.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when request is null.</exception>
        public async Task<ApiResponse<ConversionResult>> TranscodeAsync(TranscodeRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            try
            {
                if (!TryResolveInputFile(request.InputPath, out var inputPath))
                    return ApiResponse<ConversionResult>.Failure("Input file does not exist");

                if (!TryResolveOutputPath(request.OutputPath, out var outputPath))
                    return ApiResponse<ConversionResult>.Failure("Output path is not allowed");

                var settings = new TranscodeSettings
                {
                    OutputFormat = request.OutputFormat,
                    Bitrate = request.Bitrate,
                    Codec = request.Codec,
                    Quality = request.Quality
                };

                var result = await _ffmpegService.TranscodeAsync(inputPath, outputPath, settings);

                _logger.LogInformation(
                    "Transcode completed: {Input} -> {Output} ({Duration}ms)",
                    request.InputPath,
                    request.OutputPath,
                    result.ExecutionTime.TotalMilliseconds);

                return ApiResponse<ConversionResult>.Success(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Transcode operation failed for {InputPath}", request.InputPath);
                return ApiResponse<ConversionResult>.Failure(ex.Message);
            }
        }

        /// <summary>
        /// Trims a video file to a specified duration or timeframe.
        /// Supports start time and duration or end time specifications.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when request is null.</exception>
        public async Task<ApiResponse<ConversionResult>> TrimAsync(TrimRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            try
            {
                if (!TryResolveInputFile(request.InputPath, out var inputPath))
                    return ApiResponse<ConversionResult>.Failure("Input file does not exist");

                if (!TryResolveOutputPath(request.OutputPath, out var outputPath))
                    return ApiResponse<ConversionResult>.Failure("Output path is not allowed");

                var settings = new TrimSettings
                {
                    StartTime = request.StartTime,
                    EndTime = request.EndTime,
                    Duration = request.Duration
                };

                var result = await _ffmpegService.TrimAsync(inputPath, outputPath, settings);

                _logger.LogInformation(
                    "Trim completed: {Input} -> {Output} ({StartTime}-{Duration})",
                    request.InputPath,
                    request.OutputPath,
                    request.StartTime,
                    request.Duration);

                return ApiResponse<ConversionResult>.Success(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Trim operation failed");
                return ApiResponse<ConversionResult>.Failure(ex.Message);
            }
        }

        /// <summary>
        /// Merges multiple video files into a single output file.
        /// Maintains codec compatibility and handles stream synchronization.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when request is null.</exception>
        public async Task<ApiResponse<ConversionResult>> MergeAsync(MergeRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            try
            {
                if (request.InputPaths == null || request.InputPaths.Count == 0)
                    return ApiResponse<ConversionResult>.Failure("No input files provided");

                var inputPaths = new List<string>(request.InputPaths.Count);
                foreach (var path in request.InputPaths)
                {
                    if (!TryResolveInputFile(path, out var inputPath))
                        return ApiResponse<ConversionResult>.Failure("One or more input files do not exist");

                    inputPaths.Add(inputPath);
                }

                if (!TryResolveOutputPath(request.OutputPath, out var outputPath))
                    return ApiResponse<ConversionResult>.Failure("Output path is not allowed");

                var settings = new MergeSettings
                {
                    MaintainAspectRatio = request.MaintainAspectRatio
                };

                var result = await _ffmpegService.MergeAsync(inputPaths, outputPath, settings);

                _logger.LogInformation(
                    "Merge completed: {Count} files -> {Output}",
                    request.InputPaths.Count,
                    request.OutputPath);

                return ApiResponse<ConversionResult>.Success(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Merge operation failed");
                return ApiResponse<ConversionResult>.Failure(ex.Message);
            }
        }

        /// <summary>
        /// Adds a watermark overlay to a video file.
        /// Supports image watermarks with position and opacity customization.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when request is null.</exception>
        public async Task<ApiResponse<ConversionResult>> WatermarkAsync(WatermarkRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            try
            {
                if (!TryResolveInputFile(request.InputPath, out var inputPath))
                    return ApiResponse<ConversionResult>.Failure("Input file does not exist");

                if (!TryResolveInputFile(request.WatermarkPath, out var watermarkPath))
                    return ApiResponse<ConversionResult>.Failure("Watermark file does not exist");

                if (!TryResolveOutputPath(request.OutputPath, out var outputPath))
                    return ApiResponse<ConversionResult>.Failure("Output path is not allowed");

                var settings = new WatermarkSettings
                {
                    WatermarkPath = watermarkPath,
                    PositionX = request.PositionX,
                    PositionY = request.PositionY,
                    Opacity = request.Opacity,
                    Scale = request.Scale
                };

                var result = await _ffmpegService.WatermarkAsync(inputPath, outputPath, settings);

                _logger.LogInformation(
                    "Watermark applied: {Input} -> {Output}",
                    request.InputPath,
                    request.OutputPath);

                return ApiResponse<ConversionResult>.Success(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Watermark operation failed");
                return ApiResponse<ConversionResult>.Failure(ex.Message);
            }
        }

        /// <summary>
        /// Retrieves the status and metadata of a media file without performing conversions.
        /// Returns codec info, duration, bitrate, and resolution.
        /// </summary>
        public ApiResponse<MediaFile> GetMediaInfoAsync(string filePath)
        {
            try
            {
                if (!TryResolveInputFile(filePath, out var resolvedPath))
                {
                    return ApiResponse<MediaFile>.Failure("File not found");
                }

                // This would integrate with FFprobe or ffmpeg metadata extraction
                var info = new MediaFile { FilePath = resolvedPath };
                return ApiResponse<MediaFile>.Success(info);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to retrieve media info for {FilePath}", filePath);
                return ApiResponse<MediaFile>.Failure(ex.Message);
            }
        }

        /// <summary>
        /// Embeds a subtitle file into a video either as a selectable stream
        /// (soft embed) or burned into the video frames (hard embed).
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when request is null.</exception>
        public async Task<ApiResponse<ConversionResult>> EmbedSubtitlesAsync(SubtitleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            try
            {
                if (!TryResolveInputFile(request.InputPath, out var inputPath))
                    return ApiResponse<ConversionResult>.Failure("Input file does not exist");

                if (!TryResolveInputFile(request.SubtitlePath, out var subtitlePath))
                    return ApiResponse<ConversionResult>.Failure("Subtitle file does not exist");

                if (!TryResolveOutputPath(request.OutputPath, out var outputPath))
                    return ApiResponse<ConversionResult>.Failure("Output path is not allowed");

                var inputMedia = new MediaFile(inputPath);

                var settings = new SubtitleSettings
                {
                    SubtitlePath = subtitlePath,
                    HardEmbed = request.HardEmbed,
                    Language = request.Language,
                    FontName = request.FontName,
                    FontSize = request.FontSize
                };

                var result = await _ffmpegService.EmbedSubtitlesAsync(inputMedia, outputPath, settings);

                _logger.LogInformation(
                    "Subtitle embedding completed ({Mode}): {Input} -> {Output}",
                    request.HardEmbed ? "hard" : "soft",
                    request.InputPath,
                    request.OutputPath);

                return ApiResponse<ConversionResult>.Success(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Subtitle embedding failed for {InputPath}", request.InputPath);
                return ApiResponse<ConversionResult>.Failure(ex.Message);
            }
        }

        /// <summary>
        /// Extracts thumbnail images from a video file at specified timestamps
        /// or evenly distributed across its duration.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when request is null.</exception>
        public async Task<ApiResponse<ThumbnailResult>> ExtractThumbnailsAsync(ThumbnailRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            try
            {
                if (!TryResolveInputFile(request.InputPath, out var inputPath))
                    return ApiResponse<ThumbnailResult>.Failure("Input file does not exist");

                if (!TryResolveOutputPath(request.OutputPattern, out var outputPattern))
                    return ApiResponse<ThumbnailResult>.Failure("Output path is not allowed");

                var inputMedia = new MediaFile(inputPath);

                var settings = new ThumbnailSettings
                {
                    Count = request.Count,
                    Width = request.Width,
                    Height = request.Height,
                    Format = string.Equals(request.Format, "png", StringComparison.OrdinalIgnoreCase)
                        ? ThumbnailFormat.Png
                        : ThumbnailFormat.Jpeg
                };

                foreach (var ts in request.TimestampsSeconds)
                    settings.Times.Add(TimeSpan.FromSeconds(ts));

                var result = await _ffmpegService.ExtractThumbnailsAsync(inputMedia, outputPattern, settings);

                _logger.LogInformation(
                    "Thumbnail extraction completed: {Count} thumbnails from {Input}",
                    result.Thumbnails.Count,
                    request.InputPath);

                return ApiResponse<ThumbnailResult>.Success(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Thumbnail extraction failed for {InputPath}", request.InputPath);
                return ApiResponse<ThumbnailResult>.Failure(ex.Message);
            }
        }

        /// <summary>
        /// Extracts audio from a video file and saves as a standalone audio file.
        /// Supports multiple audio codecs (MP3, AAC, OPUS, FLAC) and configurable bitrate.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when request is null.</exception>
        public async Task<ApiResponse<ConversionResult>> ExtractAudioAsync(AudioExtractRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            try
            {
                if (!TryResolveInputFile(request.InputPath, out var inputPath))
                    return ApiResponse<ConversionResult>.Failure("Input file does not exist");

                if (!TryResolveOutputPath(request.OutputPath, out var outputPath))
                    return ApiResponse<ConversionResult>.Failure("Output path is not allowed");

                var inputMedia = new MediaFile(inputPath);

                // Map string audio codec to enum
                if (!Enum.TryParse<AudioCodec>(request.AudioCodec, true, out var audioCodec))
                {
                    _logger.LogWarning("Invalid audio codec specified: {AudioCodec}, defaulting to MP3", request.AudioCodec);
                    audioCodec = AudioCodec.MP3;
                }

                var result = await _ffmpegService.ExtractAudioAsync(
                    inputMedia,
                    outputPath,
                    audioCodec,
                    request.AudioBitrate
                );

                _logger.LogInformation(
                    "Audio extraction completed: {Input} -> {Output} ({Codec} @ {Bitrate}kbps)",
                    request.InputPath,
                    request.OutputPath,
                    audioCodec,
                    request.AudioBitrate
                );

                return ApiResponse<ConversionResult>.Success(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Audio extraction failed for {InputPath}", request.InputPath);
                return ApiResponse<ConversionResult>.Failure(ex.Message);
            }
        }

        /// <summary>
        /// Probes a media file and returns its metadata using ffprobe.
        /// </summary>
        /// <param name="path">Path to the media file to probe.</param>
        /// <returns>Media file information including duration, bitrate, codecs, and resolution.</returns>
        [HttpGet(ProbeRoute)]
        public ApiResponse<MediaFile> Probe([FromQuery] string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    _logger.LogWarning("Probe request with missing path parameter");
                    return ApiResponse<MediaFile>.Failure(PathParameterRequired, StatusCodeBadRequest);
                }

                if (!TryResolveInputFile(path, out var resolvedPath))
                {
                    return ApiResponse<MediaFile>.Failure(FileNotFound, StatusCodeNotFound);
                }

                // Probe the media file
                var probeResult = _mediaProbeService.Probe(resolvedPath);

                // Create MediaFile from probe result
                var mediaFile = new MediaFile(resolvedPath);
                mediaFile.Duration = probeResult.Duration;
                mediaFile.Bitrate = probeResult.Bitrate;

                // Extract video and audio information from streams
                foreach (var stream in probeResult.Streams)
                {
                    if (stream.Width.HasValue && stream.Height.HasValue)
                    {
                        mediaFile.Width = stream.Width.Value;
                        mediaFile.Height = stream.Height.Value;
                        mediaFile.VideoCodec = stream.Codec;
                    }
                    else if (stream.Channels.HasValue)
                    {
                        mediaFile.AudioChannels = stream.Channels.Value;
                        mediaFile.AudioCodec = stream.Codec;
                    }
                }

                _logger.LogInformation("Media probe completed successfully for: {Path}", path);
                return ApiResponse<MediaFile>.Ok(mediaFile, MediaFileProbedSuccessfully);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Media probe failed for path: {Path}", path);
                return ApiResponse<MediaFile>.Failure(ex.Message, StatusCodeInternalServerError);
            }
        }
    }
}
