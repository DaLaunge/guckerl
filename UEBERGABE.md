# Guckerl (WiFi Cam) – Übergabe-Beschreibung

Stand: Version 1.13.0 (November 2026) · Lizenz: GPL-3.0-or-later · Urheber in den Quelltexten: „DaLaunge“

## 1. Was ist Guckerl?

Guckerl macht aus einem Android-Handy eine kabellose Webcam für **OBS Studio**. Das Handy sendet Bild
(Motion-JPEG) und Ton über das lokale Netzwerk (WLAN oder USB-Tethering). OBS holt den Strom über eine
Browser- oder Medienquelle ab.

Es besteht aus zwei Teilen:

| Teil | Was | Wo |
|---|---|---|
| **Guckerl-App** | Android-App (APK), nimmt Kamera und Mikrofon auf und stellt sie per HTTP bereit | `app/` |
| **Guckerl Helper** | kleines Windows-Programm (optional, empfohlen), gibt jeder Kamera eine feste Adresse, zeigt eine Vorschau, schaltet selbstständig zwischen USB und WLAN um und glättet Pausen | `pc-helper/` |

Keine Werbung, keine Tracker, keine Google-Dienste, keine fremden Bibliotheken. Der Strom läuft nur im lokalen Netz.

## 2. Funktionen

**App**
- Vollbild-Vorschau mit Fadenkreuz, Zwei-Finger-Zoom (auch 0,5× bei Weitwinkel), Kamera- und Auflösungswahl
- Bildrate bis 60 fps, Bildqualität automatisch (passt sich der Verbindung an) oder fest
- Stumm-Schalter, FPS-Anzeige, Stream pausieren, ohne dass OBS die Verbindung verliert
- Bildschirm: bleibt an und wird abgedunkelt, sobald jemand zuschaut / bleibt hell / darf ausgehen
- Ton wahlweise unkomprimiert (WAV, 768 kbit/s) oder komprimiert (AAC, etwa 64 kbit/s, noch nicht mit OBS erprobt)
- Mehrere Handys gleichzeitig, jedes mit eigenem Namen
- Button „PC-Programm senden“ verschickt den Helper (Zip mit Quelltext) per Mail oder Messenger an den PC

**Helper (Windows)**
- Feste Adresse pro Kamera: `http://localhost:9000/<name>/` – bleibt gleich, auch wenn sich die IP des Handys ändert
- Findet die Handys selbstständig im Netz (UDP-Broadcast) und über USB-Tethering
- Wählt automatisch den besten Weg (USB vor LAN vor WLAN), OBS bleibt dabei verbunden
- Live-Vorschau mit Zählern (empfangen, angezeigt, Datenrate, längste Pause), Bildrate einstellbar
- Eigene Vorschaufenster pro Handy, frei skalierbar, Doppelklick oder F11 = randloser Vollbildmodus
- „Glättung gegen Pausen“: Puffer von 0 bis 1000 ms oder „auto“, Bild und Ton werden gleich lang verzögert
- Versionsprüfung: Hilfsprogramm und App müssen in **Hauptversion und Nebenversion** übereinstimmen,
  sonst erscheint ein rotes Hinweisfeld
- Fenster ist in der Größe veränderbar, Autostart mit Windows wählbar

## 3. Inbetriebnahme für Nutzer

**Handy**
1. APK `Guckerl-<Version>.apk` installieren (Installation aus unbekannten Quellen erlauben).
2. App öffnen, Kamera- und Mikrofonzugriff erlauben.
3. Menü (Symbol ≡) öffnen und der Kamera einen Namen geben, zum Beispiel „Küche“.

**PC (nur einmal einrichten)**
1. In der App im Menü „PC-Programm senden“ wählen und die Zip-Datei an den PC schicken.
2. Zip entpacken (zum Beispiel nach Dokumente) und `Start.bat` doppelklicken. Beim ersten Start wird das Programm
   mit dem in Windows enthaltenen C#-Compiler erstellt, das dauert einige Sekunden. Es ist nichts zu installieren.
3. Im Fenster die Kamera wählen, „Adresse kopieren“.
4. In OBS: Quellen → Plus → **Browser**, URL einfügen, Breite 1280, Höhe 720.

Ohne Helper geht es auch: Browser-Quelle mit `http://<Handy-IP>:8080/` (die IP sollte dann fest vergeben sein).

**Wichtig:** Der Strom ist weder verschlüsselt noch durch ein Passwort geschützt. Jeder im selben Netz kann ihn sehen.
Nur in vertrauenswürdigen Netzen verwenden.

## 4. Technik in Kürze

- **Handy-Server:** TCP-Port 8080 (reiner `ServerSocket`, keine Bibliothek)
  - `/video` (optional `?fps=N`) – `multipart/x-mixed-replace`, JPEG-Einzelbilder
  - `/audio` – WAV (endloser Kopf) oder AAC (ADTS), je nach Einstellung
  - `/snapshot` – ein JPEG, `/info` – `GUCKERL1|Name|Port|Version`, `/` – Seite mit Bild und Ton
- **Entdeckung:** UDP-Broadcast `WIFICAM1|Name|Port|Version` an Port 9876, zusätzlich NSD (`_http._tcp`)
- **Bildaufnahme:** Camera2 → YUV_420_888 → NV21 → JPEG, drei Encoder-Threads, automatische Qualität 25–90
- **Helper-Server:** Port 9000, je Kamera ein Relay, das den Strom vom besten Pfad holt und an OBS weitergibt;
  Glättung als Jitter-Puffer im Relay
- **Programmiersprachen:** Java (App), C# 5 ohne Zusatzbibliotheken (Helper, .NET Framework, Windows-Compiler `csc.exe`)
- `minSdk` 24, `targetSdk` 36

## 5. Bauen und Veröffentlichen

Voraussetzung: JDK 17 oder neuer, Android SDK (Plattform 36).

```
./gradlew assembleDebug      # APK in app/build/outputs/apk/debug
./gradlew assembleRelease    # unsignierte Release-APK (F-Droid signiert selbst)
```

Der Gradle-Build packt `pc-helper/` als `GuckerlHelper.zip` in die App, es liegen keine fertigen Programme im Repository.

Versionierung nach SemVer (`MAJOR.MINOR.PATCH`, `versionCode = MAJOR*10000 + MINOR*100 + PATCH`). Jede Änderung erhöht
mindestens PATCH, ein neues Feature MINOR. Bei jeder neuen Version aktualisieren:
`app/build.gradle`, `CHANGELOG.md`, `fastlane/metadata/android/{de,en-US}/changelogs/<versionCode>.txt`,
`fdroid/de.stefan.guckerl.yml`. Danach committen, mit `vMAJOR.MINOR.PATCH` taggen und pushen.

Repository: `https://github.com/DaLaunge/guckerl` (öffentlich). **Stand beachten:** Im Remote liegt bisher nur der erste
Commit. Die Versionen bis 1.13.0 sind lokal committet und noch nicht veröffentlicht. Es gibt noch keinen Tag und keinen
GitHub-Release mit APK.

## 6. Getestet / noch offen

**Getestet:** Pixel 10 Pro Fold (Android 16) als Handy, Surface Pro 11 als PC, OBS-Browserquelle, WLAN über Handy-Hotspot,
USB-Umschaltung. Der Helper und die neueren Funktionen (Glättung, Vorschaufenster) wurden am PC zusätzlich mit simulierten
Handys geprüft.

**Offen oder bekannte Grenzen**
- AAC-Ton: auf dem Handy und in OBS noch nicht erprobt, WAV bleibt der sichere Standard
- Ton bei ausgeschaltetem Bildschirm: die Kamera pausiert, ein Vordergrunddienst ist nicht umgesetzt
- Start nach dem Neustart des Handys ist nicht eingebaut: Android erlaubt das nur mit der Berechtigung
  „Über anderen Apps einblenden“, die auf dem Gerät des Auftraggebers nicht vergeben werden konnte, und nach einem
  Neustart muss ein Handy mit Bildschirmsperre erst entsperrt werden
- Helper nur für Windows, keine Mac- oder Linux-Version
- Die APK ist mit dem Debug-Schlüssel signiert, für den Store signiert F-Droid selbst
- Einreichung bei F-Droid steht aus (Entwurf in `fdroid/`, Einreichung über GitLab `fdroiddata`)
- Es gibt keine Bildschirmfotos für den Store

## 7. Lizenz und Mitwirken

GPL-3.0-or-later (siehe `LICENSE`). Quelltext und Änderungsverlauf: `CHANGELOG.md`.
