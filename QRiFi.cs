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
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.0.0")]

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
            Console.WriteLine((ok == cases && cases > 0 ? "OK " : "FAILED ") + ok + "/" + cases);
            return ok == cases && cases > 0 ? 0 : 1;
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
        public static readonly List<Language> All = new List<Language>
        {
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
            }),
        };

        public static readonly Dictionary<string, string[]> ThemeNames = new Dictionary<string, string[]>
        {
            {"en", new[] {"System", "Light", "Dark"}},
            {"de", new[] {"System", "Hell", "Dunkel"}},
        };

        public static Language Current = All[0];

        public static string T(string key)
        {
            string s;
            if (Current.Text.TryGetValue(key, out s)) return s;
            if (All[0].Text.TryGetValue(key, out s)) return s;
            return key;
        }

        public static Language Find(string code)
        {
            foreach (var l in All) if (string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)) return l;
            return null;
        }

        public static Language Default()
        {
            return Find(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) ?? All[0];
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
        const string Sans = "Segoe UI", Mono = "Consolas";
        const string SvgSans = "'Segoe UI', -apple-system, 'Helvetica Neue', Arial, sans-serif";
        const string SvgMono = "Consolas, Menlo, 'DejaVu Sans Mono', monospace";
        static readonly Color Ink = Color.FromArgb(29, 29, 31), Sub = Color.FromArgb(110, 110, 115),
                              Border = Color.FromArgb(210, 210, 215), Dash = Color.FromArgb(199, 199, 204),
                              Empty = Color.FromArgb(242, 242, 247);

        public readonly QrCode Qr;
        public readonly bool Placeholder;
        readonly string title, hint, label;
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
            using (var bmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                titleSize = Fit(g, ssid, Sans, FontStyle.Bold, TitleMax, TitleMin, out title);
                hintSize = Fit(g, hint, Sans, FontStyle.Regular, HintMax, HintMin, out hint);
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
                text = string.Concat(el, 0, n) + "…";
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
            DrawText(g, title, Sans, FontStyle.Bold, titleSize, Placeholder ? Sub : Ink, ox, oy, TitleY, TitleH, s);
            DrawText(g, hint, Sans, FontStyle.Regular, hintSize, Sub, ox, oy, HintY, HintH, s);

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
            DrawText(g, label, Sans, FontStyle.Regular, LabelSize, Sub, ox, oy, LabelY, LabelH, s);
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
            sb.Append(SvgText(title, SvgSans, 700, titleSize, Ink, TitleY, TitleH));
            sb.Append(SvgText(hint, SvgSans, 400, hintSize, Sub, HintY, HintH));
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
                sb.Append(SvgText(label, SvgSans, 400, LabelSize, Sub, LabelY, LabelH));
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
        static string family;

        // Windows 11 bringt "Segoe UI Variable" mit, Windows 10 nur "Segoe UI"
        public static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            if (family == null)
                using (var f = new Font("Segoe UI Variable Text", 10f))
                    family = f.Name == "Segoe UI Variable Text" ? f.Name : "Segoe UI";
            return new Font(family, size, style);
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
        Segmented segSec, segLanguage, segTheme;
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

            segLanguage = new Segmented { Location = new Point(X, 580), Size = new Size(124, 32), Font = Ui.Font(9f) };
            segLanguage.Items = Strings.All.ConvertAll(l => l.Code.ToUpperInvariant()).ToArray();
            segTheme = new Segmented { Location = new Point(X + W - 172, 580), Size = new Size(172, 32), Font = Ui.Font(9f) };
            var ver = typeof(MainForm).Assembly.GetName().Version;
            lblCopy = new Label
            {
                Text = string.Format("QRiFi {0}.{1}.{2}  ·  © 2026 René Leitner", ver.Major, ver.Minor, ver.Build),
                Location = new Point(X - 2, 624), Size = new Size(W + 4, 20), Font = Ui.Font(8.5f)
            };
            Controls.AddRange(new Control[] { lblHead, inSsid, segSec, inPw, chkShow, chkHidden, chkCard, btnSave, btnCopy, btnPrint,
                                              lblStatus, segLanguage, segTheme, lblCopy, view });
            int tab = 0;
            foreach (Control c in new Control[] { inSsid, segSec, inPw, chkShow, chkHidden, chkCard, btnSave, btnCopy, btnPrint, segLanguage, segTheme })
                c.TabIndex = tab++;

            segLanguage.SelectedIndexChanged += delegate
            {
                if (loading || segLanguage.SelectedIndex < 0) return;
                var l = Strings.All[segLanguage.SelectedIndex];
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
            segLanguage.SelectedIndex = Strings.All.IndexOf(Strings.Current);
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

        void SaveQr()
        {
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
            if (qr == null) return;
            try
            {
                using (var bmp = card.ToBitmap(1f)) Clipboard.SetImage(bmp);
                SetStatus(T("Copied"), pal.Ok);
            }
            catch (Exception ex) { SetStatus(T("CopyFailed") + ex.Message, pal.Error); }
        }

        // Druckt die Karte 12 cm breit, oben mittig auf der Seite
        void PrintCard()
        {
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
