# TagDisplay

A small desktop utility for viewing the metadata inside audio files.

One day, I needed to view the embedded metadata tags for a handful of audio files. I had an MP3 file and I wanted to view the ID3 data. I had a WAV file and I wanted to view the CartChunk data. I could have easily downloaded an application that allowed for the viewing and updating of audio metadata. But I didn't need such a large, robust application. I needed a small and quick utility that could give me the data needed without the bloat.

## What it does

- Opens a folder (with or without subfolders), individual files, or anything dropped on the window.
- Lists title, artist, album, length, format, bit rate and sample rate, with album art. Click a column to sort, or type to filter.
- Shows the selected file's artwork and main properties in a side panel.
- Double-click a file, or press Enter, for all of its tags, audio properties, artwork, CartChunk and Broadcast Wave (BWF) data.
- Plays the selected file: press Space to play or pause, and drag the slider to move through it.

- Edits the tags, cover image, CartChunk and BWF data of one file at a time: open its details and choose Edit.

CartChunk and BWF data can be added to any WAV file under 4 GB. The Cart level reference and the BWF UMID and loudness values are shown but cannot be edited. The Cart title and artist are separate from the normal tags; a button copies them over.

## How saving works

TagDisplay edits a copy, then checks that the audio is identical, that the new values were stored, and that no other tag it can read was changed. Only then does the copy replace your file. If a check fails, your file is left as it was and TagDisplay tells you why. Saving needs enough free space for the copy.

Supported files: MP3, MP2, WAV and BWF (including CartChunk), FLAC, APE, OGG, Opus, MP4/M4A, AAC, WMA, AIFF, WavPack and Musepack.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). To use Visual Studio, you need the 2026 version.

```bash
dotnet run --project src/TagDisplay
```

```bash
dotnet test
```

## Project layout

| Folder | Contents |
|---|---|
| `src/TagDisplay.Core` | Finding, reading and saving audio files, with no UI code |
| `src/TagDisplay.Playback` | Playing audio files, shared with [TotalTagger](https://github.com/Coffmans/TotalTagger) |
| `src/TagDisplay` | The [Avalonia](https://avaloniaui.net) desktop app |
| `tests/TagDisplay.Tests` | Tests for both, including the real windows run without a display |

Tags are read with [ATL.NET](https://github.com/Zeugma440/atldotnet) and written with [TagLib#](https://github.com/mono/taglib-sharp), which is licensed under the LGPL 2.1. ATL.NET can write tags too, but it changed some tags that had not been edited, including CartChunk text. TagDisplay reads and writes CartChunk (AES46) and BWF (EBU Tech 3285) data itself.

Audio is played with [LibVLC](https://www.videolan.org/vlc/libvlc.html), which is licensed under the LGPL 2.1 or later. The Windows build includes the parts of it that play audio, listed in `src/TagDisplay.Playback/LibVlc.props`. On Linux and macOS, playback needs VLC to be installed; it has not been tested on macOS.
