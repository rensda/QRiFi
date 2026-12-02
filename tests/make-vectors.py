#!/usr/bin/env python3
"""Erzeugt tests/vectors.txt aus dem bewährten Original-Skript wlan_qr.py.

Aufruf:  python -I tests/make-vectors.py <Pfad zu wlan_qr.py>

Format je Fall (Texte als UTF-8-Hex, leer = "-"):
  CASE <ssid> <passwort> <offen 0|1> <versteckt 0|1>
  PAYLOAD <payload>
  SIZE <n>
  n Zeilen aus 0/1 (Module, 1 = dunkel)
"""
import importlib.util
import os
import sys

CASES = [
    ("MeinWLAN", "geheim123", False, False),
    ("Gast-Netz", "", True, False),
    ("Versteckt", "Passwort!2026", False, True),
    ('a;b:c\\d"e,f', 'p;w:x\\y"z,!', False, False),
    ("Café-Gäste 🙂", "Grüße-ß-€-🙂", False, True),
    ("Langer WLAN-Name mit Leerzeichen 0123456789", "A" * 21 + "b" * 21 + "9" * 21, False, False),
]


def hx(text):
    return text.encode("utf-8").hex() if text else "-"


def main():
    spec = importlib.util.spec_from_file_location("wlan_qr", sys.argv[1])
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    out = []
    for ssid, pw, is_open, hidden in CASES:
        payload = mod.wifi_payload(ssid, "nopass" if is_open else "WPA", pw, hidden)
        qr = mod.QrCode(payload.encode("utf-8"))
        out.append("CASE {} {} {} {}".format(hx(ssid), hx(pw), int(is_open), int(hidden)))
        out.append("PAYLOAD " + hx(payload))
        out.append("SIZE {}".format(qr.size))
        for row in qr.modules:
            out.append("".join("1" if m else "0" for m in row))
    target = os.path.join(os.path.dirname(os.path.abspath(__file__)), "vectors.txt")
    with open(target, "w", encoding="ascii", newline="\n") as f:
        f.write("\n".join(out) + "\n")
    print("{} Faelle -> {}".format(len(CASES), target))


if __name__ == "__main__":
    main()
