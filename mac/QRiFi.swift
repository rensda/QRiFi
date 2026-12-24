// QRiFi – WiFi QR code generator for macOS (SwiftUI, macOS 13+, Apple Silicon)
// Copyright © 2026 René Leitner
// SPDX-License-Identifier: Apache-2.0 OR MIT
// Build: ./build-mac.sh

import SwiftUI
import AppKit
import UniformTypeIdentifiers

// MARK: - QR code (byte mode, error correction level M, versions 1-40)

struct QrCode {
    private static let eccPerBlock = [-1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28,
        26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28]
    private static let numBlocks = [-1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17,
        17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49]

    let version: Int
    let size: Int
    private(set) var mask = 0
    private var modules: [Bool]
    private var isFunc: [Bool]

    func get(_ x: Int, _ y: Int) -> Bool { modules[y * size + x] }

    /// nil if the data does not fit into a QR code
    init?(data: [UInt8]) {
        var ver = 0
        for v in 1...40 where 4 + QrCode.ccBits(v) + data.count * 8 <= QrCode.dataCodewords(v) * 8 {
            ver = v
            break
        }
        if ver == 0 { return nil }
        version = ver
        size = ver * 4 + 17
        modules = Array(repeating: false, count: size * size)
        isFunc = Array(repeating: false, count: size * size)

        var bits: [Int] = []
        func append(_ val: Int, _ n: Int) {
            var i = n - 1
            while i >= 0 { bits.append((val >> i) & 1); i -= 1 }
        }
        append(4, 4)
        append(data.count, QrCode.ccBits(ver))
        for b in data { append(Int(b), 8) }
        let cap = QrCode.dataCodewords(ver) * 8
        append(0, min(4, cap - bits.count))
        append(0, (8 - bits.count % 8) % 8)
        var pad = 0xEC
        while bits.count < cap { append(pad, 8); pad ^= 0xEC ^ 0x11 }
        var codewords = Array(repeating: 0, count: bits.count / 8)
        for i in 0..<bits.count { codewords[i >> 3] |= bits[i] << (7 - (i & 7)) }

        drawFunctionPatterns()
        drawCodewords(addEccAndInterleave(codewords))

        var best = Int.max, msk = 0
        for m in 0..<8 {
            applyMask(m)
            drawFormatBits(m)
            let p = penalty()
            if p < best { best = p; msk = m }
            applyMask(m)   // XOR undoes the mask
        }
        mask = msk
        applyMask(msk)
        drawFormatBits(msk)
    }

    private static func ccBits(_ v: Int) -> Int { v < 10 ? 8 : 16 }

    private static func rawModules(_ ver: Int) -> Int {
        var r = (16 * ver + 128) * ver + 64
        if ver >= 2 {
            let n = ver / 7 + 2
            r -= (25 * n - 10) * n - 55
            if ver >= 7 { r -= 36 }
        }
        return r
    }

    private static func dataCodewords(_ ver: Int) -> Int {
        rawModules(ver) / 8 - eccPerBlock[ver] * numBlocks[ver]
    }

    private static func bit(_ x: Int, _ i: Int) -> Bool { ((x >> i) & 1) != 0 }

    private static func gfMul(_ x: Int, _ y: Int) -> Int {
        var z = 0
        var i = 7
        while i >= 0 {
            z = (z << 1) ^ ((z >> 7) * 0x11D)
            z ^= ((y >> i) & 1) * x
            i -= 1
        }
        return z
    }

    private static func rsDivisor(_ degree: Int) -> [Int] {
        var result = Array(repeating: 0, count: degree)
        result[degree - 1] = 1
        var root = 1
        for _ in 0..<degree {
            for j in 0..<degree {
                result[j] = gfMul(result[j], root)
                if j + 1 < degree { result[j] ^= result[j + 1] }
            }
            root = gfMul(root, 2)
        }
        return result
    }

    private static func rsRemainder(_ data: [Int], _ divisor: [Int]) -> [Int] {
        let n = divisor.count
        var result = Array(repeating: 0, count: n)
        for b in data {
            let factor = b ^ result[0]
            result.removeFirst()
            result.append(0)
            for i in 0..<n { result[i] ^= gfMul(divisor[i], factor) }
        }
        return result
    }

    private mutating func setFunc(_ x: Int, _ y: Int, _ dark: Bool) {
        let i = y * size + x
        modules[i] = dark
        isFunc[i] = true
    }

    private mutating func drawFunctionPatterns() {
        let s = size
        for i in 0..<s {
            setFunc(6, i, i % 2 == 0)
            setFunc(i, 6, i % 2 == 0)
        }
        for c in [(3, 3), (s - 4, 3), (3, s - 4)] {
            for dy in -4...4 {
                for dx in -4...4 {
                    let x = c.0 + dx, y = c.1 + dy
                    if x >= 0 && x < s && y >= 0 && y < s {
                        let d = max(abs(dx), abs(dy))
                        setFunc(x, y, d != 2 && d != 4)
                    }
                }
            }
        }
        let pos = alignmentPositions()
        let np = pos.count
        for i in 0..<np {
            for j in 0..<np {
                if (i == 0 && j == 0) || (i == 0 && j == np - 1) || (i == np - 1 && j == 0) { continue }
                for dy in -2...2 {
                    for dx in -2...2 {
                        setFunc(pos[i] + dx, pos[j] + dy, max(abs(dx), abs(dy)) != 1)
                    }
                }
            }
        }
        drawFormatBits(0)
        drawVersion()
    }

    private func alignmentPositions() -> [Int] {
        if version == 1 { return [] }
        let n = version / 7 + 2
        let step = (version * 8 + n * 3 + 5) / (n * 4 - 4) * 2
        var result = Array(repeating: 0, count: n)
        result[0] = 6
        for i in 1..<n { result[n - i] = size - 7 - (i - 1) * step }
        return result
    }

    private mutating func drawFormatBits(_ msk: Int) {
        let data = (0 << 3) | msk   // 0 = error correction level M
        var rem = data
        for _ in 0..<10 { rem = (rem << 1) ^ ((rem >> 9) * 0x537) }
        let bits = ((data << 10) | rem) ^ 0x5412
        let s = size
        for i in 0..<6 { setFunc(8, i, QrCode.bit(bits, i)) }
        setFunc(8, 7, QrCode.bit(bits, 6))
        setFunc(8, 8, QrCode.bit(bits, 7))
        setFunc(7, 8, QrCode.bit(bits, 8))
        for i in 9..<15 { setFunc(14 - i, 8, QrCode.bit(bits, i)) }
        for i in 0..<8 { setFunc(s - 1 - i, 8, QrCode.bit(bits, i)) }
        for i in 8..<15 { setFunc(8, s - 15 + i, QrCode.bit(bits, i)) }
        setFunc(8, s - 8, true)
    }

    private mutating func drawVersion() {
        if version < 7 { return }
        var rem = version
        for _ in 0..<12 { rem = (rem << 1) ^ ((rem >> 11) * 0x1F25) }
        let bits = (version << 12) | rem
        for i in 0..<18 {
            let a = size - 11 + i % 3, b = i / 3
            setFunc(a, b, QrCode.bit(bits, i))
            setFunc(b, a, QrCode.bit(bits, i))
        }
    }

    private func addEccAndInterleave(_ data: [Int]) -> [Int] {
        let nBlocks = QrCode.numBlocks[version], eccLen = QrCode.eccPerBlock[version]
        let raw = QrCode.rawModules(version) / 8
        let numShort = nBlocks - raw % nBlocks
        let shortLen = raw / nBlocks
        let divisor = QrCode.rsDivisor(eccLen)
        var blocks: [[Int]] = []
        var k = 0
        for i in 0..<nBlocks {
            let len = shortLen - eccLen + (i < numShort ? 0 : 1)
            let dat = Array(data[k..<(k + len)])
            k += len
            var blk = dat
            if i < numShort { blk.append(0) }
            blk += QrCode.rsRemainder(dat, divisor)
            blocks.append(blk)
        }
        var result: [Int] = []
        for i in 0..<blocks[0].count {
            for j in 0..<blocks.count where i != shortLen - eccLen || j >= numShort {
                result.append(blocks[j][i])
            }
        }
        return result
    }

    private mutating func drawCodewords(_ data: [Int]) {
        let s = size, total = data.count * 8
        var i = 0
        var right = s - 1
        while right >= 1 {
            if right == 6 { right = 5 }
            let upward = ((right + 1) & 2) == 0
            for vert in 0..<s {
                for j in 0..<2 {
                    let x = right - j, y = upward ? s - 1 - vert : vert
                    let idx = y * s + x
                    if !isFunc[idx] && i < total {
                        modules[idx] = QrCode.bit(data[i >> 3], 7 - (i & 7))
                        i += 1
                    }
                }
            }
            right -= 2
        }
    }

    private mutating func applyMask(_ msk: Int) {
        let s = size
        for y in 0..<s {
            for x in 0..<s {
                let idx = y * s + x
                if isFunc[idx] { continue }
                let c: Bool
                switch msk {
                case 0: c = (x + y) % 2 == 0
                case 1: c = y % 2 == 0
                case 2: c = x % 3 == 0
                case 3: c = (x + y) % 3 == 0
                case 4: c = (x / 3 + y / 2) % 2 == 0
                case 5: c = x * y % 2 + x * y % 3 == 0
                case 6: c = (x * y % 2 + x * y % 3) % 2 == 0
                default: c = ((x + y) % 2 + x * y % 3) % 2 == 0
                }
                if c { modules[idx].toggle() }
            }
        }
    }

    private func penalty() -> Int {
        let s = size, m = modules
        var result = 0
        var arr = Array(repeating: false, count: s + 8)   // line with 4 light modules margin on each side
        for line in 0..<(2 * s) {
            for i in 0..<s { arr[i + 4] = line < s ? m[line * s + i] : m[i * s + (line - s)] }
            var run = 1
            for i in 1...s {
                if i < s && arr[i + 4] == arr[i + 3] {
                    run += 1
                } else {
                    if run >= 5 { result += 3 + run - 5 }
                    run = 1
                }
            }
            for i in 0..<(s - 2) {
                if arr[i + 4] && !arr[i + 5] && arr[i + 6] && arr[i + 7] && arr[i + 8] && !arr[i + 9] && arr[i + 10] {
                    let before = !(arr[i] || arr[i + 1] || arr[i + 2] || arr[i + 3])
                    var after = true
                    let end = min(i + 15, s + 8)
                    var j = i + 11
                    while j < end { if arr[j] { after = false }; j += 1 }
                    if before || after { result += 40 }
                }
            }
        }
        for y in 0..<(s - 1) {
            for x in 0..<(s - 1) {
                let c = m[y * s + x]
                if c == m[y * s + x + 1] && c == m[(y + 1) * s + x] && c == m[(y + 1) * s + x + 1] { result += 3 }
            }
        }
        let dark = m.filter { $0 }.count
        let total = s * s
        let k = (abs(dark * 20 - total * 10) + total - 1) / total - 1
        return result + k * 10
    }

    // MARK: Output

    func svg(border: Int = 4) -> String {
        let n = size + 2 * border
        var path = ""
        for y in 0..<size {
            for x in 0..<size where get(x, y) { path += "M\(x + border),\(y + border)h1v1h-1z" }
        }
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 \(n) \(n)\" width=\"\(n)mm\" height=\"\(n)mm\" shape-rendering=\"crispEdges\">\n" +
            "<rect width=\"100%\" height=\"100%\" fill=\"#fff\"/>\n<path d=\"\(path)\" fill=\"#000\"/>\n</svg>\n"
    }

    /// Black on white, `scale` pixels per module, with quiet zone
    func cgImage(scale: Int, border: Int = 4) -> CGImage? {
        let n = (size + 2 * border) * scale
        var pixels = [UInt8](repeating: 255, count: n * n)
        for y in 0..<size {
            for x in 0..<size where get(x, y) {
                for py in 0..<scale {
                    let row = ((y + border) * scale + py) * n + (x + border) * scale
                    for px in 0..<scale { pixels[row + px] = 0 }
                }
            }
        }
        guard let provider = CGDataProvider(data: Data(pixels) as CFData) else { return nil }
        return CGImage(width: n, height: n, bitsPerComponent: 8, bitsPerPixel: 8, bytesPerRow: n,
                       space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGBitmapInfo(rawValue: 0),
                       provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
    }

    func pngData(scale: Int) -> Data? {
        guard let img = cgImage(scale: scale) else { return nil }
        return NSBitmapImageRep(cgImage: img).representation(using: .png, properties: [:])
    }
}

// MARK: - WiFi payload (understood by iOS and Android cameras)

enum Wifi {
    /// Escapes per Unicode scalar (not per Character): a ";" followed by a combining mark
    /// forms one Character in Swift and would otherwise stay unescaped.
    static func escape(_ text: String) -> String {
        var out = String.UnicodeScalarView()
        for s in text.unicodeScalars {
            if "\\;,:\"".unicodeScalars.contains(s) { out.append("\\") }
            out.append(s)
        }
        return String(out)
    }

    static func payload(ssid: String, open: Bool, password: String, hidden: Bool) -> String {
        var p = open
            ? "WIFI:T:nopass;S:\(escape(ssid));"
            : "WIFI:T:WPA;S:\(escape(ssid));P:\(escape(password));"
        if hidden { p += "H:true;" }
        return p + ";"
    }
}

// MARK: - Self-test against tests/vectors.txt (run by build-mac.sh)

enum SelfTest {
    static func unhex(_ h: Substring) -> String {
        if h == "-" { return "" }
        var bytes: [UInt8] = []
        var i = h.startIndex
        while i < h.endIndex {
            let j = h.index(i, offsetBy: 2)
            bytes.append(UInt8(h[i..<j], radix: 16) ?? 0)
            i = j
        }
        return String(decoding: bytes, as: UTF8.self)
    }

    static func run(_ path: String) -> Int32 {
        guard let text = try? String(contentsOfFile: path, encoding: .utf8) else {
            print("FAILED: cannot read \(path)")
            return 1
        }
        let lines = text.split(separator: "\n", omittingEmptySubsequences: false)
        var cases = 0, ok = 0
        for i in lines.indices where lines[i].hasPrefix("CASE ") {
            cases += 1
            let c = lines[i].split(separator: " ")
            let expPayload = unhex(lines[i + 1].dropFirst(8))
            let size = Int(lines[i + 2].dropFirst(5)) ?? -1
            let payload = Wifi.payload(ssid: unhex(c[1]), open: c[3] == "1", password: unhex(c[2]), hidden: c[4] == "1")
            var err: String?
            if payload != expPayload {
                err = "payload differs: \(payload)"
            } else if let qr = QrCode(data: Array(payload.utf8)) {
                if qr.size != size {
                    err = "size \(qr.size) != \(size)"
                } else {
                    outer: for y in 0..<size {
                        let row = Array(lines[i + 3 + y])
                        for x in 0..<size where qr.get(x, y) != (row[x] == "1") {
                            err = "module \(x),\(y) differs"
                            break outer
                        }
                    }
                }
            } else {
                err = "data too long"
            }
            if let e = err { print("FAIL case \(cases): \(e)") } else { ok += 1 }
        }
        let l10n = L10n.check()
        if let e = l10n { print("FAIL translations: \(e)") }
        let passed = ok == cases && cases > 0 && l10n == nil
        print("\(passed ? "OK" : "FAILED") \(ok)/\(cases), \(L10n.languages.count) languages")
        return passed ? 0 : 1
    }
}

// MARK: - Localization

struct Lang: Identifiable {
    let code: String
    let name: String
    var id: String { code }
}

enum L10n {
    /// Sorted by the name in the language itself
    static let languages = [
        Lang(code: "cs", name: "Čeština"),
        Lang(code: "da", name: "Dansk"),
        Lang(code: "de", name: "Deutsch"),
        Lang(code: "en", name: "English"),
        Lang(code: "es", name: "Español"),
        Lang(code: "fr", name: "Français"),
        Lang(code: "it", name: "Italiano"),
        Lang(code: "nl", name: "Nederlands"),
        Lang(code: "nb", name: "Norsk bokmål"),
        Lang(code: "pl", name: "Polski"),
        Lang(code: "pt", name: "Português"),
        Lang(code: "fi", name: "Suomi"),
        Lang(code: "sv", name: "Svenska"),
        Lang(code: "tr", name: "Türkçe"),
        Lang(code: "el", name: "Ελληνικά"),
        Lang(code: "ru", name: "Русский"),
        Lang(code: "uk", name: "Українська"),
        Lang(code: "ja", name: "日本語"),
        Lang(code: "ko", name: "한국어"),
        Lang(code: "zh", name: "简体中文"),
    ]
    static let themeCodes = ["system", "light", "dark"]
    static let themeNames: [String: [String]] = [
        "cs": ["Systém", "Světlý", "Tmavý"],
        "da": ["System", "Lyst", "Mørkt"],
        "de": ["System", "Hell", "Dunkel"],
        "en": ["System", "Light", "Dark"],
        "es": ["Sistema", "Claro", "Oscuro"],
        "fr": ["Système", "Clair", "Sombre"],
        "it": ["Sistema", "Chiaro", "Scuro"],
        "nl": ["Systeem", "Licht", "Donker"],
        "nb": ["System", "Lyst", "Mørkt"],
        "pl": ["System", "Jasny", "Ciemny"],
        "pt": ["Sistema", "Claro", "Escuro"],
        "fi": ["Oletus", "Vaalea", "Tumma"],
        "sv": ["System", "Ljust", "Mörkt"],
        "tr": ["Sistem", "Açık", "Koyu"],
        "el": ["Σύστημα", "Φωτεινό", "Σκοτεινό"],
        "ru": ["Система", "Светлая", "Тёмная"],
        "uk": ["Система", "Світла", "Темна"],
        "ja": ["システム", "ライト", "ダーク"],
        "ko": ["시스템", "밝게", "어둡게"],
        "zh": ["系统", "浅色", "深色"],
    ]

    /// Fonts put in front of the usual list in SVG files (Japanese, Korean, Chinese)
    static let svgFonts: [String: String] = [
        "ja": "'Yu Gothic UI', 'Yu Gothic', 'Hiragino Sans', ",
        "ko": "'Malgun Gothic', 'Apple SD Gothic Neo', ",
        "zh": "'Microsoft YaHei UI', 'Microsoft YaHei', 'PingFang SC', ",
    ]

    static let table: [String: [String: String]] = [
        "cs": [
            "Title": "QRiFi – QR kód pro Wi-Fi",
            "Ssid": "Název sítě (SSID)",
            "Security": "Zabezpečení",
            "Wpa": "WPA / WPA2 / WPA3 (výchozí)",
            "Open": "Žádné (otevřená síť)",
            "Password": "Heslo",
            "Show": "Zobrazit heslo",
            "Hidden": "Skrytá síť",
            "CardPw": "Zobrazit heslo na kartě",
            "CardHint": "Namiřte sem fotoaparát telefonu a připojte se",
            "CardTitle": "Vaše Wi-Fi",
            "Save": "Uložit …",
            "Copy": "Kopírovat",
            "Print": "Tisk …",
            "Language": "Jazyk",
            "Appearance": "Vzhled",
            "FmtCardPng": "Karta – obrázek PNG",
            "FmtCardSvg": "Karta – grafika SVG",
            "FmtQrPng": "Jen QR kód – obrázek PNG",
            "FmtQrSvg": "Jen QR kód – grafika SVG",
            "NeedSsid": "Zadejte název sítě.",
            "NeedPw": "Zadejte heslo k Wi-Fi.",
            "ShortPw": "Poznámka: hesla WPA mají nejméně 8 znaků. Zkontrolujte to prosím.",
            "LongSsid": "Poznámka: názvy sítí mají nejvýše 32 bajtů. Zkontrolujte to prosím.",
            "LongPw": "Poznámka: hesla WPA mají nejvýše 63 znaků. Zkontrolujte to prosím.",
            "CopyFailed": "Kopírování se nezdařilo.",
            "TooLong": "Data jsou pro QR kód příliš dlouhá.",
            "Ready": "Hotovo. Kód otestujete naskenováním fotoaparátem telefonu.",
            "Saved": "Uloženo do: ",
            "SaveFailed": "Uložení se nezdařilo: ",
            "Copied": "✔ Obrázek zkopírován do schránky.",
            "Format": "Formát:",
        ],
        "da": [
            "Title": "QRiFi – QR-kode til wi-fi",
            "Ssid": "Netværksnavn (SSID)",
            "Security": "Sikkerhed",
            "Wpa": "WPA / WPA2 / WPA3 (standard)",
            "Open": "Ingen (åbent netværk)",
            "Password": "Adgangskode",
            "Show": "Vis adgangskode",
            "Hidden": "Skjult netværk",
            "CardPw": "Vis adgangskode på kortet",
            "CardHint": "Peg mobilkameraet hertil for at oprette forbindelse",
            "CardTitle": "Dit wi-fi",
            "Save": "Gem …",
            "Copy": "Kopiér",
            "Print": "Udskriv …",
            "Language": "Sprog",
            "Appearance": "Udseende",
            "FmtCardPng": "Kort – PNG-billede",
            "FmtCardSvg": "Kort – SVG-grafik",
            "FmtQrPng": "Kun QR-kode – PNG-billede",
            "FmtQrSvg": "Kun QR-kode – SVG-grafik",
            "NeedSsid": "Angiv netværksnavnet.",
            "NeedPw": "Angiv adgangskoden til wi-fi.",
            "ShortPw": "Bemærk: WPA-adgangskoder har mindst 8 tegn. Kontrollér venligst.",
            "LongSsid": "Bemærk: netværksnavne har højst 32 byte. Kontrollér venligst.",
            "LongPw": "Bemærk: WPA-adgangskoder har højst 63 tegn. Kontrollér venligst.",
            "CopyFailed": "Kopiering mislykkedes.",
            "TooLong": "Dataene er for lange til en QR-kode.",
            "Ready": "Færdig. Scan koden med et mobilkamera for at teste den.",
            "Saved": "Gemt i: ",
            "SaveFailed": "Det lykkedes ikke at gemme: ",
            "Copied": "✔ Billedet er kopieret til udklipsholderen.",
            "Format": "Format:",
        ],
        "de": [
            "Title": "QRiFi – WLAN-QR-Code",
            "Ssid": "WLAN-Name (SSID)",
            "Security": "Verschlüsselung",
            "Wpa": "WPA / WPA2 / WPA3 (Standard)",
            "Open": "Keine (offenes WLAN)",
            "Password": "Passwort",
            "Show": "Passwort anzeigen",
            "Hidden": "Verstecktes WLAN",
            "CardPw": "Passwort auf der Karte zeigen",
            "CardHint": "Zum Verbinden die Handykamera auf den Code richten",
            "CardTitle": "Ihr WLAN",
            "Save": "Speichern …",
            "Copy": "Kopieren",
            "Print": "Drucken …",
            "Language": "Sprache",
            "Appearance": "Darstellung",
            "FmtCardPng": "Karte – PNG-Bild",
            "FmtCardSvg": "Karte – SVG-Grafik",
            "FmtQrPng": "Nur QR-Code – PNG-Bild",
            "FmtQrSvg": "Nur QR-Code – SVG-Grafik",
            "NeedSsid": "Bitte den WLAN-Namen eingeben.",
            "NeedPw": "Bitte das WLAN-Passwort eingeben.",
            "ShortPw": "Hinweis: WPA-Passwörter haben mindestens 8 Zeichen. Bitte prüfen.",
            "LongSsid": "Hinweis: WLAN-Namen haben höchstens 32 Byte. Bitte prüfen.",
            "LongPw": "Hinweis: WPA-Passwörter haben höchstens 63 Zeichen. Bitte prüfen.",
            "CopyFailed": "Kopieren fehlgeschlagen.",
            "TooLong": "Die Daten sind zu lang für einen QR-Code.",
            "Ready": "Fertig. Zum Testen den Code mit der Handykamera scannen.",
            "Saved": "Gespeichert unter: ",
            "SaveFailed": "Speichern fehlgeschlagen: ",
            "Copied": "✔ Bild in die Zwischenablage kopiert.",
            "Format": "Format:",
        ],
        "en": [
            "Title": "QRiFi – WiFi QR Code",
            "Ssid": "Network name (SSID)",
            "Security": "Security",
            "Wpa": "WPA / WPA2 / WPA3 (default)",
            "Open": "None (open network)",
            "Password": "Password",
            "Show": "Show password",
            "Hidden": "Hidden network",
            "CardPw": "Show password on card",
            "CardHint": "Point your phone camera here to join",
            "CardTitle": "Your WiFi",
            "Save": "Save …",
            "Copy": "Copy",
            "Print": "Print …",
            "Language": "Language",
            "Appearance": "Appearance",
            "FmtCardPng": "Card – PNG image",
            "FmtCardSvg": "Card – SVG graphic",
            "FmtQrPng": "QR code only – PNG image",
            "FmtQrSvg": "QR code only – SVG graphic",
            "NeedSsid": "Please enter the network name.",
            "NeedPw": "Please enter the WiFi password.",
            "ShortPw": "Note: WPA passwords have at least 8 characters. Please check.",
            "LongSsid": "Note: network names have at most 32 bytes. Please check.",
            "LongPw": "Note: WPA passwords have at most 63 characters. Please check.",
            "CopyFailed": "Copy failed.",
            "TooLong": "The data is too long for a QR code.",
            "Ready": "Done. Scan the code with a phone camera to test it.",
            "Saved": "Saved to: ",
            "SaveFailed": "Saving failed: ",
            "Copied": "✔ Image copied to the clipboard.",
            "Format": "Format:",
        ],
        "es": [
            "Title": "QRiFi – Código QR de wifi",
            "Ssid": "Nombre de la red (SSID)",
            "Security": "Seguridad",
            "Wpa": "WPA / WPA2 / WPA3 (predeterminado)",
            "Open": "Ninguna (red abierta)",
            "Password": "Contraseña",
            "Show": "Mostrar contraseña",
            "Hidden": "Red oculta",
            "CardPw": "Mostrar contraseña en la tarjeta",
            "CardHint": "Apunta aquí con la cámara del teléfono para conectarte",
            "CardTitle": "Tu wifi",
            "Save": "Guardar …",
            "Copy": "Copiar",
            "Print": "Imprimir …",
            "Language": "Idioma",
            "Appearance": "Apariencia",
            "FmtCardPng": "Tarjeta – imagen PNG",
            "FmtCardSvg": "Tarjeta – gráfico SVG",
            "FmtQrPng": "Solo código QR – imagen PNG",
            "FmtQrSvg": "Solo código QR – gráfico SVG",
            "NeedSsid": "Escribe el nombre de la red.",
            "NeedPw": "Escribe la contraseña del wifi.",
            "ShortPw": "Nota: las contraseñas WPA tienen al menos 8 caracteres. Revísala.",
            "LongSsid": "Nota: los nombres de red tienen como máximo 32 bytes. Revísalo.",
            "LongPw": "Nota: las contraseñas WPA tienen como máximo 63 caracteres. Revísala.",
            "CopyFailed": "Error al copiar.",
            "TooLong": "Los datos son demasiado largos para un código QR.",
            "Ready": "Listo. Escanea el código con la cámara de un teléfono para probarlo.",
            "Saved": "Guardado en: ",
            "SaveFailed": "Error al guardar: ",
            "Copied": "✔ Imagen copiada en el portapapeles.",
            "Format": "Formato:",
        ],
        "fr": [
            "Title": "QRiFi – QR code Wi-Fi",
            "Ssid": "Nom du réseau (SSID)",
            "Security": "Sécurité",
            "Wpa": "WPA / WPA2 / WPA3 (par défaut)",
            "Open": "Aucune (réseau ouvert)",
            "Password": "Mot de passe",
            "Show": "Afficher le mot de passe",
            "Hidden": "Réseau masqué",
            "CardPw": "Mot de passe sur la carte",
            "CardHint": "Visez ce code avec l’appareil photo pour vous connecter",
            "CardTitle": "Votre Wi-Fi",
            "Save": "Enregistrer …",
            "Copy": "Copier",
            "Print": "Imprimer …",
            "Language": "Langue",
            "Appearance": "Apparence",
            "FmtCardPng": "Carte – image PNG",
            "FmtCardSvg": "Carte – graphique SVG",
            "FmtQrPng": "QR code seul – image PNG",
            "FmtQrSvg": "QR code seul – graphique SVG",
            "NeedSsid": "Veuillez saisir le nom du réseau.",
            "NeedPw": "Veuillez saisir le mot de passe Wi-Fi.",
            "ShortPw": "Remarque : les mots de passe WPA comptent au moins 8 caractères. Veuillez vérifier.",
            "LongSsid": "Remarque : les noms de réseau comptent au plus 32 octets. Veuillez vérifier.",
            "LongPw": "Remarque : les mots de passe WPA comptent au plus 63 caractères. Veuillez vérifier.",
            "CopyFailed": "Échec de la copie.",
            "TooLong": "Les données sont trop longues pour un QR code.",
            "Ready": "Terminé. Scannez le code avec l’appareil photo d’un téléphone pour le tester.",
            "Saved": "Enregistré sous : ",
            "SaveFailed": "Échec de l’enregistrement : ",
            "Copied": "✔ Image copiée dans le presse-papiers.",
            "Format": "Format :",
        ],
        "it": [
            "Title": "QRiFi – Codice QR Wi-Fi",
            "Ssid": "Nome della rete (SSID)",
            "Security": "Sicurezza",
            "Wpa": "WPA / WPA2 / WPA3 (predefinito)",
            "Open": "Nessuna (rete aperta)",
            "Password": "Password",
            "Show": "Mostra password",
            "Hidden": "Rete nascosta",
            "CardPw": "Mostra la password sulla scheda",
            "CardHint": "Inquadra il codice con la fotocamera per connetterti",
            "CardTitle": "Il tuo Wi-Fi",
            "Save": "Salva …",
            "Copy": "Copia",
            "Print": "Stampa …",
            "Language": "Lingua",
            "Appearance": "Aspetto",
            "FmtCardPng": "Scheda – immagine PNG",
            "FmtCardSvg": "Scheda – grafica SVG",
            "FmtQrPng": "Solo codice QR – immagine PNG",
            "FmtQrSvg": "Solo codice QR – grafica SVG",
            "NeedSsid": "Inserisci il nome della rete.",
            "NeedPw": "Inserisci la password del Wi-Fi.",
            "ShortPw": "Nota: le password WPA hanno almeno 8 caratteri. Controlla.",
            "LongSsid": "Nota: i nomi di rete hanno al massimo 32 byte. Controlla.",
            "LongPw": "Nota: le password WPA hanno al massimo 63 caratteri. Controlla.",
            "CopyFailed": "Copia non riuscita.",
            "TooLong": "I dati sono troppo lunghi per un codice QR.",
            "Ready": "Fatto. Inquadra il codice con la fotocamera di un telefono per provarlo.",
            "Saved": "Salvato in: ",
            "SaveFailed": "Salvataggio non riuscito: ",
            "Copied": "✔ Immagine copiata negli appunti.",
            "Format": "Formato:",
        ],
        "nl": [
            "Title": "QRiFi – wifi-QR-code",
            "Ssid": "Netwerknaam (SSID)",
            "Security": "Beveiliging",
            "Wpa": "WPA / WPA2 / WPA3 (standaard)",
            "Open": "Geen (open netwerk)",
            "Password": "Wachtwoord",
            "Show": "Wachtwoord tonen",
            "Hidden": "Verborgen netwerk",
            "CardPw": "Wachtwoord op kaart tonen",
            "CardHint": "Richt je telefooncamera hierop om verbinding te maken",
            "CardTitle": "Je wifi",
            "Save": "Opslaan …",
            "Copy": "Kopiëren",
            "Print": "Afdrukken …",
            "Language": "Taal",
            "Appearance": "Weergave",
            "FmtCardPng": "Kaart – PNG-afbeelding",
            "FmtCardSvg": "Kaart – SVG-afbeelding",
            "FmtQrPng": "Alleen QR-code – PNG-afbeelding",
            "FmtQrSvg": "Alleen QR-code – SVG-afbeelding",
            "NeedSsid": "Voer de netwerknaam in.",
            "NeedPw": "Voer het wifiwachtwoord in.",
            "ShortPw": "Let op: WPA-wachtwoorden hebben minstens 8 tekens. Controleer dit.",
            "LongSsid": "Let op: netwerknamen hebben maximaal 32 bytes. Controleer dit.",
            "LongPw": "Let op: WPA-wachtwoorden hebben maximaal 63 tekens. Controleer dit.",
            "CopyFailed": "Kopiëren mislukt.",
            "TooLong": "De gegevens zijn te lang voor een QR-code.",
            "Ready": "Klaar. Scan de code met een telefooncamera om hem te testen.",
            "Saved": "Opgeslagen in: ",
            "SaveFailed": "Opslaan mislukt: ",
            "Copied": "✔ Afbeelding naar het klembord gekopieerd.",
            "Format": "Formaat:",
        ],
        "nb": [
            "Title": "QRiFi – QR-kode for wifi",
            "Ssid": "Nettverksnavn (SSID)",
            "Security": "Sikkerhet",
            "Wpa": "WPA / WPA2 / WPA3 (standard)",
            "Open": "Ingen (åpent nettverk)",
            "Password": "Passord",
            "Show": "Vis passord",
            "Hidden": "Skjult nettverk",
            "CardPw": "Vis passord på kortet",
            "CardHint": "Pek mobilkameraet hit for å koble til",
            "CardTitle": "Ditt wifi",
            "Save": "Lagre …",
            "Copy": "Kopier",
            "Print": "Skriv ut …",
            "Language": "Språk",
            "Appearance": "Utseende",
            "FmtCardPng": "Kort – PNG-bilde",
            "FmtCardSvg": "Kort – SVG-grafikk",
            "FmtQrPng": "Bare QR-kode – PNG-bilde",
            "FmtQrSvg": "Bare QR-kode – SVG-grafikk",
            "NeedSsid": "Skriv inn nettverksnavnet.",
            "NeedPw": "Skriv inn wifi-passordet.",
            "ShortPw": "Merk: WPA-passord har minst 8 tegn. Kontroller.",
            "LongSsid": "Merk: nettverksnavn har maks. 32 byte. Kontroller.",
            "LongPw": "Merk: WPA-passord har maks. 63 tegn. Kontroller.",
            "CopyFailed": "Kopiering mislyktes.",
            "TooLong": "Dataene er for lange for en QR-kode.",
            "Ready": "Ferdig. Skann koden med et mobilkamera for å teste den.",
            "Saved": "Lagret i: ",
            "SaveFailed": "Lagring mislyktes: ",
            "Copied": "✔ Bildet er kopiert til utklippstavlen.",
            "Format": "Format:",
        ],
        "pl": [
            "Title": "QRiFi – kod QR do Wi-Fi",
            "Ssid": "Nazwa sieci (SSID)",
            "Security": "Zabezpieczenia",
            "Wpa": "WPA / WPA2 / WPA3 (domyślnie)",
            "Open": "Brak (sieć otwarta)",
            "Password": "Hasło",
            "Show": "Pokaż hasło",
            "Hidden": "Sieć ukryta",
            "CardPw": "Pokaż hasło na karcie",
            "CardHint": "Skieruj tu aparat telefonu, aby się połączyć",
            "CardTitle": "Twoje Wi-Fi",
            "Save": "Zapisz …",
            "Copy": "Kopiuj",
            "Print": "Drukuj …",
            "Language": "Język",
            "Appearance": "Wygląd",
            "FmtCardPng": "Karta – obraz PNG",
            "FmtCardSvg": "Karta – grafika SVG",
            "FmtQrPng": "Tylko kod QR – obraz PNG",
            "FmtQrSvg": "Tylko kod QR – grafika SVG",
            "NeedSsid": "Wpisz nazwę sieci.",
            "NeedPw": "Wpisz hasło do Wi-Fi.",
            "ShortPw": "Uwaga: hasła WPA mają co najmniej 8 znaków. Sprawdź.",
            "LongSsid": "Uwaga: nazwy sieci mają najwyżej 32 bajty. Sprawdź.",
            "LongPw": "Uwaga: hasła WPA mają najwyżej 63 znaki. Sprawdź.",
            "CopyFailed": "Kopiowanie nie powiodło się.",
            "TooLong": "Dane są za długie dla kodu QR.",
            "Ready": "Gotowe. Zeskanuj kod aparatem telefonu, aby go przetestować.",
            "Saved": "Zapisano w: ",
            "SaveFailed": "Zapisywanie nie powiodło się: ",
            "Copied": "✔ Obraz skopiowany do schowka.",
            "Format": "Format:",
        ],
        "pt": [
            "Title": "QRiFi – Código QR de Wi-Fi",
            "Ssid": "Nome da rede (SSID)",
            "Security": "Segurança",
            "Wpa": "WPA / WPA2 / WPA3 (padrão)",
            "Open": "Nenhuma (rede aberta)",
            "Password": "Senha",
            "Show": "Mostrar senha",
            "Hidden": "Rede oculta",
            "CardPw": "Mostrar senha no cartão",
            "CardHint": "Aponte a câmera do celular aqui para se conectar",
            "CardTitle": "Seu Wi-Fi",
            "Save": "Salvar …",
            "Copy": "Copiar",
            "Print": "Imprimir …",
            "Language": "Idioma",
            "Appearance": "Aparência",
            "FmtCardPng": "Cartão – imagem PNG",
            "FmtCardSvg": "Cartão – gráfico SVG",
            "FmtQrPng": "Só o código QR – imagem PNG",
            "FmtQrSvg": "Só o código QR – gráfico SVG",
            "NeedSsid": "Digite o nome da rede.",
            "NeedPw": "Digite a senha do Wi-Fi.",
            "ShortPw": "Observação: senhas WPA têm no mínimo 8 caracteres. Verifique.",
            "LongSsid": "Observação: nomes de rede têm no máximo 32 bytes. Verifique.",
            "LongPw": "Observação: senhas WPA têm no máximo 63 caracteres. Verifique.",
            "CopyFailed": "Falha ao copiar.",
            "TooLong": "Os dados são longos demais para um código QR.",
            "Ready": "Pronto. Escaneie o código com a câmera de um celular para testar.",
            "Saved": "Salvo em: ",
            "SaveFailed": "Falha ao salvar: ",
            "Copied": "✔ Imagem copiada para a área de transferência.",
            "Format": "Formato:",
        ],
        "fi": [
            "Title": "QRiFi – Wi-Fi-QR-koodi",
            "Ssid": "Verkon nimi (SSID)",
            "Security": "Suojaus",
            "Wpa": "WPA / WPA2 / WPA3 (oletus)",
            "Open": "Ei mitään (avoin verkko)",
            "Password": "Salasana",
            "Show": "Näytä salasana",
            "Hidden": "Piilotettu verkko",
            "CardPw": "Näytä salasana kortissa",
            "CardHint": "Yhdistä osoittamalla tätä puhelimen kameralla",
            "CardTitle": "Wi-Fi-verkkosi",
            "Save": "Tallenna …",
            "Copy": "Kopioi",
            "Print": "Tulosta …",
            "Language": "Kieli",
            "Appearance": "Ulkoasu",
            "FmtCardPng": "Kortti – PNG-kuva",
            "FmtCardSvg": "Kortti – SVG-grafiikka",
            "FmtQrPng": "Vain QR-koodi – PNG-kuva",
            "FmtQrSvg": "Vain QR-koodi – SVG-grafiikka",
            "NeedSsid": "Kirjoita verkon nimi.",
            "NeedPw": "Kirjoita Wi-Fi-salasana.",
            "ShortPw": "Huomaa: WPA-salasanoissa on vähintään 8 merkkiä. Tarkista.",
            "LongSsid": "Huomaa: verkon nimessä on enintään 32 tavua. Tarkista.",
            "LongPw": "Huomaa: WPA-salasanoissa on enintään 63 merkkiä. Tarkista.",
            "CopyFailed": "Kopiointi epäonnistui.",
            "TooLong": "Tiedot ovat liian pitkät QR-koodiin.",
            "Ready": "Valmis. Testaa koodi skannaamalla se puhelimen kameralla.",
            "Saved": "Tallennettu: ",
            "SaveFailed": "Tallennus epäonnistui: ",
            "Copied": "✔ Kuva kopioitu leikepöydälle.",
            "Format": "Muoto:",
        ],
        "sv": [
            "Title": "QRiFi – QR-kod för wifi",
            "Ssid": "Nätverksnamn (SSID)",
            "Security": "Säkerhet",
            "Wpa": "WPA / WPA2 / WPA3 (standard)",
            "Open": "Ingen (öppet nätverk)",
            "Password": "Lösenord",
            "Show": "Visa lösenord",
            "Hidden": "Dolt nätverk",
            "CardPw": "Visa lösenord på kortet",
            "CardHint": "Rikta mobilkameran hit för att ansluta",
            "CardTitle": "Ditt wifi",
            "Save": "Spara …",
            "Copy": "Kopiera",
            "Print": "Skriv ut …",
            "Language": "Språk",
            "Appearance": "Utseende",
            "FmtCardPng": "Kort – PNG-bild",
            "FmtCardSvg": "Kort – SVG-grafik",
            "FmtQrPng": "Endast QR-kod – PNG-bild",
            "FmtQrSvg": "Endast QR-kod – SVG-grafik",
            "NeedSsid": "Ange nätverksnamnet.",
            "NeedPw": "Ange wifi-lösenordet.",
            "ShortPw": "Obs! WPA-lösenord har minst 8 tecken. Kontrollera.",
            "LongSsid": "Obs! Nätverksnamn har högst 32 byte. Kontrollera.",
            "LongPw": "Obs! WPA-lösenord har högst 63 tecken. Kontrollera.",
            "CopyFailed": "Det gick inte att kopiera.",
            "TooLong": "Datan är för lång för en QR-kod.",
            "Ready": "Klart. Skanna koden med en mobilkamera för att testa den.",
            "Saved": "Sparad i: ",
            "SaveFailed": "Det gick inte att spara: ",
            "Copied": "✔ Bilden har kopierats till urklipp.",
            "Format": "Format:",
        ],
        "tr": [
            "Title": "QRiFi – Wi-Fi QR kodu",
            "Ssid": "Ağ adı (SSID)",
            "Security": "Güvenlik",
            "Wpa": "WPA / WPA2 / WPA3 (varsayılan)",
            "Open": "Yok (açık ağ)",
            "Password": "Şifre",
            "Show": "Şifreyi göster",
            "Hidden": "Gizli ağ",
            "CardPw": "Şifreyi kartta göster",
            "CardHint": "Bağlanmak için telefon kamerasını buraya tutun",
            "CardTitle": "Wi-Fi ağınız",
            "Save": "Kaydet …",
            "Copy": "Kopyala",
            "Print": "Yazdır …",
            "Language": "Dil",
            "Appearance": "Görünüm",
            "FmtCardPng": "Kart – PNG görüntüsü",
            "FmtCardSvg": "Kart – SVG grafiği",
            "FmtQrPng": "Yalnızca QR kodu – PNG görüntüsü",
            "FmtQrSvg": "Yalnızca QR kodu – SVG grafiği",
            "NeedSsid": "Lütfen ağ adını girin.",
            "NeedPw": "Lütfen Wi-Fi şifresini girin.",
            "ShortPw": "Not: WPA şifreleri en az 8 karakterdir. Lütfen kontrol edin.",
            "LongSsid": "Not: Ağ adları en fazla 32 bayttır. Lütfen kontrol edin.",
            "LongPw": "Not: WPA şifreleri en fazla 63 karakterdir. Lütfen kontrol edin.",
            "CopyFailed": "Kopyalanamadı.",
            "TooLong": "Veriler bir QR kodu için çok uzun.",
            "Ready": "Tamam. Test etmek için kodu bir telefon kamerasıyla tarayın.",
            "Saved": "Kaydedildi: ",
            "SaveFailed": "Kaydedilemedi: ",
            "Copied": "✔ Görüntü panoya kopyalandı.",
            "Format": "Biçim:",
        ],
        "el": [
            "Title": "QRiFi – Κωδικός QR για Wi-Fi",
            "Ssid": "Όνομα δικτύου (SSID)",
            "Security": "Ασφάλεια",
            "Wpa": "WPA / WPA2 / WPA3 (προεπιλογή)",
            "Open": "Καμία (ανοιχτό δίκτυο)",
            "Password": "Κωδικός πρόσβασης",
            "Show": "Εμφάνιση κωδικού",
            "Hidden": "Κρυφό δίκτυο",
            "CardPw": "Κωδικός πάνω στην κάρτα",
            "CardHint": "Στρέψτε εδώ την κάμερα του κινητού για σύνδεση",
            "CardTitle": "Το Wi-Fi σας",
            "Save": "Αποθήκευση …",
            "Copy": "Αντιγραφή",
            "Print": "Εκτύπωση …",
            "Language": "Γλώσσα",
            "Appearance": "Εμφάνιση",
            "FmtCardPng": "Κάρτα – εικόνα PNG",
            "FmtCardSvg": "Κάρτα – γραφικό SVG",
            "FmtQrPng": "Μόνο κωδικός QR – εικόνα PNG",
            "FmtQrSvg": "Μόνο κωδικός QR – γραφικό SVG",
            "NeedSsid": "Εισαγάγετε το όνομα του δικτύου.",
            "NeedPw": "Εισαγάγετε τον κωδικό του Wi-Fi.",
            "ShortPw": "Σημείωση: οι κωδικοί WPA έχουν τουλάχιστον 8 χαρακτήρες. Ελέγξτε τον.",
            "LongSsid": "Σημείωση: τα ονόματα δικτύων έχουν έως 32 byte. Ελέγξτε το.",
            "LongPw": "Σημείωση: οι κωδικοί WPA έχουν έως 63 χαρακτήρες. Ελέγξτε τον.",
            "CopyFailed": "Η αντιγραφή απέτυχε.",
            "TooLong": "Τα δεδομένα είναι πολύ μεγάλα για κωδικό QR.",
            "Ready": "Έτοιμο. Σαρώστε τον κωδικό QR με την κάμερα ενός κινητού για δοκιμή.",
            "Saved": "Αποθηκεύτηκε στο: ",
            "SaveFailed": "Η αποθήκευση απέτυχε: ",
            "Copied": "✔ Η εικόνα αντιγράφηκε στο πρόχειρο.",
            "Format": "Μορφή:",
        ],
        "ru": [
            "Title": "QRiFi – QR-код для Wi-Fi",
            "Ssid": "Имя сети (SSID)",
            "Security": "Защита",
            "Wpa": "WPA / WPA2 / WPA3 (по умолчанию)",
            "Open": "Нет (открытая сеть)",
            "Password": "Пароль",
            "Show": "Показать пароль",
            "Hidden": "Скрытая сеть",
            "CardPw": "Пароль на карточке",
            "CardHint": "Наведите сюда камеру телефона, чтобы подключиться",
            "CardTitle": "Ваш Wi-Fi",
            "Save": "Сохранить …",
            "Copy": "Копировать",
            "Print": "Печать …",
            "Language": "Язык",
            "Appearance": "Оформление",
            "FmtCardPng": "Карточка – изображение PNG",
            "FmtCardSvg": "Карточка – графика SVG",
            "FmtQrPng": "Только QR-код – изображение PNG",
            "FmtQrSvg": "Только QR-код – графика SVG",
            "NeedSsid": "Введите имя сети.",
            "NeedPw": "Введите пароль Wi-Fi.",
            "ShortPw": "Примечание: пароли WPA содержат не менее 8 символов. Проверьте.",
            "LongSsid": "Примечание: имя сети занимает не более 32 байт. Проверьте.",
            "LongPw": "Примечание: пароли WPA содержат не более 63 символов. Проверьте.",
            "CopyFailed": "Не удалось скопировать.",
            "TooLong": "Данные слишком длинные для QR-кода.",
            "Ready": "Готово. Отсканируйте код камерой телефона, чтобы проверить его.",
            "Saved": "Сохранено в: ",
            "SaveFailed": "Не удалось сохранить: ",
            "Copied": "✔ Изображение скопировано в буфер обмена.",
            "Format": "Формат:",
        ],
        "uk": [
            "Title": "QRiFi – QR-код для Wi-Fi",
            "Ssid": "Назва мережі (SSID)",
            "Security": "Захист",
            "Wpa": "WPA / WPA2 / WPA3 (типово)",
            "Open": "Немає (відкрита мережа)",
            "Password": "Пароль",
            "Show": "Показати пароль",
            "Hidden": "Прихована мережа",
            "CardPw": "Пароль на картці",
            "CardHint": "Наведіть сюди камеру телефона, щоб підключитися",
            "CardTitle": "Ваш Wi-Fi",
            "Save": "Зберегти …",
            "Copy": "Копіювати",
            "Print": "Друк …",
            "Language": "Мова",
            "Appearance": "Вигляд",
            "FmtCardPng": "Картка – зображення PNG",
            "FmtCardSvg": "Картка – графіка SVG",
            "FmtQrPng": "Лише QR-код – зображення PNG",
            "FmtQrSvg": "Лише QR-код – графіка SVG",
            "NeedSsid": "Введіть назву мережі.",
            "NeedPw": "Введіть пароль Wi-Fi.",
            "ShortPw": "Примітка: паролі WPA мають щонайменше 8 символів. Перевірте.",
            "LongSsid": "Примітка: назва мережі має не більше 32 байтів. Перевірте.",
            "LongPw": "Примітка: паролі WPA мають не більше 63 символів. Перевірте.",
            "CopyFailed": "Не вдалося скопіювати.",
            "TooLong": "Дані задовгі для QR-коду.",
            "Ready": "Готово. Відскануйте код камерою телефона, щоб перевірити його.",
            "Saved": "Збережено в: ",
            "SaveFailed": "Не вдалося зберегти: ",
            "Copied": "✔ Зображення скопійовано в буфер обміну.",
            "Format": "Формат:",
        ],
        "ja": [
            "Title": "QRiFi – Wi-Fi QR コード",
            "Ssid": "ネットワーク名 (SSID)",
            "Security": "セキュリティ",
            "Wpa": "WPA / WPA2 / WPA3 (既定)",
            "Open": "なし (オープン ネットワーク)",
            "Password": "パスワード",
            "Show": "パスワードを表示",
            "Hidden": "非表示のネットワーク",
            "CardPw": "カードにパスワードを表示",
            "CardHint": "スマートフォンのカメラをここに向けて接続",
            "CardTitle": "Wi-Fi ネットワーク",
            "Save": "保存 …",
            "Copy": "コピー",
            "Print": "印刷 …",
            "Language": "言語",
            "Appearance": "外観",
            "FmtCardPng": "カード – PNG 画像",
            "FmtCardSvg": "カード – SVG グラフィック",
            "FmtQrPng": "QR コードのみ – PNG 画像",
            "FmtQrSvg": "QR コードのみ – SVG グラフィック",
            "NeedSsid": "ネットワーク名を入力してください。",
            "NeedPw": "Wi-Fi のパスワードを入力してください。",
            "ShortPw": "注意: WPA のパスワードは 8 文字以上です。確認してください。",
            "LongSsid": "注意: ネットワーク名は最大 32 バイトです。確認してください。",
            "LongPw": "注意: WPA のパスワードは最大 63 文字です。確認してください。",
            "CopyFailed": "コピーできませんでした。",
            "TooLong": "データが長すぎるため QR コードにできません。",
            "Ready": "完了しました。スマートフォンのカメラでコードを読み取って確認してください。",
            "Saved": "保存先: ",
            "SaveFailed": "保存できませんでした: ",
            "Copied": "✔ 画像をクリップボードにコピーしました。",
            "Format": "形式:",
        ],
        "ko": [
            "Title": "QRiFi – Wi-Fi QR 코드",
            "Ssid": "네트워크 이름(SSID)",
            "Security": "보안",
            "Wpa": "WPA / WPA2 / WPA3(기본값)",
            "Open": "없음(개방형 네트워크)",
            "Password": "비밀번호",
            "Show": "비밀번호 표시",
            "Hidden": "숨겨진 네트워크",
            "CardPw": "카드에 비밀번호 표시",
            "CardHint": "휴대폰 카메라를 여기에 대면 연결됩니다",
            "CardTitle": "Wi-Fi 네트워크",
            "Save": "저장 …",
            "Copy": "복사",
            "Print": "인쇄 …",
            "Language": "언어",
            "Appearance": "모양",
            "FmtCardPng": "카드 – PNG 이미지",
            "FmtCardSvg": "카드 – SVG 그래픽",
            "FmtQrPng": "QR 코드만 – PNG 이미지",
            "FmtQrSvg": "QR 코드만 – SVG 그래픽",
            "NeedSsid": "네트워크 이름을 입력하세요.",
            "NeedPw": "Wi-Fi 비밀번호를 입력하세요.",
            "ShortPw": "참고: WPA 비밀번호는 8자 이상입니다. 확인하세요.",
            "LongSsid": "참고: 네트워크 이름은 최대 32바이트입니다. 확인하세요.",
            "LongPw": "참고: WPA 비밀번호는 최대 63자입니다. 확인하세요.",
            "CopyFailed": "복사하지 못했습니다.",
            "TooLong": "데이터가 너무 길어 QR 코드로 만들 수 없습니다.",
            "Ready": "완료되었습니다. 휴대폰 카메라로 코드를 스캔해 테스트하세요.",
            "Saved": "저장 위치: ",
            "SaveFailed": "저장하지 못했습니다: ",
            "Copied": "✔ 이미지를 클립보드에 복사했습니다.",
            "Format": "형식:",
        ],
        "zh": [
            "Title": "QRiFi – Wi-Fi 二维码",
            "Ssid": "网络名称 (SSID)",
            "Security": "安全性",
            "Wpa": "WPA / WPA2 / WPA3 (默认)",
            "Open": "无 (开放网络)",
            "Password": "密码",
            "Show": "显示密码",
            "Hidden": "隐藏网络",
            "CardPw": "在卡片上显示密码",
            "CardHint": "将手机相机对准此处即可连接",
            "CardTitle": "您的 Wi-Fi",
            "Save": "保存 …",
            "Copy": "复制",
            "Print": "打印 …",
            "Language": "语言",
            "Appearance": "外观",
            "FmtCardPng": "卡片 – PNG 图片",
            "FmtCardSvg": "卡片 – SVG 图形",
            "FmtQrPng": "仅二维码 – PNG 图片",
            "FmtQrSvg": "仅二维码 – SVG 图形",
            "NeedSsid": "请输入网络名称。",
            "NeedPw": "请输入 Wi-Fi 密码。",
            "ShortPw": "注意：WPA 密码至少为 8 个字符。请检查。",
            "LongSsid": "注意：网络名称最多为 32 字节。请检查。",
            "LongPw": "注意：WPA 密码最多为 63 个字符。请检查。",
            "CopyFailed": "复制失败。",
            "TooLong": "数据太长，无法生成二维码。",
            "Ready": "完成。请用手机相机扫描二维码进行测试。",
            "Saved": "已保存到：",
            "SaveFailed": "保存失败：",
            "Copied": "✔ 图片已复制到剪贴板。",
            "Format": "格式：",
        ],
    ]

    static func t(_ key: String, _ lang: String) -> String {
        table[lang]?[key] ?? table["en"]?[key] ?? key
    }

    static func systemDefault() -> String {
        for pref in Locale.preferredLanguages {
            if let lang = translation(for: pref) { return lang }
        }
        return "en"
    }

    /// Translation for a system language such as "de-AT" or "zh-Hans-CN": Norwegian (no, nn) uses Bokmål;
    /// there is none for Traditional Chinese (Taiwan, Hong Kong, Macau), then nil
    static func translation(for tag: String) -> String? {
        let parts = tag.split(whereSeparator: { $0 == "-" || $0 == "_" }).map(String.init)
        guard var lang = parts.first?.lowercased() else { return nil }
        if lang == "no" || lang == "nn" { lang = "nb" }
        if lang == "zh" && parts.contains(where: { ["Hant", "TW", "HK", "MO"].contains($0) }) { return nil }
        return table[lang] != nil ? lang : nil
    }

    /// Self-test: every language has every text, and a theme name for each theme
    static func check() -> String? {
        let keys = Set(table["en"].map { Array($0.keys) } ?? [])
        for lang in languages {
            guard let texts = table[lang.code] else { return "\(lang.code): missing" }
            if Set(texts.keys) != keys { return "\(lang.code): keys differ from English" }
            if let empty = texts.first(where: { $0.value.isEmpty }) { return "\(lang.code): \(empty.key) is empty" }
            if themeNames[lang.code]?.count != themeCodes.count { return "\(lang.code): theme names" }
        }
        return table.count == languages.count ? nil : "table and language list differ"
    }
}

// MARK: - Model

/// Only language, theme and the "password on card" switch are stored (UserDefaults). WiFi data is never saved.
final class Model: ObservableObject {
    static let shared = Model()
    private let defaults = UserDefaults.standard

    @Published var language: String { didSet { defaults.set(language, forKey: "Language"); update() } }
    @Published var theme: String { didSet { defaults.set(theme, forKey: "Theme"); applyAppearance() } }
    @Published var ssid = "" { didSet { update() } }
    @Published var open = false { didSet { update() } }
    @Published var password = "" { didSet { update() } }
    @Published var showPassword = false
    @Published var hidden = false { didSet { update() } }
    @Published var cardPassword: Bool { didSet { defaults.set(cardPassword, forKey: "CardPassword") } }

    @Published private(set) var qr: QrCode?
    @Published private(set) var status = ""
    @Published private(set) var statusKind = 0   // 0 = info, 1 = ok, 2 = warning, 3 = error

    private init() {
        let d = UserDefaults.standard
        let lang = d.string(forKey: "Language") ?? ""
        language = L10n.table[lang] != nil ? lang : L10n.systemDefault()
        let th = d.string(forKey: "Theme") ?? "system"
        theme = L10n.themeCodes.contains(th) ? th : "system"
        cardPassword = d.object(forKey: "CardPassword") as? Bool ?? true
        update()
    }

    func t(_ key: String) -> String { L10n.t(key, language) }

    var themeNames: [String] { L10n.themeNames[language] ?? L10n.themeNames["en"]! }

    func applyAppearance() {
        switch theme {
        case "dark": NSApp?.appearance = NSAppearance(named: .darkAqua)
        case "light": NSApp?.appearance = NSAppearance(named: .aqua)
        default: NSApp?.appearance = nil
        }
    }

    private func setStatus(_ key: String, _ kind: Int, suffix: String = "") {
        status = t(key) + suffix
        statusKind = kind
    }

    func update() {
        qr = nil
        if ssid.isEmpty { setStatus("NeedSsid", 0); return }
        if !open && password.isEmpty { setStatus("NeedPw", 0); return }
        let payload = Wifi.payload(ssid: ssid, open: open, password: password, hidden: hidden)
        guard let code = QrCode(data: Array(payload.utf8)) else { setStatus("TooLong", 3); return }
        qr = code
        if ssid.utf8.count > 32 { setStatus("LongSsid", 2) }
        else if !open && password.utf8.count < 8 { setStatus("ShortPw", 2) }
        else if !open && password.utf8.count > 63 { setStatus("LongPw", 2) }
        else { setStatus("Ready", 1) }
    }

    /// The guest card as shown, saved, copied and printed
    var card: GuestCard {
        GuestCard(qr: qr, title: ssid.isEmpty ? t("CardTitle") : ssid, placeholder: ssid.isEmpty,
                  hint: t("CardHint"), label: t("Password"),
                  password: !open && cardPassword && !password.isEmpty ? password : nil,
                  svgFonts: L10n.svgFonts[language] ?? "")
    }

    private var safeFileName: String {
        let bad = CharacterSet(charactersIn: "/\\:*?\"<>|").union(.controlCharacters).union(.newlines)
        let cleaned = ssid.unicodeScalars.map { bad.contains($0) ? "_" : String($0) }.joined()
            .trimmingCharacters(in: .whitespaces)
        return cleaned.isEmpty ? "WLAN" : String(cleaned.prefix(100))
    }

    func save() {
        guard let qr = qr else { return }
        let card = self.card
        let panel = NSSavePanel()
        panel.title = t("Save").replacingOccurrences(of: "…", with: "").trimmingCharacters(in: .whitespaces)
        panel.nameFieldStringValue = "WLAN-\(safeFileName).png"
        panel.allowedContentTypes = [.png]
        panel.directoryURL = FileManager.default.urls(for: .desktopDirectory, in: .userDomainMask).first

        // Format choice: card or QR code only, each as PNG or SVG
        let popup = NSPopUpButton(frame: .zero, pullsDown: false)
        popup.addItems(withTitles: [t("FmtCardPng"), t("FmtCardSvg"), t("FmtQrPng"), t("FmtQrSvg")])
        let handler = FormatHandler(panel: panel)
        defer { withExtendedLifetime(handler) {} }   // must outlive the open panel
        popup.target = handler
        popup.action = #selector(FormatHandler.changed(_:))
        let label = NSTextField(labelWithString: t("Format"))
        let stack = NSStackView(views: [label, popup])
        stack.edgeInsets = NSEdgeInsets(top: 8, left: 8, bottom: 8, right: 8)
        panel.accessoryView = stack

        guard panel.runModal() == .OK, let url = panel.url else { return }
        let qrOnly = popup.indexOfSelectedItem >= 2
        do {
            if url.pathExtension.lowercased() == "svg" {
                try (qrOnly ? qr.svg() : card.svg()).write(to: url, atomically: true, encoding: .utf8)
            } else {
                guard let data = qrOnly ? qr.pngData(scale: 20) : card.pngData(scale: 2) else {
                    throw CocoaError(.fileWriteUnknown)
                }
                try data.write(to: url, options: .atomic)
            }
            setStatus("Saved", 1, suffix: url.path)
        } catch {
            setStatus("SaveFailed", 3, suffix: error.localizedDescription)
        }
    }

    func copy() {
        guard qr != nil else { return }
        guard let data = card.pngData(scale: 1) else { setStatus("CopyFailed", 3); return }
        let pb = NSPasteboard.general
        // The card contains the WiFi password: keep it on this Mac (no Universal Clipboard)
        // and mark it as confidential for clipboard managers (nspasteboard.org)
        pb.prepareForNewContents(with: .currentHostOnly)
        pb.setData(data, forType: .png)
        if let img = NSImage(data: data), let tiff = img.tiffRepresentation { pb.setData(tiff, forType: .tiff) }
        pb.setData(Data(), forType: NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType"))
        setStatus("Copied", 1)
    }

    /// Prints the card 12 cm wide, centred at the top of the page (vector output)
    func printCard() {
        guard qr != nil else { return }
        let card = self.card
        let width: CGFloat = 120 / 25.4 * 72
        let view = CardNSView(frame: NSRect(x: 0, y: 0, width: width, height: width * card.height / GuestCard.w))
        view.card = card
        let info = NSPrintInfo.shared.copy() as? NSPrintInfo ?? NSPrintInfo()
        info.isHorizontallyCentered = true
        info.isVerticallyCentered = false
        info.horizontalPagination = .fit
        info.verticalPagination = .fit
        let op = NSPrintOperation(view: view, printInfo: info)
        op.jobTitle = "QRiFi – \(ssid)"
        _ = op.run()
    }
}

/// Switches the save panel between PNG and SVG (entries 0/2 = PNG, 1/3 = SVG)
final class FormatHandler: NSObject {
    weak var panel: NSSavePanel?
    init(panel: NSSavePanel) { self.panel = panel }

    @objc func changed(_ sender: NSPopUpButton) {
        guard let panel = panel else { return }
        let svg = sender.indexOfSelectedItem % 2 == 1
        let type: UTType = svg ? .svg : .png
        panel.allowedContentTypes = [type]
        let base = (panel.nameFieldStringValue as NSString).deletingPathExtension
        panel.nameFieldStringValue = base + (svg ? ".svg" : ".png")
    }
}

// MARK: - Guest card

/// Name, hint, QR code and (optionally) the password, in card units (width 600) –
/// the same layout as the Windows app. Always dark on white: it gets printed, also in dark mode.
struct GuestCard {
    static let w: CGFloat = 600, pad: CGFloat = 44, radius: CGFloat = 28
    static let inner: CGFloat = w - 2 * pad
    static let titleY: CGFloat = 44, titleH: CGFloat = 52, hintY: CGFloat = 96, hintH: CGFloat = 30, qrY: CGFloat = 144
    static let sepY: CGFloat = qrY + inner + 22, labelY: CGFloat = sepY + 14, labelH: CGFloat = 26
    static let pwY: CGFloat = labelY + labelH, pwH: CGFloat = 36
    static let titleMax: CGFloat = 40, titleMin: CGFloat = 22, hintMax: CGFloat = 20, hintMin: CGFloat = 14
    static let labelSize: CGFloat = 18, pwSize: CGFloat = 26

    static let ink = NSColor(srgbRed: 29 / 255, green: 29 / 255, blue: 31 / 255, alpha: 1)
    static let sub = NSColor(srgbRed: 110 / 255, green: 110 / 255, blue: 115 / 255, alpha: 1)
    static let border = NSColor(srgbRed: 210 / 255, green: 210 / 255, blue: 215 / 255, alpha: 1)
    static let dash = NSColor(srgbRed: 199 / 255, green: 199 / 255, blue: 204 / 255, alpha: 1)
    static let empty = NSColor(srgbRed: 242 / 255, green: 242 / 255, blue: 247 / 255, alpha: 1)
    static let svgSansBase = "-apple-system, 'Helvetica Neue', 'Segoe UI', Arial, sans-serif"
    static let svgMono = "Menlo, Consolas, 'DejaVu Sans Mono', monospace"

    let qr: QrCode?
    let placeholder: Bool
    let title: String, titleSize: CGFloat
    let hint: String, hintSize: CGFloat
    let label: String
    let svgSans: String   // Japanese, Korean, Chinese: the language's fonts first
    let pwLines: [String]
    let height: CGFloat

    /// password == nil: no password on the card (open network or switched off)
    init(qr: QrCode?, title: String, placeholder: Bool, hint: String, label: String, password: String?, svgFonts: String = "") {
        self.qr = qr
        self.placeholder = placeholder
        self.label = label
        svgSans = svgFonts + GuestCard.svgSansBase
        let ft = GuestCard.fit(title, bold: true, max: GuestCard.titleMax, min: GuestCard.titleMin)
        self.title = ft.0
        titleSize = ft.1
        let fh = GuestCard.fit(hint, bold: false, max: GuestCard.hintMax, min: GuestCard.hintMin)
        self.hint = fh.0
        hintSize = fh.1
        var lines: [String] = []
        if let pw = password, !pw.isEmpty {
            var line = ""
            for ch in pw {
                let next = line + String(ch)
                if !line.isEmpty && GuestCard.width(next, GuestCard.mono(GuestCard.pwSize)) > GuestCard.inner {
                    lines.append(line)
                    line = String(ch)
                } else {
                    line = next
                }
            }
            if !line.isEmpty { lines.append(line) }
        }
        pwLines = lines
        height = lines.isEmpty ? GuestCard.qrY + GuestCard.inner + GuestCard.pad
                               : GuestCard.pwY + CGFloat(lines.count) * GuestCard.pwH + 36
    }

    static func sans(_ size: CGFloat, bold: Bool) -> NSFont { .systemFont(ofSize: size, weight: bold ? .bold : .regular) }
    static func mono(_ size: CGFloat) -> NSFont { .monospacedSystemFont(ofSize: size, weight: .bold) }

    static func width(_ s: String, _ font: NSFont) -> CGFloat {
        NSAttributedString(string: s, attributes: [.font: font]).size().width
    }

    /// Largest size at which the text fits; otherwise the smallest size, shortened with "…"
    static func fit(_ s: String, bold: Bool, max: CGFloat, min: CGFloat) -> (String, CGFloat) {
        var size = max
        while size >= min {
            if width(s, sans(size, bold: bold)) <= inner { return (s, size) }
            size -= 1
        }
        var chars = Array(s)
        while !chars.isEmpty {
            chars.removeLast()
            let t = String(chars) + "…"
            if width(t, sans(min, bold: bold)) <= inner { return (t, min) }
        }
        return ("…", min)
    }

    /// Draws the card with its top left corner at (ox, oy), `s` points per card unit.
    /// Needs a flipped current NSGraphicsContext.
    func draw(ox: CGFloat, oy: CGFloat, s: CGFloat) {
        let w = GuestCard.w, pad = GuestCard.pad, inner = GuestCard.inner
        let shape = NSBezierPath(roundedRect: NSRect(x: ox + s, y: oy + s, width: (w - 2) * s, height: (height - 2) * s),
                                 xRadius: GuestCard.radius * s, yRadius: GuestCard.radius * s)
        NSColor.white.setFill()
        shape.fill()
        GuestCard.border.setStroke()
        shape.lineWidth = max(1, 2 * s)
        shape.stroke()

        text(title, GuestCard.sans(titleSize * s, bold: true), placeholder ? GuestCard.sub : GuestCard.ink,
             ox, oy, GuestCard.titleY, GuestCard.titleH, s)
        text(hint, GuestCard.sans(hintSize * s, bold: false), GuestCard.sub, ox, oy, GuestCard.hintY, GuestCard.hintH, s)

        let area = NSRect(x: ox + pad * s, y: oy + GuestCard.qrY * s, width: inner * s, height: inner * s)
        if let qr = qr {
            let n = CGFloat(qr.size + 8)
            let m = area.width / n
            let path = NSBezierPath()
            for y in 0..<qr.size {
                for x in 0..<qr.size where qr.get(x, y) {
                    path.appendRect(NSRect(x: area.minX + (CGFloat(x) + 4) * m, y: area.minY + (CGFloat(y) + 4) * m,
                                           width: m, height: m))
                }
            }
            let ctx = NSGraphicsContext.current
            ctx?.shouldAntialias = false   // crisp module edges
            NSColor.black.setFill()
            path.fill()
            ctx?.shouldAntialias = true
        } else {
            GuestCard.empty.setFill()
            area.fill()
        }

        guard !pwLines.isEmpty else { return }
        let line = NSBezierPath()
        line.move(to: NSPoint(x: ox + pad * s, y: oy + GuestCard.sepY * s))
        line.line(to: NSPoint(x: ox + (w - pad) * s, y: oy + GuestCard.sepY * s))
        line.lineWidth = max(1, 2 * s)
        line.setLineDash([6 * s, 6 * s], count: 2, phase: 0)
        GuestCard.dash.setStroke()
        line.stroke()
        text(label, GuestCard.sans(GuestCard.labelSize * s, bold: false), GuestCard.sub,
             ox, oy, GuestCard.labelY, GuestCard.labelH, s)
        for (i, l) in pwLines.enumerated() {
            text(l, GuestCard.mono(GuestCard.pwSize * s), GuestCard.ink,
                 ox, oy, GuestCard.pwY + CGFloat(i) * GuestCard.pwH, GuestCard.pwH, s)
        }
    }

    private func text(_ str: String, _ font: NSFont, _ color: NSColor,
                      _ ox: CGFloat, _ oy: CGFloat, _ y: CGFloat, _ h: CGFloat, _ s: CGFloat) {
        let a = NSAttributedString(string: str, attributes: [.font: font, .foregroundColor: color])
        let size = a.size()
        a.draw(at: NSPoint(x: ox + (GuestCard.w * s - size.width) / 2, y: oy + y * s + (h * s - size.height) / 2))
    }

    func pngData(scale: CGFloat) -> Data? {
        let pw = Int((GuestCard.w * scale).rounded(.up)), ph = Int((height * scale).rounded(.up))
        guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pw, pixelsHigh: ph, bitsPerSample: 8,
                                         samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                         colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0),
              let base = NSGraphicsContext(bitmapImageRep: rep) else { return nil }
        let cg = base.cgContext
        cg.translateBy(x: 0, y: CGFloat(ph))
        cg.scaleBy(x: 1, y: -1)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: cg, flipped: true)
        NSColor.white.setFill()
        NSRect(x: 0, y: 0, width: pw, height: ph).fill()
        draw(ox: 0, oy: 0, s: scale)
        NSGraphicsContext.restoreGraphicsState()
        return rep.representation(using: .png, properties: [:])
    }

    /// XML-safe: escape special characters, drop control characters that XML forbids
    static func xml(_ s: String) -> String {
        var out = ""
        for u in s.unicodeScalars {
            if u.value < 0x20 && u != "\t" { continue }
            if u.value == 0xFFFE || u.value == 0xFFFF { continue }
            switch u {
            case "&": out += "&amp;"
            case "<": out += "&lt;"
            case ">": out += "&gt;"
            case "\"": out += "&quot;"
            default: out.unicodeScalars.append(u)
            }
        }
        return out
    }

    private static func num(_ v: CGFloat) -> String { String(format: "%.6g", locale: Locale(identifier: "en_US_POSIX"), Double(v)) }

    private static func svgText(_ t: String, _ family: String, _ weight: Int, _ size: CGFloat,
                                _ hex: String, _ y: CGFloat, _ h: CGFloat) -> String {
        "<text x=\"\(num(w / 2))\" y=\"\(num(y + h / 2))\" font-family=\"\(family)\" font-weight=\"\(weight)\" " +
        "font-size=\"\(num(size))\" fill=\"#\(hex)\" text-anchor=\"middle\" dominant-baseline=\"central\" " +
        "xml:space=\"preserve\">\(xml(t))</text>\n"
    }

    func svg() -> String {
        let w = GuestCard.w, pad = GuestCard.pad
        var s = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
        s += "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 \(GuestCard.num(w)) \(GuestCard.num(height))\" " +
             "width=\"100mm\" height=\"\(String(format: "%.2f", locale: Locale(identifier: "en_US_POSIX"), Double(100 * height / w)))mm\">\n"
        s += "<rect x=\"1\" y=\"1\" width=\"\(GuestCard.num(w - 2))\" height=\"\(GuestCard.num(height - 2))\" " +
             "rx=\"\(GuestCard.num(GuestCard.radius))\" fill=\"#fff\" stroke=\"#D2D2D7\" stroke-width=\"2\"/>\n"
        s += GuestCard.svgText(title, svgSans, 700, titleSize, "1D1D1F", GuestCard.titleY, GuestCard.titleH)
        s += GuestCard.svgText(hint, svgSans, 400, hintSize, "6E6E73", GuestCard.hintY, GuestCard.hintH)
        if let qr = qr {
            var d = ""
            for y in 0..<qr.size {
                for x in 0..<qr.size where qr.get(x, y) { d += "M\(x + 4),\(y + 4)h1v1h-1z" }
            }
            s += "<g transform=\"translate(\(GuestCard.num(pad)),\(GuestCard.num(GuestCard.qrY))) " +
                 "scale(\(GuestCard.num(GuestCard.inner / CGFloat(qr.size + 8))))\" shape-rendering=\"crispEdges\">" +
                 "<path d=\"\(d)\" fill=\"#000\"/></g>\n"
        }
        if !pwLines.isEmpty {
            s += "<line x1=\"\(GuestCard.num(pad))\" y1=\"\(GuestCard.num(GuestCard.sepY))\" x2=\"\(GuestCard.num(w - pad))\" " +
                 "y2=\"\(GuestCard.num(GuestCard.sepY))\" stroke=\"#C7C7CC\" stroke-width=\"2\" stroke-dasharray=\"6 6\"/>\n"
            s += GuestCard.svgText(label, svgSans, 400, GuestCard.labelSize, "6E6E73", GuestCard.labelY, GuestCard.labelH)
            for (i, l) in pwLines.enumerated() {
                s += GuestCard.svgText(l, GuestCard.svgMono, 700, GuestCard.pwSize, "1D1D1F",
                                       GuestCard.pwY + CGFloat(i) * GuestCard.pwH, GuestCard.pwH)
            }
        }
        return s + "</svg>\n"
    }
}

/// Draws the card scaled to its own width (preview and printing)
final class CardNSView: NSView {
    var card: GuestCard? { didSet { needsDisplay = true } }
    override var isFlipped: Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        guard let card = card else { return }
        card.draw(ox: 0, oy: 0, s: bounds.width / GuestCard.w)
    }
}

struct CardPreview: NSViewRepresentable {
    let card: GuestCard

    func makeNSView(context: Context) -> CardNSView {
        let v = CardNSView()
        v.card = card
        return v
    }

    func updateNSView(_ v: CardNSView, context: Context) { v.card = card }
}

// MARK: - UI

struct ContentView: View {
    @ObservedObject var m = Model.shared

    private func t(_ key: String) -> String { m.t(key) }

    private var statusColor: Color {
        [Color.secondary, Color.green, Color.orange, Color.red][m.statusKind]
    }

    var body: some View {
        let card = m.card
        HStack(spacing: 0) {
            Form {
                Section {
                    TextField(t("Ssid"), text: $m.ssid)
                    Picker(t("Security"), selection: $m.open) {
                        Text(t("Wpa")).tag(false)
                        Text(t("Open")).tag(true)
                    }
                    Group {
                        if m.showPassword {
                            TextField(t("Password"), text: $m.password)
                        } else {
                            SecureField(t("Password"), text: $m.password)
                        }
                    }
                    .disabled(m.open)
                    Toggle(t("Show"), isOn: $m.showPassword)
                        .disabled(m.open)
                }
                Section {
                    Toggle(t("Hidden"), isOn: $m.hidden)
                    Toggle(t("CardPw"), isOn: $m.cardPassword)
                        .disabled(m.open)
                } footer: {
                    Text(m.status)
                        .font(.callout)
                        .foregroundColor(statusColor)
                        .fixedSize(horizontal: false, vertical: true)
                        .textSelection(.enabled)
                }
            }
            .formStyle(.grouped)
            .frame(width: 360)

            ZStack {
                Color(nsColor: .underPageBackgroundColor)
                CardPreview(card: card)
                    .aspectRatio(GuestCard.w / card.height, contentMode: .fit)
                    .shadow(color: .black.opacity(0.18), radius: 14, y: 6)
                    .padding(36)
            }
        }
        .frame(width: 940, height: 640)
        .navigationTitle(t("Title"))
        .toolbar {
            ToolbarItemGroup(placement: .primaryAction) {
                Button { m.copy() } label: { Label(t("Copy"), systemImage: "doc.on.doc") }
                    .help(t("Copy"))
                    .keyboardShortcut("c", modifiers: [.command, .shift])
                    .disabled(m.qr == nil)
                Button { m.printCard() } label: { Label(t("Print"), systemImage: "printer") }
                    .help(t("Print"))
                    .disabled(m.qr == nil)
                Button { m.save() } label: { Text(t("Save")).bold() }
                    .buttonStyle(.borderedProminent)
                    .tint(Color(red: 79 / 255, green: 70 / 255, blue: 229 / 255))
                    .keyboardShortcut("s", modifiers: .command)
                    .disabled(m.qr == nil)
            }
        }
        .onAppear { m.applyAppearance() }
    }
}

/// Language and appearance live in the standard Settings window (QRiFi → Settings…, ⌘,)
struct SettingsView: View {
    @ObservedObject var m = Model.shared

    private var appVersion: String {
        Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.2.0"
    }

    var body: some View {
        Form {
            Picker(m.t("Language"), selection: $m.language) {
                ForEach(L10n.languages) { lang in Text(lang.name).tag(lang.code) }
            }
            Picker(m.t("Appearance"), selection: $m.theme) {
                ForEach(Array(L10n.themeCodes.enumerated()), id: \.offset) { index, code in
                    Text(m.themeNames[index]).tag(code)
                }
            }
            Text("QRiFi \(appVersion)  ·  © 2026 René Leitner")
                .font(.caption)
                .foregroundColor(.secondary)
        }
        .formStyle(.grouped)
        .frame(width: 380)
        .fixedSize()
    }
}

// MARK: - App

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
}

struct QRiFiApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var appDelegate

    var body: some Scene {
        WindowGroup {
            ContentView()
        }
        .windowResizability(.contentSize)
        .commands {
            CommandGroup(replacing: .newItem) {}
            CommandGroup(replacing: .printItem) {
                Button(Model.shared.t("Print")) { Model.shared.printCard() }
                    .keyboardShortcut("p", modifiers: .command)
            }
        }

        Settings {
            SettingsView()
        }
    }
}

@main
enum Entry {
    static func main() {
        let args = CommandLine.arguments
        if args.count == 3 && args[1] == "--selftest" {
            exit(SelfTest.run(args[2]))
        }
        QRiFiApp.main()
    }
}
