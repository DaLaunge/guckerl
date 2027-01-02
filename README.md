# Guckerl (WiFi Cam)

Guckerl turns an Android phone into a wireless webcam. The phone streams video (MJPEG)
and audio (compressed AAC) over WiFi; OBS Studio (browser source or media source) shows it as a camera.

Guckerl macht aus einem Android-Handy eine kabellose WiFi-Webcam für OBS (Bild und Ton per WLAN).

## Features

- MJPEG video stream and separate WAV audio stream over the local network
- Full-screen preview with crosshair, pinch to zoom, automatic wide-angle switching
- Choose camera, resolution, frame rate (up to 60 fps) and image quality (automatic, adapts to the connection),
  mute button, FPS display,
  pause without disconnecting OBS
- Several phones at once, each with its own name
- With the Windows helper all phones stay in sync (picture and sound), with one common, adjustable delay
- Optional Windows helper (`pc-helper/`) that gives every camera a fixed, named address
  (`http://localhost:9000/<name>/`) so OBS keeps working when the phone's IP changes.
  The app can send the helper's source code to the PC (menu: "PC-Programm senden").
  The helper also shows a live preview of the camera, next to OBS, so you see at once that everything works.
  With USB tethering the helper switches automatically between USB and WLAN: it relays the stream to OBS over the best
  connection, OBS stays connected.
  The helper has all settings in one window with tabs; it can change the phone's camera, resolution, frame rate, quality, zoom and sound remotely, at once
  (switch "Fernsteuern" in the app menu, on by default).
  It also straightens the barrel distortion ("fisheye") of a wide-angle camera in the picture for OBS, per camera,
  with a slider (works with any phone model). The picture is always landscape; turn it in OBS if a phone is held upright.
  A slider and input field set the preview frame rate (0 to 60 fps or unlimited), and counters show the received and
  displayed frames per second, the data rate and the longest pause, to find out where a stutter comes from.
- No ads, no trackers, no Google services, no third-party libraries

## Using it with OBS

1. Open Guckerl on the phone (same WiFi as the PC). The menu shows the stream address.
2. In OBS add a **Browser** source with the address `http://<phone-ip>:8080/` (width 1280, height 720).
   Alternatively use a **Media Source** with `http://<phone-ip>:8080/video` (video only) and a second one
   with `http://<phone-ip>:8080/audio`.
3. Give the phone a fixed IP address (router DHCP reservation) or use the Windows helper.

The stream is not encrypted and has no password. Only use it in networks you trust.

## Build

Requirements: JDK 17 or newer and the Android SDK (platform 36).

```
./gradlew assembleDebug      # debug APK in app/build/outputs/apk/debug
./gradlew assembleRelease    # unsigned release APK (F-Droid signs it itself)
```

The Gradle build zips `pc-helper/` into the app's assets (`GuckerlHelper.zip`), so no prebuilt binaries are
checked in. On Windows, `Start.bat` inside that zip compiles `GuckerlHelper.cs` with the C# compiler that
ships with Windows and starts the program.

## Downloads

When a new `versionName` reaches `main`, `.github/workflows/release.yml` creates the tag `vMAJOR.MINOR.PATCH`
and publishes the APK and `GuckerlHelper.exe` on the [releases page](https://github.com/DaLaunge/guckerl/releases). It needs the repository
secret `SIGNING_KEYSTORE_BASE64` (the base64 text of the signing keystore), so that updates install over the
existing app. The exe is not code signed.

## F-Droid

Store texts and the icon live in `fastlane/metadata/android/`. A draft of the F-Droid build recipe is in
`fdroid/de.stefan.guckerl.yml`, ready to be submitted to
[fdroiddata](https://gitlab.com/fdroid/fdroiddata). Screenshots can be added in
`fastlane/metadata/android/<locale>/images/phoneScreenshots/`.

## Versioning

Guckerl uses [Semantic Versioning](https://semver.org/): `MAJOR.MINOR.PATCH`.

- `versionName` in `app/build.gradle` is the human-readable version (for example `1.0.1`).
- `versionCode` is derived from it: `MAJOR * 10000 + MINOR * 100 + PATCH` (so `1.0.1` is `10001`).
- The version is shown in the app under *Menu > Hilfe*.
- Every change is listed in [CHANGELOG.md](CHANGELOG.md).
- Every change, however small, raises at least the PATCH number (a bug fix is `1.0.1` -> `1.0.2`, a new feature raises MINOR).

To publish a new version:

1. Raise `versionName` and `versionCode` in `app/build.gradle`.
2. Add a section to `CHANGELOG.md` and the texts `fastlane/metadata/android/{de,en-US}/changelogs/<versionCode>.txt`.
3. Update `versionName`, `versionCode`, `commit` and `CurrentVersion*` in `fdroid/de.stefan.guckerl.yml`.
4. Commit and merge into `main`; the release and its tag are created from there (see Downloads).

## License

GPL-3.0-or-later, see [LICENSE](LICENSE).
