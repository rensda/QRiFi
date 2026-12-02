# QRiFi – Design (kurz)

## Absicht
Die WLAN-QR-Skripte (`wlan_qr.ps1`, `wlan_qr.py`) werden zu einer echten, kompilierten App
„QRiFi“ – aufgebaut und ausgeliefert wie PWGen. Gäste verbinden sich per Handykamera ins WLAN.

## Ziele
- Windows x64 + Arm64: portable EXE + je ein MSI (`-x64`, `-arm64`), ohne WiX.
- macOS (nur Apple Silicon / arm64): DMG, PKG, ZIP.
- Funktionen wie das Skript: SSID, WPA/WPA2/WPA3 oder offen, verstecktes WLAN,
  Passwort anzeigen, Live-Vorschau, Speichern als PNG/SVG, Kopieren in die Zwischenablage.
- Dark Mode (System/Hell/Dunkel) wie PWGen, deutsche Oberfläche.
- GitHub Actions: Build bei Push, Release-Entwurf bei Tag `vX.Y.Z` mit SHA256SUMS und
  Notes aus CHANGELOG.md; Signieren optional über dieselben Secrets wie PWGen.
- Privates Repo `rensda/QRiFi`, Start mit Version 1.0.0.

## Nicht-Ziele
- Keine fremden Bibliotheken (QR-Encoder ist eingebaut, portiert aus dem Skript).
- Kein Linux, keine Mobil-App, keine Speicherung von WLAN-Passwörtern.

## Ansätze
1. **Wie PWGen: C# (.NET Framework 4.x, csc aus Windows) + Swift** – gewählt: gleiche
   Werkzeuge, Build-Skripte und Workflows wiederverwendbar, keine Installation nötig;
   die AnyCPU-EXE läuft auf Windows-on-Arm nativ.
2. .NET 8 / Avalonia für beide Plattformen – verworfen: größere Pakete, weicht von PWGen ab.
3. Electron/Tauri – verworfen: schwer, Laufzeit-Abhängigkeiten.

## Dem Entwickler überlassen
Icon-Gestaltung, genaue Fensteranordnung, Texte im Detail.
