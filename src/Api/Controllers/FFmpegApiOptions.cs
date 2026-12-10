// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;

namespace FFmpegDotnetWrapper.Api.Controllers;

/// <summary>
/// Options for <see cref="FFmpegController"/>, bound from configuration or registered in DI.
/// </summary>
public class FFmpegApiOptions
{
    /// <summary>
    /// Gets or sets the directory that every client-supplied input, output, and auxiliary file path must resolve into.
    /// Requests whose paths resolve outside this directory are rejected. Symbolic links are not resolved.
    /// Defaults to <see cref="AppContext.BaseDirectory"/>.
    /// </summary>
    public string MediaRootDirectory { get; set; } = AppContext.BaseDirectory;
}
