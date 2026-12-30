<p align="center">
  <img src="docs/logo.svg" alt="Scrubby Video Player" width="100%">
</p>

<h3 align="center">The video player for people who look at single frames.</h3>

<p align="center">
  Step forward. Step back. Hold the key. It keeps up.
</p>

---

Most players are built to play. Ask them for one frame back and they stutter, skip or think about it. Scrubby is built the other way round: **every frame, in order, the moment you press the key**, forward and backward, in 4K, at 120 frames a second, in HDR.

And it stays out of your way. The parts of the control bar you do not use can be switched off, so the window shows what you use and nothing else.

<p align="center">
  <img src="docs/img/main.png" alt="Scrubby with a video open" width="100%">
</p>

## Why Scrubby

**Stepping that does not lag.** Tap a key for one frame, hold it to keep going, add Ctrl for three at a time. Scrubby keeps the frames around you ready on the graphics card, so the next frame is already waiting when you press the key, not when the decoder gets round to it.

**Only what you need.** Never loop or cut clips? One switch and those buttons are gone. The same goes for the frame step buttons, the frame stamp, and pan and zoom. The control bar closes the gap and still looks like it was designed that way. Text and buttons can be made larger or smaller separately.

**Your videos stay your videos.** Likes, playlists, tags and notes live in the app. Nothing is written into your files, nothing is uploaded, nothing phones home.

<p align="center">
  <img src="docs/img/step.gif" alt="Stepping through a video frame by frame" width="100%">
</p>

## What you get

### Look closely

- **Frame by frame**, both directions, tapped or held, one or three frames per step
- **Exact position**: switch on the frame stamp, such as `m02s14f037`, next to the ordinary clock, and press J to type a position and jump to it
- **The timeline handle** shows the frame stamp, the time with milliseconds, or both
- **Zoom** with the wheel, **pan** by dragging, **rotate** in quarter turns, and one key to put everything back
- **Fullscreen** with the controls or without them
- **HDR** shown as HDR on an HDR screen, or in standard colours if you prefer

### Keep what you find

- **Save the frame** on screen as a picture with one key: full size whatever the zoom, named after the video and the position
- **HDR pictures** as standard, HDR, or both at once, in 8 or 16 bit
- **Loop a range** and **save it as a clip**: cut exactly on the frames you chose, saved as a new file, the original untouched (needs a video encoder on the PC: NVIDIA, AMD, Intel or the one in Windows)

### Find it again

<p align="center">
  <img src="docs/img/lists.png" alt="Folder list, liked videos and playlists in the side menu" width="100%">
</p>

- **The folder you are in**, listed beside the video: click to jump
- **Liked** videos one click away, whatever folder they are in, each with its full location underneath
- **Playlists** as a tree you fold open and shut
- **Coloured tags**, several per video, shown as small flags in every list
- **Notes**: a line of your own under a liked or playlist video, so you know what is in it without opening it
- **Workspaces**: separate sets of likes, playlists and save folders, for work, for home, for a side project, each with its own icon and colour. Off until you want them

### Make it yours

<p align="center">
  <img src="docs/img/bar-setup.png" alt="Setting up the control bar: parts that would be removed are shown in red" width="100%">
</p>

- **Control bar setup** with a live preview: what you are about to remove lights up red, what you are about to add lights up green
- **Every key can be changed.** Clashes are shown before they can be saved, and one button brings a key back to its default
- **Sizes**: text and control bar scale separately
- **Dark and light**, with sixteen accent colours
- **Settings you can search**

<p align="center">
  <img src="docs/img/settings.png" alt="The settings window" width="49%">
  <img src="docs/img/keys.png" alt="Keyboard shortcuts with the mouse guide" width="49%">
</p>

### Plays what you have

H.264, HEVC, AV1, VP9, VP8, ProRes, MPEG-2, MPEG-4, MJPEG, WMV, Theora, in MP4, MOV, MKV, WebM, AVI, TS and more. 8 and 10 bit, HDR10 and HLG, variable frame rate, rotated phone videos. Text subtitles with adjustable delay.

### Fits your graphics card

A slider sets how much of the card's memory holds ready frames, and it tells you when you go past what is safe for your card. A built-in test tries your own video and suggests a size. Nothing is measured in secret and nothing is sent anywhere.

## Default keys

| Key | Does |
|---|---|
| A / D | previous / next frame |
| Ctrl + A / D | three frames per step |
| Left / Right | skip back / forward (10 seconds, adjustable) |
| Page Up / Page Down | previous / next video |
| J | jump to a position |
| Up / Down | volume |
| Space | play / pause |
| S | save the frame |
| [ / ] | start / end of the loop range |
| Ctrl + S | save the range as a clip |
| L | like |
| R | rotate |
| Q, W, E | reset pan, reset pan and zoom, reset zoom |
| \ | reset the whole view |
| C, O / P | subtitles, subtitle delay |
| M | mute |
| Enter, Esc | fullscreen, leave fullscreen |

Wheel zooms, Ctrl + wheel zooms finely, dragging pans.

## What it needs

Windows 11, 64-bit, and a graphics card that supports Direct3D 11. It is built and tested on Windows 11; Windows 10 may work but is untested. Nothing to install: unpack the folder and start `Scrubby.exe`.

## Get it

Download the newest `Scrubby` zip from [Releases](../../releases/latest), unpack it anywhere and start `Scrubby.exe`. Keep the folder `app` next to it. To remove Scrubby, delete the folder; its settings and lists are in `%APPDATA%\Scrubby`. Pictures and clips you saved stay where you saved them (`Pictures\Scrubby` and `Videos\Scrubby` unless you chose other folders).

Windows may ask whether you trust the app the first time, because it is not signed by a company. That is normal for small free programs: choose "More info", then "Run anyway".

## Who made it

Scrubby is made by [ceki404](https://github.com/ceki404). I wanted a player that steps through video without stuttering and could not find one, so I planned this one and tested it until it did.

**The code was written with AI.** I decided how the app should work and checked that it does; I did not write the code myself. The app itself does not use AI to run. If you would rather not use AI-made software, no hard feelings.

Found a bug or have an idea? Open an issue.

## Building it yourself

You need the .NET 10 SDK and the shared libraries (DLL files) of FFmpeg 8.1 from an LGPL build.

`package.cmd` builds the app into `dist\Scrubby`. It expects the SDK in `tools\dotnet` and the FFmpeg DLLs in `tools\ffmpeg\bin`, both inside this folder. With the SDK installed system-wide the same step is:

```
dotnet build app\FramePlayer.csproj -t:Package -c Release -r win-x64 --self-contained true -p:PackageDir=%CD%\dist\Scrubby -p:PublishDir=%CD%\dist\Scrubby\app\ -p:FFmpegDir=<folder with the FFmpeg DLLs>
```

The projects and code namespaces are still called FramePlayer, the app's working name.

`core.tests`, `ui.gallery` and `app\Testing` hold the checks used while building the app. Many of them need test videos: `make-testclips.cmd` generates them (test patterns and tones, about 600 MB, NVIDIA graphics card needed). A few checks also want a 4K 120 fps HDR clip from a phone, named in the environment variable `SCRUBBY_TEST_CLIP`.

## Licence

MIT, see [LICENSE](LICENSE). Fonts and libraries by others are listed in [THIRD-PARTY.md](THIRD-PARTY.md).
