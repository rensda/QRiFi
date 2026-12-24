// QRiFi – WLAN-QR-Code-Generator (WinForms, .NET Framework 4.x)
// Copyright © 2026 René Leitner
// SPDX-License-Identifier: Apache-2.0 OR MIT
// Kompilieren: siehe build.ps1
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("QRiFi – WiFi QR Code Generator")]
[assembly: System.Reflection.AssemblyProduct("QRiFi")]
[assembly: System.Reflection.AssemblyCompany("René Leitner")]
[assembly: System.Reflection.AssemblyCopyright("Copyright © 2026 René Leitner")]
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.0.0")]

namespace QRiFi
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--selftest") return SelfTest.Run(args[1]);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
    }

    // --- QR-Code (Byte-Modus, Fehlerkorrektur-Stufe M, Versionen 1-40) -------------
    sealed class QrCode
    {
        static readonly int[] EccPerBlock = { -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28,
            26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 };
        static readonly int[] NumBlocks = { -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17,
            17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 };

        public readonly int Version, Size, Mask;
        readonly bool[] modules, isFunc;

        public bool Get(int x, int y) { return modules[y * Size + x]; }

        public QrCode(byte[] data)
        {
            int ver = 0;
            for (int v = 1; v <= 40; v++)
                if (4 + CcBits(v) + data.Length * 8 <= DataCodewords(v) * 8) { ver = v; break; }
            if (ver == 0) throw new ArgumentException("Data too long for a QR code.");
            Version = ver;
            Size = ver * 4 + 17;

            var bits = new List<int>();
            AppendBits(bits, 4, 4);
            AppendBits(bits, data.Length, CcBits(ver));
            foreach (byte b in data) AppendBits(bits, b, 8);
            int cap = DataCodewords(ver) * 8;
            AppendBits(bits, 0, Math.Min(4, cap - bits.Count));
            AppendBits(bits, 0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < cap; pad ^= 0xEC ^ 0x11) AppendBits(bits, pad, 8);
            var codewords = new int[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++) codewords[i >> 3] |= bits[i] << (7 - (i & 7));

            modules = new bool[Size * Size];
            isFunc = new bool[Size * Size];
            DrawFunctionPatterns();
            DrawCodewords(AddEccAndInterleave(codewords));

            int best = int.MaxValue, msk = 0;
            for (int m = 0; m < 8; m++)
            {
                ApplyMask(m);
                DrawFormatBits(m);
                int p = Penalty();
                if (p < best) { best = p; msk = m; }
                ApplyMask(m);   // XOR macht die Maske rückgängig
            }
            Mask = msk;
            ApplyMask(msk);
            DrawFormatBits(msk);
        }

        static int CcBits(int v) { return v < 10 ? 8 : 16; }

        static int RawModules(int ver)
        {
            int r = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int n = ver / 7 + 2;
                r -= (25 * n - 10) * n - 55;
                if (ver >= 7) r -= 36;
            }
            return r;
        }

        static int DataCodewords(int ver) { return RawModules(ver) / 8 - EccPerBlock[ver] * NumBlocks[ver]; }

        static void AppendBits(List<int> bits, int val, int n) { for (int i = n - 1; i >= 0; i--) bits.Add((val >> i) & 1); }

        static bool Bit(int x, int i) { return ((x >> i) & 1) != 0; }

        static int GfMul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z;
        }

        static int[] RsDivisor(int degree)
        {
            var result = new int[degree];
            result[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    result[j] = GfMul(result[j], root);
                    if (j + 1 < degree) result[j] ^= result[j + 1];
                }
                root = GfMul(root, 2);
            }
            return result;
        }

        static int[] RsRemainder(int[] data, int[] divisor)
        {
            int n = divisor.Length;
            var result = new int[n];
            foreach (int b in data)
            {
                int factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, n - 1);
                result[n - 1] = 0;
                for (int i = 0; i < n; i++) result[i] ^= GfMul(divisor[i], factor);
            }
            return result;
        }

        void SetFunc(int x, int y, bool dark)
        {
            int i = y * Size + x;
            modules[i] = dark;
            isFunc[i] = true;
        }

        void DrawFunctionPatterns()
        {
            int s = Size;
            for (int i = 0; i < s; i++)
            {
                SetFunc(6, i, i % 2 == 0);
                SetFunc(i, 6, i % 2 == 0);
            }
            foreach (var c in new[] { new[] { 3, 3 }, new[] { s - 4, 3 }, new[] { 3, s - 4 } })
                for (int dy = -4; dy <= 4; dy++)
                    for (int dx = -4; dx <= 4; dx++)
                    {
                        int x = c[0] + dx, y = c[1] + dy;
                        if (x >= 0 && x < s && y >= 0 && y < s)
                        {
                            int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                            SetFunc(x, y, d != 2 && d != 4);
                        }
                    }
            int[] pos = AlignmentPositions();
            int np = pos.Length;
            for (int i = 0; i < np; i++)
                for (int j = 0; j < np; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == np - 1) || (i == np - 1 && j == 0)) continue;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            SetFunc(pos[i] + dx, pos[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
            DrawFormatBits(0);
            DrawVersion();
        }

        int[] AlignmentPositions()
        {
            if (Version == 1) return new int[0];
            int n = Version / 7 + 2;
            int step = (Version * 8 + n * 3 + 5) / (n * 4 - 4) * 2;
            var result = new int[n];
            result[0] = 6;
            for (int i = 1; i < n; i++) result[n - i] = Size - 7 - (i - 1) * step;
            return result;
        }

        void DrawFormatBits(int msk)
        {
            int data = (0 << 3) | msk;   // 0 = Fehlerkorrektur-Stufe M
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;
            int s = Size;
            for (int i = 0; i < 6; i++) SetFunc(8, i, Bit(bits, i));
            SetFunc(8, 7, Bit(bits, 6));
            SetFunc(8, 8, Bit(bits, 7));
            SetFunc(7, 8, Bit(bits, 8));
            for (int i = 9; i < 15; i++) SetFunc(14 - i, 8, Bit(bits, i));
            for (int i = 0; i < 8; i++) SetFunc(s - 1 - i, 8, Bit(bits, i));
            for (int i = 8; i < 15; i++) SetFunc(8, s - 15 + i, Bit(bits, i));
            SetFunc(8, s - 8, true);
        }

        void DrawVersion()
        {
            if (Version < 7) return;
            int rem = Version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = (Version << 12) | rem;
            for (int i = 0; i < 18; i++)
            {
                int a = Size - 11 + i % 3, b = i / 3;
                SetFunc(a, b, Bit(bits, i));
                SetFunc(b, a, Bit(bits, i));
            }
        }

        int[] AddEccAndInterleave(int[] data)
        {
            int nBlocks = NumBlocks[Version], eccLen = EccPerBlock[Version];
            int raw = RawModules(Version) / 8;
            int numShort = nBlocks - raw % nBlocks;
            int shortLen = raw / nBlocks;
            int[] divisor = RsDivisor(eccLen);
            var blocks = new List<int[]>();
            for (int i = 0, k = 0; i < nBlocks; i++)
            {
                int len = shortLen - eccLen + (i < numShort ? 0 : 1);
                var dat = new int[len];
                Array.Copy(data, k, dat, 0, len);
                k += len;
                int[] ecc = RsRemainder(dat, divisor);
                var blk = new List<int>(dat);
                if (i < numShort) blk.Add(0);
                blk.AddRange(ecc);
                blocks.Add(blk.ToArray());
            }
            var result = new List<int>();
            for (int i = 0; i < blocks[0].Length; i++)
                for (int j = 0; j < blocks.Count; j++)
                    if (i != shortLen - eccLen || j >= numShort) result.Add(blocks[j][i]);
            return result.ToArray();
        }

        void DrawCodewords(int[] data)
        {
            int s = Size, i = 0, total = data.Length * 8;
            for (int right = s - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                bool upward = ((right + 1) & 2) == 0;
                for (int vert = 0; vert < s; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j, y = upward ? s - 1 - vert : vert;
                        int idx = y * s + x;
                        if (!isFunc[idx] && i < total)
                        {
                            modules[idx] = Bit(data[i >> 3], 7 - (i & 7));
                            i++;
                        }
                    }
            }
        }

        void ApplyMask(int msk)
        {
            int s = Size;
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    int idx = y * s + x;
                    if (isFunc[idx]) continue;
                    bool c;
                    switch (msk)
                    {
                        case 0: c = (x + y) % 2 == 0; break;
                        case 1: c = y % 2 == 0; break;
                        case 2: c = x % 3 == 0; break;
                        case 3: c = (x + y) % 3 == 0; break;
                        case 4: c = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: c = x * y % 2 + x * y % 3 == 0; break;
                        case 6: c = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: c = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (c) modules[idx] = !modules[idx];
                }
        }

        int Penalty()
        {
            int s = Size, result = 0;
            var m = modules;
            var arr = new bool[s + 8];   // Zeile/Spalte mit 4 hellen Modulen Rand links und rechts
            for (int line = 0; line < 2 * s; line++)
            {
                for (int i = 0; i < s; i++)
                    arr[i + 4] = line < s ? m[line * s + i] : m[i * s + (line - s)];
                int run = 1;
                for (int i = 1; i <= s; i++)
                {
                    if (i < s && arr[i + 4] == arr[i + 3]) run++;
                    else
                    {
                        if (run >= 5) result += 3 + run - 5;
                        run = 1;
                    }
                }
                for (int i = 0; i < s - 2; i++)
                {
                    if (arr[i + 4] && !arr[i + 5] && arr[i + 6] && arr[i + 7] && arr[i + 8] && !arr[i + 9] && arr[i + 10])
                    {
                        bool before = !(arr[i] || arr[i + 1] || arr[i + 2] || arr[i + 3]);
                        bool after = true;
                        int end = Math.Min(i + 15, s + 8);
                        for (int j = i + 11; j < end; j++) if (arr[j]) after = false;
                        if (before || after) result += 40;
                    }
                }
            }
            for (int y = 0; y < s - 1; y++)
                for (int x = 0; x < s - 1; x++)
                {
                    bool c = m[y * s + x];
                    if (c == m[y * s + x + 1] && c == m[(y + 1) * s + x] && c == m[(y + 1) * s + x + 1]) result += 3;
                }
            int dark = 0;
            foreach (bool b in m) if (b) dark++;
            int total = s * s;
            int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            return result + k * 10;
        }

        // --- Ausgabe ---------------------------------------------------------------
        public string ToSvg(int border)
        {
            int n = Size + 2 * border;
            var sb = new StringBuilder();
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    if (Get(x, y)) sb.Append("M").Append(x + border).Append(",").Append(y + border).Append("h1v1h-1z");
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 " + n + " " + n + "\" width=\"" + n + "mm\" height=\"" + n +
                "mm\" shape-rendering=\"crispEdges\">\n<rect width=\"100%\" height=\"100%\" fill=\"#fff\"/>\n<path d=\"" +
                sb + "\" fill=\"#000\"/>\n</svg>\n";
        }

        public Bitmap ToBitmap(int scale, int border)
        {
            int n = (Size + 2 * border) * scale;
            var bmp = new Bitmap(n, n);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                        if (Get(x, y)) g.FillRectangle(Brushes.Black, (x + border) * scale, (y + border) * scale, scale, scale);
            }
            return bmp;
        }
    }

    // --- WLAN-Text im WIFI:-Format (versteht iOS und Android) ---------------------
    static class Wifi
    {
        public static string Escape(string text)
        {
            foreach (string ch in new[] { "\\", ";", ",", ":", "\"" }) text = text.Replace(ch, "\\" + ch);
            return text;
        }

        public static string Payload(string ssid, bool open, string pw, bool hidden)
        {
            string p = open
                ? "WIFI:T:nopass;S:" + Escape(ssid) + ";"
                : "WIFI:T:WPA;S:" + Escape(ssid) + ";P:" + Escape(pw) + ";";
            if (hidden) p += "H:true;";
            return p + ";";
        }
    }

    // --- Selbsttest gegen die Referenzwerte aus tests/vectors.txt -----------------
    static class SelfTest
    {
        [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern bool AttachConsole(int pid);

        static string Unhex(string h)
        {
            if (h == "-") return "";
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = byte.Parse(h.Substring(i * 2, 2), NumberStyles.HexNumber);
            return new UTF8Encoding(false, true).GetString(b);
        }

        public static int Run(string path)
        {
            AttachConsole(-1);   // GUI-EXE: Ausgabe in die aufrufende Konsole
            var lines = File.ReadAllLines(path);
            int cases = 0, ok = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("CASE ")) continue;
                cases++;
                string[] c = lines[i].Split(' ');
                string expPayload = Unhex(lines[i + 1].Substring(8));
                int size = int.Parse(lines[i + 2].Substring(5));
                string payload = Wifi.Payload(Unhex(c[1]), c[3] == "1", Unhex(c[2]), c[4] == "1");
                string err = null;
                if (payload != expPayload) err = "payload differs: " + payload;
                else
                {
                    var qr = new QrCode(Encoding.UTF8.GetBytes(payload));
                    if (qr.Size != size) err = "size " + qr.Size + " != " + size;
                    else
                        for (int y = 0; y < size && err == null; y++)
                            for (int x = 0; x < size; x++)
                                if (qr.Get(x, y) != (lines[i + 3 + y][x] == '1')) { err = "module " + x + "," + y + " differs"; break; }
                }
                if (err == null) ok++;
                else Console.WriteLine("FAIL case " + cases + ": " + err);
            }
            string l10n = Strings.Check();
            if (l10n != null) Console.WriteLine("FAIL translations: " + l10n);
            bool passed = ok == cases && cases > 0 && l10n == null;
            Console.WriteLine((passed ? "OK " : "FAILED ") + ok + "/" + cases + ", " + Strings.All.Count + " languages");
            return passed ? 0 : 1;
        }
    }

    // --- Übersetzungen ------------------------------------------------------------
    class Language
    {
        public string Code, Name;
        public Dictionary<string, string> Text;
        public Language(string code, string name, Dictionary<string, string> text) { Code = code; Name = name; Text = text; }
        public override string ToString() { return Name; }
    }

    static class Strings
    {
        // Sortiert nach dem Namen in der eigenen Sprache
        public static readonly List<Language> All = new List<Language>
        {
            new Language("cs", "Čeština", new Dictionary<string, string>
            {
                {"Title", "QRiFi – QR kód pro Wi-Fi"},
                {"Ssid", "Název sítě"},
                {"Security", "Zabezpečení"},
                {"Wpa", "WPA / WPA2 / WPA3 (výchozí)"},
                {"Open", "Žádné (otevřená síť)"},
                {"Password", "Heslo"},
                {"Show", "Zobrazit heslo"},
                {"Hidden", "Skrytá síť"},
                {"Heading", "Karta Wi-Fi pro hosty"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Otevřená síť"},
                {"CardPw", "Zobrazit heslo na kartě"},
                {"CardHint", "Namiřte sem fotoaparát telefonu a připojte se"},
                {"CardTitle", "Vaše Wi-Fi"},
                {"Save", "Uložit …"},
                {"Copy", "Kopírovat"},
                {"Print", "Tisk …"},
                {"PrintFailed", "Tisk se nezdařil: "},
                {"NeedSsid", "Zadejte název sítě."},
                {"NeedPw", "Zadejte heslo k Wi-Fi."},
                {"ShortPw", "Poznámka: hesla WPA mají nejméně 8 znaků. Zkontrolujte to prosím."},
                {"LongSsid", "Poznámka: názvy sítí mají nejvýše 32 bajtů. Zkontrolujte to prosím."},
                {"LongPw", "Poznámka: hesla WPA mají nejvýše 63 znaků. Zkontrolujte to prosím."},
                {"Ready", "Hotovo. Kód otestujete naskenováním fotoaparátem telefonu."},
                {"Saved", "Uloženo do:\n"},
                {"SaveFailed", "Uložení se nezdařilo: "},
                {"Copied", "✔ Obrázek zkopírován (vložte ho např. do Wordu pomocí Ctrl+V)."},
                {"CopyFailed", "Kopírování se nezdařilo: "},
                {"SaveTitle", "Uložit kartu pro hosty"},
                {"SaveFilter", "Karta – obrázek PNG (*.png)|*.png|Karta – grafika SVG (*.svg)|*.svg|Jen QR kód – obrázek PNG (*.png)|*.png|Jen QR kód – grafika SVG (*.svg)|*.svg"},
                {"Overwrite", "{0} již existuje.\nChcete soubor nahradit?"},
                {"Error", "Chyba: "},
                {"Language", "Jazyk"},
            }),
            new Language("da", "Dansk", new Dictionary<string, string>
            {
                {"Title", "QRiFi – QR-kode til wi-fi"},
                {"Ssid", "Netværksnavn"},
                {"Security", "Sikkerhed"},
                {"Wpa", "WPA / WPA2 / WPA3 (standard)"},
                {"Open", "Ingen (åbent netværk)"},
                {"Password", "Adgangskode"},
                {"Show", "Vis adgangskode"},
                {"Hidden", "Skjult netværk"},
                {"Heading", "Wi-fi-kort til gæster"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Åbent netværk"},
                {"CardPw", "Vis adgangskode på kortet"},
                {"CardHint", "Peg mobilkameraet hertil for at oprette forbindelse"},
                {"CardTitle", "Dit wi-fi"},
                {"Save", "Gem …"},
                {"Copy", "Kopiér"},
                {"Print", "Udskriv …"},
                {"PrintFailed", "Udskrivningen mislykkedes: "},
                {"NeedSsid", "Angiv netværksnavnet."},
                {"NeedPw", "Angiv adgangskoden til wi-fi."},
                {"ShortPw", "Bemærk: WPA-adgangskoder har mindst 8 tegn. Kontrollér venligst."},
                {"LongSsid", "Bemærk: netværksnavne har højst 32 byte. Kontrollér venligst."},
                {"LongPw", "Bemærk: WPA-adgangskoder har højst 63 tegn. Kontrollér venligst."},
                {"Ready", "Færdig. Scan koden med et mobilkamera for at teste den."},
                {"Saved", "Gemt i:\n"},
                {"SaveFailed", "Det lykkedes ikke at gemme: "},
                {"Copied", "✔ Billedet er kopieret (indsæt det f.eks. i Word med Ctrl+V)."},
                {"CopyFailed", "Kopiering mislykkedes: "},
                {"SaveTitle", "Gem gæstekort"},
                {"SaveFilter", "Kort – PNG-billede (*.png)|*.png|Kort – SVG-grafik (*.svg)|*.svg|Kun QR-kode – PNG-billede (*.png)|*.png|Kun QR-kode – SVG-grafik (*.svg)|*.svg"},
                {"Overwrite", "{0} findes allerede.\nVil du erstatte den?"},
                {"Error", "Fejl: "},
                {"Language", "Sprog"},
            }),
            new Language("de", "Deutsch", new Dictionary<string, string>
            {
                {"Title", "QRiFi – WLAN-QR-Code"},
                {"Ssid", "WLAN-Name"},
                {"Security", "Verschlüsselung"},
                {"Wpa", "WPA / WPA2 / WPA3 (Standard)"},
                {"Open", "Keine (offenes WLAN)"},
                {"Password", "Passwort"},
                {"Show", "Passwort anzeigen"},
                {"Hidden", "Verstecktes WLAN"},
                {"Heading", "WLAN-Gäste-Karte"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Offenes WLAN"},
                {"CardPw", "Passwort auf der Karte zeigen"},
                {"CardHint", "Zum Verbinden die Handykamera auf den Code richten"},
                {"CardTitle", "Ihr WLAN"},
                {"Save", "Speichern …"},
                {"Copy", "Kopieren"},
                {"Print", "Drucken …"},
                {"PrintFailed", "Drucken fehlgeschlagen: "},
                {"NeedSsid", "Bitte den WLAN-Namen eingeben."},
                {"NeedPw", "Bitte das WLAN-Passwort eingeben."},
                {"ShortPw", "Hinweis: WPA-Passwörter haben mindestens 8 Zeichen. Bitte prüfen."},
                {"LongSsid", "Hinweis: WLAN-Namen haben höchstens 32 Byte. Bitte prüfen."},
                {"LongPw", "Hinweis: WPA-Passwörter haben höchstens 63 Zeichen. Bitte prüfen."},
                {"Ready", "Fertig. Zum Testen den Code mit der Handykamera scannen."},
                {"Saved", "Gespeichert unter:\n"},
                {"SaveFailed", "Speichern fehlgeschlagen: "},
                {"Copied", "✔ Bild kopiert (z. B. in Word mit Strg+V einfügen)."},
                {"CopyFailed", "Kopieren fehlgeschlagen: "},
                {"SaveTitle", "Gäste-Karte speichern"},
                {"SaveFilter", "Karte – PNG-Bild (*.png)|*.png|Karte – SVG-Grafik (*.svg)|*.svg|Nur QR-Code – PNG-Bild (*.png)|*.png|Nur QR-Code – SVG-Grafik (*.svg)|*.svg"},
                {"Overwrite", "{0} ist bereits vorhanden.\nMöchten Sie die Datei ersetzen?"},
                {"Error", "Fehler: "},
                {"Language", "Sprache"},
            }),
            new Language("en", "English", new Dictionary<string, string>
            {
                {"Title", "QRiFi – WiFi QR Code"},
                {"Ssid", "Network name"},
                {"Security", "Security"},
                {"Wpa", "WPA / WPA2 / WPA3 (default)"},
                {"Open", "None (open network)"},
                {"Password", "Password"},
                {"Show", "Show password"},
                {"Hidden", "Hidden network"},
                {"Heading", "WiFi guest card"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Open network"},
                {"CardPw", "Show password on card"},
                {"CardHint", "Point your phone camera here to join"},
                {"CardTitle", "Your WiFi"},
                {"Save", "Save …"},
                {"Copy", "Copy"},
                {"Print", "Print …"},
                {"PrintFailed", "Printing failed: "},
                {"NeedSsid", "Please enter the network name."},
                {"NeedPw", "Please enter the WiFi password."},
                {"ShortPw", "Note: WPA passwords have at least 8 characters. Please check."},
                {"LongSsid", "Note: network names have at most 32 bytes. Please check."},
                {"LongPw", "Note: WPA passwords have at most 63 characters. Please check."},
                {"Ready", "Done. Scan the code with a phone camera to test it."},
                {"Saved", "Saved to:\n"},
                {"SaveFailed", "Saving failed: "},
                {"Copied", "✔ Image copied (paste it e.g. into Word with Ctrl+V)."},
                {"CopyFailed", "Copy failed: "},
                {"SaveTitle", "Save guest card"},
                {"SaveFilter", "Card – PNG image (*.png)|*.png|Card – SVG graphic (*.svg)|*.svg|QR code only – PNG image (*.png)|*.png|QR code only – SVG graphic (*.svg)|*.svg"},
                {"Overwrite", "{0} already exists.\nDo you want to replace it?"},
                {"Error", "Error: "},
                {"Language", "Language"},
            }),
            new Language("es", "Español", new Dictionary<string, string>
            {
                {"Title", "QRiFi – Código QR de wifi"},
                {"Ssid", "Nombre de la red"},
                {"Security", "Seguridad"},
                {"Wpa", "WPA / WPA2 / WPA3 (predeterminado)"},
                {"Open", "Ninguna (red abierta)"},
                {"Password", "Contraseña"},
                {"Show", "Mostrar contraseña"},
                {"Hidden", "Red oculta"},
                {"Heading", "Tarjeta de wifi para invitados"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Red abierta"},
                {"CardPw", "Mostrar contraseña en la tarjeta"},
                {"CardHint", "Apunta aquí con la cámara del teléfono para conectarte"},
                {"CardTitle", "Tu wifi"},
                {"Save", "Guardar …"},
                {"Copy", "Copiar"},
                {"Print", "Imprimir …"},
                {"PrintFailed", "Error al imprimir: "},
                {"NeedSsid", "Escribe el nombre de la red."},
                {"NeedPw", "Escribe la contraseña del wifi."},
                {"ShortPw", "Nota: las contraseñas WPA tienen al menos 8 caracteres. Revísala."},
                {"LongSsid", "Nota: los nombres de red tienen como máximo 32 bytes. Revísalo."},
                {"LongPw", "Nota: las contraseñas WPA tienen como máximo 63 caracteres. Revísala."},
                {"Ready", "Listo. Escanea el código con la cámara de un teléfono para probarlo."},
                {"Saved", "Guardado en:\n"},
                {"SaveFailed", "Error al guardar: "},
                {"Copied", "✔ Imagen copiada (pégala, p. ej., en Word con Ctrl+V)."},
                {"CopyFailed", "Error al copiar: "},
                {"SaveTitle", "Guardar tarjeta para invitados"},
                {"SaveFilter", "Tarjeta – imagen PNG (*.png)|*.png|Tarjeta – gráfico SVG (*.svg)|*.svg|Solo código QR – imagen PNG (*.png)|*.png|Solo código QR – gráfico SVG (*.svg)|*.svg"},
                {"Overwrite", "{0} ya existe.\n¿Quieres reemplazarlo?"},
                {"Error", "Error: "},
                {"Language", "Idioma"},
            }),
            new Language("fr", "Français", new Dictionary<string, string>
            {
                {"Title", "QRiFi – QR code Wi-Fi"},
                {"Ssid", "Nom du réseau"},
                {"Security", "Sécurité"},
                {"Wpa", "WPA / WPA2 / WPA3 (par défaut)"},
                {"Open", "Aucune (réseau ouvert)"},
                {"Password", "Mot de passe"},
                {"Show", "Afficher le mot de passe"},
                {"Hidden", "Réseau masqué"},
                {"Heading", "Carte Wi-Fi pour invités"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Réseau ouvert"},
                {"CardPw", "Mot de passe sur la carte"},
                {"CardHint", "Visez ce code avec l’appareil photo pour vous connecter"},
                {"CardTitle", "Votre Wi-Fi"},
                {"Save", "Enregistrer …"},
                {"Copy", "Copier"},
                {"Print", "Imprimer …"},
                {"PrintFailed", "Échec de l’impression : "},
                {"NeedSsid", "Veuillez saisir le nom du réseau."},
                {"NeedPw", "Veuillez saisir le mot de passe Wi-Fi."},
                {"ShortPw", "Remarque : les mots de passe WPA comptent au moins 8 caractères. Veuillez vérifier."},
                {"LongSsid", "Remarque : les noms de réseau comptent au plus 32 octets. Veuillez vérifier."},
                {"LongPw", "Remarque : les mots de passe WPA comptent au plus 63 caractères. Veuillez vérifier."},
                {"Ready", "Terminé. Scannez le code avec l’appareil photo d’un téléphone pour le tester."},
                {"Saved", "Enregistré sous :\n"},
                {"SaveFailed", "Échec de l’enregistrement : "},
                {"Copied", "✔ Image copiée (collez-la p. ex. dans Word avec Ctrl+V)."},
                {"CopyFailed", "Échec de la copie : "},
                {"SaveTitle", "Enregistrer la carte pour invités"},
                {"SaveFilter", "Carte – image PNG (*.png)|*.png|Carte – graphique SVG (*.svg)|*.svg|QR code seul – image PNG (*.png)|*.png|QR code seul – graphique SVG (*.svg)|*.svg"},
                {"Overwrite", "{0} existe déjà.\nVoulez-vous le remplacer ?"},
                {"Error", "Erreur : "},
                {"Language", "Langue"},
            }),
            new Language("it", "Italiano", new Dictionary<string, string>
            {
                {"Title", "QRiFi – Codice QR Wi-Fi"},
                {"Ssid", "Nome della rete"},
                {"Security", "Sicurezza"},
                {"Wpa", "WPA / WPA2 / WPA3 (predefinito)"},
                {"Open", "Nessuna (rete aperta)"},
                {"Password", "Password"},
                {"Show", "Mostra password"},
                {"Hidden", "Rete nascosta"},
                {"Heading", "Scheda Wi-Fi per gli ospiti"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Rete aperta"},
                {"CardPw", "Mostra la password sulla scheda"},
                {"CardHint", "Inquadra il codice con la fotocamera per connetterti"},
                {"CardTitle", "Il tuo Wi-Fi"},
                {"Save", "Salva …"},
                {"Copy", "Copia"},
                {"Print", "Stampa …"},
                {"PrintFailed", "Stampa non riuscita: "},
                {"NeedSsid", "Inserisci il nome della rete."},
                {"NeedPw", "Inserisci la password del Wi-Fi."},
                {"ShortPw", "Nota: le password WPA hanno almeno 8 caratteri. Controlla."},
                {"LongSsid", "Nota: i nomi di rete hanno al massimo 32 byte. Controlla."},
                {"LongPw", "Nota: le password WPA hanno al massimo 63 caratteri. Controlla."},
                {"Ready", "Fatto. Inquadra il codice con la fotocamera di un telefono per provarlo."},
                {"Saved", "Salvato in:\n"},
                {"SaveFailed", "Salvataggio non riuscito: "},
                {"Copied", "✔ Immagine copiata (incollala ad es. in Word con Ctrl+V)."},
                {"CopyFailed", "Copia non riuscita: "},
                {"SaveTitle", "Salva la scheda per gli ospiti"},
                {"SaveFilter", "Scheda – immagine PNG (*.png)|*.png|Scheda – grafica SVG (*.svg)|*.svg|Solo codice QR – immagine PNG (*.png)|*.png|Solo codice QR – grafica SVG (*.svg)|*.svg"},
                {"Overwrite", "{0} esiste già.\nVuoi sostituirlo?"},
                {"Error", "Errore: "},
                {"Language", "Lingua"},
            }),
            new Language("nl", "Nederlands", new Dictionary<string, string>
            {
                {"Title", "QRiFi – wifi-QR-code"},
                {"Ssid", "Netwerknaam"},
                {"Security", "Beveiliging"},
                {"Wpa", "WPA / WPA2 / WPA3 (standaard)"},
                {"Open", "Geen (open netwerk)"},
                {"Password", "Wachtwoord"},
                {"Show", "Wachtwoord tonen"},
                {"Hidden", "Verborgen netwerk"},
                {"Heading", "Wifi-gastenkaart"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Open netwerk"},
                {"CardPw", "Wachtwoord op kaart tonen"},
                {"CardHint", "Richt je telefooncamera hierop om verbinding te maken"},
                {"CardTitle", "Je wifi"},
                {"Save", "Opslaan …"},
                {"Copy", "Kopiëren"},
                {"Print", "Afdrukken …"},
                {"PrintFailed", "Afdrukken mislukt: "},
                {"NeedSsid", "Voer de netwerknaam in."},
                {"NeedPw", "Voer het wifiwachtwoord in."},
                {"ShortPw", "Let op: WPA-wachtwoorden hebben minstens 8 tekens. Controleer dit."},
                {"LongSsid", "Let op: netwerknamen hebben maximaal 32 bytes. Controleer dit."},
                {"LongPw", "Let op: WPA-wachtwoorden hebben maximaal 63 tekens. Controleer dit."},
                {"Ready", "Klaar. Scan de code met een telefooncamera om hem te testen."},
                {"Saved", "Opgeslagen in:\n"},
                {"SaveFailed", "Opslaan mislukt: "},
                {"Copied", "✔ Afbeelding gekopieerd (plak deze bijv. in Word met Ctrl+V)."},
                {"CopyFailed", "Kopiëren mislukt: "},
                {"SaveTitle", "Gastenkaart opslaan"},
                {"SaveFilter", "Kaart – PNG-afbeelding (*.png)|*.png|Kaart – SVG-afbeelding (*.svg)|*.svg|Alleen QR-code – PNG-afbeelding (*.png)|*.png|Alleen QR-code – SVG-afbeelding (*.svg)|*.svg"},
                {"Overwrite", "{0} bestaat al.\nWil je het vervangen?"},
                {"Error", "Fout: "},
                {"Language", "Taal"},
            }),
            new Language("nb", "Norsk bokmål", new Dictionary<string, string>
            {
                {"Title", "QRiFi – QR-kode for wifi"},
                {"Ssid", "Nettverksnavn"},
                {"Security", "Sikkerhet"},
                {"Wpa", "WPA / WPA2 / WPA3 (standard)"},
                {"Open", "Ingen (åpent nettverk)"},
                {"Password", "Passord"},
                {"Show", "Vis passord"},
                {"Hidden", "Skjult nettverk"},
                {"Heading", "Wifi-kort for gjester"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Åpent nettverk"},
                {"CardPw", "Vis passord på kortet"},
                {"CardHint", "Pek mobilkameraet hit for å koble til"},
                {"CardTitle", "Ditt wifi"},
                {"Save", "Lagre …"},
                {"Copy", "Kopier"},
                {"Print", "Skriv ut …"},
                {"PrintFailed", "Utskriften mislyktes: "},
                {"NeedSsid", "Skriv inn nettverksnavnet."},
                {"NeedPw", "Skriv inn wifi-passordet."},
                {"ShortPw", "Merk: WPA-passord har minst 8 tegn. Kontroller."},
                {"LongSsid", "Merk: nettverksnavn har maks. 32 byte. Kontroller."},
                {"LongPw", "Merk: WPA-passord har maks. 63 tegn. Kontroller."},
                {"Ready", "Ferdig. Skann koden med et mobilkamera for å teste den."},
                {"Saved", "Lagret i:\n"},
                {"SaveFailed", "Lagring mislyktes: "},
                {"Copied", "✔ Bildet er kopiert (lim det inn f.eks. i Word med Ctrl+V)."},
                {"CopyFailed", "Kopiering mislyktes: "},
                {"SaveTitle", "Lagre gjestekort"},
                {"SaveFilter", "Kort – PNG-bilde (*.png)|*.png|Kort – SVG-grafikk (*.svg)|*.svg|Bare QR-kode – PNG-bilde (*.png)|*.png|Bare QR-kode – SVG-grafikk (*.svg)|*.svg"},
                {"Overwrite", "{0} finnes allerede.\nVil du erstatte den?"},
                {"Error", "Feil: "},
                {"Language", "Språk"},
            }),
            new Language("pl", "Polski", new Dictionary<string, string>
            {
                {"Title", "QRiFi – kod QR do Wi-Fi"},
                {"Ssid", "Nazwa sieci"},
                {"Security", "Zabezpieczenia"},
                {"Wpa", "WPA / WPA2 / WPA3 (domyślnie)"},
                {"Open", "Brak (sieć otwarta)"},
                {"Password", "Hasło"},
                {"Show", "Pokaż hasło"},
                {"Hidden", "Sieć ukryta"},
                {"Heading", "Karta Wi-Fi dla gości"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Sieć otwarta"},
                {"CardPw", "Pokaż hasło na karcie"},
                {"CardHint", "Skieruj tu aparat telefonu, aby się połączyć"},
                {"CardTitle", "Twoje Wi-Fi"},
                {"Save", "Zapisz …"},
                {"Copy", "Kopiuj"},
                {"Print", "Drukuj …"},
                {"PrintFailed", "Drukowanie nie powiodło się: "},
                {"NeedSsid", "Wpisz nazwę sieci."},
                {"NeedPw", "Wpisz hasło do Wi-Fi."},
                {"ShortPw", "Uwaga: hasła WPA mają co najmniej 8 znaków. Sprawdź."},
                {"LongSsid", "Uwaga: nazwy sieci mają najwyżej 32 bajty. Sprawdź."},
                {"LongPw", "Uwaga: hasła WPA mają najwyżej 63 znaki. Sprawdź."},
                {"Ready", "Gotowe. Zeskanuj kod aparatem telefonu, aby go przetestować."},
                {"Saved", "Zapisano w:\n"},
                {"SaveFailed", "Zapisywanie nie powiodło się: "},
                {"Copied", "✔ Obraz skopiowany (wklej go np. do Worda skrótem Ctrl+V)."},
                {"CopyFailed", "Kopiowanie nie powiodło się: "},
                {"SaveTitle", "Zapisz kartę dla gości"},
                {"SaveFilter", "Karta – obraz PNG (*.png)|*.png|Karta – grafika SVG (*.svg)|*.svg|Tylko kod QR – obraz PNG (*.png)|*.png|Tylko kod QR – grafika SVG (*.svg)|*.svg"},
                {"Overwrite", "{0} już istnieje.\nCzy chcesz go zastąpić?"},
                {"Error", "Błąd: "},
                {"Language", "Język"},
            }),
            new Language("pt", "Português", new Dictionary<string, string>
            {
                {"Title", "QRiFi – Código QR de Wi-Fi"},
                {"Ssid", "Nome da rede"},
                {"Security", "Segurança"},
                {"Wpa", "WPA / WPA2 / WPA3 (padrão)"},
                {"Open", "Nenhuma (rede aberta)"},
                {"Password", "Senha"},
                {"Show", "Mostrar senha"},
                {"Hidden", "Rede oculta"},
                {"Heading", "Cartão de Wi-Fi para convidados"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Rede aberta"},
                {"CardPw", "Mostrar senha no cartão"},
                {"CardHint", "Aponte a câmera do celular aqui para se conectar"},
                {"CardTitle", "Seu Wi-Fi"},
                {"Save", "Salvar …"},
                {"Copy", "Copiar"},
                {"Print", "Imprimir …"},
                {"PrintFailed", "Falha ao imprimir: "},
                {"NeedSsid", "Digite o nome da rede."},
                {"NeedPw", "Digite a senha do Wi-Fi."},
                {"ShortPw", "Observação: senhas WPA têm no mínimo 8 caracteres. Verifique."},
                {"LongSsid", "Observação: nomes de rede têm no máximo 32 bytes. Verifique."},
                {"LongPw", "Observação: senhas WPA têm no máximo 63 caracteres. Verifique."},
                {"Ready", "Pronto. Escaneie o código com a câmera de um celular para testar."},
                {"Saved", "Salvo em:\n"},
                {"SaveFailed", "Falha ao salvar: "},
                {"Copied", "✔ Imagem copiada (cole, por exemplo, no Word com Ctrl+V)."},
                {"CopyFailed", "Falha ao copiar: "},
                {"SaveTitle", "Salvar cartão de Wi-Fi"},
                {"SaveFilter", "Cartão – imagem PNG (*.png)|*.png|Cartão – gráfico SVG (*.svg)|*.svg|Só o código QR – imagem PNG (*.png)|*.png|Só o código QR – gráfico SVG (*.svg)|*.svg"},
                {"Overwrite", "{0} já existe.\nDeseja substituí-lo?"},
                {"Error", "Erro: "},
                {"Language", "Idioma"},
            }),
            new Language("fi", "Suomi", new Dictionary<string, string>
            {
                {"Title", "QRiFi – Wi-Fi-QR-koodi"},
                {"Ssid", "Verkon nimi"},
                {"Security", "Suojaus"},
                {"Wpa", "WPA / WPA2 / WPA3 (oletus)"},
                {"Open", "Ei mitään (avoin verkko)"},
                {"Password", "Salasana"},
                {"Show", "Näytä salasana"},
                {"Hidden", "Piilotettu verkko"},
                {"Heading", "Wi-Fi-vieraskortti"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Avoin verkko"},
                {"CardPw", "Näytä salasana kortissa"},
                {"CardHint", "Yhdistä osoittamalla tätä puhelimen kameralla"},
                {"CardTitle", "Wi-Fi-verkkosi"},
                {"Save", "Tallenna …"},
                {"Copy", "Kopioi"},
                {"Print", "Tulosta …"},
                {"PrintFailed", "Tulostus epäonnistui: "},
                {"NeedSsid", "Kirjoita verkon nimi."},
                {"NeedPw", "Kirjoita Wi-Fi-salasana."},
                {"ShortPw", "Huomaa: WPA-salasanoissa on vähintään 8 merkkiä. Tarkista."},
                {"LongSsid", "Huomaa: verkon nimessä on enintään 32 tavua. Tarkista."},
                {"LongPw", "Huomaa: WPA-salasanoissa on enintään 63 merkkiä. Tarkista."},
                {"Ready", "Valmis. Testaa koodi skannaamalla se puhelimen kameralla."},
                {"Saved", "Tallennettu:\n"},
                {"SaveFailed", "Tallennus epäonnistui: "},
                {"Copied", "✔ Kuva kopioitu (liitä se esim. Wordiin painamalla Ctrl+V)."},
                {"CopyFailed", "Kopiointi epäonnistui: "},
                {"SaveTitle", "Tallenna vieraskortti"},
                {"SaveFilter", "Kortti – PNG-kuva (*.png)|*.png|Kortti – SVG-grafiikka (*.svg)|*.svg|Vain QR-koodi – PNG-kuva (*.png)|*.png|Vain QR-koodi – SVG-grafiikka (*.svg)|*.svg"},
                {"Overwrite", "{0} on jo olemassa.\nHaluatko korvata sen?"},
                {"Error", "Virhe: "},
                {"Language", "Kieli"},
            }),
            new Language("sv", "Svenska", new Dictionary<string, string>
            {
                {"Title", "QRiFi – QR-kod för wifi"},
                {"Ssid", "Nätverksnamn"},
                {"Security", "Säkerhet"},
                {"Wpa", "WPA / WPA2 / WPA3 (standard)"},
                {"Open", "Ingen (öppet nätverk)"},
                {"Password", "Lösenord"},
                {"Show", "Visa lösenord"},
                {"Hidden", "Dolt nätverk"},
                {"Heading", "Wifi-kort för gäster"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Öppet nätverk"},
                {"CardPw", "Visa lösenord på kortet"},
                {"CardHint", "Rikta mobilkameran hit för att ansluta"},
                {"CardTitle", "Ditt wifi"},
                {"Save", "Spara …"},
                {"Copy", "Kopiera"},
                {"Print", "Skriv ut …"},
                {"PrintFailed", "Utskriften misslyckades: "},
                {"NeedSsid", "Ange nätverksnamnet."},
                {"NeedPw", "Ange wifi-lösenordet."},
                {"ShortPw", "Obs! WPA-lösenord har minst 8 tecken. Kontrollera."},
                {"LongSsid", "Obs! Nätverksnamn har högst 32 byte. Kontrollera."},
                {"LongPw", "Obs! WPA-lösenord har högst 63 tecken. Kontrollera."},
                {"Ready", "Klart. Skanna koden med en mobilkamera för att testa den."},
                {"Saved", "Sparad i:\n"},
                {"SaveFailed", "Det gick inte att spara: "},
                {"Copied", "✔ Bilden har kopierats (klistra in den t.ex. i Word med Ctrl+V)."},
                {"CopyFailed", "Det gick inte att kopiera: "},
                {"SaveTitle", "Spara gästkort"},
                {"SaveFilter", "Kort – PNG-bild (*.png)|*.png|Kort – SVG-grafik (*.svg)|*.svg|Endast QR-kod – PNG-bild (*.png)|*.png|Endast QR-kod – SVG-grafik (*.svg)|*.svg"},
                {"Overwrite", "{0} finns redan.\nVill du ersätta den?"},
                {"Error", "Fel: "},
                {"Language", "Språk"},
            }),
            new Language("tr", "Türkçe", new Dictionary<string, string>
            {
                {"Title", "QRiFi – Wi-Fi QR kodu"},
                {"Ssid", "Ağ adı"},
                {"Security", "Güvenlik"},
                {"Wpa", "WPA / WPA2 / WPA3 (varsayılan)"},
                {"Open", "Yok (açık ağ)"},
                {"Password", "Şifre"},
                {"Show", "Şifreyi göster"},
                {"Hidden", "Gizli ağ"},
                {"Heading", "Misafir Wi-Fi kartı"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Açık ağ"},
                {"CardPw", "Şifreyi kartta göster"},
                {"CardHint", "Bağlanmak için telefon kamerasını buraya tutun"},
                {"CardTitle", "Wi-Fi ağınız"},
                {"Save", "Kaydet …"},
                {"Copy", "Kopyala"},
                {"Print", "Yazdır …"},
                {"PrintFailed", "Yazdırılamadı: "},
                {"NeedSsid", "Lütfen ağ adını girin."},
                {"NeedPw", "Lütfen Wi-Fi şifresini girin."},
                {"ShortPw", "Not: WPA şifreleri en az 8 karakterdir. Lütfen kontrol edin."},
                {"LongSsid", "Not: Ağ adları en fazla 32 bayttır. Lütfen kontrol edin."},
                {"LongPw", "Not: WPA şifreleri en fazla 63 karakterdir. Lütfen kontrol edin."},
                {"Ready", "Tamam. Test etmek için kodu bir telefon kamerasıyla tarayın."},
                {"Saved", "Kaydedildi:\n"},
                {"SaveFailed", "Kaydedilemedi: "},
                {"Copied", "✔ Görüntü kopyalandı (örneğin Word’e Ctrl+V ile yapıştırın)."},
                {"CopyFailed", "Kopyalanamadı: "},
                {"SaveTitle", "Misafir kartını kaydet"},
                {"SaveFilter", "Kart – PNG görüntüsü (*.png)|*.png|Kart – SVG grafiği (*.svg)|*.svg|Yalnızca QR kodu – PNG görüntüsü (*.png)|*.png|Yalnızca QR kodu – SVG grafiği (*.svg)|*.svg"},
                {"Overwrite", "{0} zaten var.\nDeğiştirmek istiyor musunuz?"},
                {"Error", "Hata: "},
                {"Language", "Dil"},
            }),
            new Language("el", "Ελληνικά", new Dictionary<string, string>
            {
                {"Title", "QRiFi – Κωδικός QR για Wi-Fi"},
                {"Ssid", "Όνομα δικτύου"},
                {"Security", "Ασφάλεια"},
                {"Wpa", "WPA / WPA2 / WPA3 (προεπιλογή)"},
                {"Open", "Καμία (ανοιχτό δίκτυο)"},
                {"Password", "Κωδικός πρόσβασης"},
                {"Show", "Εμφάνιση κωδικού"},
                {"Hidden", "Κρυφό δίκτυο"},
                {"Heading", "Κάρτα Wi-Fi επισκεπτών"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Ανοιχτό δίκτυο"},
                {"CardPw", "Κωδικός πάνω στην κάρτα"},
                {"CardHint", "Στρέψτε εδώ την κάμερα του κινητού για σύνδεση"},
                {"CardTitle", "Το Wi-Fi σας"},
                {"Save", "Αποθήκευση …"},
                {"Copy", "Αντιγραφή"},
                {"Print", "Εκτύπωση …"},
                {"PrintFailed", "Η εκτύπωση απέτυχε: "},
                {"NeedSsid", "Εισαγάγετε το όνομα του δικτύου."},
                {"NeedPw", "Εισαγάγετε τον κωδικό του Wi-Fi."},
                {"ShortPw", "Σημείωση: οι κωδικοί WPA έχουν τουλάχιστον 8 χαρακτήρες. Ελέγξτε τον."},
                {"LongSsid", "Σημείωση: τα ονόματα δικτύων έχουν έως 32 byte. Ελέγξτε το."},
                {"LongPw", "Σημείωση: οι κωδικοί WPA έχουν έως 63 χαρακτήρες. Ελέγξτε τον."},
                {"Ready", "Έτοιμο. Σαρώστε τον κωδικό QR με την κάμερα ενός κινητού για δοκιμή."},
                {"Saved", "Αποθηκεύτηκε στο:\n"},
                {"SaveFailed", "Η αποθήκευση απέτυχε: "},
                {"Copied", "✔ Η εικόνα αντιγράφηκε (επικολλήστε την π.χ. στο Word με Ctrl+V)."},
                {"CopyFailed", "Η αντιγραφή απέτυχε: "},
                {"SaveTitle", "Αποθήκευση κάρτας επισκεπτών"},
                {"SaveFilter", "Κάρτα – εικόνα PNG (*.png)|*.png|Κάρτα – γραφικό SVG (*.svg)|*.svg|Μόνο κωδικός QR – εικόνα PNG (*.png)|*.png|Μόνο κωδικός QR – γραφικό SVG (*.svg)|*.svg"},
                {"Overwrite", "Το {0} υπάρχει ήδη.\nΘέλετε να το αντικαταστήσετε;"},
                {"Error", "Σφάλμα: "},
                {"Language", "Γλώσσα"},
            }),
            new Language("ru", "Русский", new Dictionary<string, string>
            {
                {"Title", "QRiFi – QR-код для Wi-Fi"},
                {"Ssid", "Имя сети"},
                {"Security", "Защита"},
                {"Wpa", "WPA / WPA2 / WPA3 (по умолчанию)"},
                {"Open", "Нет (открытая сеть)"},
                {"Password", "Пароль"},
                {"Show", "Показать пароль"},
                {"Hidden", "Скрытая сеть"},
                {"Heading", "Гостевая карточка Wi-Fi"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Открытая сеть"},
                {"CardPw", "Пароль на карточке"},
                {"CardHint", "Наведите сюда камеру телефона, чтобы подключиться"},
                {"CardTitle", "Ваш Wi-Fi"},
                {"Save", "Сохранить …"},
                {"Copy", "Копировать"},
                {"Print", "Печать …"},
                {"PrintFailed", "Не удалось напечатать: "},
                {"NeedSsid", "Введите имя сети."},
                {"NeedPw", "Введите пароль Wi-Fi."},
                {"ShortPw", "Примечание: пароли WPA содержат не менее 8 символов. Проверьте."},
                {"LongSsid", "Примечание: имя сети занимает не более 32 байт. Проверьте."},
                {"LongPw", "Примечание: пароли WPA содержат не более 63 символов. Проверьте."},
                {"Ready", "Готово. Отсканируйте код камерой телефона, чтобы проверить его."},
                {"Saved", "Сохранено в:\n"},
                {"SaveFailed", "Не удалось сохранить: "},
                {"Copied", "✔ Изображение скопировано (вставьте его, например, в Word с помощью Ctrl+V)."},
                {"CopyFailed", "Не удалось скопировать: "},
                {"SaveTitle", "Сохранить гостевую карточку"},
                {"SaveFilter", "Карточка – изображение PNG (*.png)|*.png|Карточка – графика SVG (*.svg)|*.svg|Только QR-код – изображение PNG (*.png)|*.png|Только QR-код – графика SVG (*.svg)|*.svg"},
                {"Overwrite", "{0} уже существует.\nЗаменить его?"},
                {"Error", "Ошибка: "},
                {"Language", "Язык"},
            }),
            new Language("uk", "Українська", new Dictionary<string, string>
            {
                {"Title", "QRiFi – QR-код для Wi-Fi"},
                {"Ssid", "Назва мережі"},
                {"Security", "Захист"},
                {"Wpa", "WPA / WPA2 / WPA3 (типово)"},
                {"Open", "Немає (відкрита мережа)"},
                {"Password", "Пароль"},
                {"Show", "Показати пароль"},
                {"Hidden", "Прихована мережа"},
                {"Heading", "Гостьова картка Wi-Fi"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "Відкрита мережа"},
                {"CardPw", "Пароль на картці"},
                {"CardHint", "Наведіть сюди камеру телефона, щоб підключитися"},
                {"CardTitle", "Ваш Wi-Fi"},
                {"Save", "Зберегти …"},
                {"Copy", "Копіювати"},
                {"Print", "Друк …"},
                {"PrintFailed", "Не вдалося надрукувати: "},
                {"NeedSsid", "Введіть назву мережі."},
                {"NeedPw", "Введіть пароль Wi-Fi."},
                {"ShortPw", "Примітка: паролі WPA мають щонайменше 8 символів. Перевірте."},
                {"LongSsid", "Примітка: назва мережі має не більше 32 байтів. Перевірте."},
                {"LongPw", "Примітка: паролі WPA мають не більше 63 символів. Перевірте."},
                {"Ready", "Готово. Відскануйте код камерою телефона, щоб перевірити його."},
                {"Saved", "Збережено в:\n"},
                {"SaveFailed", "Не вдалося зберегти: "},
                {"Copied", "✔ Зображення скопійовано (вставте його, наприклад, у Word за допомогою Ctrl+V)."},
                {"CopyFailed", "Не вдалося скопіювати: "},
                {"SaveTitle", "Зберегти гостьову картку"},
                {"SaveFilter", "Картка – зображення PNG (*.png)|*.png|Картка – графіка SVG (*.svg)|*.svg|Лише QR-код – зображення PNG (*.png)|*.png|Лише QR-код – графіка SVG (*.svg)|*.svg"},
                {"Overwrite", "{0} уже існує.\nЗамінити його?"},
                {"Error", "Помилка: "},
                {"Language", "Мова"},
            }),
            new Language("ja", "日本語", new Dictionary<string, string>
            {
                {"Title", "QRiFi – Wi-Fi QR コード"},
                {"Ssid", "ネットワーク名"},
                {"Security", "セキュリティ"},
                {"Wpa", "WPA / WPA2 / WPA3 (既定)"},
                {"Open", "なし (オープン ネットワーク)"},
                {"Password", "パスワード"},
                {"Show", "パスワードを表示"},
                {"Hidden", "非表示のネットワーク"},
                {"Heading", "ゲスト用 Wi-Fi カード"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "暗号化なし"},
                {"CardPw", "カードにパスワードを表示"},
                {"CardHint", "スマートフォンのカメラをここに向けて接続"},
                {"CardTitle", "Wi-Fi ネットワーク"},
                {"Save", "保存 …"},
                {"Copy", "コピー"},
                {"Print", "印刷 …"},
                {"PrintFailed", "印刷できませんでした: "},
                {"NeedSsid", "ネットワーク名を入力してください。"},
                {"NeedPw", "Wi-Fi のパスワードを入力してください。"},
                {"ShortPw", "注意: WPA のパスワードは 8 文字以上です。確認してください。"},
                {"LongSsid", "注意: ネットワーク名は最大 32 バイトです。確認してください。"},
                {"LongPw", "注意: WPA のパスワードは最大 63 文字です。確認してください。"},
                {"Ready", "完了しました。スマートフォンのカメラでコードを読み取って確認してください。"},
                {"Saved", "保存先:\n"},
                {"SaveFailed", "保存できませんでした: "},
                {"Copied", "✔ 画像をコピーしました (Word などに Ctrl+V で貼り付けできます)。"},
                {"CopyFailed", "コピーできませんでした: "},
                {"SaveTitle", "ゲスト用カードを保存"},
                {"SaveFilter", "カード – PNG 画像 (*.png)|*.png|カード – SVG グラフィック (*.svg)|*.svg|QR コードのみ – PNG 画像 (*.png)|*.png|QR コードのみ – SVG グラフィック (*.svg)|*.svg"},
                {"Overwrite", "{0} は既に存在します。\n置き換えますか?"},
                {"Error", "エラー: "},
                {"Language", "言語"},
            }),
            new Language("ko", "한국어", new Dictionary<string, string>
            {
                {"Title", "QRiFi – Wi-Fi QR 코드"},
                {"Ssid", "네트워크 이름"},
                {"Security", "보안"},
                {"Wpa", "WPA / WPA2 / WPA3(기본값)"},
                {"Open", "없음(개방형 네트워크)"},
                {"Password", "비밀번호"},
                {"Show", "비밀번호 표시"},
                {"Hidden", "숨겨진 네트워크"},
                {"Heading", "게스트용 Wi-Fi 카드"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "개방형 네트워크"},
                {"CardPw", "카드에 비밀번호 표시"},
                {"CardHint", "휴대폰 카메라를 여기에 대면 연결됩니다"},
                {"CardTitle", "Wi-Fi 네트워크"},
                {"Save", "저장 …"},
                {"Copy", "복사"},
                {"Print", "인쇄 …"},
                {"PrintFailed", "인쇄하지 못했습니다: "},
                {"NeedSsid", "네트워크 이름을 입력하세요."},
                {"NeedPw", "Wi-Fi 비밀번호를 입력하세요."},
                {"ShortPw", "참고: WPA 비밀번호는 8자 이상입니다. 확인하세요."},
                {"LongSsid", "참고: 네트워크 이름은 최대 32바이트입니다. 확인하세요."},
                {"LongPw", "참고: WPA 비밀번호는 최대 63자입니다. 확인하세요."},
                {"Ready", "완료되었습니다. 휴대폰 카메라로 코드를 스캔해 테스트하세요."},
                {"Saved", "저장 위치:\n"},
                {"SaveFailed", "저장하지 못했습니다: "},
                {"Copied", "✔ 이미지를 복사했습니다(예: Word에서 Ctrl+V로 붙여 넣기)."},
                {"CopyFailed", "복사하지 못했습니다: "},
                {"SaveTitle", "게스트 카드 저장"},
                {"SaveFilter", "카드 – PNG 이미지 (*.png)|*.png|카드 – SVG 그래픽 (*.svg)|*.svg|QR 코드만 – PNG 이미지 (*.png)|*.png|QR 코드만 – SVG 그래픽 (*.svg)|*.svg"},
                {"Overwrite", "{0}이(가) 이미 있습니다.\n바꾸시겠습니까?"},
                {"Error", "오류: "},
                {"Language", "언어"},
            }),
            new Language("zh", "简体中文", new Dictionary<string, string>
            {
                {"Title", "QRiFi – Wi-Fi 二维码"},
                {"Ssid", "网络名称"},
                {"Security", "安全性"},
                {"Wpa", "WPA / WPA2 / WPA3 (默认)"},
                {"Open", "无 (开放网络)"},
                {"Password", "密码"},
                {"Show", "显示密码"},
                {"Hidden", "隐藏网络"},
                {"Heading", "访客 Wi-Fi 卡片"},
                {"SegWpa", "WPA / WPA2 / WPA3"},
                {"SegOpen", "开放网络"},
                {"CardPw", "在卡片上显示密码"},
                {"CardHint", "将手机相机对准此处即可连接"},
                {"CardTitle", "您的 Wi-Fi"},
                {"Save", "保存 …"},
                {"Copy", "复制"},
                {"Print", "打印 …"},
                {"PrintFailed", "打印失败："},
                {"NeedSsid", "请输入网络名称。"},
                {"NeedPw", "请输入 Wi-Fi 密码。"},
                {"ShortPw", "注意：WPA 密码至少为 8 个字符。请检查。"},
                {"LongSsid", "注意：网络名称最多为 32 字节。请检查。"},
                {"LongPw", "注意：WPA 密码最多为 63 个字符。请检查。"},
                {"Ready", "完成。请用手机相机扫描二维码进行测试。"},
                {"Saved", "已保存到：\n"},
                {"SaveFailed", "保存失败："},
                {"Copied", "✔ 图片已复制（可用 Ctrl+V 粘贴到 Word 等程序中）。"},
                {"CopyFailed", "复制失败："},
                {"SaveTitle", "保存访客卡片"},
                {"SaveFilter", "卡片 – PNG 图片 (*.png)|*.png|卡片 – SVG 图形 (*.svg)|*.svg|仅二维码 – PNG 图片 (*.png)|*.png|仅二维码 – SVG 图形 (*.svg)|*.svg"},
                {"Overwrite", "{0} 已存在。\n要替换它吗？"},
                {"Error", "错误："},
                {"Language", "语言"},
            }),
        };

        public static readonly Language English = Find("en");

        public static readonly Dictionary<string, string[]> ThemeNames = new Dictionary<string, string[]>
        {
            {"cs", new[] {"Systém", "Světlý", "Tmavý"}},
            {"da", new[] {"System", "Lyst", "Mørkt"}},
            {"de", new[] {"System", "Hell", "Dunkel"}},
            {"en", new[] {"System", "Light", "Dark"}},
            {"es", new[] {"Sistema", "Claro", "Oscuro"}},
            {"fr", new[] {"Système", "Clair", "Sombre"}},
            {"it", new[] {"Sistema", "Chiaro", "Scuro"}},
            {"nl", new[] {"Systeem", "Licht", "Donker"}},
            {"nb", new[] {"System", "Lyst", "Mørkt"}},
            {"pl", new[] {"System", "Jasny", "Ciemny"}},
            {"pt", new[] {"Sistema", "Claro", "Escuro"}},
            {"fi", new[] {"Oletus", "Vaalea", "Tumma"}},
            {"sv", new[] {"System", "Ljust", "Mörkt"}},
            {"tr", new[] {"Sistem", "Açık", "Koyu"}},
            {"el", new[] {"Σύστημα", "Φωτεινό", "Σκοτεινό"}},
            {"ru", new[] {"Система", "Светлая", "Тёмная"}},
            {"uk", new[] {"Система", "Світла", "Темна"}},
            {"ja", new[] {"システム", "ライト", "ダーク"}},
            {"ko", new[] {"시스템", "밝게", "어둡게"}},
            {"zh", new[] {"系统", "浅色", "深色"}},
        };

        // Segoe UI hat keine japanischen, koreanischen und chinesischen Zeichen: dafür die Windows-Schrift der Sprache
        public static readonly Dictionary<string, string> UiFonts = new Dictionary<string, string>
        {
            {"ja", "Yu Gothic UI"},
            {"ko", "Malgun Gothic"},
            {"zh", "Microsoft YaHei UI"},
        };

        // Schriften, die in der SVG-Datei vor die übliche Liste gestellt werden
        public static readonly Dictionary<string, string> SvgFonts = new Dictionary<string, string>
        {
            {"ja", "'Yu Gothic UI', 'Yu Gothic', 'Hiragino Sans', "},
            {"ko", "'Malgun Gothic', 'Apple SD Gothic Neo', "},
            {"zh", "'Microsoft YaHei UI', 'Microsoft YaHei', 'PingFang SC', "},
        };

        public static Language Current = English;

        public static string T(string key)
        {
            string s;
            if (Current.Text.TryGetValue(key, out s)) return s;
            if (English.Text.TryGetValue(key, out s)) return s;
            return key;
        }

        public static Language Find(string code)
        {
            foreach (var l in All) if (string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)) return l;
            return null;
        }

        public static Language Default()
        {
            return ForCulture(CultureInfo.CurrentUICulture) ?? English;
        }

        // Übersetzung zur Systemsprache: Norwegisch (no, nn) -> Bokmål;
        // für traditionelles Chinesisch (Taiwan, Hongkong, Macau) gibt es keine, dann Englisch
        public static Language ForCulture(CultureInfo c)
        {
            string code = c.TwoLetterISOLanguageName;
            if (code == "no" || code == "nn") code = "nb";
            if (code == "zh")
            {
                string n = c.Name;
                if (n.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0 || n == "zh-CHT" ||
                    n.EndsWith("-TW") || n.EndsWith("-HK") || n.EndsWith("-MO"))
                    return null;
            }
            return Find(code);
        }

        // Selbsttest: jede Sprache hat jeden Text, Platzhalter und Dateifilter passen
        public static string Check()
        {
            foreach (var l in All)
            {
                foreach (var k in English.Text.Keys)
                    if (!l.Text.ContainsKey(k) || l.Text[k].Length == 0) return l.Code + ": " + k + " missing";
                foreach (var k in l.Text.Keys)
                    if (!English.Text.ContainsKey(k)) return l.Code + ": " + k + " unknown";
                if (!l.Text["Overwrite"].Contains("{0}")) return l.Code + ": Overwrite without {0}";
                if (l.Text["SaveFilter"].Split('|').Length != 8) return l.Code + ": SaveFilter needs 8 parts";
                string[] themes;
                if (!ThemeNames.TryGetValue(l.Code, out themes) || themes.Length != 3) return l.Code + ": theme names";
            }
            return null;
        }
    }

    // --- Farben für helles und dunkles Design ------------------------------------
    class Palette
    {
        public bool Dark;
        public Color Back, Input, Text, SubText, Button, ButtonBorder, Accent, Ok, Warn, Error, Dim, Frame, Stage;

        public static readonly Palette Light = new Palette
        {
            Dark = false,
            Back = Color.FromArgb(249, 249, 251), Input = Color.White, Text = Color.FromArgb(26, 26, 30),
            SubText = Color.FromArgb(96, 96, 104), Button = Color.White, ButtonBorder = Color.FromArgb(222, 222, 228),
            Accent = Color.FromArgb(79, 70, 229), Ok = Color.FromArgb(16, 124, 16), Warn = Color.FromArgb(196, 98, 0),
            Error = Color.FromArgb(196, 43, 28), Dim = Color.FromArgb(96, 96, 104), Frame = Color.FromArgb(222, 222, 228),
            Stage = Color.FromArgb(236, 236, 241),
        };

        public static readonly Palette DarkTheme = new Palette
        {
            Dark = true,
            Back = Color.FromArgb(32, 32, 34), Input = Color.FromArgb(45, 45, 48), Text = Color.FromArgb(245, 245, 247),
            SubText = Color.FromArgb(160, 160, 168), Button = Color.FromArgb(45, 45, 48), ButtonBorder = Color.FromArgb(64, 64, 70),
            Accent = Color.FromArgb(110, 102, 255), Ok = Color.FromArgb(108, 203, 95), Warn = Color.FromArgb(252, 185, 0),
            Error = Color.FromArgb(255, 153, 164), Dim = Color.FromArgb(160, 160, 168), Frame = Color.FromArgb(64, 64, 70),
            Stage = Color.FromArgb(22, 22, 24),
        };
    }

    // System-DLLs nur aus System32 laden (Schutz vor DLL-Planting neben der portablen EXE)
    static class NativeMethods
    {
        [DllImport("dwmapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);
    }

    // --- Gäste-Karte: Name, Hinweis, QR-Code und (optional) Passwort ----------------
    // Maße in Karten-Einheiten (Breite 600). Dieselbe Aufteilung nutzt die macOS-App.
    // Die Karte ist immer schwarz/grau auf weiß – sie wird gedruckt, auch im dunklen Design.
    sealed class GuestCard
    {
        public const int W = 600, Pad = 44, Inner = W - 2 * Pad, Radius = 28;
        const int TitleY = 44, TitleH = 52, HintY = 96, HintH = 30, QrY = 144, SepY = QrY + Inner + 22,
                  LabelY = SepY + 14, LabelH = 26, PwY = LabelY + LabelH, PwH = 36;
        const float TitleMax = 40, TitleMin = 22, HintMax = 20, HintMin = 14, LabelSize = 18, PwSize = 26;
        const string Mono = "Consolas";
        const string SvgSansBase = "'Segoe UI', -apple-system, 'Helvetica Neue', Arial, sans-serif";
        const string SvgMono = "Consolas, Menlo, 'DejaVu Sans Mono', monospace";
        static readonly Color Ink = Color.FromArgb(29, 29, 31), Sub = Color.FromArgb(110, 110, 115),
                              Border = Color.FromArgb(210, 210, 215), Dash = Color.FromArgb(199, 199, 204),
                              Empty = Color.FromArgb(242, 242, 247);

        public readonly QrCode Qr;
        public readonly bool Placeholder;
        readonly string title, hint, label;
        readonly string sans, svgSans;   // Schrift je nach Sprache (CJK: eigene Schrift)
        readonly float titleSize, hintSize;
        readonly List<string> pwLines = new List<string>();
        public readonly int H;

        // pw == null: kein Passwort auf der Karte (offenes WLAN oder ausgeschaltet)
        public GuestCard(QrCode qr, string ssid, bool placeholder, string hintText, string pwLabel, string pw)
        {
            Qr = qr;
            Placeholder = placeholder;
            hint = hintText;
            label = pwLabel;
            sans = Ui.CardFamily;
            string fonts;
            svgSans = (Strings.SvgFonts.TryGetValue(Strings.Current.Code, out fonts) ? fonts : "") + SvgSansBase;
            using (var bmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                titleSize = Fit(g, ssid, sans, FontStyle.Bold, TitleMax, TitleMin, out title);
                hintSize = Fit(g, hint, sans, FontStyle.Regular, HintMax, HintMin, out hint);
                if (!string.IsNullOrEmpty(pw)) Wrap(g, pw);
            }
            H = pwLines.Count == 0 ? QrY + Inner + Pad : PwY + pwLines.Count * PwH + 36;
        }

        static string[] Elements(string s)
        {
            var list = new List<string>();
            var e = StringInfo.GetTextElementEnumerator(s);
            while (e.MoveNext()) list.Add((string)e.Current);
            return list.ToArray();
        }

        static float Measure(Graphics g, string s, string family, FontStyle style, float size)
        {
            using (var f = new Font(family, size, style, GraphicsUnit.Pixel))
                return g.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic).Width;
        }

        // Größte Schrift, bei der der Text passt; sonst kleinste Schrift und mit "…" kürzen
        static float Fit(Graphics g, string s, string family, FontStyle style, float max, float min, out string text)
        {
            text = s;
            for (float size = max; size >= min; size -= 1)
                if (Measure(g, s, family, style, size) <= Inner) return size;
            var el = Elements(s);
            for (int n = el.Length - 1; n > 0; n--)
            {
                text = string.Join("", el, 0, n) + "…";
                if (Measure(g, text, family, style, min) <= Inner) return min;
            }
            text = "…";
            return min;
        }

        // Passwort zeichenweise umbrechen (Passwörter haben meist keine Leerzeichen)
        void Wrap(Graphics g, string pw)
        {
            string line = "";
            foreach (string ch in Elements(pw))
            {
                if (line.Length > 0 && Measure(g, line + ch, Mono, FontStyle.Bold, PwSize) > Inner)
                {
                    pwLines.Add(line);
                    line = "";
                }
                line += ch;
            }
            if (line.Length > 0) pwLines.Add(line);
        }

        static GraphicsPathEx RoundRect(float x, float y, float w, float h, float r)
        {
            return new GraphicsPathEx(x, y, w, h, r);
        }

        // Zeichnet die Karte mit linker oberer Ecke (ox, oy) im Maßstab s (Pixel je Karten-Einheit)
        public void Draw(Graphics g, float ox, float oy, float s)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var path = RoundRect(ox + s, oy + s, (W - 2) * s, (H - 2) * s, Radius * s).Path)
            {
                g.FillPath(Brushes.White, path);
                using (var pen = new Pen(Border, Math.Max(1f, 2 * s))) g.DrawPath(pen, path);
            }
            DrawText(g, title, sans, FontStyle.Bold, titleSize, Placeholder ? Sub : Ink, ox, oy, TitleY, TitleH, s);
            DrawText(g, hint, sans, FontStyle.Regular, hintSize, Sub, ox, oy, HintY, HintH, s);

            // QR-Code mit ganzzahliger Modulgröße (scharfe Kanten), zentriert in der Fläche
            float area = Inner * s, ax = ox + Pad * s, ay = oy + QrY * s;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            if (Qr == null)
                using (var b = new SolidBrush(Empty)) g.FillRectangle(b, ax, ay, area, area);
            else
            {
                int n = Qr.Size + 8;
                int m = Math.Max(1, (int)(area / n));
                int qx = (int)Math.Round(ax + (area - Qr.Size * m) / 2), qy = (int)Math.Round(ay + (area - Qr.Size * m) / 2);
                for (int y = 0; y < Qr.Size; y++)
                    for (int x = 0; x < Qr.Size; x++)
                        if (Qr.Get(x, y)) g.FillRectangle(Brushes.Black, qx + x * m, qy + y * m, m, m);
            }
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            if (pwLines.Count == 0) return;
            using (var pen = new Pen(Dash, Math.Max(1f, 2 * s)) { DashPattern = new[] { 3f, 3f } })
                g.DrawLine(pen, ox + Pad * s, oy + SepY * s, ox + (W - Pad) * s, oy + SepY * s);
            DrawText(g, label, sans, FontStyle.Regular, LabelSize, Sub, ox, oy, LabelY, LabelH, s);
            for (int i = 0; i < pwLines.Count; i++)
                DrawText(g, pwLines[i], Mono, FontStyle.Bold, PwSize, Ink, ox, oy, PwY + i * PwH, PwH, s);
        }

        static void DrawText(Graphics g, string text, string family, FontStyle style, float size, Color color,
                             float ox, float oy, int y, int h, float s)
        {
            using (var f = new Font(family, size * s, style, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(color))
            using (var fmt = new StringFormat(StringFormat.GenericTypographic)
                   { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                fmt.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawString(text, f, b, new RectangleF(ox, oy + y * s, W * s, h * s), fmt);
            }
        }

        public Bitmap ToBitmap(float scale)
        {
            var bmp = new Bitmap((int)Math.Ceiling(W * scale), (int)Math.Ceiling(H * scale));
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                Draw(g, 0, 0, scale);
            }
            return bmp;
        }

        // XML-sicher: Sonderzeichen maskieren, in XML verbotene Steuerzeichen weglassen
        static string Xml(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c < 0x20 && c != '\t') continue;
                if (c == '￾' || c == '￿') continue;
                switch (c)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        static string SvgText(string text, string family, int weight, float size, Color c, int y, int h)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "<text x=\"{0}\" y=\"{1}\" font-family=\"{2}\" font-weight=\"{3}\" font-size=\"{4}\" fill=\"#{5:X2}{6:X2}{7:X2}\" " +
                "text-anchor=\"middle\" dominant-baseline=\"central\" xml:space=\"preserve\">{8}</text>\n",
                W / 2, y + h / 2f, family, weight, size, c.R, c.G, c.B, Xml(text));
        }

        public string ToSvg()
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {0} {1}\" width=\"100mm\" height=\"{2:0.##}mm\">\n",
                W, H, 100.0 * H / W);
            sb.AppendFormat("<rect x=\"1\" y=\"1\" width=\"{0}\" height=\"{1}\" rx=\"{2}\" fill=\"#fff\" stroke=\"#D2D2D7\" stroke-width=\"2\"/>\n",
                W - 2, H - 2, Radius);
            sb.Append(SvgText(title, svgSans, 700, titleSize, Ink, TitleY, TitleH));
            sb.Append(SvgText(hint, svgSans, 400, hintSize, Sub, HintY, HintH));
            if (Qr != null)
            {
                int n = Qr.Size + 8;
                var d = new StringBuilder();
                for (int y = 0; y < Qr.Size; y++)
                    for (int x = 0; x < Qr.Size; x++)
                        if (Qr.Get(x, y)) d.Append("M").Append(x + 4).Append(",").Append(y + 4).Append("h1v1h-1z");
                sb.AppendFormat(CultureInfo.InvariantCulture,
                    "<g transform=\"translate({0},{1}) scale({2:0.######})\" shape-rendering=\"crispEdges\"><path d=\"{3}\" fill=\"#000\"/></g>\n",
                    Pad, QrY, (double)Inner / n, d);
            }
            if (pwLines.Count > 0)
            {
                sb.AppendFormat("<line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{1}\" stroke=\"#C7C7CC\" stroke-width=\"2\" stroke-dasharray=\"6 6\"/>\n",
                    Pad, SepY, W - Pad);
                sb.Append(SvgText(label, svgSans, 400, LabelSize, Sub, LabelY, LabelH));
                for (int i = 0; i < pwLines.Count; i++)
                    sb.Append(SvgText(pwLines[i], SvgMono, 700, PwSize, Ink, PwY + i * PwH, PwH));
            }
            sb.Append("</svg>\n");
            return sb.ToString();
        }
    }

    sealed class GraphicsPathEx
    {
        public readonly System.Drawing.Drawing2D.GraphicsPath Path = new System.Drawing.Drawing2D.GraphicsPath();
        public GraphicsPathEx(float x, float y, float w, float h, float r)
        {
            float d = Math.Min(2 * r, Math.Min(w, h));
            Path.AddArc(x, y, d, d, 180, 90);
            Path.AddArc(x + w - d, y, d, d, 270, 90);
            Path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            Path.AddArc(x, y + h - d, d, d, 90, 90);
            Path.CloseFigure();
        }
    }

    // Vorschau-Fläche: Karte mit weichem Schatten, auf die verfügbare Größe skaliert
    class CardView : Control
    {
        public GuestCard Card;
        public Color Stage = Color.FromArgb(242, 242, 247), Edge = Color.Silver;

        public CardView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Stage);
            using (var pen = new Pen(Edge)) g.DrawLine(pen, 0, 0, 0, Height);
            if (Card == null) return;
            const int margin = 36;
            float s = Math.Min((Width - 2f * margin) / GuestCard.W, (Height - 2f * margin) / Card.H);
            s = Math.Min(s, 1f);
            float w = GuestCard.W * s, h = Card.H * s;
            float ox = (float)Math.Round((Width - w) / 2), oy = (float)Math.Round((Height - h) / 2);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            for (int i = 1; i <= 8; i++)
                using (var p = new GraphicsPathEx(ox - i / 2f, oy + i, w + i, h + i / 2f, GuestCard.Radius * s + i).Path)
                using (var b = new SolidBrush(Color.FromArgb(7, 0, 0, 0)))
                    g.FillPath(b, p);
            Card.Draw(g, ox, oy, s);
        }
    }

    // --- Eigene Bedienelemente im Windows-11-Stil (abgerundet, ohne 3D-Rahmen) ------------
    static class Ui
    {
        static string family, languageFamily;

        static bool Installed(string name)
        {
            using (var f = new Font(name, 10f)) return f.Name == name;
        }

        // Windows 11 bringt "Segoe UI Variable" mit, Windows 10 nur "Segoe UI";
        // Japanisch, Koreanisch und Chinesisch nutzen die Windows-Schrift der Sprache
        public static string Family { get { return languageFamily ?? BaseFamily; } }

        public static string BaseFamily
        {
            get
            {
                if (family == null) family = Installed("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
                return family;
            }
        }

        // Schrift für die Gäste-Karte
        public static string CardFamily { get { return languageFamily ?? "Segoe UI"; } }

        // Eigene Schrift der Sprache, falls nötig und installiert; sonst null
        public static string FamilyFor(Language l)
        {
            string f;
            return Strings.UiFonts.TryGetValue(l.Code, out f) && Installed(f) ? f : null;
        }

        public static void SetLanguage(Language l) { languageFamily = FamilyFor(l); }

        public static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font(Family, size, style);
        }

        public static System.Drawing.Drawing2D.GraphicsPath Round(RectangleF r, float radius)
        {
            return new GraphicsPathEx(r.X, r.Y, r.Width, r.Height, radius).Path;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }

    abstract class FluentControl : Control
    {
        protected Palette Pal = Palette.Light;
        protected bool Hover, Pressed;

        protected FluentControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.StandardClick, true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public void SetPalette(Palette p) { Pal = p; Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = Pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Pressed = true; Focus(); Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { AccessibleName = Text; Invalidate(); base.OnTextChanged(e); }

        protected Graphics Begin(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Pal.Back);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            return g;
        }

        // Tastatur-Fokus: Ring in der Akzentfarbe (nur wenn per Tastatur bedient)
        protected void FocusRing(Graphics g, RectangleF r, float radius)
        {
            if (!Focused || !ShowFocusCues) return;
            using (var p = Ui.Round(r, radius))
            using (var pen = new Pen(Pal.Text, 2f))
                g.DrawPath(pen, p);
        }
    }

    // Schaltfläche: Akzent (gefüllt) oder normal (mit Rahmen)
    class FluentButton : FluentControl
    {
        public bool Accent;

        public FluentButton() { AccessibleRole = AccessibleRole.PushButton; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            var r = new RectangleF(1, 1, Width - 2, Height - 2);
            Color fill, text, border;
            if (Accent)
            {
                fill = !Enabled ? Ui.Mix(Pal.Accent, Pal.Back, 0.55f)
                     : Pressed ? Ui.Mix(Pal.Accent, Color.Black, 0.15f)
                     : Hover ? Ui.Mix(Pal.Accent, Color.White, 0.12f) : Pal.Accent;
                text = Enabled ? Color.White : Ui.Mix(Color.White, Pal.Back, 0.3f);
                border = fill;
            }
            else
            {
                fill = Pressed ? Ui.Mix(Pal.Input, Pal.Text, 0.08f) : Hover && Enabled ? Ui.Mix(Pal.Input, Pal.Text, 0.04f) : Pal.Input;
                text = Enabled ? Pal.Text : Pal.SubText;
                border = Pal.Frame;
            }
            using (var p = Ui.Round(r, 6))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(border)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, Rectangle.Round(r), text, fill,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            FocusRing(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 7);
        }
    }

    // Ein/Aus-Schalter mit Beschriftung (statt Kontrollkästchen)
    class ToggleSwitch : FluentControl
    {
        bool on;
        public event EventHandler CheckedChanged;

        public ToggleSwitch() { AccessibleRole = AccessibleRole.CheckButton; }

        public bool Checked
        {
            get { return on; }
            set
            {
                if (on == value) return;
                on = value;
                AccessibleDescription = on ? "On" : "Off";
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e) { if (Enabled) Checked = !Checked; base.OnClick(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            const float tw = 40, th = 20;
            float ty = (Height - th) / 2f;
            var track = new RectangleF(1, ty, tw, th);
            Color fill = !Enabled ? Ui.Mix(on ? Pal.Accent : Pal.Input, Pal.Back, 0.5f) : on ? Pal.Accent : Pal.Input;
            using (var p = Ui.Round(track, th / 2))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (!on) using (var pen = new Pen(Enabled ? Pal.SubText : Pal.Frame)) g.DrawPath(pen, p);
            }
            float k = Hover && Enabled ? 14 : 12;
            float kx = on ? track.Right - 4 - k : track.X + 4, ky = ty + (th - k) / 2f;
            if (Hover && Enabled && !on) kx = track.X + 3;
            if (Hover && Enabled && on) kx = track.Right - 3 - k;
            Color knob = on ? Color.White : (Enabled ? Pal.SubText : Pal.Frame);
            using (var b = new SolidBrush(knob)) g.FillEllipse(b, kx, ky, k, k);
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)tw + 12, 0, Width - (int)tw - 12, Height),
                Enabled ? Pal.Text : Pal.SubText, Pal.Back, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            FocusRing(g, new RectangleF(0.5f, ty - 2.5f, tw + 1, th + 5), th / 2 + 2);
        }
    }

    // Auswahl aus wenigen Möglichkeiten nebeneinander (statt Klappliste)
    class Segmented : FluentControl
    {
        string[] items = new string[0];
        int index = -1;
        int hoverIndex = -1;
        public event EventHandler SelectedIndexChanged;

        public Segmented() { AccessibleRole = AccessibleRole.PageTabList; }

        public string[] Items
        {
            get { return items; }
            set { items = value ?? new string[0]; Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return index; }
            set
            {
                if (index == value) return;
                index = value;
                AccessibleDescription = index >= 0 && index < items.Length ? items[index] : "";
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        int At(int x) { return items.Length == 0 ? -1 : Math.Max(0, Math.Min(items.Length - 1, x * items.Length / Math.Max(1, Width))); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = At(e.X);
            if (h != hoverIndex) { hoverIndex = h; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e) { if (Enabled) SelectedIndex = At(e.X); base.OnMouseClick(e); }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left && index > 0) SelectedIndex = index - 1;
            else if (e.KeyCode == Keys.Right && index < items.Length - 1) SelectedIndex = index + 1;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            var r = new RectangleF(1, 1, Width - 2, Height - 2);
            using (var p = Ui.Round(r, 7))
            {
                using (var b = new SolidBrush(Ui.Mix(Pal.Input, Pal.Text, Pal.Dark ? 0.0f : 0.035f))) g.FillPath(b, p);
                using (var pen = new Pen(Pal.Frame)) g.DrawPath(pen, p);
            }
            float w = r.Width / Math.Max(1, items.Length);
            for (int i = 0; i < items.Length; i++)
            {
                var seg = new RectangleF(r.X + i * w + 3, r.Y + 3, w - 6, r.Height - 6);
                bool sel = i == index;
                if (sel || (i == hoverIndex && Enabled))
                    using (var p = Ui.Round(seg, 5))
                    using (var b = new SolidBrush(sel ? Pal.Accent : Ui.Mix(Pal.Input, Pal.Text, 0.07f)))
                        g.FillPath(b, p);
                Color fg = sel ? Color.White : Enabled ? Pal.Text : Pal.SubText;
                TextRenderer.DrawText(g, items[i], Font, Rectangle.Round(seg), fg, Color.Transparent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            FocusRing(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8);
        }
    }

    // Klappliste für viele Möglichkeiten (Sprache): Feld mit Pfeil, Auswahl in einem Menü
    class DropDown : FluentControl
    {
        string[] items = new string[0];
        int index = -1;
        public event EventHandler SelectedIndexChanged;
        public string[] ItemFamilies;   // Schrift je Eintrag im Menü (sonst die Schrift des Feldes)

        public DropDown() { AccessibleRole = AccessibleRole.ComboBox; }

        public string[] Items
        {
            get { return items; }
            set { items = value ?? new string[0]; Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return index; }
            set
            {
                if (index == value) return;
                index = value;
                AccessibleDescription = index >= 0 && index < items.Length ? items[index] : "";
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e) { if (Enabled) Open(); base.OnClick(e); }

        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.F4 || (e.KeyCode == Keys.Down && e.Alt))
            {
                Open();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up && index > 0) SelectedIndex = index - 1;
            else if (e.KeyCode == Keys.Down && index < items.Length - 1) SelectedIndex = index + 1;
            base.OnKeyDown(e);
        }

        void Open()
        {
            var menu = new ContextMenuStrip { Renderer = new MenuRenderer(Pal), ShowImageMargin = false,
                                              ShowCheckMargin = true, Font = Font };
            for (int i = 0; i < items.Length; i++)
            {
                int n = i;
                var item = new ToolStripMenuItem(items[i]) { Checked = i == index, ForeColor = Pal.Text, Padding = new Padding(0, 2, 0, 2) };
                if (ItemFamilies != null && i < ItemFamilies.Length && ItemFamilies[i] != null)
                    item.Font = new Font(ItemFamilies[i], Font.SizeInPoints);
                item.Click += delegate { SelectedIndex = n; };
                menu.Items.Add(item);
            }
            menu.Closed += delegate { BeginInvoke(new Action(menu.Dispose)); };
            // Windows 11: abgerundete Ecken wie die übrigen Menüs (Windows 10 ignoriert das)
            int corner = 3;
            NativeMethods.DwmSetWindowAttribute(menu.Handle, 33, ref corner, 4);
            menu.Show(this, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
            if (index >= 0 && index < menu.Items.Count) menu.Items[index].Select();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Begin(e);
            var r = new RectangleF(1, 1, Width - 2, Height - 2);
            Color fill = Pressed ? Ui.Mix(Pal.Input, Pal.Text, 0.08f) : Hover && Enabled ? Ui.Mix(Pal.Input, Pal.Text, 0.04f) : Pal.Input;
            using (var p = Ui.Round(r, 7))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(Pal.Frame)) g.DrawPath(pen, p);
            }
            string text = index >= 0 && index < items.Length ? items[index] : "";
            TextRenderer.DrawText(g, text, Font, new Rectangle(8, 0, Width - 30, Height), Enabled ? Pal.Text : Pal.SubText, fill,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            // Pfeil nach oben: das Menü öffnet sich über dem Feld
            float cx = Width - 15, cy = Height / 2f;
            using (var pen = new Pen(Enabled ? Pal.SubText : Pal.Frame, 1.5f))
                g.DrawLines(pen, new[] { new PointF(cx - 4, cy + 2), new PointF(cx, cy - 2), new PointF(cx + 4, cy + 2) });
            FocusRing(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8);
        }
    }

    // Auswahl-Menü passend zum hellen oder dunklen Design, Häkchen in der Akzentfarbe
    class MenuRenderer : ToolStripProfessionalRenderer
    {
        readonly Palette pal;
        public MenuRenderer(Palette p) : base(new MenuColors(p)) { pal = p; RoundedEdges = false; }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(pal.Accent, 2f))
                e.Graphics.DrawLines(pen, new[] { new PointF(cx - 4, cy), new PointF(cx - 1, cy + 3), new PointF(cx + 4, cy - 3) });
        }
    }

    class MenuColors : ProfessionalColorTable
    {
        readonly Palette pal;
        public MenuColors(Palette p) { pal = p; UseSystemColors = false; }
        Color Hot { get { return Ui.Mix(pal.Input, pal.Text, 0.08f); } }
        public override Color ToolStripDropDownBackground { get { return pal.Input; } }
        public override Color MenuBorder { get { return pal.Frame; } }
        public override Color MenuItemBorder { get { return Hot; } }
        public override Color MenuItemSelected { get { return Hot; } }
        public override Color MenuItemSelectedGradientBegin { get { return Hot; } }
        public override Color MenuItemSelectedGradientEnd { get { return Hot; } }
        public override Color ImageMarginGradientBegin { get { return pal.Input; } }
        public override Color ImageMarginGradientMiddle { get { return pal.Input; } }
        public override Color ImageMarginGradientEnd { get { return pal.Input; } }
        public override Color CheckBackground { get { return pal.Input; } }
        public override Color CheckSelectedBackground { get { return Hot; } }
        public override Color CheckPressedBackground { get { return Hot; } }
        public override Color ButtonSelectedBorder { get { return Hot; } }
    }

    // Eingabefeld mit abgerundetem Rahmen und Akzent-Linie unten bei Fokus (wie Windows 11)
    class InputBox : Panel
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None };
        Palette pal = Palette.Light;

        public InputBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.UserPaint, true);
            Padding = new Padding(11, 8, 11, 6);
            Controls.Add(Box);
            Box.Dock = DockStyle.Fill;
            Box.GotFocus += delegate { Invalidate(); };
            Box.LostFocus += delegate { Invalidate(); };
            Cursor = Cursors.IBeam;
            Click += delegate { Box.Focus(); };
        }

        public void SetPalette(Palette p)
        {
            pal = p;
            Box.BackColor = p.Input;
            Box.ForeColor = p.Text;
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(pal.Back);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            Color fill = Enabled ? pal.Input : Ui.Mix(pal.Input, pal.Back, 0.6f);
            Box.BackColor = fill;
            using (var p = Ui.Round(r, 5))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(pal.Frame)) g.DrawPath(pen, p);
            }
            bool focus = Box.Focused;
            using (var pen = new Pen(focus ? pal.Accent : pal.SubText, focus ? 2f : 1f))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                float y = Height - (focus ? 1.5f : 1f);
                g.DrawLine(pen, 4, y, Width - 5, y);
            }
        }
    }

    class MainForm : Form
    {
        Label lblHead, lblSsid, lblSec, lblPw, lblStatus, lblCopy;
        InputBox inSsid, inPw;
        TextBox txtSsid, txtPw;
        Segmented segSec, segTheme;
        DropDown ddLanguage;
        ToggleSwitch chkShow, chkHidden, chkCard;
        FluentButton btnSave, btnCopy, btnPrint;
        CardView view;
        Timer debounce;
        QrCode qr;
        GuestCard card;
        bool cardPassword = true;
        string themeMode = "system";
        Palette pal = Palette.Light;
        static readonly string[] ThemeCodes = { "system", "light", "dark" };
        bool loading;

        const string IniName = "QRiFi.ini";
        static readonly string ExeDir = Path.GetDirectoryName(Application.ExecutablePath);
        static readonly string ExeIni = Path.Combine(ExeDir, IniName);
        static readonly string SettingsPath = IsInstalled()
            ? Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QRiFi"), IniName)
            : ExeIni;

        // Installiert (unter Program Files) -> Einstellungen pro Benutzer in %APPDATA%, sonst portabel
        static bool IsInstalled()
        {
            var roots = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetEnvironmentVariable("ProgramW6432") ?? "",
            };
            foreach (string pf in roots)
                if (pf.Length > 0 && ExeDir.StartsWith(pf.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        public MainForm()
        {
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = Ui.Font(10f);
            ClientSize = new Size(960, 660);
            try
            {
                using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("QRiFi.ico"))
                    if (s != null) Icon = new Icon(s);
            }
            catch { }

            // Links die Eingaben, rechts die Gäste-Karte als Vorschau
            const int X = 28, W = 304;
            lblHead = new Label { Location = new Point(X - 2, 22), AutoSize = true, Font = Ui.Font(15f, FontStyle.Bold) };
            lblSsid = AddLabel(X, 74);
            inSsid = new InputBox { Location = new Point(X, 96), Size = new Size(W, 36) };
            lblSec = AddLabel(X, 146);
            segSec = new Segmented { Location = new Point(X, 168), Size = new Size(W, 36) };
            lblPw = AddLabel(X, 218);
            inPw = new InputBox { Location = new Point(X, 240), Size = new Size(W, 36) };
            txtSsid = inSsid.Box;
            txtPw = inPw.Box;
            txtSsid.MaxLength = txtPw.MaxLength = 200;
            txtPw.UseSystemPasswordChar = true;
            chkShow = new ToggleSwitch { Location = new Point(X, 288), Size = new Size(W, 30) };
            chkHidden = new ToggleSwitch { Location = new Point(X, 322), Size = new Size(W, 30) };
            chkCard = new ToggleSwitch { Location = new Point(X, 356), Size = new Size(W, 30), Checked = true };
            btnSave = new FluentButton { Accent = true, Location = new Point(X, 408), Size = new Size(W, 42), Enabled = false,
                                         Font = Ui.Font(10.5f, FontStyle.Bold) };
            btnCopy = new FluentButton { Location = new Point(X, 458), Size = new Size(148, 38), Enabled = false };
            btnPrint = new FluentButton { Location = new Point(X + W - 148, 458), Size = new Size(148, 38), Enabled = false };
            lblStatus = new Label { Location = new Point(X - 2, 508), Size = new Size(W + 4, 56), Font = Ui.Font(9f) };
            view = new CardView { Location = new Point(360, 0), Size = new Size(600, 660) };

            // Sprachen mit ihrem eigenen Namen (z. B. "Français", "日本語")
            ddLanguage = new DropDown { Location = new Point(X, 580), Size = new Size(108, 32), Font = Ui.Font(9f) };
            ddLanguage.Items = Strings.All.ConvertAll(l => l.Name).ToArray();
            ddLanguage.ItemFamilies = Strings.All.ConvertAll(l => Ui.FamilyFor(l) ?? Ui.BaseFamily).ToArray();
            segTheme = new Segmented { Location = new Point(X + W - 188, 580), Size = new Size(188, 32), Font = Ui.Font(9f) };
            var ver = typeof(MainForm).Assembly.GetName().Version;
            lblCopy = new Label
            {
                Text = string.Format("QRiFi {0}.{1}.{2}  ·  © 2026 René Leitner", ver.Major, ver.Minor, ver.Build),
                Location = new Point(X - 2, 624), Size = new Size(W + 4, 20), Font = Ui.Font(8.5f)
            };
            Controls.AddRange(new Control[] { lblHead, inSsid, segSec, inPw, chkShow, chkHidden, chkCard, btnSave, btnCopy, btnPrint,
                                              lblStatus, ddLanguage, segTheme, lblCopy, view });
            int tab = 0;
            foreach (Control c in new Control[] { inSsid, segSec, inPw, chkShow, chkHidden, chkCard, btnSave, btnCopy, btnPrint, ddLanguage, segTheme })
                c.TabIndex = tab++;

            ddLanguage.SelectedIndexChanged += delegate
            {
                if (loading || ddLanguage.SelectedIndex < 0) return;
                var l = Strings.All[ddLanguage.SelectedIndex];
                if (l == Strings.Current) return;
                Strings.Current = l;
                ApplyLanguage();
                SaveSettings();
            };
            segTheme.SelectedIndexChanged += delegate
            {
                if (loading || segTheme.SelectedIndex < 0) return;
                themeMode = ThemeCodes[segTheme.SelectedIndex];
                ApplyTheme();
                SaveSettings();
            };

            debounce = new Timer { Interval = 250 };
            debounce.Tick += delegate { UpdateQr(); };
            EventHandler restart = delegate { debounce.Stop(); debounce.Start(); };
            txtSsid.TextChanged += restart;
            txtPw.TextChanged += restart;
            segSec.SelectedIndexChanged += delegate { if (!loading) UpdateQr(); };
            chkHidden.CheckedChanged += delegate { UpdateQr(); };
            chkCard.CheckedChanged += delegate
            {
                if (loading) return;
                cardPassword = chkCard.Checked;
                SaveSettings();
                UpdateQr();
            };
            chkShow.CheckedChanged += delegate { txtPw.UseSystemPasswordChar = !chkShow.Checked; };
            btnSave.Click += delegate { SaveQr(); };
            btnCopy.Click += delegate { CopyQr(); };
            btnPrint.Click += delegate { PrintCard(); };

            UserPreferenceChangedEventHandler onPref = (s, e) =>
            {
                if (e.Category == UserPreferenceCategory.General && themeMode == "system")
                    BeginInvoke(new Action(ApplyTheme));
            };
            SystemEvents.UserPreferenceChanged += onPref;
            FormClosed += delegate { SystemEvents.UserPreferenceChanged -= onPref; debounce.Dispose(); };
            Shown += delegate { txtSsid.Focus(); };

            Strings.Current = Strings.Default();
            LoadSettings();
            loading = true;
            ddLanguage.SelectedIndex = Strings.All.IndexOf(Strings.Current);
            chkCard.Checked = cardPassword;
            loading = false;
            ApplyLanguage();
            ApplyTheme();
        }

        Label AddLabel(int x, int y)
        {
            var l = new Label { Location = new Point(x - 2, y), AutoSize = true, Font = Ui.Font(9f, FontStyle.Bold) };
            Controls.Add(l);
            return l;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetDarkTitleBar(pal.Dark);
        }

        static string T(string key) { return Strings.T(key); }

        void ApplyLanguage()
        {
            bool wasLoading = loading;
            loading = true;
            string family = Ui.Family;
            Ui.SetLanguage(Strings.Current);
            if (Ui.Family != family) ApplyFonts();
            ddLanguage.AccessibleName = T("Language");
            Text = T("Title");
            lblHead.Text = T("Heading");
            lblSsid.Text = T("Ssid");
            lblSec.Text = T("Security");
            lblPw.Text = T("Password");
            chkShow.Text = T("Show");
            chkHidden.Text = T("Hidden");
            chkCard.Text = T("CardPw");
            btnSave.Text = T("Save");
            btnCopy.Text = T("Copy");
            btnPrint.Text = T("Print");
            int sec = Math.Max(0, segSec.SelectedIndex);
            segSec.Items = new[] { T("SegWpa"), T("SegOpen") };
            segSec.SelectedIndex = sec;
            string[] names;
            if (!Strings.ThemeNames.TryGetValue(Strings.Current.Code, out names)) names = Strings.ThemeNames["en"];
            segTheme.Items = names;
            segTheme.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeCodes, themeMode));
            loading = wasLoading;
            UpdateQr();
        }

        // Schrift aller Bedienelemente auf die der Sprache umstellen (Größe und Stil bleiben)
        void ApplyFonts()
        {
            SuspendLayout();
            foreach (Control c in Controls) c.Font = Ui.Font(c.Font.SizeInPoints, c.Font.Style);
            ResumeLayout(true);
        }

        // --- Design -------------------------------------------------------------------
        static bool SystemUsesDarkTheme()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }
        }

        void SetDarkTitleBar(bool dark)
        {
            if (!IsHandleCreated) return;
            int v = dark ? 1 : 0;
            if (NativeMethods.DwmSetWindowAttribute(Handle, 20, ref v, 4) != 0)
                NativeMethods.DwmSetWindowAttribute(Handle, 19, ref v, 4);
        }

        void ApplyTheme()
        {
            bool dark = themeMode == "dark" || (themeMode == "system" && SystemUsesDarkTheme());
            pal = dark ? Palette.DarkTheme : Palette.Light;
            SuspendLayout();
            BackColor = pal.Back;
            ForeColor = pal.Text;
            foreach (Control c in Controls)
            {
                var f = c as FluentControl;
                if (f != null) f.SetPalette(pal);
                var i = c as InputBox;
                if (i != null) i.SetPalette(pal);
                if (c is Label) { c.BackColor = pal.Back; c.ForeColor = pal.SubText; }
            }
            lblHead.ForeColor = pal.Text;
            view.Stage = pal.Stage;
            view.Edge = pal.Frame;
            ResumeLayout(true);
            SetDarkTitleBar(dark);
            UpdateQr();
            Invalidate(true);
        }

        // --- QR-Code ------------------------------------------------------------------
        void UpdateQr()
        {
            debounce.Stop();
            bool open = segSec.SelectedIndex == 1;
            inPw.Enabled = !open;
            chkShow.Enabled = !open;
            chkCard.Enabled = !open;
            qr = null;
            if (txtSsid.Text.Length == 0) SetStatus(T("NeedSsid"), pal.SubText);
            else if (!open && txtPw.Text.Length == 0) SetStatus(T("NeedPw"), pal.SubText);
            else
            {
                try
                {
                    qr = new QrCode(Encoding.UTF8.GetBytes(Wifi.Payload(txtSsid.Text, open, txtPw.Text, chkHidden.Checked)));
                    if (Encoding.UTF8.GetByteCount(txtSsid.Text) > 32) SetStatus(T("LongSsid"), pal.Warn);
                    else if (!open && Encoding.UTF8.GetByteCount(txtPw.Text) < 8) SetStatus(T("ShortPw"), pal.Warn);
                    else if (!open && Encoding.UTF8.GetByteCount(txtPw.Text) > 63) SetStatus(T("LongPw"), pal.Warn);
                    else SetStatus(T("Ready"), pal.Ok);
                }
                catch (Exception ex) { SetStatus(T("Error") + ex.Message, pal.Error); }
            }
            btnSave.Enabled = btnCopy.Enabled = btnPrint.Enabled = qr != null;
            bool empty = txtSsid.Text.Length == 0;
            card = new GuestCard(qr, empty ? T("CardTitle") : txtSsid.Text, empty, T("CardHint"), T("Password"),
                !open && cardPassword && txtPw.Text.Length > 0 ? txtPw.Text : null);
            view.Card = card;
            view.Invalidate();
        }

        void SetStatus(string text, Color color)
        {
            lblStatus.ForeColor = color;
            lblStatus.Text = text;
        }

        static string SafeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            s = s.Trim().TrimEnd('.');
            return s.Length == 0 ? "WLAN" : s;
        }

        // Noch nicht übernommene Eingaben (Entprellung, 250 ms) sofort übernehmen – sonst würden
        // Speichern/Kopieren/Drucken einen QR-Code mit dem vorherigen Namen/Passwort ausgeben.
        // (Die macOS-App aktualisiert bei jeder Eingabe sofort.)
        void FlushPendingInput()
        {
            if (debounce.Enabled) UpdateQr();
        }

        void SaveQr()
        {
            FlushPendingInput();
            if (qr == null) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = T("SaveTitle");
                dlg.Filter = T("SaveFilter");
                dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                dlg.FileName = "WLAN-" + SafeFileName(txtSsid.Text) + ".png";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                // Format kommt aus dem gewählten Filter; die Endung wird passend erzwungen
                bool svg = dlg.FilterIndex == 2 || dlg.FilterIndex == 4;
                bool qrOnly = dlg.FilterIndex >= 3;
                string file = Path.ChangeExtension(dlg.FileName, svg ? ".svg" : ".png");
                // Der Dialog hat nur für dlg.FileName nach dem Überschreiben gefragt – bei geänderter Endung erneut fragen
                if (!string.Equals(file, dlg.FileName, StringComparison.OrdinalIgnoreCase) && File.Exists(file) &&
                    MessageBox.Show(this, string.Format(T("Overwrite"), Path.GetFileName(file)), T("SaveTitle"),
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                try
                {
                    if (svg)
                        File.WriteAllText(file, qrOnly ? qr.ToSvg(4) : card.ToSvg(), new UTF8Encoding(false));
                    else
                        using (var bmp = qrOnly ? qr.ToBitmap(20, 4) : card.ToBitmap(2f)) bmp.Save(file, ImageFormat.Png);
                    SetStatus(T("Saved") + file, pal.Ok);
                }
                catch (Exception ex) { SetStatus(T("SaveFailed") + ex.Message, pal.Error); }
            }
        }

        void CopyQr()
        {
            FlushPendingInput();
            if (qr == null) return;
            try
            {
                using (var bmp = card.ToBitmap(1f))
                {
                    // Die Karte enthält das WLAN-Passwort: nicht in den Zwischenablage-Verlauf (Win+V) und
                    // nicht in die Cloud-Zwischenablage. Einfügen (Strg+V) funktioniert wie gewohnt.
                    var data = new DataObject();
                    data.SetImage(bmp);
                    foreach (string f in new[] { "ExcludeClipboardContentFromMonitorProcessing",
                                                 "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
                        data.SetData(f, false, new MemoryStream(new byte[4]));   // DWORD 0
                    Clipboard.SetDataObject(data, true);
                }
                SetStatus(T("Copied"), pal.Ok);
            }
            catch (Exception ex) { SetStatus(T("CopyFailed") + ex.Message, pal.Error); }
        }

        // Druckt die Karte 12 cm breit, oben mittig auf der Seite
        void PrintCard()
        {
            FlushPendingInput();
            if (qr == null) return;
            var c = card;
            try
            {
                using (var doc = new PrintDocument())
                using (var dlg = new PrintDialog { Document = doc, UseEXDialog = true })
                {
                    doc.DocumentName = "QRiFi – " + txtSsid.Text;
                    doc.PrintPage += (s, e) =>
                    {
                        var g = e.Graphics;
                        g.PageUnit = GraphicsUnit.Pixel;
                        float dpi = g.DpiX;
                        float scale = 120f / 25.4f * dpi / GuestCard.W;
                        var mb = e.MarginBounds;   // 1/100 Zoll
                        float pageW = e.PageBounds.Width / 100f * dpi;
                        float top = mb.Top / 100f * dpi - e.PageSettings.HardMarginY / 100f * dpi;
                        float left = (pageW - GuestCard.W * scale) / 2 - e.PageSettings.HardMarginX / 100f * dpi;
                        c.Draw(g, left, Math.Max(0, top), scale);
                        e.HasMorePages = false;
                    };
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    doc.Print();
                }
            }
            catch (Exception ex) { SetStatus(T("PrintFailed") + ex.Message, pal.Error); }
        }

        // --- Einstellungen: Sprache, Design, Passwort auf der Karte (WLAN-Daten werden nie gespeichert) ---
        void LoadSettings()
        {
            try
            {
                string path = File.Exists(SettingsPath) ? SettingsPath : ExeIni;
                if (!File.Exists(path)) return;
                foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i < 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    if (k == "Language") { var l = Strings.Find(v); if (l != null) Strings.Current = l; }
                    else if (k == "Theme" && Array.IndexOf(ThemeCodes, v) >= 0) themeMode = v;
                    else if (k == "CardPassword") cardPassword = v != "0";
                }
            }
            catch { }
        }

        void SaveSettings()
        {
            if (loading) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                File.WriteAllLines(SettingsPath, new[] { "Language=" + Strings.Current.Code, "Theme=" + themeMode, "CardPassword=" + (cardPassword ? "1" : "0") }, Encoding.UTF8);
            }
            catch { } // z. B. schreibgeschützter USB-Stick
        }
    }
}
