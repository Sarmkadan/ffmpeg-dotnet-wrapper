namespace FFmpegDotnetWrapper.Tests;

using System;
using System.IO;
using System.Threading.Tasks;

using FFmpegDotnetWrapper.Models;
using FFmpegDotnetWrapper.Services;

using FluentAssertions;

using Xunit;

public class FFmpegProcessRunnerValidationTests
{
    [Fact]
    public async Task RunAsync_WhenConversionOptionsInvalid_ThrowsBeforeStartingProcess()
    {
        // The executable does not exist: if validation ran after Process.Start, the test would fail
        // with a process-start error instead of ArgumentOutOfRangeException.
        var runner = new FFmpegProcessRunner();
        var request = new FFmpegProcessRequest
        {
            FileName = "nonexistent-ffmpeg-binary-for-validation-test",
            Arguments = string.Empty,
            ConversionOptions = new ConversionOptions
            {
                // The test assembly is a file that always exists, so only the Crf rule can fail.
                InputPath = typeof(FFmpegProcessRunnerValidationTests).Assembly.Location,
                OutputPath = Path.Combine(Path.GetTempPath(), "ffmpeg-validation-test-unused.mp4"),
                Crf = 60,
            }
        };

        Func<Task> act = () => runner.RunAsync(request, progress: null);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("Crf");
    }
}
