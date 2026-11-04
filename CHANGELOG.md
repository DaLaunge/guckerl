# Changelog

All notable changes to Guckerl are listed here. The format follows
[Keep a Changelog](https://keepachangelog.com/), the versions follow
[Semantic Versioning](https://semver.org/).

## [1.3.0] - 2026-11-04

### Added
- Automatic image quality: the phone watches how many frames the connected viewers can take. When the connection is
  too slow it lowers the JPEG quality (down to 25), and when the viewers keep up it raises it again in steps (up to 90).
  In a simulated 5 Mbit/s link this raised the delivered frame rate from about 6 to about 19 frames per second.
- Menu entry "Qualität" with the fixed levels Hoch (90), Mittel (75) and Niedrig (55) next to "Auto". The choice is saved
  and the current quality is shown in the FPS display.

### Changed
- Converting and compressing the camera images no longer happens on the camera thread. Two encoder threads work in
  parallel, and a frame that finishes late is dropped instead of being sent after a newer one.
- The server uses a small send buffer. A slow viewer is noticed at once and old frames no longer pile up in the buffer,
  which keeps the delay low.
- The chroma planes are converted from block copies instead of sample by sample. On a desktop Java this is not faster
  (0.3 ms for a 720p frame), the result is identical; the gain on phones comes from the separate threads.

## [1.2.0] - 2026-11-04

### Added
- Windows helper: the preview frame rate can be set with a slider (0 = no stream, 1 to 60 fps, far right = unlimited)
  and by typing a number or "max" into an input field. The value is saved.
- Windows helper: counters under the preview show the received frames per second, the frames per second actually
  displayed, the data rate (Mbit/s and average frame size) and the longest pause between two frames.
  The helper points out whether the PC or the network is the bottleneck.
- The status shows when the connection is up but no frames arrive.

### Changed
- The preview is drawn as soon as a frame arrives instead of at most eight times per second, so high frame rates are
  shown smoothly.
- The server's `?fps=N` limit now follows a running schedule and hits the requested rate much more closely
  (before, a limit near the camera's frame rate delivered noticeably fewer frames, for example 33 instead of 45).

## [1.1.1] - 2026-11-03

### Changed
- The switches in the menu (FPS, crosshair) are easier to see on every system colour: each switch sits on a coloured plate
  that follows the phone's system accent colour when on and is grey when off, with a clearly drawn track and thumb.

## [1.1.0] - 2026-11-03

### Added
- The Windows helper shows a live preview of the selected camera with a status line ("Bild kommt an: N Bilder pro Sekunde"),
  so the user sees at once that the app works, even without OBS.
- The video stream accepts an optional `?fps=N` parameter that limits the frame rate of a single viewer.
  The helper's preview uses it (8 fps) so it adds little load to the WiFi; OBS keeps receiving the full stream at the same time.

### Fixed
- The helper's first step still said "WiFi-Cam-App" instead of "Guckerl-App".

## [1.0.2] - 2026-11-03

### Fixed
- The buttons "Hilfe" and "PC-Programm senden" are now exactly aligned: the second button was pushed down by the
  baseline alignment of the row and looked smaller.

## [1.0.1] - 2026-11-03

### Added
- The app version is shown in the help dialog (*Menu > Hilfe*).
- Versioning with `CHANGELOG.md` and per-version F-Droid changelog texts.

### Changed
- The buttons "Hilfe" and "PC-Programm senden" are now exactly the same size, and their text is no longer clipped.

## [1.0] - 2026-11-01

First version (versionCode 1, tag `v1.0`).

- Phone camera as MJPEG stream and microphone as WAV stream over WiFi for OBS.
- Full-screen preview with crosshair, pinch to zoom, camera and resolution selection.
- Mute button, FPS display, pause without disconnecting OBS, keep-screen-on switch.
- Camera name and announcement on the local network for the Windows helper.
- Windows helper (source + `Start.bat`) that gives every camera a fixed, named address.
