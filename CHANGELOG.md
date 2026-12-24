# Changelog

## 1.2.1 – 2026-12-24

- Copy: the card contains the WiFi password, so it no longer goes into the Windows clipboard history
  or cloud clipboard, nor to other Apple devices through Universal Clipboard. Pasting on the same
  computer works as before.
- Windows: Save, Copy and Print right after typing no longer use the previous name or password.
- Windows: a network name too long for the card is shortened correctly instead of showing
  "System.String[]…".
- Build: signing certificates are only used for `main` and release tags, never for unreviewed branches.

## 1.2.0 – 2026-12-05

- 20 languages instead of 2: Czech, Danish, Dutch, English, Finnish, French, German, Greek, Italian,
  Japanese, Korean, Norwegian (Bokmål), Polish, Portuguese (Brazil), Russian, Simplified Chinese,
  Spanish, Swedish, Turkish and Ukrainian. The guest card (hint, "Password", placeholder name) uses
  the chosen language too. At first start QRiFi picks the system language; English otherwise.
- Windows: the language is now chosen from a list (bottom left) instead of the EN | DE switch.
  Japanese, Korean and Chinese use the matching Windows font (Yu Gothic UI, Malgun Gothic,
  Microsoft YaHei UI) for the window and the card.
- The self-test also checks that every language has every text.
- QRiFi is open source: licensed under Apache 2.0 or MIT, at your option (`LICENSE-APACHE`,
  `LICENSE-MIT`).

## 1.1.0 – 2026-12-03

New look: QRiFi now makes a printable guest card.

- The preview shows a finished card: network name, "Point your phone camera here to join", the QR
  code and, if you want, the password in an easy-to-read typewriter font (0/O and 1/l look different).
- New switch "Show password on card" (on by default, remembered).
- Save as card (PNG or SVG) or as QR code only, like before.
- Copy now copies the whole card. New: Print (the card is printed 12 cm wide).
- Windows: new Windows 11 look with rounded fields, on/off switches, a two-part selector for the
  security type and rounded buttons, in light and dark mode. macOS: form in the sidebar, Copy, Print and Save in
  the toolbar, language and appearance in QRiFi → Settings… (⌘,).

## 1.0.0 – 2026-12-02

First release of QRiFi, built from the WLAN-QR-Code scripts.

- Windows app (x64 and Arm64): MSI per platform and a portable EXE.
- macOS app for Apple Silicon: DMG, PKG and ZIP.
- WPA/WPA2/WPA3, open and hidden networks; special characters, umlauts and emoji.
- Live preview, save as PNG or SVG, copy to the clipboard. Asks before replacing an existing file.
- Hints for a WPA password shorter than 8 or longer than 63 characters and for a network name
  longer than 32 bytes.
- English and German UI, dark mode (System / Light / Dark).
- Built-in self-test against reference QR codes, run by CI on every build.
