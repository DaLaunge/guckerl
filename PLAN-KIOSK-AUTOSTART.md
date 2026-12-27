# guckerl: Einzweck-Webcam mit Autostart, Kiosk und Selbst-Update

Übergabe aus einem Planungsgespräch (claude.ai, 14.11.2026) an Claude Code.
Der Plan wurde ohne Einsicht in den Quellcode erstellt. Bitte zuerst den Ist-Stand
des Projekts prüfen und den Plan daran anpassen.

## Ziel

Android-Handys dienen ausschließlich als Webcam. Gewünschtes Verhalten:

1. Handy bekommt Strom → es schaltet sich ein, auch wenn es heruntergefahren war.
2. Nach dem Boot startet guckerl von selbst und bleibt im Vordergrund.
3. Neue guckerl-Versionen installieren sich automatisch, ohne Bestätigung am Handy.
4. Systemupdates dürfen den Ablauf nicht kaputt machen.

## Rahmenbedingungen

- guckerl läuft auf dem Handy als native APK.
- Gerätepark gemischt: Pixel, verschiedene Samsung-Modelle (u. a. Galaxy S10,
  das früher mit Magisk gerootet war), später eventuell andere Hersteller.
- Die Handys haben keine andere Aufgabe: kein Google-Konto, keine SIM,
  keine Displaysperre, keine Systemupdates nötig.
- Stefan arbeitet unter Windows und möchte im Alltag nicht auf die Kommandozeile.
  Einrichtung und Updates sollen per Doppelklick bzw. automatisch laufen.
- Bevorzugt lokal im Heimnetz, ohne Cloud-Dienste.
- Ein einheitlicher Ablauf für alle Geräte; herstellerspezifische Unterschiede
  soll das Werkzeug intern abfangen.
- Root nur dort, wo es keinen anderen Weg gibt, und dann ohne dauerhaftes Magisk.

## Architektur

Drei Bausteine:

| Baustein | Aufgabe |
|---|---|
| guckerl-APK (erweitert) | Launcher, Kiosk als Device Owner, Selbst-Update, Samsung-Knox-Aufruf |
| Einrichtungsprogramm (Windows, GUI) | Ein Klick pro Handy: installieren, Device Owner setzen, Einschalten bei Strom aktivieren |
| Update-Dienst (Windows, Heimnetz) | Stellt die jeweils neueste APK samt Versionsinfo per HTTP bereit |

## Arbeitspaket 1: guckerl als Launcher und Kiosk

- Haupt-Activity zusätzlich mit `CATEGORY_HOME` und `CATEGORY_DEFAULT` deklarieren,
  damit guckerl als Start-App wählbar ist und nach jedem Boot automatisch läuft.
- `DeviceAdminReceiver` samt `device_admin.xml` anlegen.
- Wenn die App Device Owner ist (`DevicePolicyManager.isDeviceOwnerApp`):
  - `setLockTaskPackages` für das eigene Paket, dann `startLockTask()`.
  - `addPersistentPreferredActivity`, damit guckerl fest als Home-App gesetzt ist.
  - `setKeyguardDisabled(true)` und `setStatusBarDisabled(true)`.
  - `STAY_ON_WHILE_PLUGGED_IN` über `setGlobalSetting` aktivieren.
  - Kamera- und Mikrofon-Berechtigung per `setPermissionGrantState` erteilen.
- Ohne Device Owner muss die App normal weiterlaufen (Entwicklung, Testgeräte).
- **Notausgang:** versteckte Geste (z. B. fünfmal in eine Ecke tippen), die
  `stopLockTask()` aufruft und die Systemeinstellungen öffnet. Zusätzlich eine
  Funktion „Kiosk aufheben“, die `clearDeviceOwnerApp` aufruft.
- Für Entwicklungs-Builds `android:testOnly="true"` erwägen, dann lässt sich der
  Device Owner per `adb shell dpm remove-active-admin` wieder entfernen.

Hinweis: Systemupdates lassen sich per `setSystemUpdatePolicy` nur zeitlich
aufschieben, nicht dauerhaft sperren. Dauerhaft wirkt das Abschalten der
automatischen Updates in den Einstellungen plus fehlendes Google-Konto.

## Arbeitspaket 2: Selbst-Update

- Beim App-Start und einmal täglich eine Versionsdatei vom Update-Dienst abrufen
  (z. B. `version.json` mit `versionCode`, Dateiname, SHA-256).
- Ist der `versionCode` höher: APK laden, Hash prüfen, über `PackageInstaller`
  als Session installieren. Als Device Owner läuft das ohne Nutzerbestätigung.
- Nach dem Update neu starten: Receiver für `ACTION_MY_PACKAGE_REPLACED`, der die
  Haupt-Activity wieder öffnet (als Home-App startet sie ohnehin neu).
- Adresse des Update-Dienstes in der App einstellbar machen; das
  Einrichtungsprogramm kann sie beim Einrichten setzen.
- HTTP im Heimnetz braucht eine `network_security_config`, die Klartext für die
  konfigurierte Adresse erlaubt.
- Fehlerfall: Update-Dienst nicht erreichbar oder Installation scheitert →
  still weiterarbeiten, beim nächsten Intervall erneut versuchen.

Voraussetzungen, die Stefan kennen muss:

- Jede Version mit demselben Schlüssel signieren. Keystore sichern; ohne ihn
  muss jedes Handy neu eingerichtet werden.
- `versionCode` bei jedem Build erhöhen.

## Arbeitspaket 3: Update-Dienst (Windows)

- Kleiner HTTP-Server im Heimnetz, der einen Ordner ausliefert.
- Stefan legt die neue APK in den Ordner; `version.json` wird automatisch aus der
  APK erzeugt (versionCode auslesen, Hash berechnen).
- Start per Doppelklick bzw. Autostart mit Windows, ohne Konsolenfenster.
- Falls guckerl bereits ein Gegenstück am PC hat, dort integrieren statt ein
  eigenes Programm zu bauen.

## Arbeitspaket 4: Einrichtungsprogramm (Windows, GUI)

Doppelklick-Programm mit Fenster (Stefan nutzt bereits Python/tkinter als `.pyw`),
`adb` und `fastboot` aus den Android platform-tools mitgeliefert.

Ablauf beim Klick auf „Einrichten“:

1. Angeschlossenes Gerät erkennen, Hersteller und Modell auslesen
   (`getprop ro.product.manufacturer`, `ro.product.model`).
2. Vorbedingungen prüfen: keine Konten auf dem Gerät, USB-Debugging aktiv.
3. APK installieren (`adb install -r`).
4. Device Owner setzen:
   `adb shell dpm set-device-owner <paket>/<AdminReceiver>`.
5. Adresse des Update-Dienstes an die App übergeben.
6. Einschalten bei Strom aktivieren, je nach Hersteller (siehe unten).
7. Klartext-Ergebnis anzeigen: was geklappt hat, was nicht, was Stefan von Hand
   tun muss.

Vorarbeit am Handy, die nicht automatisierbar ist und im Programm als
Kurzanleitung stehen sollte: zurücksetzen, ohne Konto einrichten,
Entwickleroptionen und USB-Debugging einschalten, PC am Handy bestätigen.

## Einschalten bei Strom je Hersteller

Das ist der einzige gerätespezifische Teil. Alle Punkte sind noch am echten Gerät
zu bestätigen.

### Pixel und andere Fastboot-Geräte

- `adb reboot bootloader`, dann `fastboot oem off-mode-charge 0`, dann
  `fastboot reboot`.
- Die Einstellung liegt im Bootloader und übersteht Systemupdates.
- Offen: ob der Befehl bei gesperrtem Bootloader angenommen wird. Wenn nicht,
  muss der Bootloader entsperrt werden (löscht das Gerät, also vor Schritt 3).
- Prüfen mit `fastboot oem device-info` (Zeile `off-mode-charge`).

### Samsung, unverändert (Knox 0x0)

- Knox SDK: `SystemManager.setForceAutoStartUpState()` (Knox Custom,
  ab Knox 2.6; laut Samsung ab Android 13 unabhängig vom Chipsatz).
- Braucht eine Knox-Lizenz, die in der App aktiviert wird.
- Offen: ob die Lizenz für eine Privatperson ohne Firmenkonto zu bekommen ist
  und ob die Aktivierung eine Internetverbindung des Handys voraussetzt.
- Knox-Status am Gerät prüfbar über `getprop ro.boot.warranty_bit`
  (0 = unberührt, 1 = ausgelöst) bzw. im Download-Modus.
- Doku: https://docs.samsungknox.com/dev/knox-sdk/kbas/how-to-power-the-device-on-or-off-when-connected-or-disconnected-from-a-power-source/

### Samsung mit ausgelöstem Knox (0x1), z. B. das Galaxy S10

- Knox-Funktionen sind dort in der Regel gesperrt, auch nach Stock-Firmware.
- Weg: Stock mit Odin aufspielen, TWRP flashen, in TWRP `/system` schreibbar
  mounten und `/system/bin/lpm` durch ein Skript ersetzen, das neu startet:

  ```sh
  #!/system/bin/sh
  /system/bin/reboot
  ```

  Rechte und SELinux-Kontext der Originaldatei beibehalten, Original sichern.
- Kein Magisk im laufenden Betrieb nötig. Der Eingriff bleibt bestehen, bis
  Firmware neu aufgespielt wird.
- Nicht automatisierbar; das Einrichtungsprogramm zeigt hier nur die Anleitung.
- Bei neueren Samsung-Modellen mit schreibgeschützter Systempartition ist dieser
  Weg deutlich aufwendiger. Solche Geräte nach Möglichkeit unverändert lassen
  und den Knox-Weg nutzen.

### Andere Hersteller

- Zuerst den Fastboot-Befehl probieren. Gibt es keinen Weg, meldet das
  Einrichtungsprogramm das klar; Kiosk und Selbst-Update funktionieren trotzdem.

## Empfohlene Reihenfolge

1. Arbeitspaket 1 (Launcher und Kiosk) an einem Testgerät.
2. Arbeitspaket 2 und 3 (Selbst-Update und Update-Dienst).
3. Arbeitspaket 4 (Einrichtungsprogramm) mit dem Pixel-Weg.
4. Knox-Weg klären und einbauen.
5. S10 mit dem `lpm`-Weg umstellen und dokumentieren.

## Testplan pro Gerät

- Strom ab, Handy herunterfahren, Strom an → bootet und zeigt guckerl.
- Akku ganz leer laufen lassen, Strom an → bootet nach kurzer Ladezeit.
- Neustart im Betrieb → guckerl kommt ohne Zutun wieder.
- Neue APK in den Update-Ordner → Handy aktualisiert sich und läuft weiter.
- Notausgang-Geste → Einstellungen erreichbar, danach zurück in den Kiosk.
- Update-Dienst ausgeschaltet → guckerl läuft unverändert weiter.

## Offene Punkte

- Paketname und Name des Admin-Receivers für den `dpm`-Befehl.
- Gibt es bereits ein PC-Gegenstück zu guckerl, in das der Update-Dienst passt?
- Knox-Lizenz: Verfügbarkeit und Aktivierung.
- Verhalten des Fastboot-Befehls bei gesperrtem Bootloader je Pixel-Modell.
- Liste der konkreten Samsung-Modelle samt Android-Version und Knox-Status.

## Fortschritt

Hier bitte laufend festhalten, was umgesetzt und an welchem Gerät getestet wurde.

### 2026-11-14 – Arbeitspaket 1 umgesetzt (Version 1.20.0)

- Neu: `GuckerlAdmin` (DeviceAdminReceiver), `res/xml/device_admin.xml`, `Kiosk.java`; Änderungen in `MainActivity` und Manifest.
- Anpassung gegenüber dem Plan: Guckerl muss auch ohne Automatismen als gewöhnliche App laufen. Darum liegt die
  Home-App-Rolle in einem deaktivierten `activity-alias` (`KioskHome`), den die App nur als Device Owner einschaltet.
  Ohne Device Owner ändert sich nichts. `testOnly` wurde nicht gesetzt (würde das spätere Selbst-Update erschweren);
  Entfernen geht über „Kiosk aufheben“ (Notausgang) oder Zurücksetzen.
- Notausgang: fünfmal oben links tippen → Dialog „Einstellungen“ (Kiosk kommt beim Zurückwechseln wieder) oder „Kiosk aufheben“.
- Build erfolgreich (`Guckerl-1.20.0.apk`). **Noch an keinem Gerät getestet.**
- Test am Gerät: `adb install -r Guckerl-1.20.0.apk`, dann `adb shell dpm set-device-owner de.stefan.guckerl/.GuckerlAdmin`
  (Gerät ohne Konto, frisch zurückgesetzt).

### 2026-11-14 – Arbeitspaket 2 und 3 umgesetzt (Version 1.21.0)

- App: `Updater.java` (version.json holen, APK laden, SHA-256 prüfen, PackageInstaller-Session), `UpdateReceiver.java`
  (`MY_PACKAGE_REPLACED` öffnet die App wieder). Prüfung bei jedem Start und danach täglich; bei Fehler nach 15 Minuten
  neu. Läuft nur als Device Owner und nur mit gesetzter Adresse. Adresse: Menü (nur im Kiosk) oder
  `adb shell am start -n de.stefan.guckerl/.MainActivity --es updateurl <PC-Adresse>`.
- Helper: `UpdateServer` auf Port 9001 (eigener `TcpListener` auf allen Adressen, weil der Webserver auf 9000 nur
  `localhost` bedient). Ordner `Update` neben dem Programm; die neueste `Guckerl-x.y.z.apk` wird ausgeliefert,
  versionCode aus dem Dateinamen (statt die APK zu zerlegen), Hash automatisch. Tray-Menü „Update-Ordner für Handys öffnen“.
- Build der APK erfolgreich, Helper kompiliert. **Weder am Handy noch mit laufendem Helper getestet** (neue exe nicht
  gestartet, wegen Firewall-Abfrage).
- Testen: neue APK (höhere Version, gleicher Schlüssel) in den Ordner `Update` legen, Helper starten, am Kiosk-Handy
  Adresse setzen, App neu öffnen.

### 2026-11-14 – Arbeitspaket 4 umgesetzt (Version 1.22.0)

- Helper: `KioskSetup` (adb/fastboot-Ablauf) und `KioskSetupForm` (Fenster) in `GuckerlHelper.cs`, Tray-Menü
  „Handy als Kiosk einrichten …“. Ablauf: Gerät erkennen → Konten prüfen → APK aus dem Update-Ordner installieren →
  Device Owner → Update-Adresse übergeben → Fastboot-Weg (`oem off-mode-charge 0`, danach `oem device-info` zur Anzeige)
  → Ergebnis in Klartext. Samsung: nur Hinweis. Die Programmdatei bleibt eine Datei (Python/tkinter wurde nicht genommen).
- adb/fastboot werden nicht mitgeliefert: Suche neben dem Programm, in `%LOCALAPPDATA%\GuckerlHelper`, im Android-SDK,
  im PATH; sonst Angebot zum Download von dl.google.com nach Rückfrage.
- Start.bat bindet zusätzlich `System.IO.Compression.FileSystem.dll` ein.
- Kompiliert, APK gebaut. **Nicht ausgeführt und an keinem Handy getestet.** Offen bleibt vor allem, ob der Fastboot-Befehl
  beim Pixel 10 (gesperrter Bootloader) angenommen wird; die Ausgabe des Handys wird im Fenster angezeigt.
- Noch offen aus dem Plan: Knox-Weg (Schritt 4) und `lpm`-Weg für das S10 (Schritt 5).

### 2026-11-14 – Version 1.22.1

- Helper sucht die neueste `Guckerl-x.y.z.apk` neben dem Programm und im Ordner `Update`; der Ordner `Update` ist
  optional. Ein Versionsordner enthält genau zwei Dateien: APK und exe. Kompiliert, nicht gestartet.

### 2026-11-28 - Erster Geraetetest (Galaxy S21 5G, SM-G991B, Android 15, Knox 0x0) und Version 1.23.2

- Einrichtung ueber den Helper hat funktioniert, Kiosk war aktiv. Knoepfe reagierten dann nicht; ein Versuch kurz nach einem
  Neustart gelang (Kiosk aufgehoben). Ursache nicht bestaetigt.
- 1.23.1: Zwischenstand ohne Sperrmodus (nicht auf dem Geraet).
- 1.23.2: Layout-Endlosschleife in fitPreview behoben, Notausgang vom PC (KioskReleaseReceiver, Knopf im Helper),
  Sperrmodus wieder an. Ohne Kiosk auf dem S21 geprueft: Schleife weg, Receiver antwortet KIOSK_NOT_ACTIVE.
  Aufheben bei aktivem Kiosk noch nicht getestet. USB-Debugging vor dem Einrichten mit 'Immer zulassen' freigeben.

### 2026-11-28 - Diagnose der toten Knoepfe und Version 1.23.3

- Befund am S21: Im Fehlerfall dreht sich der Bildschirm nicht mit (Anzeige hochkant, App quer); beruehrbar sind nur
  1080x1080 Pixel. Einmal direkt nach dem Einschalten des Kiosks nachgestellt, Bildschirm aus/an hat es behoben.
  Weitere Laeufe (je eine Einstellung aus, Helper-Ablauf, bei Sperrbildschirm) zeigten den Fehler nicht. Ausloeser offen.
- 1.23.3: Helper prueft nach dem Einrichten die Beruehrflaeche und schaltet bei Bedarf den Bildschirm aus/an (deckt nur
  das Einrichten ab); Knopf 'Kiosk einrichten' im Hauptfenster. Pruefung mit Beispielzeilen und am S21 ohne Kiosk
  getestet; die Heilung an einem echten Fehlerfall noch nicht.
- Kiosk aufheben vom PC am S21 mehrfach erfolgreich.

### 2026-11-28 - Selbst-Update am S21 getestet, Drehfehler behoben (1.23.4 / 1.23.5)

- Selbst-Update 1.23.3 -> 1.23.4 -> 1.23.5 ueber WLAN am Galaxy S21 5G (Knox 0x0): installiert ohne Rueckfrage, App startet selbst, Kiosk bleibt.
  Hinweis: Nur im Kiosk (Device Owner). 'Kiosk aufheben' beendet auch das Selbst-Update.
- Ursache der toten Knoepfe: startLockTask, waehrend Android den Bildschirm noch drehte (Fixed-Rotation). Im Fehlerfall
  hatte die Selbstheilung (Bildschirm aus/an) beim ersten Versuch geholfen. 1.23.5 sperrt erst 4 s nach dem Vordergrund.
- Mit 1.23.5: nach dem Selbst-Update und nach drei Neustarts per adb Bildschirm gedreht, voll beruehrbar, Kiosk gesperrt.
- Offen: Test Pixel (ohne Knox) inkl. Fastboot 'Einschalten bei Strom'; Samsung 'Einschalten bei Strom' (Knox-Weg); S10 (lpm).

### 2026-11-28 - Version 1.24.0: Neustart vom PC

- Fenster 'Handy fernsteuern': Knopf 'Handy neu starten' (nur Kiosk-Handys, dpm.reboot). Gebaut, am Handy noch nicht getestet.

- 2026-11-28: Neustart vom PC (1.24.0) am Galaxy S21 vom Benutzer erfolgreich getestet; Selbst-Update 1.23.5 -> 1.24.0 ebenfalls erfolgreich.

### 2026-11-28 - S21 Einschalten bei Strom: Bestandsaufnahme (nur gelesen)

- SM-G991B, CSC MOB, Android 15, One UI 7.0, Bootloader G991BXXSJHZC2, gesperrt, Knox 0x0, sys.oem_unlock_allowed=1.
- /system und /vendor: ext4, nur lesbar, dynamische Partitionen, praktisch voll (kein erofs).
- Ladeprogramm: /system/etc/init/init.sec-charger.rc, 'service lpm /system/bin/lpm', class sec-charger, user root, critical.
- Update-Pakete com.wssyncmldm und com.sec.android.soagent vorhanden und aktiv.
- Kein belegter Weg fuer dieses Modell gefunden. ddybing/samsung-autoboot: ein Commit, S21/Android 15 nicht genannt, ungetestet.

- 2026-11-28: Auf dem S21 per adb deaktiviert (disable-user): com.wssyncmldm, com.sec.android.soagent; geprueft, keine Prozesse. Rueckgaengig: adb shell pm enable <paket>. Ob damit jedes Update verhindert wird, ist nicht belegt; Verhalten nach Neustart noch nicht geprueft.
