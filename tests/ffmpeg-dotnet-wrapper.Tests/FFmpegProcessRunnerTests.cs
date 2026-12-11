// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using FFmpegDotnetWrapper.Models;
using FFmpegDotnetWrapper.Services;

using FluentAssertions;

using Xunit;

namespace FFmpegDotnetWrapper.Tests;

/// <summary>
/// Behavioural tests for <see cref="FFmpegProcessRunner"/> that launch POSIX shell stand-ins for ffmpeg.
/// On Windows the tests return early (they are not reported as skipped, because xUnit 2.9 has no
/// runtime skip).
/// </summary>
public class FFmpegProcessRunnerTests : IDisposable
{
    private readonly FakeFfmpegBinary _binaries = new();

    public void Dispose() => _binaries.Dispose();

    private static bool IsUnsupportedPlatform => OperatingSystem.IsWindows();

    private static FFmpegProcessRequest Request(
        string fileName,
        TimeSpan? timeout = null,
        TimeSpan totalDuration = default,
        bool parseProgress = false,
        string operationId = "op-1") => new()
    {
        FileName = fileName,
        Arguments = string.Empty,
        Timeout = timeout,
        TotalDuration = totalDuration,
        ParseProgressFromStdOut = parseProgress,
        OperationId = operationId,
    };

    /// <summary>Synchronous progress sink, so report order is deterministic.</summary>
    private sealed class RecordingProgress : IProgress<FFmpegProgressUpdate>
    {
        public List<FFmpegProgressUpdate> Updates { get; } = new();

        public void Report(FFmpegProgressUpdate value) => Updates.Add(value);
    }

    [Fact]
    public async Task RunAsync_WhenProgressBlocksAreWritten_ReportsOneUpdatePerBlockInOrder()
    {
        if (IsUnsupportedPlatform) return;

        var stdout = string.Join('\n',
            "frame=50",
            "fps=25.0",
            "total_size=4096",
            "out_time_us=2000000",
            "bitrate=1234.5kbits/s",
            "speed=2.0x",
            "progress=continue",
            "frame=125",
            "fps=31.5",
            "total_size=8192",
            "out_time_us=5000000",
            "bitrate=1234.5kbits/s",
            "speed=2.0x",
            "progress=end");
        var ffmpeg = _binaries.CreateScript("ffmpeg", stdout);
        var progress = new RecordingProgress();
        var runner = new FFmpegProcessRunner();

        var result = await runner.RunAsync(
            Request(ffmpeg, totalDuration: TimeSpan.FromSeconds(10), parseProgress: true),
            progress);

        result.Success.Should().BeTrue();
        progress.Updates.Should().HaveCount(2);

        var first = progress.Updates[0];
        first.OperationId.Should().Be("op-1");
        first.ProcessedDuration.Should().Be(TimeSpan.FromSeconds(2));
        first.TotalDuration.Should().Be(TimeSpan.FromSeconds(10));
        first.ProgressPercentage.Should().BeApproximately(20.0, 0.001);
        first.BitrateKbps.Should().BeApproximately(1234.5, 0.001);
        first.EncodingSpeed.Should().BeApproximately(2.0, 0.001);
        first.FramesProcessed.Should().Be(50);
        first.FramesPerSecond.Should().BeApproximately(25.0, 0.001);
        first.OutputSizeBytes.Should().Be(4096);

        var second = progress.Updates[1];
        second.ProcessedDuration.Should().Be(TimeSpan.FromSeconds(5));
        second.ProgressPercentage.Should().BeApproximately(50.0, 0.001);
        second.FramesProcessed.Should().Be(125);
        second.FramesPerSecond.Should().BeApproximately(31.5, 0.001);
        second.OutputSizeBytes.Should().Be(8192);
    }

    [Fact]
    public async Task RunAsync_WhenProgressFieldsAreNotAvailable_ParsesThemAsZero()
    {
        if (IsUnsupportedPlatform) return;

        var stdout = string.Join('\n',
            "out_time_us=N/A",
            "bitrate=N/A",
            "speed=N/A",
            "progress=continue");
        var ffmpeg = _binaries.CreateScript("ffmpeg", stdout);
        var progress = new RecordingProgress();
        var runner = new FFmpegProcessRunner();

        await runner.RunAsync(
            Request(ffmpeg, totalDuration: TimeSpan.FromSeconds(10), parseProgress: true),
            progress);

        progress.Updates.Should().HaveCount(1);
        var update = progress.Updates[0];
        update.ProcessedDuration.Should().Be(TimeSpan.Zero);
        update.ProgressPercentage.Should().Be(0.0);
        update.BitrateKbps.Should().Be(0.0);
        update.EncodingSpeed.Should().Be(0.0);
    }

    [Fact]
    public async Task RunAsync_WhenExitCodeIsNonZero_ReportsFailureWithStderrTail()
    {
        if (IsUnsupportedPlatform) return;

        var ffmpeg = _binaries.CreateScript(
            "ffmpeg",
            stdout: "",
            exitCode: 3,
            extraShellLines: "echo 'Invalid data found when processing input' >&2");
        var runner = new FFmpegProcessRunner();

        var result = await runner.RunAsync(Request(ffmpeg), progress: null);

        result.ExitCode.Should().Be(3);
        result.Success.Should().BeFalse();
        result.TimedOut.Should().BeFalse();
        result.WasCancelled.Should().BeFalse();
        result.StdErrTail.Should().Contain("Invalid data found when processing input");
    }

    [Fact]
    public async Task RunAsync_WhenStderrExceedsCap_RetainsOnlyBoundedTailEndingWithLastLine()
    {
        if (IsUnsupportedPlatform) return;

        // ~2000 lines of ~90 chars each is well over the 64 KB retention cap.
        var ffmpeg = _binaries.CreateScript(
            "ffmpeg",
            stdout: "",
            extraShellLines:
                "i=0; while [ $i -lt 2000 ]; do echo \"stderr line $i padding padding padding padding padding padding padding padding padding\" >&2; i=$((i+1)); done");
        var runner = new FFmpegProcessRunner();

        var result = await runner.RunAsync(Request(ffmpeg), progress: null);

        result.StdErrTail.Length.Should().BeLessThanOrEqualTo(64 * 1024);
        result.StdErrTail.Should().Contain("stderr line 1999");
        result.StdErrTail.Should().NotContain("stderr line 0 ");
    }

    [Fact]
    public async Task RunAsync_WhenTimeoutElapses_ReportsTimedOutNotCancelled()
    {
        if (IsUnsupportedPlatform) return;

        // "exec" replaces the shell with sleep, so no orphaned child keeps the stdout/stderr pipes open.
        var ffmpeg = _binaries.CreateScript("ffmpeg", stdout: "", extraShellLines: "exec sleep 30");
        var runner = new FFmpegProcessRunner();

        var result = await runner.RunAsync(
            Request(ffmpeg, timeout: TimeSpan.FromMilliseconds(300)),
            progress: null);

        result.TimedOut.Should().BeTrue();
        result.WasCancelled.Should().BeFalse();
        result.Success.Should().BeFalse();
        result.ExecutionTime.Should().BeLessThan(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task RunAsync_WhenCallerCancels_ReportsWasCancelledAndGracefulExit()
    {
        if (IsUnsupportedPlatform) return;

        // Blocks until a byte arrives on stdin (the 'q' sent on cancellation), then exits cleanly.
        var ffmpeg = _binaries.CreateScript(
            "ffmpeg",
            stdout: "",
            extraShellLines: "dd bs=1 count=1 >/dev/null 2>&1");
        var runner = new FFmpegProcessRunner();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        var result = await runner.RunAsync(Request(ffmpeg), progress: null, cts.Token);

        result.WasCancelled.Should().BeTrue();
        result.TimedOut.Should().BeFalse();
        // Exit code 0 proves the script ended on its own from 'q', not via Kill after the 5 s grace period.
        result.ExitCode.Should().Be(0);
        result.ExecutionTime.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }
}
