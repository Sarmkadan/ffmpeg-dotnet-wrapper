using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using FluentAssertions;

using Microsoft.Extensions.Logging.Abstractions;

using Moq;

using FFmpegDotnetWrapper.Events;

using Xunit;

namespace FFmpegDotnetWrapper.BackgroundJobs.Tests;

/// <summary>
/// Tests for <see cref="BackgroundJobService"/> covering dispatch of queued work, cancellation before start, and priority ordering.
/// </summary>
public class BackgroundJobTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

    private static BackgroundJobService CreateService()
    {
        var eventPublisher = new Mock<IEventPublisher>();
        eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<FFmpegEvent>()))
            .Returns(Task.CompletedTask);

        return new BackgroundJobService(
            new NullLogger<BackgroundJobService>(),
            eventPublisher.Object,
            new JobQueue(new NullLogger<JobQueue>()));
    }

    /// <summary>
    /// Polls the job until it reaches the expected state or the timeout elapses.
    /// </summary>
    private static async Task<BackgroundJob> WaitForStateAsync(BackgroundJobService service, string jobId, JobState expected)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (true)
        {
            var job = await service.GetJobAsync(jobId);
            if (job != null && job.State == expected)
                return job;

            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Job {jobId} did not reach {expected}; last state {job?.State}");

            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task EnqueueJob_WhenWorkCompletes_MarksJobCompleted()
    {
        // Arrange
        var service = CreateService();
        var ran = false;

        // Act
        var jobId = service.EnqueueJob("work", _ =>
        {
            ran = true;
            return Task.CompletedTask;
        });

        // Assert
        var job = await WaitForStateAsync(service, jobId, JobState.Completed);
        ran.Should().BeTrue();
        job.CompletedAt.Should().NotBeNull();
        job.ProgressPercentage.Should().Be(100);
    }

    [Fact]
    public async Task EnqueueJob_WhenTwoJobsEnqueued_BothComplete()
    {
        // Arrange
        var service = CreateService();

        // Act
        var first = service.EnqueueJob("first", _ => Task.CompletedTask);
        var second = service.EnqueueJob("second", _ => Task.CompletedTask);

        // Assert
        await WaitForStateAsync(service, first, JobState.Completed);
        await WaitForStateAsync(service, second, JobState.Completed);
    }

    [Fact]
    public async Task CancelJobAsync_WhenJobIsStillQueued_MarksJobCancelled()
    {
        // Arrange: a blocker occupies the single dispatch slot so the next job stays queued.
        var service = CreateService();
        var blockerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBlocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockerId = service.EnqueueJob("blocker", async _ =>
        {
            blockerStarted.SetResult();
            await releaseBlocker.Task;
        });
        await blockerStarted.Task.WaitAsync(WaitTimeout);

        var queuedRan = false;
        var queuedId = service.EnqueueJob("queued", _ =>
        {
            queuedRan = true;
            return Task.CompletedTask;
        });

        // Act
        var cancelled = await service.CancelJobAsync(queuedId);
        releaseBlocker.SetResult();

        // Assert
        cancelled.Should().BeTrue();
        await WaitForStateAsync(service, blockerId, JobState.Completed);

        var job = await service.GetJobAsync(queuedId);
        job.Should().NotBeNull();
        job!.State.Should().Be(JobState.Cancelled);
        job.CompletedAt.Should().NotBeNull();
        queuedRan.Should().BeFalse();
    }

    [Fact]
    public async Task EnqueueJob_WhenHighPriorityEnqueuedAfterLow_HighPriorityStartsFirst()
    {
        // Arrange: hold the single dispatch slot so both candidates are waiting in the queue together.
        var service = CreateService();
        var blockerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBlocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.EnqueueJob("blocker", async _ =>
        {
            blockerStarted.SetResult();
            await releaseBlocker.Task;
        }, priority: JobPriority.Normal);
        await blockerStarted.Task.WaitAsync(WaitTimeout);

        var startOrder = new List<string>();
        var order = new object();

        Func<CancellationToken, Task> Record(string name) => _ =>
        {
            lock (order)
                startOrder.Add(name);
            return Task.CompletedTask;
        };

        // Act
        var lowId = service.EnqueueJob("low", Record("low"), priority: JobPriority.Low);
        var highId = service.EnqueueJob("high", Record("high"), priority: JobPriority.High);
        releaseBlocker.SetResult();

        // Assert
        await WaitForStateAsync(service, lowId, JobState.Completed);
        await WaitForStateAsync(service, highId, JobState.Completed);

        lock (order)
            startOrder.Should().Equal("high", "low");
    }
}
