using System;

using FFmpegDotnetWrapper.Api.DTOs;

using Xunit;

namespace FFmpegDotnetWrapper.Tests;

public class ApiRequestTests
{
    [Fact]
    public void TranscodeRequest_HasDefaultValues()
    {
        // Arrange & Act
        var request = new TranscodeRequest();

        // Assert
        Assert.NotNull(request.RequestId);
        Assert.NotEqual(Guid.Empty, Guid.Parse(request.RequestId));
        Assert.InRange(request.CreatedAt, DateTime.UtcNow.AddSeconds(-5), DateTime.UtcNow.AddSeconds(5));
        Assert.Null(request.CorrelationId);
        Assert.Null(request.TenantId);
        Assert.Equal(string.Empty, request.InputPath);
        Assert.Equal(string.Empty, request.OutputPath);
        Assert.Equal("mp4", request.OutputFormat);
        Assert.Null(request.Codec);
        Assert.Null(request.Bitrate);
        Assert.Null(request.Quality);
    }

    [Fact]
    public void TranscodeRequest_CanSetAndGetProperties()
    {
        // Arrange
        var request = new TranscodeRequest
        {
            RequestId = "test-request-id",
            CreatedAt = new DateTime(2023, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            CorrelationId = "test-correlation-id",
            TenantId = "test-tenant-id",
            InputPath = "/test/input.mp4",
            OutputPath = "/test/output.mp4",
            OutputFormat = "mkv",
            Codec = "h265",
            Bitrate = 2500,
            Quality = 23
        };

        // Act & Assert
        Assert.Equal("test-request-id", request.RequestId);
        Assert.Equal(new DateTime(2023, 1, 1, 12, 0, 0, DateTimeKind.Utc), request.CreatedAt);
        Assert.Equal("test-correlation-id", request.CorrelationId);
        Assert.Equal("test-tenant-id", request.TenantId);
        Assert.Equal("/test/input.mp4", request.InputPath);
        Assert.Equal("/test/output.mp4", request.OutputPath);
        Assert.Equal("mkv", request.OutputFormat);
        Assert.Equal("h265", request.Codec);
        Assert.Equal(2500, request.Bitrate);
        Assert.Equal(23, request.Quality);
    }

    [Fact]
    public void TranscodeRequest_CanSetNullablePropertiesToNull()
    {
        // Arrange
        var request = new TranscodeRequest
        {
            RequestId = "test-request-id",
            CreatedAt = new DateTime(2023, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            CorrelationId = null,
            TenantId = null,
            InputPath = "/test/input.mp4",
            OutputPath = "/test/output.mp4",
            OutputFormat = "mkv",
            Codec = null,
            Bitrate = null,
            Quality = null
        };

        // Act & Assert
        Assert.Equal("test-request-id", request.RequestId);
        Assert.Equal(new DateTime(2023, 1, 1, 12, 0, 0, DateTimeKind.Utc), request.CreatedAt);
        Assert.Null(request.CorrelationId);
        Assert.Null(request.TenantId);
        Assert.Equal("/test/input.mp4", request.InputPath);
        Assert.Equal("/test/output.mp4", request.OutputPath);
        Assert.Equal("mkv", request.OutputFormat);
        Assert.Null(request.Codec);
        Assert.Null(request.Bitrate);
        Assert.Null(request.Quality);
    }

    [Fact]
    public void TranscodeRequest_Guard_ThrowsOnNullInputPath()
    {
        // Arrange
        var request = new TranscodeRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.InputPath = null!);
    }

    [Fact]
    public void TranscodeRequest_Guard_ThrowsOnNullOutputPath()
    {
        // Arrange
        var request = new TranscodeRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.OutputPath = null!);
    }

    [Fact]
    public void TranscodeRequest_Guard_ThrowsOnNullOutputFormat()
    {
        // Arrange
        var request = new TranscodeRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.OutputFormat = null!);
    }

    [Fact]
    public void TranscodeRequest_Guard_AllowsNullCodec()
    {
        // Arrange
        var request = new TranscodeRequest();

        // Act
        request.Codec = null;

        // Assert
        Assert.Null(request.Codec);
    }

    [Fact]
    public void TranscodeRequest_Validation_RequiresInputPath()
    {
        // Arrange
        var request = new TranscodeRequest
        {
            RequestId = "test-request-id",
            CreatedAt = new DateTime(2023, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            InputPath = string.Empty, // Empty string should trigger validation
            OutputPath = "/test/output.mp4"
        };

        // Act & Assert
        Assert.Throws<System.ComponentModel.DataAnnotations.ValidationException>(() =>
        {
            // Trigger validation by trying to validate the object
            var context = new System.ComponentModel.DataAnnotations.ValidationContext(request);
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, context, validateAllProperties: true);
        });
    }

    [Fact]
    public void TranscodeRequest_Validation_RequiresOutputPath()
    {
        // Arrange
        var request = new TranscodeRequest
        {
            RequestId = "test-request-id",
            CreatedAt = new DateTime(2023, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            InputPath = "/test/input.mp4",
            OutputPath = string.Empty // Empty string should trigger validation
        };

        // Act & Assert
        Assert.Throws<System.ComponentModel.DataAnnotations.ValidationException>(() =>
        {
            // Trigger validation by trying to validate the object
            var context = new System.ComponentModel.DataAnnotations.ValidationContext(request);
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, context, validateAllProperties: true);
        });
    }

    [Fact]
    public void TranscodeRequest_Validation_BitrateRange()
    {
        // Arrange
        var request = new TranscodeRequest
        {
            RequestId = "test-request-id",
            CreatedAt = new DateTime(2023, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            InputPath = "/test/input.mp4",
            OutputPath = "/test/output.mp4",
            Bitrate = 0 // Below minimum of 1
        };

        // Act & Assert
        Assert.Throws<System.ComponentModel.DataAnnotations.ValidationException>(() =>
        {
            // Trigger validation by trying to validate the object
            var context = new System.ComponentModel.DataAnnotations.ValidationContext(request);
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, context, validateAllProperties: true);
        });
    }

    [Fact]
    public void TranscodeRequest_Validation_QualityRange()
    {
        // Arrange
        var request = new TranscodeRequest
        {
            RequestId = "test-request-id",
            CreatedAt = new DateTime(2023, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            InputPath = "/test/input.mp4",
            OutputPath = "/test/output.mp4",
            Quality = 52 // Above maximum of 51
        };

        // Act & Assert
        Assert.Throws<System.ComponentModel.DataAnnotations.ValidationException>(() =>
        {
            // Trigger validation by trying to validate the object
            var context = new System.ComponentModel.DataAnnotations.ValidationContext(request);
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, context, validateAllProperties: true);
        });
    }

    [Fact]
    public void TrimRequest_Guard_ThrowsOnNullInputPath()
    {
        // Arrange
        var request = new TrimRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.InputPath = null!);
    }

    [Fact]
    public void TrimRequest_Guard_ThrowsOnNullOutputPath()
    {
        // Arrange
        var request = new TrimRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.OutputPath = null!);
    }

    [Fact]
    public void TrimRequest_Guard_AllowsNullOptionalProperties()
    {
        // Arrange
        var request = new TrimRequest();

        // Act
        request.StartTime = null;
        request.EndTime = null;
        request.Duration = null;

        // Assert
        Assert.Null(request.StartTime);
        Assert.Null(request.EndTime);
        Assert.Null(request.Duration);
    }

    [Fact]
    public void MergeRequest_Guard_ThrowsOnNullInputPaths()
    {
        // Arrange
        var request = new MergeRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.InputPaths = null!);
    }

    [Fact]
    public void MergeRequest_Guard_ThrowsOnNullOutputPath()
    {
        // Arrange
        var request = new MergeRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.OutputPath = null!);
    }

    [Fact]
    public void WatermarkRequest_Guard_ThrowsOnNullInputPath()
    {
        // Arrange
        var request = new WatermarkRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.InputPath = null!);
    }

    [Fact]
    public void WatermarkRequest_Guard_ThrowsOnNullOutputPath()
    {
        // Arrange
        var request = new WatermarkRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.OutputPath = null!);
    }

    [Fact]
    public void WatermarkRequest_Guard_ThrowsOnNullWatermarkPath()
    {
        // Arrange
        var request = new WatermarkRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.WatermarkPath = null!);
    }

    [Fact]
    public void SubtitleRequest_Guard_ThrowsOnNullInputPath()
    {
        // Arrange
        var request = new SubtitleRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.InputPath = null!);
    }

    [Fact]
    public void SubtitleRequest_Guard_ThrowsOnNullOutputPath()
    {
        // Arrange
        var request = new SubtitleRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.OutputPath = null!);
    }

    [Fact]
    public void SubtitleRequest_Guard_ThrowsOnNullSubtitlePath()
    {
        // Arrange
        var request = new SubtitleRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.SubtitlePath = null!);
    }

    [Fact]
    public void SubtitleRequest_Guard_ThrowsOnNullFontName()
    {
        // Arrange
        var request = new SubtitleRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.FontName = null!);
    }

    [Fact]
    public void SubtitleRequest_Guard_AllowsNullLanguage()
    {
        // Arrange
        var request = new SubtitleRequest();

        // Act
        request.Language = null;

        // Assert
        Assert.Null(request.Language);
    }

    [Fact]
    public void ThumbnailRequest_Guard_ThrowsOnNullInputPath()
    {
        // Arrange
        var request = new ThumbnailRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.InputPath = null!);
    }

    [Fact]
    public void ThumbnailRequest_Guard_ThrowsOnNullOutputPattern()
    {
        // Arrange
        var request = new ThumbnailRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.OutputPattern = null!);
    }

    [Fact]
    public void ThumbnailRequest_Guard_ThrowsOnNullTimestampsSeconds()
    {
        // Arrange
        var request = new ThumbnailRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.TimestampsSeconds = null!);
    }

    [Fact]
    public void ThumbnailRequest_Guard_ThrowsOnNullFormat()
    {
        // Arrange
        var request = new ThumbnailRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.Format = null!);
    }

    [Fact]
    public void AudioExtractRequest_Guard_ThrowsOnNullInputPath()
    {
        // Arrange
        var request = new AudioExtractRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.InputPath = null!);
    }

    [Fact]
    public void AudioExtractRequest_Guard_ThrowsOnNullOutputPath()
    {
        // Arrange
        var request = new AudioExtractRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.OutputPath = null!);
    }

    [Fact]
    public void AudioExtractRequest_Guard_ThrowsOnNullAudioCodec()
    {
        // Arrange
        var request = new AudioExtractRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.AudioCodec = null!);
    }

    [Fact]
    public void ApiRequest_Guard_ThrowsOnNullRequestId()
    {
        // Arrange
        var request = new TranscodeRequest();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => request.RequestId = null!);
    }

    [Fact]
    public void ApiRequest_Guard_AllowsNullCorrelationId()
    {
        // Arrange
        var request = new TranscodeRequest();

        // Act
        request.CorrelationId = null;

        // Assert
        Assert.Null(request.CorrelationId);
    }

    [Fact]
    public void ApiRequest_Guard_AllowsNullTenantId()
    {
        // Arrange
        var request = new TranscodeRequest();

        // Act
        request.TenantId = null;

        // Assert
        Assert.Null(request.TenantId);
    }
}