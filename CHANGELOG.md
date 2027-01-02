# Changelog

All notable changes to Guckerl are listed here. The format follows
[Keep a Changelog](https://keepachangelog.com/), the versions follow
[Semantic Versioning](https://semver.org/).

## [3.3.1] - 2027-01-02

### Fixed
- PC helper: the arrow on the divider pointed the wrong way, and it jumped when the settings were folded or unfolded.

## [3.3.0] - 2027-01-02

### Added
- PC helper: a divider between preview and settings with an arrow that folds the settings away; unfolded by default, the choice is remembered.

## [3.2.0] - 2027-01-02

### Added
- PC helper: the circular spirit level also appears over the preview while the phone lies flat (phones with 3.2.0).

## [3.1.0] - 2027-01-02

### Added
- Circular spirit level: when the phone lies almost flat, its screen shows a ring with a bubble instead of the line; green within 0.5 degrees (switch "Wasserwaage").

## [3.0.1] - 2026-12-30

### Fixed
- The camera is opened again by itself after a camera error or when another app took it.
- Switching the camera twice in quick succession can no longer leave it closed.
- The sound starts again after the microphone failed; a failed microphone no longer keeps the processor busy.
- The back gesture closes selection lists and help windows on newer Android versions.
- A "|" in a camera name typed on the phone no longer disturbs the PC helper.

## [3.0.0] - 2026-12-29

### Changed
- All phones stay in sync (picture and sound), and the PC helper has one tidy settings page; the changes are listed under 2.15.2 to 2.27.0.
- PC helper: "Verbunden mit" reads "Angezeigt wird".

## [2.27.0] - 2026-12-29

### Changed
- PC helper: the "Vorschau" check box is gone, "Stream" covers it; the preview alone is switched off with "Vorschau-FPS" 0.

## [2.26.0] - 2026-12-29

### Changed
- One "Wasserwaage" switch for the PC helper and all phones: the line is shown everywhere or nowhere.
- PC helper: all check boxes stand in one grid.

## [2.25.2] - 2026-12-29

### Changed
- PC helper: the value fields are narrower and all flush, the drop-down lists are equally wide.

## [2.25.1] - 2026-12-29

### Changed
- PC helper: all sliders stand together above the drop-down lists and check boxes; "Zweitstart" is now "Instanzen".

## [2.25.0] - 2026-12-29

### Changed
- PC helper: the picture quality is stepless from 25 to 90, "Auto" on the very right (phones with 2.25.0; older ones keep the steps).

## [2.24.0] - 2026-12-29

### Changed
- PC helper: the picture quality is a slider (55, 75, 90 and "Auto" on the very right).

## [2.23.2] - 2026-12-29

### Fixed
- PC helper: the drop-down lists are only as wide as their entries and no longer reach out of the window.

## [2.23.1] - 2026-12-29

### Fixed
- PC helper: labels, fields and sliders are lined up.

## [2.23.0] - 2026-12-29

### Added
- Resolutions up to 4K (3840 × 2160), where the camera offers them. Large ones need much more network, phone and PC power.

### Changed
- PC helper: the resolution is a slider; a height can be typed in.

## [2.22.0] - 2026-12-29

### Added
- Camera frame rate: 10, 15 and 20 pictures per second in addition to 30 and 60, in the app and as steps of the helper's slider. Below 30 the camera keeps running at 30 and the app leaves pictures out.

### Removed
- PC helper: the orange note "nicht synchron (App aktualisieren)"; the red version warning already says it.

## [2.21.0] - 2026-12-29

### Changed
- PC helper: all settings on one page without tabs, with shorter labels; the camera frame rate (30 or 60) is a slider.

## [2.20.0] - 2026-12-29

### Changed
- PC helper: the buffer can be up to 10 seconds (was 5), for weak or unsteady networks.

## [2.19.0] - 2026-12-29

### Changed
- PC helper: smaller value fields with the units in the labels, the buffer is entered in seconds, and "Raster", "Wasserwaage", "Vorschau" share one line below the sliders.

## [2.18.0] - 2026-12-29

### Changed
- PC helper: all sliders look alike, with the value to the right; every value can also be typed in (new for the fisheye correction).

## [2.17.0] - 2026-12-29

### Changed
- PC helper: the tabs "Videoeinstellungen" and "Programm" are now one tab, "Settings".

## [2.16.0] - 2026-12-29

### Changed
- PC helper: shorter labels "Raster", "Wasserwaage", "Vorschau" and "Puffer" (was "Synchron, Verzögerung").

### Removed
- PC helper window: the buttons "Kiosk einrichten" and "Update-Ordner für Handys öffnen" (both stay in the tray menu), the explanation below them and the program name on the tab "Programm".

## [2.15.2] - 2026-12-29

### Changed
- PC helper: while a sync delay is set, OBS always gets the phones through the helper; the USB/WLAN switching can only be turned off with the delay at 0.

## [2.15.1] - 2026-12-29

### Fixed
- Viewer page of the phone: the sound no longer lags many seconds behind (since the switch to AAC in 2.11.0).

### Changed
- PC helper: "Automatisch zwischen USB und WLAN umschalten" is on at every start; switching it off lasts until the program is closed.

## [2.15.0] - 2026-12-29

### Removed
- PC helper: the automatic turning of the picture and the list "Ausrichtung". OBS always gets the landscape picture; turn it there if needed.

## [2.14.0] - 2026-12-29

### Removed
- The lock buttons in the app and in the PC helper (also the picture lock of 2.13.0). The screen follows Android's rotation setting; fixed picture orientations stay available in the helper's "Ausrichtung" list.

## [2.13.0] - 2026-12-29

### Changed
- The lock button in the app now pins the picture that reaches the PC (landscape or upright), together with the screen. Unlocked, the picture follows the phone as before. A lock set in the PC helper goes first.

## [2.12.0] - 2026-12-29

### Changed
- App: the screen really turns now, following Android's rotation setting and rotation lock; held upright the buttons are at the bottom and the preview is tall. Before, the screen stayed landscape and only the buttons and the menu were turned. The stream is not affected.
- App: the lock button pins the current screen position. A kiosk phone follows its sensor.

## [2.11.1] - 2026-12-29

### Changed
- App: the menu button "Bildschirm: an, wird abgedunkelt" is orange.

## [2.11.0] - 2026-12-29

### Changed
- The sound is always compressed (AAC), also with capture times for the PC helper. Only a phone without a usable AAC encoder still sends uncompressed WAV.

### Removed
- App: the menu switch "Ton komprimieren".

## [2.10.0] - 2026-12-29

### Added
- Several phones stay in sync: every picture and piece of sound carries its capture time, the PC helper measures each phone's clock and shows everything the same delay after it was recorded (default 1500 ms, adjustable, 0 = off). App and PC helper both have to be 2.10.0.

### Changed
- PC helper: the common delay replaces "Glättung gegen Pausen" and its "auto" mode, which delayed every camera differently.
- With the PC helper the sound is transmitted uncompressed, also when "Ton komprimieren" is on.

## [2.9.1] - 2026-12-25

### Changed
- PC helper: the number field of the zoom looks like an input field of Windows 11 (rounded, line at the bottom in the accent colour while typing, the "x" inside the field).

## [2.9.0] - 2026-12-25

### Added
- PC helper: tab "Handy", the zoom can be typed in as a number next to the slider (comma or point, up to two decimals, Enter or leaving the field sends it, Esc undoes). Values outside the range of the camera are limited to it.

## [2.8.3] - 2026-12-25

### Changed
- App: in the menu all switches are at the top now, below the addresses; the selections (name, screen, camera, resolution, quality, frame rate) follow below them.

## [2.8.2] - 2026-12-25

### Changed
- App: "Ton komprimieren" (AAC audio) and "Wasserwaage" are on by default now. A phone on which a switch was already used keeps its setting.

## [2.8.1] - 2026-12-25

### Changed
- App: the menu switch "Beim Hochfahren starten" is called "Autostart" now and shares one row with "Fernsteuern".

## [2.8.0] - 2026-12-25

### Added
- App: menu switch "Beim Hochfahren starten" for ordinary phones (it existed in 1.11.0 only). Guckerl then opens itself after the phone has booted and begins to stream. Android 10 and newer need "Über anderen Apps einblenden" for that; the switch leads to the setting. With a PIN or pattern Android waits for the first unlock; without one the screen is turned on and the swipe lock screen is dismissed. On a kiosk phone the switch is not shown, Guckerl starts there anyway. New permission: RECEIVE_BOOT_COMPLETED.

## [2.7.4] - 2026-12-20

### Changed
- PC helper: the buttons "Ausrichtung sperren" and "Vorschau in eigenem Fenster" above the camera list are flat icon buttons with Windows icons now (Segoe Fluent Icons / MDL2), with a hover effect; a locked orientation is shown in orange.

## [2.7.3] - 2026-12-20

### Changed
- PC helper: the button "App auf x.y.z aktualisieren" moved from the tab "Handy" to the row below the camera list, between "Adresse kopieren" and "Programm beenden". It stays up to date whichever tab is open.

## [2.7.2] - 2026-12-20

### Changed
- App: after an update from the PC helper, Guckerl opens itself again. On an ordinary phone Android needs "Über anderen Apps einblenden" for that; the first update from the PC helper asks for it once.

## [2.7.1] - 2026-12-20

### Changed
- PC helper: the tab "Bild & Vorschau" is called "Videoeinstellungen" now.

## [2.7.0] - 2026-12-20

### Added
- PC helper: tab "Programm", "Wenn Guckerl Helper schon läuft": only one instance (a notice, as before), several instances at once, or close the running instances when it is started. Several instances: only the first one serves the OBS addresses (port 9000); the others show the preview and the settings.

## [2.6.6] - 2026-12-20

### Changed
- PC helper: the option "Automatisch zwischen USB und WLAN umschalten" no longer says "(empfohlen)".

## [2.6.5] - 2026-12-20

### Changed
- PC helper: the tab "Bild & Vorschau" is more compact. The headings and the grey explanations are gone; the explanations are tool tips of the controls now.

## [2.6.4] - 2026-12-20

### Fixed
- App: the camera no longer keeps searching for focus (the picture seemed to grow and shrink). It uses the continuous video autofocus, which moves smoothly, and always focuses on the middle of the picture.

## [2.6.3] - 2026-12-20

### Fixed
- PC helper: the tabs on the right no longer flicker while the values of the phone are read again every few seconds. Only values that really changed are set, and the tabs are drawn off screen first.

## [2.6.2] - 2026-12-20

### Changed
- PC helper: the tabs "Bild" and "Vorschau" are one tab "Bild & Vorschau" (picture for OBS first, then the preview in the window).
- PC helper: the button to update the app on a phone (tab "Handy") is always shown for a phone that supports it. It is active when the PC holds a newer APK and otherwise says why there is nothing to do (app up to date, no APK in the update folder, port in use), instead of being hidden.

## [2.6.1] - 2026-12-08

### Changed
- The PC helper's message after a successful firewall check is shorter.

## [2.6.0] - 2026-12-08

### Added
- The name of a phone can be changed in the PC helper (tab "Handy"). The OBS address follows the name, so the helper asks first and shows the new address; fisheye correction and orientation go with the phone.

## [2.5.3] - 2026-12-07

### Fixed
- Front camera: the picture of the PC helper was upside down in automatic orientation (the app sent the wrong angle for the front camera).

### Changed
- PC helper: while charging, the flash stands in the place of the warning marks, so the percentage stays where it is.

## [2.5.2] - 2026-12-07

### Changed
- PC helper: the battery column sits next to the phone name, right-aligned, with warning marks (! up to 50 %, !! up to 20 %, !!! up to 10 %) in the colours of the bar on the phone; the list needs no horizontal scroll bar any more.

## [2.5.1] - 2026-12-07

### Changed
- App: the battery level in the corner box is drawn as a bar (green, orange below half, red from 20 %).

## [2.5.0] - 2026-12-07

### Added
- Update the app from the PC: when the PC helper holds a newer APK (next to the program or in "Update") than a phone runs, the tab "Handy" shows "App auf x.y.z aktualisieren". The phone downloads it from the PC, checks it and installs it; on an ordinary phone Android asks for confirmation (and once for the permission to install apps). New permissions: REQUEST_INSTALL_PACKAGES, UPDATE_PACKAGES_WITHOUT_USER_ACTION.

## [2.4.0] - 2026-12-07

### Added
- Battery level: in the corner box of the app (also with "FPS" switched off) and in a column of the phone list of the PC helper (red from 20 % unless charging, a flash while charging).

### Changed
- PC helper: the list shows only phones that are there; one that has not reported for 12 seconds disappears and comes back by itself. The column "Status" is gone.

## [2.3.5] - 2026-12-07

### Fixed
- App: entering the camera name (and the kiosk update address) works the way the phone is held: the screen turns with the dialog and the keyboard and goes back to landscape afterwards.

## [2.3.4] - 2026-12-06

### Changed
- App: the selection lists have no close button any more (choose an entry, tap beside the list or use the back key).

## [2.3.3] - 2026-12-06

### Changed
- App: selection lists and help look like Android dialogs (system radio buttons, rounded window with shadow, only as big as the content, the screen is no longer greyed out).

## [2.3.2] - 2026-12-06

### Fixed
- App: selection lists and help texts of the menu turn with the phone like the menu itself (they always appeared in landscape).

## [2.3.1] - 2026-12-06

### Fixed
- App: the FPS display no longer covers the menu or the buttons; it moves to a free corner depending on how the phone is turned.

## [2.3.0] - 2026-12-06

### Added
- PC helper: orientation can be locked in all four positions (0, 90, 180, 270 degrees); the lock button takes the one shown right now.

### Fixed
- PC helper: the entries of a drop-down could hardly be picked, because the window refreshed every second and moved the highlight back.
- PC helper: with the phone looking down almost flat, the picture no longer flips on its own (automatic mode keeps the last orientation beyond 70 degrees of tilt).

## [2.2.1] - 2026-12-06

### Changed
- PC helper: the lock and the enlarge buttons moved to the preview side, right above the list of phones.

## [2.2.0] - 2026-12-06

### Changed
- PC helper: the preview moved above the list of phones and shares tabs with the setup guide ("Vorschau" / "Anleitung"; the guide is shown first until the setup is done). The right column holds the numbers and the settings tabs. The window is smaller (about 990 x 580) and can be made smaller. Replaces the hide button of 2.1.0.

## [2.1.0] - 2026-12-06

### Changed
- PC helper: more compact window. The setup guide can be hidden (button "Anleitung ausblenden", it hides itself once the setup is done), the list of phones needs room for four phones only, the tabs on the right take the room the window gives them and scroll when it is small, the left column is narrower. The window is about 280 px lower and 150 px narrower and can be made smaller.

## [2.0.2] - 2026-12-06

### Added
- App: remembers the chosen camera, the resolution per camera and mute for the next start (the orientation lock, quality, frame rate, screen mode and the switches were saved already).

## [2.0.1] - 2026-12-06

### Changed
- App menu: the web address now sits directly below the stream status, then the name of the phone.

## [2.0.0] - 2026-12-06

### Changed
- Version 2.0: stream status on top of the app menu, the name of the phone right below it.

## [1.29.1] - 2026-12-06

### Changed
- App menu tidied up: shorter labels ("Wasserwaage", "Ton komprimieren", "Fernsteuern") so two switches fit in a row; name of the phone at the very top, then screen and camera.

## [1.29.0] - 2026-12-06

### Added
- App: lock button between mute and menu: locks the orientation of the buttons and the menu the way it is shown right now.
- PC helper: lock button next to the preview: locks the picture in the orientation it is shown right now (same as the drop-down in tab Bild); press again to go back to automatic.

## [1.28.3] - 2026-12-05

### Fixed
- App: held upright, the menu and the buttons were cut off at the bottom (the layer was sized to the whole screen instead of
  the free area without the display cut-outs).

### Changed
- App: the buttons now only turn on the spot: the column stays at the right edge of the screen with stop on top, then mute,
  then menu, whichever way the phone is held (in the portrait layout the order is mirrored accordingly). The menu opens
  next to the column and slides in from there. When the phone is turned, the buttons and the menu turn with a short animation.

## [1.28.2] - 2026-12-05

### Changed
- App: the button "Beenden" closes Guckerl at once, without the question "Guckerl beenden?" (the dialog stayed landscape
  and was hard to reach).

## [1.28.1] - 2026-12-05

### Fixed
- App: held upright, the buttons and the menu were turned the wrong way (upside down); now they read upright.

## [1.28.0] - 2026-12-05

### Changed
- App: the phone's screen always stays landscape, so the whole picture is visible. When the phone is held upright, only the
  buttons and the menu turn to a portrait layout (buttons in a row at the bottom, the menu above them, readable upright).
  The position comes from the gravity sensor, with a dead zone; held flat it stays as it was. The menu entry "Anzeige am Handy"
  and its setting in the helper are gone.

## [1.27.3] - 2026-12-05

### Fixed
- App: the screen layout did not follow the phone's turn. The size was read from a context with a fixed configuration
  (landscape), so the portrait layout never came on; now the real screen size is used, and the layout is also arranged
  again whenever the root view changes its shape.

### Changed
- Windows helper: the orientation switch is a drop-down in the tab "Bild" again (Automatisch, Quer sperren, Hochkant
  sperren, Hochkant sperren andersherum gedreht); the row under the preview is gone.
- Windows helper: new drop-down "Anzeige am Handy" in the tab "Handy" turns the phone's screen from the PC (needs the new app).
- App: the screen orientation can be set remotely (state "orient", "orients").

## [1.27.2] - 2026-12-05

### Changed
- Windows helper: the orientation switch is always visible under the preview ("Ausrichtung": Auto, Quer sperren, Hochkant
  sperren) instead of a drop-down in the tab "Bild". The locks ignore the phone's sensors completely (for the top view,
  where the sensors do not clearly say upright or landscape). A second click on the portrait lock turns the picture the
  other way round.

## [1.27.1] - 2026-12-05

### Fixed
- App: the screen has its own layout for portrait now. The four buttons sit in a row at the bottom and the menu opens
  above them over the whole width; before, the landscape layout was kept and the menu was pushed off the screen when
  the phone turned (menu entry "Anzeige am Handy").

## [1.27.0] - 2026-12-05

### Added
- Windows helper: portrait or landscape picture. The stream from the phone stays landscape; the phone sends how it is
  held with every picture, and the helper turns the picture by quarter turns for OBS and its preview (for example
  upright videos for Instagram). Per camera in the tab "Bild": "Automatisch" (follows the phone, with a dead zone),
  "Quer festhalten" and "Hochkant festhalten" (lock). The tilt data stays in the turned picture, so the level line
  still fits, also after the fisheye correction (which used to drop it).
- App: "Anzeige am Handy" in the menu (landscape, portrait, automatic) turns only the phone's own screen, not the stream.

## [1.26.3] - 2026-12-05

### Fixed
- Windows helper: the main window no longer pushes itself in front of other windows (the large preview, the tray menu).
  Changing the window's minimum size and height activated it; this now happens without activating, and only when the
  height really changes.

## [1.26.2] - 2026-12-05

### Fixed
- Windows helper: a double click on the preview opens the large preview window, and it now stays in front. Before,
  the main window took the focus back at once and hid it.

## [1.26.1] - 2026-12-05

### Changed
- Windows helper: the tabs "Vorschau" and "OBS" are one tab "Vorschau" (preview, frame rate, smoothing, USB/WLAN
  switching), because for the user it is the same thing.
- Windows helper: the preview in the main window always has the phone's 16:9 shape, so the black bars at its sides are
  gone. The camera list takes the remaining height.

## [1.26.0] - 2026-12-05

### Changed
- Windows helper: the settings of the selected camera are now tabs in the main window instead of separate windows:
  "Handy" (camera, resolution, frame rate, quality, screen, zoom, sound, stream, restart), "Bild" (fisheye correction,
  grid, level line), "Vorschau" (preview, smoothing, USB/WLAN switching) and "Programm" (autostart, kiosk setup, firewall,
  update folder). The window "Handy fernsteuern" and its button are gone; the key C in the large preview opens the tab.
- Phone settings act at once, without OK: every change is sent to the phone when it is made (the zoom while the slider
  is dragged, at most about seven times a second). Changes made while a request is on its way are sent together afterwards.
  Errors show in the status line of the tab instead of a message box. What was changed lately is not overwritten by the
  phone's answers for four seconds; after a camera change the lists are read again when the phone has restarted its camera.

### Added
- Windows helper: the options `--no-network` (opens no port) and `--demo <port>` (a pretend phone at 127.0.0.1:<port>), to
  test the window without a phone and without a firewall question.

## [1.25.0] - 2026-12-05

### Added
- Windows helper: slider "Fischauge ausgleichen" (0 to 100 %) in the window "Handy fernsteuern", per camera. The helper
  straightens the barrel distortion of a wide-angle camera in the picture it passes to OBS and to the preview
  (radius r becomes r * (1 - k * r^2); no black edges, the corners are cut off a little). It is done on the PC, so it
  works with every phone model and the phone is unchanged. It acts at once (not with OK) and is remembered per camera.
  It needs the automatic USB/WLAN switching, because with "direct" OBS gets the picture from the phone. The picture is
  decoded, calculated on all processor cores and encoded again (JPEG quality 92) while the slider is above 0.

## [1.24.1] - 2026-12-05

### Fixed
- Windows helper: in OBS the sound came about 2.8 seconds after the picture (measured in a recording: the cue ball hits
  the green ball, the click is heard 2.8 s later). The page for OBS played the sound with an audio element, which buffers
  a live stream like a file and never catches up. The page now plays the sound itself (Web Audio, AAC through WebCodecs)
  with a buffer of about 120 ms and drops what is further ahead, so the delay cannot grow. The audio element stays as
  fallback where Web Audio or WebCodecs is missing.
- Windows helper: the sound queue of a listener held up to 4 seconds (WAV); now at most about 300 ms.
- Windows helper: while someone listens, the picture is held back by 150 ms (the lead of the sound player), so that
  picture and sound stay together in OBS.

## [1.24.0] - 2026-11-28

### Added
- Remote restart: the window "Handy fernsteuern" of the Windows helper has the button "Handy neu starten" (asks first,
  works over WLAN or USB tethering like the other remote control functions). It is active only for kiosk phones, because
  Android lets only a device owner restart the phone. The app offers it as `canreboot` and accepts `reboot=1`.
  As with the whole remote control there is no password: anyone in the same network can send it while remote control is
  allowed on the phone.

## [1.23.5] - 2026-11-28

### Fixed
- Kiosk mode: the app is pinned (lock task mode) only 4 seconds after it came to the front. Pinning while Android was
  still turning the screen (start after an update or after the setup) left the screen in portrait, with only a square of
  1080 x 1080 pixels reacting to touch (Galaxy S21 5G, Android 15).

## [1.23.4] - 2026-11-28

### Changed
- No functional changes. A version with a higher version code to test the self update of kiosk phones.

## [1.23.3] - 2026-11-28

### Added
- Windows helper: at the end of the kiosk setup it reads over USB whether the whole app window takes touches. Seen on a
  Galaxy S21 5G: sometimes the screen does not turn with the kiosk and only a square of 1080 x 1080 pixels reacts.
  In that case the helper switches the phone's screen off and on again (at most twice) and checks again.
  This covers the setup only; the trigger of the fault is not known yet and the app itself is unchanged.
- Windows helper: button "Kiosk einrichten" in the main window (before: only in the menu of the tray icon).

## [1.23.2] - 2026-11-28

### Fixed
- The camera preview laid itself out without end (about 30 times per second): each layout pass set the layout parameters
  again and so asked for the next pass. They are now set only when the size changes.

### Added
- Emergency exit from the PC: the button "Kiosk aufheben (USB)" in the helper's kiosk window gives up the kiosk without
  any touch on the phone (receiver `KioskReleaseReceiver`, only callable by adb and the system). The PC has to be allowed
  for USB debugging with "always allow" before the kiosk is set up.

### Changed
- Lock task mode and the disabled status bar are on again (off in 1.23.1). The cause of the dead buttons seen on a Galaxy
  S21 5G is not confirmed.

## [1.23.1] - 2026-11-28

### Changed
- Kiosk mode: lock task mode is switched off and the status bar is no longer disabled (temporary). On a Galaxy S21 5G
  the buttons did not react in kiosk mode and the kiosk could not be left; the cause is not found yet. Guckerl stays the
  home app, so it still starts after power-on.

## [1.23.0] - 2026-11-21

### Added
- Windows helper: the window "Handy fernsteuern" has a new row "Handy-Bildschirm" (on and dimmed, on and bright, may
  switch off). The app reports and accepts it through the existing remote control (`screen`, `screens`).

### Changed
- The standard of the screen setting is fixed to "on, dimmed when somebody watches" (before, an old stored value of a
  very early version could decide). A phone keeps the value it has saved; change it in the menu or from the helper.
- On a kiosk phone (device owner) the option "may switch off" is not offered.

## [1.22.3] - 2026-11-21

### Changed
- The app now starts with the menu closed on every phone (before: only in kiosk mode, and open on a normal start).
  The button with the three bars opens the menu.

## [1.22.2] - 2026-11-21

### Changed
- Kiosk mode (device owner): the app starts with the menu closed, so an unattended phone shows only the picture after
  power-on. The button with the three bars opens the menu. Without device owner the menu is open at start as before.

## [1.22.1] - 2026-11-14

### Changed
- Windows helper: the newest `Guckerl-x.y.z.apk` is looked for next to the program as well as in the folder `Update`.
  Kiosk setup and the update service therefore work with just the APK and the exe in one folder; the `Update` folder
  stays optional.

## [1.22.0] - 2026-11-14

### Added
- Windows helper: setup window "Handy als Kiosk einrichten" (tray menu). One click on a phone that is connected by USB:
  detects maker and model, checks that no account is on the phone, installs the newest APK of the Update folder, sets
  Guckerl as device owner, hands over the address of the update service, and on non-Samsung phones tries to switch on
  "power on when charging" with fastboot (`oem off-mode-charge 0`). A plain-language result lists what worked and what
  is left to do by hand. Samsung phones get a hint instead (Knox or lpm way, not automated yet).
- adb and fastboot are not shipped. The window looks for them (next to the program, in an Android SDK, on the PATH) and
  otherwise offers to download Google's platform-tools after asking.
- Start.bat links `System.IO.Compression.FileSystem.dll` (for unpacking the platform-tools).

### Unchanged
- The app itself did not change; the setup is optional and only for dedicated webcam phones.

## [1.21.0] - 2026-11-14

### Added
- Self update for a kiosk phone (device owner only): at every start of the app and then once a day, the phone asks the
  update service for `version.json`. When the `versionCode` is higher, it downloads the APK, checks the SHA-256 and
  installs it through a PackageInstaller session without any prompt. After the update the app opens again.
  When the service is not reachable the phone keeps working and tries again after 15 minutes.
- The update address is set in the menu (shown in kiosk mode only) or handed over with
  `adb shell am start -n de.stefan.guckerl/.MainActivity --es updateurl <PC>` (port 9001 is the default).
- Windows helper: update service on port 9001 (option `--update-port`). It serves the newest `Guckerl-x.y.z.apk` of the
  folder `Update` next to the program (option `--update-dir`); version code and hash are made from the file automatically.
  Tray menu: "Update-Ordner für Handys öffnen". The firewall rule of the program file covers the new port.

### Unchanged
- A phone that is not device owner never contacts the update service; Guckerl stays a plain app there.
- Every version must be signed with the same key (the debug key of the build PC) and raise the version code.

## [1.20.0] - 2026-11-14

### Added
- Optional kiosk mode for a phone that serves only as a webcam. It switches on only when Guckerl is set as device owner
  (`adb shell dpm set-device-owner de.stefan.guckerl/.GuckerlAdmin`): the app becomes the home app (so it starts by itself
  after every boot), is pinned in lock task mode, the lock screen and status bar are off, the screen stays on while
  charging, and camera and microphone are granted.
- Emergency exit: tap five times in the top left corner. A dialog offers the system settings (the kiosk returns when you
  switch back to Guckerl) or "Kiosk aufheben", which gives up the device owner role completely.
- In kiosk mode the screen setting "may switch off" is skipped.

### Unchanged
- Without device owner nothing changes: Guckerl stays an ordinary app that you start by hand and check on the PC. The home
  app entry is a disabled alias that is only switched on in kiosk mode.

## [1.19.3] - 2026-11-11

### Changed
- Windows helper: the program file made by Start.bat carries the version in its name, `GuckerlHelper-<version>.exe`, so it
  is always clear which version is open. Start.bat reads the version from `Quellcode\Version.cs`, closes every running
  `GuckerlHelper*` program, rebuilds when the version changed and removes the older files of the folder.
- The autostart entry follows the new file name when the old file is gone and the new one lies in the same folder.
  (An entry that points into another folder is not changed; switch the autostart check box off and on there.)
- The Anleitung names the new file name.

## [1.19.2] - 2026-11-11

### Changed
- The helper's exe now carries the version in its file properties (Explorer: right click, Properties, Details: file
  version and product version), generated from the app's version like the APK's name. The compiled test copies are named
  `GuckerlHelper-<version>.exe`.

## [1.19.1] - 2026-11-11

### Fixed
- Windows helper, smoothing: the sound was only delayed, not smoothed. A pause in the network (for example 300 ms) still
  became a gap in the sound, while the picture went on evenly, and the sound then lagged behind the picture. The sound
  now goes through the same kind of buffer as the picture: it is held back by the same time and played out in the
  steady rhythm of the sound itself, so a pause no longer makes a gap and picture and sound stay together.
  Measured with a simulated phone that stalls for 250 ms every 3 seconds and a buffer of 400 ms: gaps in the sound
  7 -> 0 (before: picture 0 gaps, sound 7 gaps); delay of picture and sound 407 ms and 420 ms.
- The buffer works on whole samples (WAV) or whole frames (AAC), so nothing is cut in the middle when the buffer is
  made smaller; when "auto" raises the buffer, the sound waits until it is filled, when it lowers it, the oldest
  pieces are dropped.

## [1.19.0] - 2026-11-09

### Added
- Horizontal line (spirit level): a line that stays level whatever the phone does, with tilt ("Neigung", how far the
  camera looks down) and rotation ("Verdrehung") as numbers. It turns green when the rotation is within 0.5 degrees.
  Menu switch "Waagerechte Linie (Wasserwaage)" on the phone (off by default) and a check box "Waagerechte Linie über
  der Vorschau" in the PC helper (key L in a preview window); both are independent. The phone's switch can also be
  changed from the helper's remote control window.
- The line is only drawn on the phone's screen and in the helper. The stream to OBS is not changed: the phone only
  adds the two numbers as an invisible comment to every JPEG (`guckerl:r=...;p=...;`), 27 bytes per picture.
- Uses the phone's gravity sensor (accelerometer as a fallback) and the camera's sensor orientation, so the line is
  right whichever way the phone is turned. When the phone points almost straight up or down, the rotation is not shown.
- Without tilt data (older app on the phone) the helper says so.

## [1.18.0] - 2026-11-06

### Changed
- Windows helper, remote control window: the changes are no longer sent one by one. They are collected and sent
  together with the new button "OK", then the window closes; "Abbrechen" (or Esc) closes it without sending anything.
  Enter works as OK. While the user is editing, the regular polling of the phone no longer overwrites the changed
  settings. If the phone cannot be reached or has the remote control switched off, the window stays open with the
  changes and says so.
- After a camera change, a changed zoom is sent after the camera has started (the zoom range belongs to the new
  camera); a resolution chosen for the old camera is not sent.

## [1.17.2] - 2026-11-06

### Fixed
- Windows helper: the notice at the bottom (versions do not fit) no longer flickers. It was brought to the front and
  redrawn every second; now this happens only when it appears, and the panel draws double-buffered.

## [1.17.1] - 2026-11-06

### Fixed
- Windows helper: the camera list no longer flickers. It was cleared and filled again every second; now the rows are
  updated in place (only changed texts are touched), the selection stays, and the list is drawn double-buffered.

## [1.17.0] - 2026-11-06

### Added
- Windows helper: it notices when the Windows Firewall blocks it (a block rule for this program file, or no rule that
  allows incoming connections in the current network profile). When no phone has shown up after 20 seconds it asks the
  user whether to fix that; on "Ja" it starts itself again with administrator rights (the Windows prompt appears once)
  and replaces the rules of this one file by an "allow" rule for all profiles. The same is available any time in the
  tray menu ("Firewall prüfen und freigeben ..."). Nothing is changed without the user's answer.
- Test option `--firewall-test [file]` prints the check result and the commands, and changes nothing.
- The Anleitung has a section about the firewall.

## [1.16.0] - 2026-11-06

### Added
- Remote control of the phone from the PC helper: the button "Handy fernsteuern ..." (in a preview window: key C or the
  right mouse button) opens a window for the chosen phone to change the camera, resolution, camera frame rate, image
  quality, zoom, sound (mute) and stream on/off. The window asks the phone every three seconds, so changes made at the
  phone show up too.
- Phone: new addresses `/control/state` (GET) and `/control/set` (POST), only answered when the request carries the
  header `X-Guckerl-Control` (a web page in a browser cannot send it, so it cannot switch the camera behind the user's
  back). New menu switch "Fernsteuerung vom PC erlauben" (on by default).
- Helper: more than two connections to the same phone are allowed now (stream, sound and remote control).

## [1.14.1] - 2026-11-06

### Changed
- Windows helper, grid: the lines are dashed now and form squares counted from the centre of the picture, eight squares
  across the picture width. A billiard table (1:2) fits exactly as 4 x 8 squares; where the picture size does not fit
  the squares, the partial squares are at the edges. The two centre lines are stronger and the centre has a ring.

## [1.14.0] - 2026-11-06

### Added
- Windows helper: check box "Raster über der Vorschau einblenden" in the settings area on the right. The grid (thirds in
  both directions and a small cross in the middle) is drawn over the preview picture and over the preview windows, to
  align the phone. In a preview window the key G or the right mouse button switches it too. The setting is remembered.
- The check boxes in the settings area are laid out evenly: same distance, long texts get as many lines as they need.

## [1.13.0] - 2026-11-05

### Added
- Windows helper: slider "Glättung gegen Pausen" (0 to 1000 ms, or "auto" at the far right, with an input field). The
  helper then holds picture and sound back for that time and passes them to OBS evenly, so that short pauses in the
  network are covered. Picture and sound are delayed by the same time and stay in sync. In "auto" the buffer follows
  the longest pause of the last 30 seconds; the time in use is shown behind the slider. Default is off (0 ms).
  Only applies while the automatic USB/WLAN switching is on.
- Helper options for tests: `--volatile` (no registry access) and `--smooth <ms|auto>`.
- The Anleitung explains the new setting.

## [1.12.5] - 2026-11-05

### Changed
- While the app is open, it now holds a WiFi lock in low-latency mode (Android 10 and newer, otherwise high-performance
  mode). Android's WiFi power saving can otherwise delay data by 100 to 300 ms in bursts, which shows up as pauses
  in the stream.

## [1.12.4] - 2026-11-05

### Changed
- Windows helper, Start.bat: closes every running Guckerl Helper (with `taskkill`), also those that were started from
  another folder. Before, only the one from the same folder was closed.

## [1.12.3] - 2026-11-05

### Changed
- Windows helper, Start.bat: a Guckerl Helper that is still running from the same folder is now closed at every start,
  not only before rebuilding. So a double click on Start.bat always gives exactly one fresh instance (restart) instead
  of a second instance that only says "läuft bereits".

## [1.12.2] - 2026-11-05

### Fixed
- Windows helper, Start.bat: before the program is rebuilt (first start or after an update), a still running Guckerl
  Helper from the same folder is closed. Before, the build failed because the file was in use. Also, the harmless
  compiler warning is no longer shown.

## [1.12.1] - 2026-11-05

### Changed
- Windows helper: a hint such as "Der PC zeigt weniger an, als ankommt." is shown as its own orange line below the
  numbers. The numbers themselves are no longer coloured.

## [1.12.0] - 2026-11-05

### Added
- Menu switch "Ton komprimiert (AAC, spart Daten)": the phone then delivers /audio as AAC (about 64 kbit/s) instead of
  uncompressed WAV (768 kbit/s). The PC helper passes either format on. Experimental: whether OBS plays the compressed
  stream well has to be tested (after switching, load the source in OBS again). If the phone has no AAC encoder, it
  stays with WAV.

### Removed
- The switch "Beim Hochfahren automatisch starten" of 1.11.0 (the system of the user does not grant the permission
  "display over other apps"), together with the boot receiver and the two permissions.

## [1.11.0] - 2026-11-05

### Added
- Menu switch "Beim Hochfahren automatisch starten": Guckerl opens itself after the phone has started (and after an
  update of the app) and begins to stream. For that Android needs the one-time permission "display over other apps"
  (the switch leads to the setting), and no screen lock may be set, otherwise Android waits for the unlock first.
  New permissions: RECEIVE_BOOT_COMPLETED and SYSTEM_ALERT_WINDOW.

## [1.10.3] - 2026-11-05

### Fixed
- Windows helper: the whole window no longer "hops". The statistics block had a different height depending on the
  state (no picture / picture / pause hint), which moved everything below it and resized the window again and again.
  It now has a fixed height, and the layout only changes controls whose position really changed.

## [1.10.2] - 2026-11-05

### Changed
- Windows helper: the frame rate slider of the main window applies to all preview windows together. At "max" the
  windows fetch everything the phone delivers; at 0 they stop. (1.10.1 had made them always unlimited.)

## [1.10.1] - 2026-11-05

### Changed
- Windows helper: the extra preview windows no longer limit the frame rate to 30; they fetch the stream unlimited like
  OBS, so they can be used for measuring. The title shows frames per second, megabit per second and the longest pause.

## [1.10.0] - 2026-11-05

### Added
- Windows helper: the window can be resized and maximized. The picture on the right side and the camera list take
  the extra room.
- Windows helper: a button next to the preview statistics (and a double click on the preview picture, or the right
  mouse button on a camera in the list) opens the live picture of a phone in its own window. This works for every phone;
  each phone gets its own window, which can be resized freely.
- In such a window, a double click (or F11) switches to borderless full screen; Esc or another double click goes back.

## [1.9.1] - 2026-11-05

### Fixed
- Windows helper window: the notice about differing versions was partly covered and cut off. It now sits fully visible
  below the buttons, in bold red text on a light red background with a red frame; its size and the window height follow
  the real text size.

## [1.9.0] - 2026-11-05

### Changed
- The two menu items "Display abdunkeln, wenn jemand zuschaut" (switch) and "Bildschirm bleibt an" (button) are merged
  into one button "Bildschirm" with three steps that change with every tap: stays on and is dimmed when somebody
  watches (default), stays on and bright, may switch off. The previous dimming setting is taken over.

## [1.8.6] - 2026-11-05

### Changed
- Windows helper window: the frame rate reads like one sentence now ("Bildrate der Vorschau: [53] FPS"), with the input
  field placed directly behind the label and exactly centred on the same line.

## [1.8.5] - 2026-11-05

### Changed
- Windows helper window: the frame rate input field now sits right behind the label "Bildrate der Vorschau (FPS)"
  and replaces the redundant displayed value. The slider below uses the full width.

## [1.8.4] - 2026-11-05

### Fixed
- Windows helper window: with larger Windows scaling the slider covered the explanation and the input field sat too
  low. Everything below the preview is now placed from the real control sizes, so nothing overlaps, no gap remains and
  the input field is centred on the slider line.

## [1.8.3] - 2026-11-05

### Changed
- Windows helper window: the frame rate slider with its label, input field and explanation now sits directly below the
  preview. The input field is centred on the slider (the slider has no ticks any more, which shifted its middle).
  The three check boxes ("Vorschau anzeigen", "Automatisch zwischen USB und WLAN umschalten", "Beim Windows-Start
  automatisch starten") are stacked below each other at the bottom of the right column.
  The preview moved to the top and the window is only as tall as its content: it grows only while a message (no camera
  found, version notice) is shown at the bottom.

## [1.8.2] - 2026-11-05

### Changed
- Windows helper: when the version of the helper and of a phone's app do not fit together, an orange notice with a bold
  headline appears at the bottom of the window. It names the phones concerned (all phones seen lately, not only the
  selected one) and says what to do. As long as everything fits, nothing is shown.

## [1.8.1] - 2026-11-05

### Changed
- Windows helper, tidier window: the switch for the automatic USB/WLAN switching and the checkbox "Vorschau anzeigen"
  moved next to the preview. The input field ("max") sits to the right of the frame rate slider and its description is
  gone, the explanation of the slider stands directly below the slider. The line "Hilfsprogramm …" below the list is
  gone. The version of the helper stays in the window title, the app's version in the column "App", and the hint under
  the list still appears when the two do not fit together.

## [1.8.0] - 2026-11-04

### Added
- The Windows helper shows its version (window title) and the version of the phone's app, and says whether both fit
  together ("Hilfsprogramm 1.8.0 · Handy-App 1.8.0 – passt"). The list has a new column "App". Both parts fit together
  when major and minor version are equal; otherwise an orange note appears.
- The phone reports its app version in the announcement message and on `/info`. The helper's own version is written
  into the zip by the app's build (`Version.cs`), so it always equals the app's version.

### Changed
- `Start.bat` rebuilds the helper after an update (it compares `Version.cs` with the one the program was built from)
  instead of only when the program is missing.
- In the list, the status "nicht erreichbar" is shortened to "offline".

## [1.7.0] - 2026-11-04

### Added
- Dimming: once somebody is watching the stream, the screen turns black and as dark as possible after 10 seconds.
  A tap wakes it, and it wakes up by itself when nobody watches any more. On an OLED screen a black picture uses
  almost no power; the app keeps streaming as before.
- Switch "Display abdunkeln, wenn jemand zuschaut" in the menu (on by default): when it is off the display stays
  fully bright.

## [1.6.0] - 2026-11-04

### Added
- Button "Beenden" in the bottom row of the menu (next to "Hilfe" and "PC-Programm senden"). After a confirmation it
  stops the stream, releases the camera and the microphone, removes the app from the list of recent apps and ends
  the process.

### Changed
- The three buttons in the bottom row are equally wide; their text is a little smaller so that nothing is clipped.

## [1.5.0] - 2026-11-04

### Added
- Menu entry "Kamera-Bildrate" with "bis 60 FPS" (default) and "30 FPS". The choice is saved.

### Changed
- The camera's frame rate was limited to 30 fps in the code. It now goes up to 60 fps where the camera and the chosen
  resolution allow it, and falls back to 30 fps in dim light so that the picture does not get too dark. A resolution
  that cannot reach 60 fps keeps its own limit.
- Three encoder threads instead of two, to keep up with 60 fps.

## [1.4.0] - 2026-11-04

### Added
- Automatic switching between USB and WLAN: the Windows helper reaches a phone over several connections at once, chooses
  the best one (USB before cable before WLAN) and switches by itself when a connection fails or a better one appears.
  OBS stays connected: it always talks to `localhost`, and the helper relays picture and sound from the phone.
  In a test with two simulated connections the stream continued within about a second, without OBS reconnecting.
- The helper also finds phones whose broadcast messages do not arrive: it asks the PC's gateways (the phone is the
  gateway with USB tethering and with its own hotspot) for the new `/info` page of the app.
- The app's menu lists all addresses of the phone with the kind of connection (WLAN, hotspot, USB, LAN) and updates
  them every second, for example when a USB cable is plugged in.
- The helper's list shows the active connection and the other ways to reach the phone.
- Option `--udp-port` for the helper (other port for the announcement messages, mainly for tests).

### Changed
- The helper relays the stream instead of redirecting OBS to the phone. A checkbox below the list turns the automatic
  switching off and restores the old redirect. The phone now serves a single viewer (the helper) instead of several.
- The preview's frame rate setting now sets how fast the phone sends while only the preview is open; while OBS is
  connected the phone sends at full rate for both.
- The counters under the preview show what arrives from the phone (the real connection), not the local relay.

### Fixed
- The message "Guckerl Helper läuft bereits" was shown as "l00E4uft".
- The preview skips a picture it cannot decode instead of dropping the connection.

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
