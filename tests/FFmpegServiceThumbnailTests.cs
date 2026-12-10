using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FFmpegDotnetWrapper.Models;
using FFmpegDotnetWrapper.Services;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace FFmpegDotnetWrapper.Tests
{
    public class FFmpegServiceThumbnailTests
    {
        private readonly Mock<ILogger<FFmpegService>> _loggerMock;
        private readonly Mock<IMediaRepository> _mediaRepositoryMock;
        private readonly Mock<IOperationRepository> _operationRepositoryMock;
        private readonly FakeFFmpegProcessRunner _processRunner;
        private readonly FFmpegService _service;
        private readonly string _tempDir;

        public FFmpegServiceThumbnailTests()
        {
            _loggerMock = new Mock<ILogger<FFmpegService>>();
            _mediaRepositoryMock = new Mock<IMediaRepository>();
            _operationRepositoryMock = new Mock<IOperationRepository>();
            _processRunner = new FakeFFmpegProcessRunner();
            _service = new FFmpegService(
                _mediaRepositoryMock.Object,
                _operationRepositoryMock.Object,
                _loggerMock.Object,
                processRunner: _processRunner);

            _tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(_tempDir);
        }

        [Fact]
        public async Task ExtractThumbnailsAsync_WithExplicitTimes_CreatesDistinctOutputPaths()
        {
            // Arrange
            var inputMedia = new MediaFile("input.mp4")
            {
                Duration = TimeSpan.FromSeconds(60)
            };
            var outputPattern = Path.Combine(_tempDir, $"thumb_{FFmpegService.FrameNumberPattern}.jpg");
            var settings = new ThumbnailSettings
            {
                Times = new System.Collections.Generic.List<TimeSpan>
                {
                    TimeSpan.FromSeconds(10),
                    TimeSpan.FromSeconds(20),
                    TimeSpan.FromSeconds(30)
                }
            };

            // Act
            var result = await _service.ExtractThumbnailsAsync(inputMedia, outputPattern, settings, CancellationToken.None);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(3, result.Thumbnails.Count);

            // Verify distinct output paths
            var expectedPaths = new[]
            {
                Path.Combine(_tempDir, "thumb_001.jpg"),
                Path.Combine(_tempDir, "thumb_002.jpg"),
                Path.Combine(_tempDir, "thumb_003.jpg")
            };

            Assert.Equal(expectedPaths, result.Thumbnails.OrderBy(p => p));

            // Verify the process runner was called with the correct arguments
            Assert.Equal(3, _processRunner.Requests.Count);
            for (int i = 0; i < 3; i++)
            {
                var request = _processRunner.Requests[i];
                Assert.Contains($"-ss {settings.Times[i].TotalSeconds}", request.Arguments);
                Assert.Contains($"thumb_{i + 1:D3}.jpg", request.Arguments);
            }
        }

        [Fact]
        public async Task ExtractThumbnailsAsync_WithEvenSpacing_DoesNotCollectUnrelatedFiles()
        {
            // Arrange
            var inputMedia = new MediaFile("input.mp4")
            {
                Duration = TimeSpan.FromSeconds(60)
            };
            var outputPattern = Path.Combine(_tempDir, $"thumb_{FFmpegService.FrameNumberPattern}.jpg");
            var settings = new ThumbnailSettings();

            // Create some unrelated files in the temp directory
            File.WriteAllText(Path.Combine(_tempDir, "unrelated1.jpg"), "test");
            File.WriteAllText(Path.Combine(_tempDir, "unrelated2.jpg"), "test");

            // Act
            var result = await _service.ExtractThumbnailsAsync(inputMedia, outputPattern, settings, CancellationToken.None);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.NotEmpty(result.Thumbnails);

            // Verify that only the generated thumbnails are collected
            var generatedFiles = Directory.GetFiles(_tempDir, "thumb_*.jpg");
            Assert.Equal(generatedFiles.OrderBy(f => f), result.Thumbnails.OrderBy(f => f));

            // Verify that unrelated files are not collected
            Assert.DoesNotContain(Path.Combine(_tempDir, "unrelated1.jpg"), result.Thumbnails);
            Assert.DoesNotContain(Path.Combine(_tempDir, "unrelated2.jpg"), result.Thumbnails);
        }

        public void Dispose()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }
    }
}
