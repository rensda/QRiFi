# Security policy

## Supported versions

Only the latest release of QRiFi gets security fixes:
[latest release](https://github.com/rensda/QRiFi/releases/latest).

## Reporting a vulnerability

Please report vulnerabilities **privately** through the repository's
[Security tab](https://github.com/rensda/QRiFi/security) → **Report a vulnerability**, not as a
public issue. QRiFi is a one-person project; answers are best effort.

## What QRiFi does with your data

- The WiFi name and password stay in memory only. They are never written to disk, except in the
  PNG/SVG file you choose to save, and are not sent anywhere (QRiFi has no network code).
- Settings files contain only the language and the theme.
- A QR code contains the WiFi password in plain text. Anyone who can see or photograph the code can
  join the network. Use a guest network for codes you put on display.

## Honest limits

- Without signing secrets the Windows files are unsigned and the macOS app is only ad-hoc signed.
- Saved images and the clipboard are readable by other programs running as the same user. Copied
  cards are kept out of the Windows clipboard history and cloud clipboard and off Universal Clipboard;
  third-party clipboard managers may ignore that request.
