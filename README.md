# QRiFi – WiFi QR Code Generator

QRiFi is a free, open-source app that turns your WiFi name and password into a QR code. Guests point their phone camera at it and
join the network, without typing the password. Works with the built-in camera on iPhone (iOS 11+)
and Android (10+).

- **Windows 10/11, x64 and Arm64** (MSI per platform, or one portable EXE for both)
- **macOS 13 or newer on Apple Silicon** (DMG, PKG or ZIP)
- 20 UI languages (follows the system language, can be switched): Čeština, Dansk, Deutsch, English,
  Español, Français, Italiano, Nederlands, Norsk bokmål, Polski, Português (Brasil), Suomi, Svenska,
  Türkçe, Ελληνικά, Русский, Українська, 日本語, 한국어, 简体中文
- No network access, no telemetry, no account. QRiFi never stores your WiFi name or password.

## Features

- **Guest card:** the live preview shows a finished card with the network name, a short "point your
  camera here" hint, the QR code and, if you want, the password in an easy-to-read font. Always dark
  on white (also in dark mode), ready for the fridge, a guest room or a café table.
- **WPA / WPA2 / WPA3** or **open** networks, plus **hidden** networks.
- Special characters (`; , : \ "`), umlauts and emoji in the name or password are encoded
  correctly.
- **Save** the card or only the QR code, as PNG (high resolution) or SVG (vector, any size).
- **Print** the card (12 cm wide).
- **Copy** the card to the clipboard, e.g. to paste it into Word.
- Hints for typical mistakes: a WPA password shorter than 8 characters, a network name longer than
  32 bytes.
- **Dark mode:** "System", "Light" or "Dark".
- Built-in QR encoder (byte mode, error correction level M), no third-party libraries.

## Install

**Download:** [latest release](https://github.com/rensda/QRiFi/releases/latest)

| File | What it is |
|------|------------|
| `QRiFi-<version>-x64.msi` | Windows x64 installer. Installs to `C:\Program Files\QRiFi` with a Start menu shortcut. |
| `QRiFi-<version>-arm64.msi` | Windows on Arm installer (Snapdragon / Copilot+ PCs). |
| `QRiFi-<version>-portable.exe` | Windows, portable. Runs natively on x64 and on Windows 11 on Arm (.NET Framework 4.8.1); emulated on Windows 10 on Arm. |
| `QRiFi-<version>.dmg` | macOS (Apple Silicon): drag QRiFi to Applications. |
| `QRiFi-<version>.pkg` | macOS installer package for MDM or a silent installation. |
| `QRiFi-<version>-macOS.zip` | macOS, the app on its own. |
| `SHA256SUMS.txt` | Checksums of all files. |

### Windows

```powershell
msiexec /i QRiFi-1.0.0-x64.msi /qn
```

- Per-machine package, needs administrator rights. Use the `-arm64.msi` on Windows on Arm.
- Both MSIs share one upgrade code: a newer version replaces the old one, also when switching
  between x64 and Arm64.
- Settings (language, theme, password on card): `%APPDATA%\QRiFi\QRiFi.ini` when installed, or
  `QRiFi.ini` next to the portable EXE.

**Code signing:** without the `WINDOWS_CERT_PFX` / `WINDOWS_CERT_PASSWORD` secrets the files are
unsigned and SmartScreen warns on first start ("More info" → "Run anyway"). CI only signs builds of
`main` and release tags (Windows and macOS).

### macOS

Open the DMG and drag QRiFi to Applications. The app is ad-hoc signed; on first start
right-click → **Open**, or allow it under System Settings → Privacy & Security. Language and
appearance are under QRiFi → Settings… (⌘,). With an Apple
Developer ID (secrets `MACOS_CERT_P12` etc., see `.github/workflows/build-mac.yml`) it is signed and
notarized instead.

## Build

**Windows** (no Visual Studio needed, uses the C# compiler that ships with Windows):

```powershell
.\build.ps1                    # QRiFi.exe
.\build-msi.ps1 -NoSign        # dist\QRiFi-<version>-x64.msi and -arm64.msi
.\QRiFi.exe --selftest tests\vectors.txt
```

**macOS** (Xcode Command Line Tools):

```bash
cd mac && ./build-mac.sh       # compiles, runs the self-test, builds DMG, PKG and ZIP
```

### Tests

`tests/vectors.txt` holds reference QR codes created from the original, field-tested script
(`tests/make-vectors.py`). Both apps must reproduce every module exactly (`--selftest`); CI runs it
on every build.

## Security automation

| What | When | Workflow |
|------|------|----------|
| **Dependabot** checks all pinned GitHub Actions for updates | Mondays | `.github/dependabot.yml` |
| **Dependabot security updates**: fix PRs for vulnerable dependencies | as soon as an advisory appears | repository setting |
| **Security audit**: zizmor checks every workflow (injection, permissions, unpinned actions, …); findings open an issue labelled `security-audit` | Mondays, or by hand | `security-audit.yml` |
| **Claude security review**: Claude Code reads the whole code base, fixes clear security problems and writes a report. The workflow (not Claude) opens an issue labelled `claude-security-review`; if code changed, it pushes a branch `claude/security-fix-<run>`, starts both builds for it and puts a one-click "open pull request" link into the issue. Fixes are never merged automatically. Needs the secret `CLAUDE_CODE_OAUTH_TOKEN` (from `claude setup-token`) or `ANTHROPIC_API_KEY`. | Mondays, or by hand | `claude-security-review.yml` |
| **Automatic fix**: Dependabot minor/patch PRs are merged by themselves once the Windows and macOS builds (including the self-test) pass. Major updates wait for review. | on every Dependabot PR | `pull-request.yml` |

The audit can also list open Dependabot alerts if a fine-grained token with "Dependabot alerts:
read" is stored as the secret `DEPENDABOT_ALERTS_TOKEN`; without it the step only notes that the
alerts could not be read and passes (GitHub still e-mails you about alerts).

## Release

1. Raise the version in `QRiFi.cs` (`AssemblyFileVersion`) and `mac/build-mac.sh` (`VERSION`).
2. Add a section `## <version> – <date>` to `CHANGELOG.md`.
3. `git tag v1.0.1 && git push origin v1.0.1`

GitHub Actions builds everything and creates a **draft** release with checksums. Publish it on the
Releases page.

## Licence

Copyright © 2026 René Leitner

Licensed under either of

- Apache License, Version 2.0 ([LICENSE-APACHE](LICENSE-APACHE))
- MIT license ([LICENSE-MIT](LICENSE-MIT))

at your option.

Unless you explicitly state otherwise, any contribution you submit for inclusion in QRiFi is
licensed as above, without any additional terms or conditions.
