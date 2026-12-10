// tests/ffmpeg-dotnet-wrapper.Tests/SlidingWindowRateLimiterTests.cs

using System.Threading;
using FFmpegDotnetWrapper.Middleware;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FFmpegDotnetWrapper.Tests;

public class SlidingWindowRateLimiterTests
{
    private static SlidingWindowRateLimiter CreateLimiter() =>
        new(NullLogger<SlidingWindowRateLimiter>.Instance);

    [Fact]
    public void AllowRequest_ShouldDenyRequests_WhenLimitReached()
    {
        var limiter = CreateLimiter();
        limiter.RegisterPolicy(new RateLimitPolicy { PolicyName = "limit", MaxRequests = 3, WindowSeconds = 60 });

        limiter.AllowRequest("client", "limit").Should().BeTrue();
        limiter.AllowRequest("client", "limit").Should().BeTrue();
        limiter.AllowRequest("client", "limit").Should().BeTrue();
        limiter.AllowRequest("client", "limit").Should().BeFalse();
    }

    [Fact]
    public void AllowRequest_ShouldAllowAgain_WhenWindowSlides()
    {
        var limiter = CreateLimiter();
        limiter.RegisterPolicy(new RateLimitPolicy { PolicyName = "slide", MaxRequests = 2, WindowSeconds = 1 });

        limiter.AllowRequest("client", "slide").Should().BeTrue();
        limiter.AllowRequest("client", "slide").Should().BeTrue();
        limiter.AllowRequest("client", "slide").Should().BeFalse();

        Thread.Sleep(1100);

        limiter.AllowRequest("client", "slide").Should().BeTrue();
    }

    [Fact]
    public void AllowRequest_ShouldNotConsumeTenantQuota_WhenUserLimitDenies()
    {
        var limiter = CreateLimiter();
        limiter.RegisterPolicy(new RateLimitPolicy { PolicyName = "quota", MaxRequests = 5, WindowSeconds = 60, PerUserLimit = true });
        limiter.RegisterPolicy(new RateLimitPolicy { PolicyName = "quota:user", MaxRequests = 1, WindowSeconds = 60 });

        limiter.AllowRequest("alice", "t1", "quota").Should().BeTrue();
        limiter.AllowRequest("alice", "t1", "quota").Should().BeFalse();

        limiter.GetStatus("t1", "quota").RequestsMade.Should().Be(1);
        limiter.GetStatus("t1", "quota").RemainingRequests.Should().Be(4);

        limiter.AllowRequest("bob", "t1", "quota").Should().BeTrue();
        limiter.GetStatus("t1", "quota").RequestsMade.Should().Be(2);
    }

    [Fact]
    public void AllowRequest_ShouldDropExpiredWindows_AfterSweep()
    {
        var limiter = CreateLimiter();
        limiter.RegisterPolicy(new RateLimitPolicy { PolicyName = "fast", MaxRequests = 1000, WindowSeconds = 1 });

        for (var i = 0; i < 10; i++)
        {
            limiter.AllowRequest($"client-{i}", "fast").Should().BeTrue();
        }

        limiter.TrackedWindowCount.Should().Be(10);

        Thread.Sleep(1100);

        // Enough calls to guarantee at least one sweep after the old windows expired.
        for (var i = 0; i < SlidingWindowRateLimiter.SweepInterval * 2; i++)
        {
            limiter.AllowRequest("probe", "fast").Should().BeTrue();
        }

        limiter.TrackedWindowCount.Should().Be(1);
    }
}
