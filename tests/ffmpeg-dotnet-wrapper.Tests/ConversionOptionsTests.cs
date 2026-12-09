namespace FFmpegDotnetWrapper.Tests;

using System;
using System.IO;

using FFmpegDotnetWrapper.Models;

using FluentAssertions;

using Xunit;

public class ConversionOptionsTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "conversion-options-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _inputPath;

    public ConversionOptionsTests()
    {
        Directory.CreateDirectory(_tempDir);
        _inputPath = Path.Combine(_tempDir, "input.mp4");
        File.WriteAllText(_inputPath, "stub");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private ConversionOptions CreateValid() => new()
    {
        InputPath = _inputPath,
        OutputPath = Path.Combine(_tempDir, "output.mp4"),
    };

    // Applies one mutation to a valid options object and asserts that Validate throws exactly TException
    // (not a subtype) with the expected ParamName and a message containing the expected fragment.
    private void AssertRejected<TException>(Action<ConversionOptions> mutate, string paramName, string messageFragment)
        where TException : ArgumentException
    {
        var options = CreateValid();
        mutate(options);

        Action act = () => options.Validate();

        var exception = act.Should().Throw<TException>().Which;
        exception.GetType().Should().Be(typeof(TException));
        exception.ParamName.Should().Be(paramName);
        exception.Message.Should().Contain(messageFragment);
    }

    private void AssertAccepted(Action<ConversionOptions> mutate)
    {
        var options = CreateValid();
        mutate(options);

        Action act = () => options.Validate();

        act.Should().NotThrow();
    }

    [Fact]
    public void Validate_WhenOptionsAreValid_DoesNotThrow()
    {
        AssertAccepted(_ => { });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WhenInputPathNotSet_ThrowsArgumentForInputPath(string? inputPath)
    {
        AssertRejected<ArgumentException>(o => o.InputPath = inputPath, "InputPath", "InputPath must be set");
    }

    [Fact]
    public void Validate_WhenInputFileDoesNotExist_ThrowsArgumentForInputPath()
    {
        var missing = Path.Combine(_tempDir, "missing.mp4");

        AssertRejected<ArgumentException>(o => o.InputPath = missing, "InputPath", "InputPath does not exist");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Validate_WhenOutputPathNotSet_ThrowsArgumentForOutputPath(string? outputPath)
    {
        AssertRejected<ArgumentException>(o => o.OutputPath = outputPath, "OutputPath", "OutputPath must be set");
    }

    [Fact]
    public void Validate_WhenOutputDirectoryMissingButCreatable_DoesNotThrow()
    {
        AssertAccepted(o => o.OutputPath = Path.Combine(_tempDir, "nested", "deeper", "output.mp4"));
    }

    [Fact]
    public void Validate_WhenOutputDirectoryCannotBeCreated_ThrowsArgumentForOutputPath()
    {
        // An ancestor of the output directory is a regular file, so the directory can never be created.
        var blocker = Path.Combine(_tempDir, "blocker");
        File.WriteAllText(blocker, "not a directory");

        AssertRejected<ArgumentException>(
            o => o.OutputPath = Path.Combine(blocker, "sub", "output.mp4"),
            "OutputPath",
            "Output directory does not exist and cannot be created");
    }

    [Fact]
    public void Validate_WhenOutputPathIsExistingDirectory_ThrowsArgumentForOutputPath()
    {
        AssertRejected<ArgumentException>(o => o.OutputPath = _tempDir, "OutputPath", "OutputPath is an existing directory");
    }

    [Fact]
    public void Validate_WhenOutputEqualsInput_ThrowsArgumentForOutputPath()
    {
        AssertRejected<ArgumentException>(o => o.OutputPath = _inputPath, "OutputPath", "OutputPath must differ from InputPath");
    }

    [Fact]
    public void Validate_WhenVideoBitrateAndCrfBothSet_ThrowsMutuallyExclusive()
    {
        AssertRejected<ArgumentException>(o =>
        {
            o.VideoBitrateKbps = 2000;
            o.Crf = 23;
        }, "VideoBitrateKbps", "mutually exclusive");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-5000)]
    [InlineData(FFmpegDotnetWrapper.Constants.FFmpegConstants.MinBitrate - 1)]
    [InlineData(FFmpegDotnetWrapper.Constants.FFmpegConstants.MaxBitrate + 1)]
    public void Validate_WhenVideoBitrateOutOfRangeOrNegative_ThrowsOutOfRangeForVideoBitrate(int bitrate)
    {
        AssertRejected<ArgumentOutOfRangeException>(
            o => o.VideoBitrateKbps = bitrate, "VideoBitrateKbps", "VideoBitrateKbps must be between");
    }

    [Theory]
    [InlineData(FFmpegDotnetWrapper.Constants.FFmpegConstants.MinBitrate)]
    [InlineData(FFmpegDotnetWrapper.Constants.FFmpegConstants.MaxBitrate)]
    public void Validate_WhenVideoBitrateAtBounds_DoesNotThrow(int bitrate)
    {
        AssertAccepted(o => o.VideoBitrateKbps = bitrate);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    public void Validate_WhenCrfOutOfRange_ThrowsOutOfRangeForCrf(int crf)
    {
        AssertRejected<ArgumentOutOfRangeException>(o => o.Crf = crf, "Crf", "Crf must be between 0 and 51");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public void Validate_WhenCrfAtBounds_DoesNotThrow(int crf)
    {
        AssertAccepted(o => o.Crf = crf);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    [InlineData(1281)]
    public void Validate_WhenWidthNotPositiveEven_ThrowsOutOfRangeForWidth(int width)
    {
        AssertRejected<ArgumentOutOfRangeException>(o => o.Width = width, "Width", "Width must be a positive even number");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    [InlineData(721)]
    public void Validate_WhenHeightNotPositiveEven_ThrowsOutOfRangeForHeight(int height)
    {
        AssertRejected<ArgumentOutOfRangeException>(o => o.Height = height, "Height", "Height must be a positive even number");
    }

    [Fact]
    public void Validate_WhenResolutionIsPositiveAndEven_DoesNotThrow()
    {
        AssertAccepted(o =>
        {
            o.Width = 1280;
            o.Height = 720;
        });
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-30.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Validate_WhenFrameRateInvalid_ThrowsOutOfRangeForFrameRate(double frameRate)
    {
        AssertRejected<ArgumentOutOfRangeException>(
            o => o.FrameRate = frameRate, "FrameRate", "FrameRate must be a finite number greater than zero");
    }

    [Fact]
    public void Validate_WhenFrameRateIsFractional_DoesNotThrow()
    {
        AssertAccepted(o => o.FrameRate = 23.976);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-128)]
    public void Validate_WhenAudioBitrateNotPositive_ThrowsOutOfRangeForAudioBitrate(int bitrate)
    {
        AssertRejected<ArgumentOutOfRangeException>(
            o => o.AudioBitrateKbps = bitrate, "AudioBitrateKbps", "AudioBitrateKbps must be positive");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-44100)]
    public void Validate_WhenAudioSampleRateNotPositive_ThrowsOutOfRangeForAudioSampleRate(int sampleRate)
    {
        AssertRejected<ArgumentOutOfRangeException>(
            o => o.AudioSampleRate = sampleRate, "AudioSampleRate", "AudioSampleRate must be positive");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void Validate_WhenAudioChannelsNotPositive_ThrowsOutOfRangeForAudioChannels(int channels)
    {
        AssertRejected<ArgumentOutOfRangeException>(
            o => o.AudioChannels = channels, "AudioChannels", "AudioChannels must be positive");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WhenVideoCodecEmptyWhenSpecified_ThrowsArgumentForVideoCodec(string codec)
    {
        AssertRejected<ArgumentException>(o => o.VideoCodec = codec, "VideoCodec", "VideoCodec must not be empty");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WhenAudioCodecEmptyWhenSpecified_ThrowsArgumentForAudioCodec(string codec)
    {
        AssertRejected<ArgumentException>(o => o.AudioCodec = codec, "AudioCodec", "AudioCodec must not be empty");
    }

    [Fact]
    public void Validate_WhenCodecsAreNull_DoesNotThrow()
    {
        AssertAccepted(_ => { });
    }

    [Theory]
    [InlineData("libx264", "aac")]
    [InlineData("hevc", "libmp3lame")]
    [InlineData("LIBX264", "AAC")]
    public void Validate_WhenCodecsSupportedByMp4_DoesNotThrow(string videoCodec, string audioCodec)
    {
        AssertAccepted(o =>
        {
            o.VideoCodec = videoCodec;
            o.AudioCodec = audioCodec;
        });
    }

    [Theory]
    [InlineData("vp9")]
    [InlineData("mpeg2video")]
    public void Validate_WhenVideoCodecUnsupportedByMp4_ThrowsArgumentForVideoCodec(string videoCodec)
    {
        AssertRejected<ArgumentException>(
            o => o.VideoCodec = videoCodec, "VideoCodec", $"VideoCodec '{videoCodec}' is not supported in the .mp4 container");
    }

    [Fact]
    public void Validate_WhenAudioCodecUnsupportedByMp4_ThrowsArgumentForAudioCodec()
    {
        AssertRejected<ArgumentException>(
            o => o.AudioCodec = "libopus", "AudioCodec", "AudioCodec 'libopus' is not supported in the .mp4 container");
    }

    [Fact]
    public void Validate_WhenWebmWithH264_ThrowsArgumentForVideoCodec()
    {
        AssertRejected<ArgumentException>(o =>
        {
            o.OutputPath = Path.Combine(_tempDir, "output.webm");
            o.VideoCodec = "libx264";
        }, "VideoCodec", "is not supported in the .webm container");
    }

    [Fact]
    public void Validate_WhenWebmWithAac_ThrowsArgumentForAudioCodec()
    {
        AssertRejected<ArgumentException>(o =>
        {
            o.OutputPath = Path.Combine(_tempDir, "output.webm");
            o.AudioCodec = "aac";
        }, "AudioCodec", "is not supported in the .webm container");
    }

    [Fact]
    public void Validate_WhenWebmWithVp9AndOpus_DoesNotThrow()
    {
        AssertAccepted(o =>
        {
            o.OutputPath = Path.Combine(_tempDir, "output.webm");
            o.VideoCodec = "libvpx-vp9";
            o.AudioCodec = "libopus";
        });
    }

    [Fact]
    public void Validate_WhenMkvWithVp9AndOpus_DoesNotThrow()
    {
        AssertAccepted(o =>
        {
            o.OutputPath = Path.Combine(_tempDir, "output.mkv");
            o.VideoCodec = "vp9";
            o.AudioCodec = "libopus";
        });
    }

    [Fact]
    public void Validate_WhenContainerExtensionUppercase_AppliesContainerRules()
    {
        AssertRejected<ArgumentException>(o =>
        {
            o.OutputPath = Path.Combine(_tempDir, "output.WEBM");
            o.VideoCodec = "h264";
        }, "VideoCodec", "is not supported in the .WEBM container");
    }

    [Fact]
    public void Validate_WhenContainerUnknown_SkipsCodecCompatibilityCheck()
    {
        AssertAccepted(o =>
        {
            o.OutputPath = Path.Combine(_tempDir, "output.avi");
            o.VideoCodec = "mjpeg";
            o.AudioCodec = "pcm_s16le";
        });
    }

    [Fact]
    public void Validate_WhenStartTimeNegative_ThrowsOutOfRangeForStartTime()
    {
        AssertRejected<ArgumentOutOfRangeException>(
            o => o.StartTime = TimeSpan.FromSeconds(-1), "StartTime", "StartTime must not be negative");
    }

    [Fact]
    public void Validate_WhenEndTimeEqualsStartTime_ThrowsOutOfRangeForEndTime()
    {
        AssertRejected<ArgumentOutOfRangeException>(o =>
        {
            o.StartTime = TimeSpan.FromSeconds(10);
            o.EndTime = TimeSpan.FromSeconds(10);
        }, "EndTime", "must be after StartTime");
    }

    [Fact]
    public void Validate_WhenEndTimeBeforeStartTime_ThrowsOutOfRangeForEndTime()
    {
        AssertRejected<ArgumentOutOfRangeException>(o =>
        {
            o.StartTime = TimeSpan.FromSeconds(10);
            o.EndTime = TimeSpan.FromSeconds(5);
        }, "EndTime", "must be after StartTime");
    }

    [Fact]
    public void Validate_WhenEndTimeZeroWithoutStartTime_ThrowsOutOfRangeForEndTime()
    {
        // StartTime defaults to zero, so an EndTime of zero is an empty range.
        AssertRejected<ArgumentOutOfRangeException>(o => o.EndTime = TimeSpan.Zero, "EndTime", "must be after StartTime");
    }

    [Fact]
    public void Validate_WhenTimeRangeWithinDuration_DoesNotThrow()
    {
        AssertAccepted(o =>
        {
            o.StartTime = TimeSpan.FromSeconds(5);
            o.EndTime = TimeSpan.FromSeconds(60);
            o.SourceDuration = TimeSpan.FromSeconds(60);
        });
    }

    [Fact]
    public void Validate_WhenSourceDurationNotPositive_ThrowsOutOfRangeForSourceDuration()
    {
        AssertRejected<ArgumentOutOfRangeException>(
            o => o.SourceDuration = TimeSpan.Zero, "SourceDuration", "SourceDuration must be greater than zero");
    }

    [Fact]
    public void Validate_WhenStartTimeAtOrAfterSourceDuration_ThrowsOutOfRangeForStartTime()
    {
        AssertRejected<ArgumentOutOfRangeException>(o =>
        {
            o.StartTime = TimeSpan.FromSeconds(60);
            o.SourceDuration = TimeSpan.FromSeconds(60);
        }, "StartTime", "StartTime (00:01:00) exceeds the source duration");
    }

    [Fact]
    public void Validate_WhenEndTimeAfterSourceDuration_ThrowsOutOfRangeForEndTime()
    {
        AssertRejected<ArgumentOutOfRangeException>(o =>
        {
            o.EndTime = TimeSpan.FromSeconds(61);
            o.SourceDuration = TimeSpan.FromSeconds(60);
        }, "EndTime", "EndTime (00:01:01) exceeds the source duration");
    }

    [Fact]
    public void Validate_WhenDurationUnknown_DoesNotCheckTimeRangeAgainstDuration()
    {
        AssertAccepted(o =>
        {
            o.StartTime = TimeSpan.FromHours(10);
            o.EndTime = TimeSpan.FromHours(11);
        });
    }

    [Fact]
    public void Validate_WhenSeveralRulesViolated_ThrowsForFirstRuleOnly()
    {
        // Validation is ordered (input, output, video, audio, codecs, time range); the first failure wins.
        var options = new ConversionOptions
        {
            InputPath = null,
            OutputPath = Path.Combine(_tempDir, "output.mp4"),
            Crf = 60,
            VideoCodec = ""
        };

        Action act = () => options.Validate();

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("InputPath");
    }
}
