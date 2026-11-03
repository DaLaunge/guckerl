# Changelog

All notable changes to Guckerl are listed here. The format follows
[Keep a Changelog](https://keepachangelog.com/), the versions follow
[Semantic Versioning](https://semver.org/).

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
