# Guckerl (WiFi Cam)

Guckerl turns an Android phone into a wireless webcam. The phone streams video (MJPEG)
and audio (WAV) over WiFi; OBS Studio (browser source or media source) shows it as a camera.

Guckerl macht aus einem Android-Handy eine kabellose WiFi-Webcam für OBS (Bild und Ton per WLAN).

## Features

- MJPEG video stream and separate WAV audio stream over the local network
- Full-screen preview with crosshair, pinch to zoom, automatic wide-angle switching
- Choose camera and resolution, mute button, FPS display, pause without disconnecting OBS
- Several phones at once, each with its own name
- Optional Windows helper (`pc-helper/`) that gives every camera a fixed, named address
  (`http://localhost:9000/<name>/`) so OBS keeps working when the phone's IP changes.
  The app can send the helper's source code to the PC (menu: "PC-Programm senden").
- Install or update Guckerl on other phones straight from the app: the menu entry "App an Handy senden"
  shares the installed APK via Nearby Share, Bluetooth, mail or messenger
- Tidy menu: camera, resolution and preview options (FPS, crosshair, screen on) live in the
  "Bild & Vorschau" submenu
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

## F-Droid

Store texts and the icon live in `fastlane/metadata/android/`. A draft of the F-Droid build recipe is in
`fdroid/de.stefan.guckerl.yml`, ready to be submitted to
[fdroiddata](https://gitlab.com/fdroid/fdroiddata). Screenshots can be added in
`fastlane/metadata/android/<locale>/images/phoneScreenshots/`.

## License

GPL-3.0-or-later, see [LICENSE](LICENSE).
