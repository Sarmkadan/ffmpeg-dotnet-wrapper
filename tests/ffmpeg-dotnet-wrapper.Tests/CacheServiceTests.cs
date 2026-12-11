// tests/ffmpeg-dotnet-wrapper.Tests/CacheServiceTests.cs

using System;
using System.Threading;
using FFmpegDotnetWrapper.Caching;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FFmpegDotnetWrapper.Tests;

public class CacheServiceTests
{
    // LRU ordering uses DateTime.UtcNow, so consecutive accesses need a small gap to get distinct timestamps.
    private const int AccessGapMs = 5;

    private static CacheService CreateCache(int maxSize = 10, TimeSpan? defaultExpiration = null) =>
        new(NullLogger<CacheService>.Instance, maxSize, defaultExpiration);

    [Fact]
    public void Get_ShouldReturnDefault_WhenKeyIsMissing()
    {
        var cache = CreateCache();

        cache.Get<string>("missing").Should().BeNull();
        cache.Get<int>("missing").Should().Be(0);
    }

    [Fact]
    public void Get_ShouldReturnDefault_WhenKeyIsEmpty()
    {
        var cache = CreateCache();

        cache.Get<string>(string.Empty).Should().BeNull();
    }

    [Fact]
    public void Get_ShouldReturnStoredValue_WhenPresent()
    {
        var cache = CreateCache();
        cache.Set("key", "value");

        cache.Get<string>("key").Should().Be("value");
    }

    [Fact]
    public void Get_ShouldReturnDefaultAndRemoveEntry_WhenExpired()
    {
        var cache = CreateCache();
        cache.Set("short", "value", TimeSpan.FromMilliseconds(20));
        Thread.Sleep(60);

        cache.Get<string>("short").Should().BeNull();
        cache.Count.Should().Be(0);
    }

    [Fact]
    public void Get_ShouldReturnDefault_WhenStoredValueHasDifferentType()
    {
        // Current behaviour: a type mismatch is reported as a miss (default), not an InvalidCastException.
        // The entry is kept, so a read with the correct type still succeeds.
        var cache = CreateCache();
        cache.Set("key", "text");

        cache.Get<int>("key").Should().Be(0);
        cache.Get<string>("key").Should().Be("text");
        cache.Count.Should().Be(1);
    }

    [Fact]
    public void Set_ShouldThrowArgumentException_WhenKeyIsEmpty()
    {
        var cache = CreateCache();

        var act = () => cache.Set("", "value");

        act.Should().Throw<ArgumentException>().WithParameterName("key");
    }

    [Fact]
    public void Set_ShouldOverwriteValue_WhenKeyExists()
    {
        var cache = CreateCache();
        cache.Set("key", "first");
        cache.Set("key", "second");

        cache.Get<string>("key").Should().Be("second");
        cache.Count.Should().Be(1);
    }

    [Fact]
    public void Set_ShouldNotEvictAnotherEntry_WhenOverwritingKeyAtFullCapacity()
    {
        var cache = CreateCache(maxSize: 2);
        cache.Set("a", "1");
        Thread.Sleep(AccessGapMs);
        cache.Set("b", "2");
        Thread.Sleep(AccessGapMs);

        // "a" is the least recently used entry, but overwriting an existing key must not trigger eviction.
        cache.Set("a", "updated");

        cache.Count.Should().Be(2);
        cache.Get<string>("a").Should().Be("updated");
        cache.Get<string>("b").Should().Be("2");
    }

    [Fact]
    public void Set_ShouldEvictEntryWithOldestLastAccess_WhenCapacityReached()
    {
        var cache = CreateCache(maxSize: 3);
        cache.Set("a", "1");
        Thread.Sleep(AccessGapMs);
        cache.Set("b", "2");
        Thread.Sleep(AccessGapMs);
        cache.Set("c", "3");
        Thread.Sleep(AccessGapMs);

        cache.Set("d", "4");

        cache.Count.Should().Be(3);
        cache.Get<string>("a").Should().BeNull();
        cache.Get<string>("b").Should().Be("2");
        cache.Get<string>("c").Should().Be("3");
        cache.Get<string>("d").Should().Be("4");
    }

    [Fact]
    public void Set_ShouldProtectRecentlyReadEntryFromEviction_WhenCapacityReached()
    {
        var cache = CreateCache(maxSize: 3);
        cache.Set("a", "1");
        Thread.Sleep(AccessGapMs);
        cache.Set("b", "2");
        Thread.Sleep(AccessGapMs);
        cache.Set("c", "3");
        Thread.Sleep(AccessGapMs);

        // Reading "a" makes "b" the least recently used entry.
        cache.Get<string>("a").Should().Be("1");
        Thread.Sleep(AccessGapMs);

        cache.Set("d", "4");

        cache.Get<string>("a").Should().Be("1");
        cache.Get<string>("b").Should().BeNull();
        cache.Get<string>("c").Should().Be("3");
        cache.Get<string>("d").Should().Be("4");
    }

    [Fact]
    public void RemoveExpiredEntries_ShouldRemoveOnlyExpiredEntries()
    {
        var cache = CreateCache();
        cache.Set("expired", "old", TimeSpan.FromMilliseconds(20));
        cache.Set("alive", "fresh", TimeSpan.FromHours(1));
        Thread.Sleep(60);

        cache.RemoveExpiredEntries();

        cache.Count.Should().Be(1);
        cache.Get<string>("alive").Should().Be("fresh");
    }

    [Fact]
    public void RemoveExpiredEntries_ShouldKeepAllEntries_WhenNoneExpired()
    {
        var cache = CreateCache();
        cache.Set("a", "1");
        cache.Set("b", "2");

        cache.RemoveExpiredEntries();

        cache.Count.Should().Be(2);
    }

    [Fact]
    public void Remove_ShouldReturnTrueAndDeleteEntry_WhenKeyExists()
    {
        var cache = CreateCache();
        cache.Set("key", "value");

        cache.Remove("key").Should().BeTrue();
        cache.Get<string>("key").Should().BeNull();
    }

    [Fact]
    public void Remove_ShouldReturnFalse_WhenKeyIsMissing()
    {
        var cache = CreateCache();

        cache.Remove("missing").Should().BeFalse();
    }

    [Fact]
    public void Remove_ShouldThrowArgumentException_WhenKeyIsEmpty()
    {
        var cache = CreateCache();

        var act = () => cache.Remove("");

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Clear_ShouldRemoveAllEntries()
    {
        var cache = CreateCache();
        cache.Set("a", "1");
        cache.Set("b", "2");

        cache.Clear();

        cache.Count.Should().Be(0);
        cache.Get<string>("a").Should().BeNull();
    }

    [Fact]
    public void GetStats_ShouldReportCountMaxSizeAndUtilization()
    {
        var cache = CreateCache(maxSize: 4);
        cache.Set("a", "1");
        cache.Set("b", "2");

        var stats = cache.GetStats();

        stats.Count.Should().Be(2);
        stats.MaxSize.Should().Be(4);
        stats.Utilization.Should().BeApproximately(50.0, 0.0001);
    }

    [Fact]
    public void GetStats_ShouldReportZeroUtilization_WhenEmpty()
    {
        var cache = CreateCache(maxSize: 4);

        var stats = cache.GetStats();

        stats.Count.Should().Be(0);
        stats.MaxSize.Should().Be(4);
        stats.Utilization.Should().Be(0);
    }
}
