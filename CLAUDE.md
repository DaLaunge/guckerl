# CLAUDE.md – Guckerl (WiFi Cam)

Android-Handy als kabellose Webcam für OBS. Sprache mit dem Nutzer: Deutsch. Sprache im Repository: Code-Kommentare,
README und CHANGELOG englisch, Oberflächentexte deutsch.

## Aufbau

| Pfad | Inhalt |
|---|---|
| `app/` | Android-App, Java 17, `de.stefan.guckerl`, minSdk 24, compile/targetSdk 36, ohne AndroidX und ohne fremde Bibliotheken |
| `pc-helper/GuckerlHelper.cs` | Windows-Programm, eine einzige C#-Datei (C# 5, gebaut mit dem `csc.exe` von Windows) |
| `pc-helper/Start.bat`, `Anleitung.txt` | wandern mit dem Quelltext als `GuckerlHelper.zip` in die APK |
| `fastlane/`, `fdroid/` | Store-Texte und Entwurf des F-Droid-Rezepts |
| `CHANGELOG.md` | Änderungsverlauf, die verlässlichste Quelle zum Stand |
| `PLAN-KIOSK-AUTOSTART.md` | Plan für Kiosk, Autostart und Selbst-Update |
| `UEBERGABE.md` | Beschreibung von Version 1.13.0, teilweise veraltet |

`Guckerl-aktuell/`, `Guckerl-<Version>/` sind Ausgabeordner, keine Quellen.

## Bauen

```
./gradlew assembleDebug      # APK in app/build/outputs/apk/debug
./gradlew assembleRelease    # unsignierte APK für F-Droid
```

Benötigt JDK 17 und das Android SDK (Plattform 36). `pc-helper/Version.cs` enthält nur den Platzhalter `Entwicklung`;
die echte Version erzeugt der Gradle-Task `helperVersion` nach `app/build/generated/helper-version/Version.cs`.

Helper bauen (nach dem Gradle-Build, PowerShell, Projektordner):

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /win32icon:pc-helper\guckerl.ico /nowarn:649 /out:GuckerlHelper.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.FileSystem.dll pc-helper\GuckerlHelper.cs app\build\generated\helper-version\Version.cs
```

Für Testbuilds `/out:` in einen temporären Ordner legen.

## Version und Release

Jede Änderung an App oder Helper erhöht die Version: PATCH bei Fehlerbehebungen, MINOR bei neuen Funktionen.
`versionCode = MAJOR*10000 + MINOR*100 + PATCH`. Gemeinsam anpassen:

- `app/build.gradle` (`versionName`, `versionCode`)
- `CHANGELOG.md`
- `fastlane/metadata/android/{de,en-US}/changelogs/<versionCode>.txt`
- `fdroid/de.stefan.guckerl.yml`

Nach jedem Release-Build zweimal ausliefern (APK = der Debug-Build):

- `Guckerl-aktuell/`: `GuckerlHelper.exe` und `Guckerl-<Version>.apk`, Inhalt ersetzen (alte APK entfernen).
  Der Pfad bleibt gleich, damit die Windows-Firewall nicht erneut fragt.
- `Guckerl-<Version>/`: `GuckerlHelper-<Version>.exe` und `Guckerl-<Version>.apk`, bleibt als Archiv.

Der Unterordner `Update/`, den der Helper dort anlegt, gehört nicht zur Auslieferung. Keine losen APKs oder EXEs im
Projektstamm. Am Ende die Ordner nennen.

Der Debug-Schlüssel (`~/.android/debug.keystore`, Kopie in `../guckerl-keystore/`) darf nicht verloren gehen oder
wechseln: Android installiert ein Update nur mit derselben Signatur. Er gehört nicht ins Repository.

## Git

- Nur lokal committen. Push, Tag (`vX.Y.Z`) und GitHub-Release erst nach ausdrücklicher Freigabe.
- Achtung: Eine neue Versionsnummer auf `main` wird von `.github/workflows/release.yml` sofort als öffentliches
  Release veröffentlicht. Die Freigabe für `main` ist also die Freigabe fürs Release.
- Autor in Quelltexten und Metadaten ist „DaLaunge“, nie der Klarname.
- Keine fertigen Programme im Repository oder in der APK.

## Testen am PC

- **`Start.bat` nicht ausführen:** Es beendet mit `taskkill` alle laufenden Guckerl Helper.
- Den Helper des Nutzers nie beenden. Ist `Guckerl-aktuell\GuckerlHelper.exe` gesperrt, den Nutzer bitten, ihn zu
  schließen.
- Registry `HKCU\Software\GuckerlHelper` nicht anfassen, Firewall-Regeln nicht ändern, keine neuen EXEs ohne die
  folgenden Optionen starten.
- Erlaubter GUI-Test (Testbuild im temporären Ordner):
  `--volatile --no-network --demo 18080 --port 19000 --udp-port 19876`. `--demo` meldet ein Schein-Handy unter
  `127.0.0.1:18080` an (z. B. kleiner Python-Mock für `/control/state` und `/control/set`). Nur diese Prozesse per PID
  beenden.

## Vorgaben für Funktionen

- Keine Werbung, Tracker, Google-Dienste oder fremden Bibliotheken.
- Keine Funktion darf eine Fremd-App (z. B. MacroDroid) voraussetzen. Geht es unter Android nicht anders, das offen sagen.
- Kiosk-Handys sind ausgemusterte Geräte (vor allem Galaxy S10 und S21), später unerreichbar: Sie müssen sich beim
  Anstecken an Strom von selbst einschalten, ohne Handgriff am Gerät. Das zuerst nachweisen, dann App und Kamera.
- Kein Knox SDK, keine Konten oder Registrierungen. Löschen und Systemänderungen sind möglich, aber vorher das
  Brick-Risiko nennen und fragen.
