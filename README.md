# Scrubby

A Windows video player for looking at videos frame by frame. Made by [ceki404](https://github.com/ceki404).

Scrubby was written because stepping through a video one frame at a time lagged in the players I tried. Its one rule: a frame step, forward or backward, never waits.

**The code was written with AI.** I planned the app, decided how it should work and tested it; I did not write the code myself. The app itself does not use AI to run and sends nothing anywhere.

## What it does

- Frame by frame, forward and backward, tapped or held; three frames per step with Ctrl
- Plays the common formats (H.264, HEVC, AV1, VP9, ProRes and more, in MP4, MOV, MKV, WebM, AVI and others), including 4K, high frame rates and HDR
- Zoom with the wheel, pan by dragging, rotate in quarter turns
- Save the frame on screen as a picture: standard, HDR or both
- Loop a range and save it as an exact clip; the original file is never changed
- Liked videos, playlists and coloured tags, kept by the app and never written into the video files
- Subtitles with adjustable delay
- Every key can be changed; the control bar can be set up to taste

## Requirements

Windows 10 or 11, 64-bit, with a graphics card that supports Direct3D 11.

## Default keys

| Key | Does |
|---|---|
| A / D | previous / next frame |
| Ctrl + A / D | three frames per step |
| Left / Right | skip back / forward |
| Up / Down | volume |
| Space | play / pause |
| S | save the frame |
| L | like |
| R | rotate |
| Q, W, E | reset pan, reset pan and zoom, reset zoom |
| C, O / P | subtitles, subtitle delay |
| M | mute |
| Enter, Esc | fullscreen, leave fullscreen |

All of them can be changed in Settings, Keyboard shortcuts.

## Building it

You need:

- the .NET 10 SDK
- the shared libraries (DLL files) of FFmpeg 8.1, from an LGPL build

`package.cmd` builds the app into `dist\Scrubby`. It expects the SDK in `tools\dotnet` and the FFmpeg DLLs in `tools\ffmpeg\bin`, both inside this folder. With the SDK installed system-wide, the same step is:

```
dotnet build app\FramePlayer.csproj -t:Package -c Release -r win-x64 --self-contained true -p:PackageDir=%CD%\dist\Scrubby -p:PublishDir=%CD%\dist\Scrubby\app\ -p:FFmpegDir=<folder with the FFmpeg DLLs>
```

The projects and code namespaces are still called FramePlayer, the app's working name.

`core.tests`, `ui.gallery` and `app\Testing` hold the checks used while building the app. Many of them need test videos: `make-testclips.cmd` generates them (test patterns and tones, about 600 MB, NVIDIA graphics card needed). A few checks also want a 4K 120 fps HDR clip from a phone, named in the environment variable `SCRUBBY_TEST_CLIP`.

## Licence

MIT, see [LICENSE](LICENSE). Fonts and libraries by others are listed in [THIRD-PARTY.md](THIRD-PARTY.md).
