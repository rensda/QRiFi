// QRiFi – WLAN-QR-Code-Generator (WinForms, .NET Framework 4.x)
// Copyright © 2026 René Leitner
// Kompilieren: siehe build.ps1
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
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
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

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
                {"Ssid", "Network name (SSID)"},
                {"Security", "Security"},
                {"Wpa", "WPA / WPA2 / WPA3 (default)"},
                {"Open", "None (open network)"},
                {"Password", "Password"},
                {"Show", "Show password"},
                {"Hidden", "Hidden network"},
                {"Save", "Save …"},
                {"Copy", "Copy to clipboard"},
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
                {"SaveTitle", "Save QR code"},
                {"SaveFilter", "PNG image (*.png)|*.png|SVG graphic (*.svg)|*.svg"},
                {"Overwrite", "{0} already exists.\nDo you want to replace it?"},
                {"Error", "Error: "},
            }),
            new Language("de", "Deutsch", new Dictionary<string, string>
            {
                {"Title", "QRiFi – WLAN-QR-Code"},
                {"Ssid", "WLAN-Name (SSID)"},
                {"Security", "Verschlüsselung"},
                {"Wpa", "WPA / WPA2 / WPA3 (Standard)"},
                {"Open", "Keine (offenes WLAN)"},
                {"Password", "Passwort"},
                {"Show", "Passwort anzeigen"},
                {"Hidden", "Verstecktes WLAN"},
                {"Save", "Speichern …"},
                {"Copy", "In die Zwischenablage kopieren"},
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
                {"SaveTitle", "QR-Code speichern"},
                {"SaveFilter", "PNG-Bild (*.png)|*.png|SVG-Grafik (*.svg)|*.svg"},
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
        public Color Back, Input, Text, SubText, Button, ButtonBorder, Accent, Ok, Warn, Error, Dim, Frame;

        public static readonly Palette Light = new Palette
        {
            Dark = false,
            Back = SystemColors.Control, Input = Color.White, Text = SystemColors.ControlText, SubText = Color.Gray,
            Button = SystemColors.Control, ButtonBorder = Color.FromArgb(173, 173, 173),
            Accent = Color.FromArgb(79, 70, 229), Ok = Color.SeaGreen, Warn = Color.DarkOrange, Error = Color.Firebrick,
            Dim = Color.DimGray, Frame = Color.FromArgb(200, 200, 200),
        };

        public static readonly Palette DarkTheme = new Palette
        {
            Dark = true,
            Back = Color.FromArgb(32, 32, 36), Input = Color.FromArgb(45, 45, 50), Text = Color.FromArgb(235, 235, 240),
            SubText = Color.FromArgb(150, 150, 160), Button = Color.FromArgb(52, 52, 58), ButtonBorder = Color.FromArgb(85, 85, 95),
            Accent = Color.FromArgb(99, 90, 245), Ok = Color.FromArgb(105, 219, 124), Warn = Color.FromArgb(255, 169, 77),
            Error = Color.FromArgb(255, 107, 107), Dim = Color.FromArgb(170, 170, 180), Frame = Color.FromArgb(70, 70, 78),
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

    // Vorschau: QR-Code immer schwarz auf weiß mit Ruhezone – auch im dunklen Design
    class QrView : Control
    {
        public QrCode Qr;
        public Color FrameColor = Color.Silver;

        public QrView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.White);
            using (var pen = new Pen(FrameColor)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            if (Qr == null) return;
            int n = Qr.Size + 8;
            int scale = Math.Max(1, (Math.Min(Width, Height) - 8) / n);
            int ox = (Width - Qr.Size * scale) / 2, oy = (Height - Qr.Size * scale) / 2;
            for (int y = 0; y < Qr.Size; y++)
                for (int x = 0; x < Qr.Size; x++)
                    if (Qr.Get(x, y)) g.FillRectangle(Brushes.Black, ox + x * scale, oy + y * scale, scale, scale);
        }
    }

    class MainForm : Form
    {
        Label lblSsid, lblSec, lblPw, lblStatus, lblCopy;
        TextBox txtSsid, txtPw;
        ComboBox cmbSec, cmbLanguage, cmbTheme;
        CheckBox chkShow, chkHidden;
        Button btnSave, btnCopy;
        QrView view;
        Timer debounce;
        QrCode qr;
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
            Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(760, 480);
            try
            {
                using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("QRiFi.ico"))
                    if (s != null) Icon = new Icon(s);
            }
            catch { }

            const int W = 300;
            lblSsid = AddLabel(16);
            txtSsid = new TextBox { Location = new Point(16, 38), Width = W, MaxLength = 200 };
            lblSec = AddLabel(76);
            cmbSec = new ComboBox { Location = new Point(16, 98), Width = W, DropDownStyle = ComboBoxStyle.DropDownList };
            lblPw = AddLabel(136);
            txtPw = new TextBox { Location = new Point(16, 158), Width = W, UseSystemPasswordChar = true, MaxLength = 200 };
            chkShow = new CheckBox { Location = new Point(16, 188), AutoSize = true };
            chkHidden = new CheckBox { Location = new Point(16, 214), AutoSize = true };
            btnSave = new Button
            {
                Location = new Point(16, 256), Size = new Size(W, 38), Enabled = false, FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            btnSave.FlatAppearance.BorderSize = 0;
            btnCopy = new Button { Location = new Point(16, 302), Size = new Size(W, 36), Enabled = false };
            lblStatus = new Label { Location = new Point(16, 350), Size = new Size(W, 80) };
            view = new QrView { Location = new Point(336, 16), Size = new Size(408, 414) };
            Controls.AddRange(new Control[] { txtSsid, cmbSec, txtPw, chkShow, chkHidden, btnSave, btnCopy, lblStatus, view });

            cmbLanguage = new ComboBox { Location = new Point(16, 444), Width = 110, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var l in Strings.All) cmbLanguage.Items.Add(l);
            cmbLanguage.SelectedIndexChanged += delegate
            {
                var l = cmbLanguage.SelectedItem as Language;
                if (loading || l == null || l == Strings.Current) return;
                Strings.Current = l;
                ApplyLanguage();
                SaveSettings();
            };
            cmbTheme = new ComboBox { Location = new Point(132, 444), Width = 100, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbTheme.SelectedIndexChanged += delegate
            {
                if (loading || cmbTheme.SelectedIndex < 0) return;
                themeMode = ThemeCodes[cmbTheme.SelectedIndex];
                ApplyTheme();
                SaveSettings();
            };
            var ver = typeof(MainForm).Assembly.GetName().Version;
            lblCopy = new Label
            {
                Text = string.Format("QRiFi {0}.{1}.{2}  ·  © 2026 René Leitner", ver.Major, ver.Minor, ver.Build),
                Location = new Point(440, 444), Size = new Size(304, 24), TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 8f)
            };
            Controls.AddRange(new Control[] { cmbLanguage, cmbTheme, lblCopy });

            debounce = new Timer { Interval = 250 };
            debounce.Tick += delegate { UpdateQr(); };
            EventHandler restart = delegate { debounce.Stop(); debounce.Start(); };
            txtSsid.TextChanged += restart;
            txtPw.TextChanged += restart;
            cmbSec.SelectedIndexChanged += delegate { if (!loading) UpdateQr(); };
            chkHidden.CheckedChanged += delegate { UpdateQr(); };
            chkShow.CheckedChanged += delegate { txtPw.UseSystemPasswordChar = !chkShow.Checked; };
            btnSave.Click += delegate { SaveQr(); };
            btnCopy.Click += delegate { CopyQr(); };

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
            cmbLanguage.SelectedItem = Strings.Current;
            loading = false;
            ApplyLanguage();
            ApplyTheme();
        }

        Label AddLabel(int y)
        {
            var l = new Label { Location = new Point(14, y), AutoSize = true };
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
            lblSsid.Text = T("Ssid");
            lblSec.Text = T("Security");
            lblPw.Text = T("Password");
            chkShow.Text = T("Show");
            chkHidden.Text = T("Hidden");
            btnSave.Text = T("Save");
            btnCopy.Text = T("Copy");
            int sec = Math.Max(0, cmbSec.SelectedIndex);
            cmbSec.Items.Clear();
            cmbSec.Items.Add(T("Wpa"));
            cmbSec.Items.Add(T("Open"));
            cmbSec.SelectedIndex = sec;
            cmbTheme.Items.Clear();
            string[] names;
            if (!Strings.ThemeNames.TryGetValue(Strings.Current.Code, out names)) names = Strings.ThemeNames["en"];
            cmbTheme.Items.AddRange(names);
            cmbTheme.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeCodes, themeMode));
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
                if (c is TextBox)
                {
                    c.BackColor = pal.Input;
                    c.ForeColor = pal.Text;
                    ((TextBox)c).BorderStyle = dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                }
                else if (c is ComboBox)
                {
                    NativeMethods.SetWindowTheme(c.Handle, dark ? "DarkMode_CFD" : null, null);
                    c.BackColor = dark ? pal.Input : SystemColors.Window;
                    c.ForeColor = pal.Text;
                }
                else if (c is CheckBox)
                {
                    c.BackColor = pal.Back;
                    c.ForeColor = pal.Text;
                    NativeMethods.SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : null, null);
                }
                else if (c == btnCopy)
                {
                    if (dark)
                    {
                        btnCopy.FlatStyle = FlatStyle.Flat;
                        btnCopy.BackColor = pal.Button;
                        btnCopy.ForeColor = pal.Text;
                        btnCopy.FlatAppearance.BorderColor = pal.ButtonBorder;
                        btnCopy.FlatAppearance.BorderSize = 1;
                    }
                    else
                    {
                        btnCopy.FlatStyle = FlatStyle.Standard;
                        btnCopy.BackColor = SystemColors.Control;
                        btnCopy.ForeColor = SystemColors.ControlText;
                        btnCopy.UseVisualStyleBackColor = true;
                    }
                }
            }
            btnSave.BackColor = pal.Accent;
            btnSave.ForeColor = Color.White;
            lblCopy.ForeColor = pal.SubText;
            view.FrameColor = pal.Frame;
            ResumeLayout(true);
            SetDarkTitleBar(dark);
            UpdateQr();
            Invalidate(true);
        }

        // --- QR-Code ------------------------------------------------------------------
        void UpdateQr()
        {
            debounce.Stop();
            bool open = cmbSec.SelectedIndex == 1;
            txtPw.Enabled = !open;
            chkShow.Enabled = !open;
            qr = null;
            if (txtSsid.Text.Length == 0) SetStatus(T("NeedSsid"), pal.Dim);
            else if (!open && txtPw.Text.Length == 0) SetStatus(T("NeedPw"), pal.Dim);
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
            btnSave.Enabled = btnCopy.Enabled = qr != null;
            view.Qr = qr;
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
                bool svg = dlg.FilterIndex == 2;
                string file = Path.ChangeExtension(dlg.FileName, svg ? ".svg" : ".png");
                // Der Dialog hat nur für dlg.FileName nach dem Überschreiben gefragt – bei geänderter Endung erneut fragen
                if (!string.Equals(file, dlg.FileName, StringComparison.OrdinalIgnoreCase) && File.Exists(file) &&
                    MessageBox.Show(this, string.Format(T("Overwrite"), Path.GetFileName(file)), T("SaveTitle"),
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                try
                {
                    if (svg)
                        File.WriteAllText(file, qr.ToSvg(4), new UTF8Encoding(false));
                    else
                        using (var bmp = qr.ToBitmap(20, 4)) bmp.Save(file, ImageFormat.Png);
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
                using (var bmp = qr.ToBitmap(10, 4)) Clipboard.SetImage(bmp);
                SetStatus(T("Copied"), pal.Ok);
            }
            catch (Exception ex) { SetStatus(T("CopyFailed") + ex.Message, pal.Error); }
        }

        // --- Einstellungen: nur Sprache und Design (WLAN-Daten werden nie gespeichert) ---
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
                File.WriteAllLines(SettingsPath, new[] { "Language=" + Strings.Current.Code, "Theme=" + themeMode }, Encoding.UTF8);
            }
            catch { } // z. B. schreibgeschützter USB-Stick
        }
    }
}
