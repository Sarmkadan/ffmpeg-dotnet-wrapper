# ConversionOptions

`ConversionOptions` describes a single file conversion: input and output paths, video and audio encoding parameters, and an optional time range. Call `Validate()` before running the conversion.

## Validation

`Validate()` checks the rules in the order below and throws on the first violation. It throws `ArgumentException` for paths, codecs, and container/codec combinations, and `ArgumentOutOfRangeException` for numeric and time values. `ParamName` is the offending property name.

| Field(s) | Rule | Exception |
|----------|------|-----------|
| `InputPath` | Must be set and the file must exist. | `ArgumentException` |
| `OutputPath` | Must be set, must not be an existing directory, and its directory must exist or be creatable. | `ArgumentException` |
| `OutputPath` / `InputPath` | Must differ. | `ArgumentException` (`OutputPath`) |
| `VideoBitrateKbps` / `Crf` | Mutually exclusive. `VideoBitrateKbps` must be within `FFmpegConstants.MinBitrate`..`MaxBitrate` (negatives rejected); `Crf` must be within `0`..`51`. | `ArgumentException` / `ArgumentOutOfRangeException` |
| `Width` / `Height` | When set, positive and even. | `ArgumentOutOfRangeException` |
| `FrameRate` | When set, finite and greater than zero. | `ArgumentOutOfRangeException` |
| `AudioBitrateKbps` / `AudioSampleRate` / `AudioChannels` | When set, positive. | `ArgumentOutOfRangeException` |
| `VideoCodec` / `AudioCodec` | When set, not empty or whitespace. | `ArgumentException` |
| `VideoCodec` / `AudioCodec` vs `OutputPath` | When the output extension is `.mp4`, `.mkv`, or `.webm`, the codec must be supported by that container (matching is case-insensitive). Other extensions are not checked. | `ArgumentException` |
| `StartTime` / `EndTime` | `StartTime` not negative; `EndTime` after `StartTime` (zero when unset). | `ArgumentOutOfRangeException` |
| `SourceDuration` | When set, greater than zero; `StartTime` and `EndTime` must lie within it. | `ArgumentOutOfRangeException` |

Supported codecs per container:

| Container | Video codecs | Audio codecs |
|-----------|--------------|--------------|
| `.mp4` | `h264`, `libx264`, `hevc`, `libx265`, `av1`, `libaom-av1` | `aac`, `libmp3lame`, `ac3` |
| `.mkv` | `h264`, `libx264`, `hevc`, `libx265`, `vp8`, `libvpx`, `vp9`, `libvpx-vp9`, `av1`, `libaom-av1`, `mpeg2video` | `aac`, `libmp3lame`, `ac3`, `libopus`, `libvorbis`, `flac`, `pcm_s16le` |
| `.webm` | `vp8`, `libvpx`, `vp9`, `libvpx-vp9`, `av1`, `libaom-av1` | `libopus`, `libvorbis` |

## Example

```csharp
var options = new ConversionOptions
{
    InputPath = "input.mov",
    OutputPath = "output/clip.mp4",
    Crf = 23,
    Width = 1280,
    Height = 720,
    StartTime = TimeSpan.FromSeconds(5),
    EndTime = TimeSpan.FromSeconds(30),
    SourceDuration = TimeSpan.FromMinutes(2)
};

try
{
    options.Validate();
}
catch (ArgumentException ex) // ArgumentOutOfRangeException derives from ArgumentException
{
    Console.WriteLine($"{ex.ParamName}: {ex.Message}");
}
```

## Use with the process runner

Set `FFmpegProcessRequest.ConversionOptions` and `FFmpegProcessRunner.RunAsync` validates the options before starting ffmpeg. Invalid options throw an `ArgumentException` (or `ArgumentOutOfRangeException`) and no process is spawned.
