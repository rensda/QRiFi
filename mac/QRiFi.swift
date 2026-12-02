// QRiFi – WiFi QR code generator for macOS (SwiftUI, macOS 13+, Apple Silicon)
// Copyright © 2026 René Leitner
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
        let passed = ok == cases && cases > 0
        print("\(passed ? "OK" : "FAILED") \(ok)/\(cases)")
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
    static let languages = [Lang(code: "en", name: "English"), Lang(code: "de", name: "Deutsch")]
    static let themeCodes = ["system", "light", "dark"]
    static let themeNames: [String: [String]] = [
        "en": ["System", "Light", "Dark"],
        "de": ["System", "Hell", "Dunkel"],
    ]

    static let table: [String: [String: String]] = [
        "en": [
            "Title": "QRiFi – WiFi QR Code",
            "Ssid": "Network name (SSID)",
            "Security": "Security",
            "Wpa": "WPA / WPA2 / WPA3 (default)",
            "Open": "None (open network)",
            "Password": "Password",
            "Show": "Show password",
            "Hidden": "Hidden network",
            "Save": "Save …",
            "Copy": "Copy to clipboard",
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
        "de": [
            "Title": "QRiFi – WLAN-QR-Code",
            "Ssid": "WLAN-Name (SSID)",
            "Security": "Verschlüsselung",
            "Wpa": "WPA / WPA2 / WPA3 (Standard)",
            "Open": "Keine (offenes WLAN)",
            "Password": "Passwort",
            "Show": "Passwort anzeigen",
            "Hidden": "Verstecktes WLAN",
            "Save": "Speichern …",
            "Copy": "In die Zwischenablage kopieren",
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
    ]

    static func t(_ key: String, _ lang: String) -> String {
        table[lang]?[key] ?? table["en"]?[key] ?? key
    }

    static func systemDefault() -> String {
        for pref in Locale.preferredLanguages {
            let code = String(pref.prefix(2))
            if table[code] != nil { return code }
        }
        return "en"
    }
}

// MARK: - Model

/// Only language and theme are stored (UserDefaults). WiFi data is never saved.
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

    @Published private(set) var qr: QrCode?
    @Published private(set) var status = ""
    @Published private(set) var statusKind = 0   // 0 = info, 1 = ok, 2 = warning, 3 = error

    private init() {
        let d = UserDefaults.standard
        let lang = d.string(forKey: "Language") ?? ""
        language = L10n.table[lang] != nil ? lang : L10n.systemDefault()
        let th = d.string(forKey: "Theme") ?? "system"
        theme = L10n.themeCodes.contains(th) ? th : "system"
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

    private var safeFileName: String {
        let bad = CharacterSet(charactersIn: "/\\:*?\"<>|").union(.controlCharacters).union(.newlines)
        let cleaned = ssid.unicodeScalars.map { bad.contains($0) ? "_" : String($0) }.joined()
            .trimmingCharacters(in: .whitespaces)
        return cleaned.isEmpty ? "WLAN" : String(cleaned.prefix(100))
    }

    func save() {
        guard let qr = qr else { return }
        let panel = NSSavePanel()
        panel.title = t("Save").replacingOccurrences(of: " …", with: "")
        panel.nameFieldStringValue = "WLAN-\(safeFileName).png"
        panel.allowedContentTypes = [.png]
        panel.directoryURL = FileManager.default.urls(for: .desktopDirectory, in: .userDomainMask).first

        // Format choice: PNG or SVG
        let popup = NSPopUpButton(frame: .zero, pullsDown: false)
        popup.addItems(withTitles: ["PNG", "SVG"])
        let handler = FormatHandler(panel: panel)
        defer { withExtendedLifetime(handler) {} }   // must outlive the open panel
        popup.target = handler
        popup.action = #selector(FormatHandler.changed(_:))
        let label = NSTextField(labelWithString: t("Format"))
        let stack = NSStackView(views: [label, popup])
        stack.edgeInsets = NSEdgeInsets(top: 8, left: 8, bottom: 8, right: 8)
        panel.accessoryView = stack

        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            if url.pathExtension.lowercased() == "svg" {
                try qr.svg().write(to: url, atomically: true, encoding: .utf8)
            } else {
                guard let data = qr.pngData(scale: 20) else { throw CocoaError(.fileWriteUnknown) }
                try data.write(to: url, options: .atomic)
            }
            setStatus("Saved", 1, suffix: url.path)
        } catch {
            setStatus("SaveFailed", 3, suffix: error.localizedDescription)
        }
    }

    func copy() {
        guard let qr = qr else { return }
        guard let data = qr.pngData(scale: 10) else { setStatus("CopyFailed", 3); return }
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setData(data, forType: .png)
        if let img = NSImage(data: data), let tiff = img.tiffRepresentation { pb.setData(tiff, forType: .tiff) }
        setStatus("Copied", 1)
    }
}

/// Switches the save panel between PNG and SVG
final class FormatHandler: NSObject {
    weak var panel: NSSavePanel?
    init(panel: NSSavePanel) { self.panel = panel }

    @objc func changed(_ sender: NSPopUpButton) {
        guard let panel = panel else { return }
        let svg = sender.indexOfSelectedItem == 1
        let type: UTType = svg ? .svg : .png
        panel.allowedContentTypes = [type]
        let base = (panel.nameFieldStringValue as NSString).deletingPathExtension
        panel.nameFieldStringValue = base + (svg ? ".svg" : ".png")
    }
}

// MARK: - UI

/// Always black on white with quiet zone – also in dark mode
struct QrView: View {
    let qr: QrCode?

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 8).fill(Color.white)
            RoundedRectangle(cornerRadius: 8).stroke(Color.secondary.opacity(0.35))
            if let qr = qr, let img = qr.cgImage(scale: 1) {
                Image(decorative: img, scale: 1)
                    .interpolation(.none)
                    .resizable()
                    .aspectRatio(1, contentMode: .fit)
                    .padding(12)
            }
        }
        .frame(width: 400, height: 400)
    }
}

struct ContentView: View {
    @ObservedObject var m = Model.shared

    private func t(_ key: String) -> String { m.t(key) }

    private var statusColor: Color {
        [Color.secondary, Color.green, Color.orange, Color.red][m.statusKind]
    }

    private var appVersion: String {
        Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.0.0"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(alignment: .top, spacing: 20) {
                VStack(alignment: .leading, spacing: 8) {
                    Text(t("Ssid"))
                    TextField("", text: $m.ssid)
                        .textFieldStyle(.roundedBorder)

                    Text(t("Security")).padding(.top, 6)
                    Picker("", selection: $m.open) {
                        Text(t("Wpa")).tag(false)
                        Text(t("Open")).tag(true)
                    }
                    .labelsHidden()

                    Text(t("Password")).padding(.top, 6)
                    Group {
                        if m.showPassword {
                            TextField("", text: $m.password)
                        } else {
                            SecureField("", text: $m.password)
                        }
                    }
                    .textFieldStyle(.roundedBorder)
                    .disabled(m.open)

                    Toggle(t("Show"), isOn: $m.showPassword)
                        .disabled(m.open)
                    Toggle(t("Hidden"), isOn: $m.hidden)

                    Button {
                        m.save()
                    } label: {
                        Text(t("Save")).bold().frame(maxWidth: .infinity)
                    }
                    .buttonStyle(.borderedProminent)
                    .tint(Color(red: 79 / 255, green: 70 / 255, blue: 229 / 255))
                    .controlSize(.large)
                    .keyboardShortcut("s", modifiers: .command)
                    .disabled(m.qr == nil)
                    .padding(.top, 14)

                    Button {
                        m.copy()
                    } label: {
                        Text(t("Copy")).frame(maxWidth: .infinity)
                    }
                    .controlSize(.large)
                    .keyboardShortcut("c", modifiers: [.command, .shift])
                    .disabled(m.qr == nil)

                    Text(m.status)
                        .font(.callout)
                        .foregroundColor(statusColor)
                        .fixedSize(horizontal: false, vertical: true)
                        .textSelection(.enabled)
                        .padding(.top, 6)
                    Spacer(minLength: 0)
                }
                .frame(width: 300)

                QrView(qr: m.qr)
            }

            HStack {
                Picker("", selection: $m.language) {
                    ForEach(L10n.languages) { lang in Text(lang.name).tag(lang.code) }
                }
                .labelsHidden()
                .frame(width: 130)
                Picker("", selection: $m.theme) {
                    ForEach(Array(L10n.themeCodes.enumerated()), id: \.offset) { index, code in
                        Text(m.themeNames[index]).tag(code)
                    }
                }
                .labelsHidden()
                .frame(width: 120)
                Spacer()
                Text("QRiFi \(appVersion)  ·  © 2026 René Leitner")
                    .help("Copyright © 2026 René Leitner")
                    .font(.caption)
                    .foregroundColor(.secondary)
            }
        }
        .padding(20)
        .fixedSize()
        .navigationTitle(t("Title"))
        .onAppear { m.applyAppearance() }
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
