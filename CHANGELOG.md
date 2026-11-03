# Changelog

All notable changes to Guckerl are listed here. The format follows
[Keep a Changelog](https://keepachangelog.com/), the versions follow
[Semantic Versioning](https://semver.org/).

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
