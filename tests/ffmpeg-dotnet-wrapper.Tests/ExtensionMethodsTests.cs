// SPDX-License-Identifier: MIT
// © 2024 Vladyslav Zaiets

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using FFmpegDotnetWrapper.Utilities;

using Xunit;

namespace FFmpegDotnetWrapper.Tests;

public class ExtensionMethodsTests
{
    [Fact]
    public void StringBuilderExtensions_ShouldHandleArguments()
    {
        var sb = new StringBuilder();
        sb.AppendArgument("first");
        Assert.Equal("first", sb.ToString());

        sb.AppendArgument(null);
        Assert.Equal("first", sb.ToString());

        sb.AppendArgument("second");
        Assert.Equal("first second", sb.ToString());

        sb.AppendArguments("third", null, "fourth");
        Assert.Equal("first second third fourth", sb.ToString());
    }

    [Fact]
    public void StringValidation_ShouldReturnCorrectStatus()
    {
        Assert.True(((string?)null).IsNullOrWhiteSpace());
        Assert.True("   ".IsNullOrWhiteSpace());
        Assert.False("content".IsNullOrWhiteSpace());

        Assert.False(((string?)null).HasValue());
        Assert.False("   ".HasValue());
        Assert.True("content".HasValue());
    }

    [Fact]
    public void StringManipulation_ShouldRepeatAndJoin()
    {
        Assert.Equal("", "ab".Repeat(0));
        Assert.Equal("ab", "ab".Repeat(1));
        Assert.Equal("ababab", "ab".Repeat(3));

        var list = new List<int> { 1, 2, 3 };
        Assert.Equal("1, 2, 3", list.Join());
        Assert.Equal("1-2-3", list.Join(x => x.ToString(), "-"));
    }

    [Fact]
    public void CollectionUtilities_ShouldCheckNullOrEmpty()
    {
        List<int>? nullList = null;
        Assert.True(nullList.IsNullOrEmpty());
        Assert.True(new List<int>().IsNullOrEmpty());
        Assert.False(new List<int> { 1 }.IsNullOrEmpty());
    }

    [Fact]
    public void CollectionUtilities_ShouldReturnSingleOrNull()
    {
        var single = new List<string?> { "only" };
        Assert.Equal("only", single.SingleOrNull());

        var empty = new List<string?>();
        Assert.Null(empty.SingleOrNull());

        var multiple = new List<string?> { "one", "two" };
        Assert.Null(multiple.SingleOrNull());
    }

    [Fact]
    public void CollectionUtilities_ShouldBatchCorrectly()
    {
        var source = Enumerable.Range(1, 10);
        var batches = source.Batch(3).ToList();

        Assert.Equal(4, batches.Count);
        Assert.Equal(3, batches[0].Count);
        Assert.Equal(3, batches[1].Count);
        Assert.Equal(3, batches[2].Count);
        Assert.Equal(1, batches[3].Count);
    }

    [Fact]
    public void ParseFractionDouble_ShouldHandleSimpleValues()
    {
        // Plain numbers should parse directly
        Assert.Equal(30.0, "30.0".ParseFractionDouble());
        Assert.Equal(25, "25".ParseFractionDouble());
        Assert.Equal(0.0, "N/A".ParseFractionDouble());
        Assert.Equal(0.0, ((string?)null).ParseFractionDouble());
        Assert.Equal(0.0, "".ParseFractionDouble());
    }

    [Fact]
    public void ParseFractionDouble_ShouldHandleFractions()
    {
        // Standard fraction
        Assert.Equal(30.0, "30000/1000".ParseFractionDouble());
        // The problematic ffprobe fraction (30000/1001 ≈ 29.97)
        Assert.Equal(29.97, "30000/1001".ParseFractionDouble(), 0.001);
        // Simple fraction
        Assert.Equal(25.0, "25/1".ParseFractionDouble());
        // Zero fraction
        Assert.Equal(0.0, "0/1".ParseFractionDouble());
        // Zero fraction with zero denominator should return 0
        Assert.Equal(0.0, "0/0".ParseFractionDouble());
    }

    [Fact]
    public void ParseFractionDouble_ShouldHandleEdgeCases()
    {
        // Very large numbers
        Assert.Equal(1000.0, "1000/1".ParseFractionDouble());
        // Negative (unlikely but should not crash)
        Assert.Equal(-30.0, "-30/1".ParseFractionDouble());
    }
}
