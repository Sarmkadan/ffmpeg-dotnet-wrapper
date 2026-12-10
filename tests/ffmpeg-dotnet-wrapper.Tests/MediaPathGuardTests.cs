// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.IO;
using FFmpegDotnetWrapper.Api.Controllers;
using FluentAssertions;
using Xunit;

namespace FFmpegDotnetWrapper.Tests;

public sealed class MediaPathGuardTests : IDisposable
{
    private readonly string _baseDirectory;
    private readonly string _mediaRoot;

    public MediaPathGuardTests()
    {
        _baseDirectory = Path.Combine(Path.GetTempPath(), "mediapathguard-" + Guid.NewGuid().ToString("N"));
        _mediaRoot = Path.Combine(_baseDirectory, "media");
        Directory.CreateDirectory(Path.Combine(_mediaRoot, "sub"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_baseDirectory))
            Directory.Delete(_baseDirectory, recursive: true);
    }

    [Fact]
    public void TryResolve_ShouldReturnFalse_WhenRelativePathTraversesOutOfRoot()
    {
        var accepted = MediaPathGuard.TryResolve(Path.Combine("..", "escape.mp4"), _mediaRoot, out var resolved);

        accepted.Should().BeFalse();
        resolved.Should().BeEmpty();
    }

    [Fact]
    public void TryResolve_ShouldReturnFalse_WhenTraversalEscapesRootFromSubdirectory()
    {
        var path = Path.Combine(_mediaRoot, "sub", "..", "..", "escape.mp4");

        var accepted = MediaPathGuard.TryResolve(path, _mediaRoot, out var resolved);

        accepted.Should().BeFalse();
        resolved.Should().BeEmpty();
    }

    [Fact]
    public void TryResolve_ShouldReturnFalse_WhenAbsolutePathIsOutsideRoot()
    {
        var path = Path.Combine(_baseDirectory, "other.mp4");

        var accepted = MediaPathGuard.TryResolve(path, _mediaRoot, out var resolved);

        accepted.Should().BeFalse();
        resolved.Should().BeEmpty();
    }

    [Fact]
    public void TryResolve_ShouldReturnFalse_WhenSiblingDirectoryNameStartsWithRootName()
    {
        var sibling = _mediaRoot + "-evil";
        var path = Path.Combine(sibling, "clip.mp4");

        var accepted = MediaPathGuard.TryResolve(path, _mediaRoot, out var resolved);

        accepted.Should().BeFalse();
        resolved.Should().BeEmpty();
    }

    [Fact]
    public void TryResolve_ShouldReturnTrue_WhenAbsolutePathIsInsideRoot()
    {
        var path = Path.Combine(_mediaRoot, "clip.mp4");

        var accepted = MediaPathGuard.TryResolve(path, _mediaRoot, out var resolved);

        accepted.Should().BeTrue();
        resolved.Should().Be(Path.GetFullPath(path));
    }

    [Fact]
    public void TryResolve_ShouldReturnTrue_WhenNestedPathStaysInsideRoot()
    {
        var path = Path.Combine(_mediaRoot, "sub", "..", "sub", "clip.mp4");

        var accepted = MediaPathGuard.TryResolve(path, _mediaRoot, out var resolved);

        accepted.Should().BeTrue();
        resolved.Should().Be(Path.GetFullPath(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryResolve_ShouldReturnFalse_WhenPathIsNullOrWhitespace(string? path)
    {
        var accepted = MediaPathGuard.TryResolve(path, _mediaRoot, out var resolved);

        accepted.Should().BeFalse();
        resolved.Should().BeEmpty();
    }

    [Fact]
    public void TryResolveExistingFile_ShouldReturnTrue_WhenFileExistsInsideRoot()
    {
        var path = Path.Combine(_mediaRoot, "sub", "clip.mp4");
        File.WriteAllText(path, "data");

        var accepted = MediaPathGuard.TryResolveExistingFile(path, _mediaRoot, out var resolved);

        accepted.Should().BeTrue();
        resolved.Should().Be(Path.GetFullPath(path));
    }

    [Fact]
    public void TryResolveExistingFile_ShouldReturnFalse_WhenFileIsMissingInsideRoot()
    {
        var path = Path.Combine(_mediaRoot, "missing.mp4");

        var accepted = MediaPathGuard.TryResolveExistingFile(path, _mediaRoot, out var resolved);

        accepted.Should().BeFalse();
        resolved.Should().BeEmpty();
    }

    [Fact]
    public void TryResolveExistingFile_ShouldReturnFalse_WhenExistingFileIsOutsideRoot()
    {
        var path = Path.Combine(_baseDirectory, "outside.mp4");
        File.WriteAllText(path, "data");

        var accepted = MediaPathGuard.TryResolveExistingFile(path, _mediaRoot, out var resolved);

        accepted.Should().BeFalse();
        resolved.Should().BeEmpty();
    }
}
