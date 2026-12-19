import AppKit
import ApplicationServices
import Carbon
import CoreGraphics
import Foundation

func attr(_ element: AXUIElement, _ name: String) -> AnyObject? {
    var value: CFTypeRef?
    return AXUIElementCopyAttributeValue(element, name as CFString, &value) == .success ? value : nil
}

func str(_ element: AXUIElement, _ name: String) -> String {
    attr(element, name).map { "\($0)" } ?? ""
}

func frame(_ element: AXUIElement) -> (Double, Double, Double, Double)? {
    guard let position = attr(element, kAXPositionAttribute),
          let size = attr(element, kAXSizeAttribute) else { return nil }
    var point = CGPoint.zero
    var value = CGSize.zero
    AXValueGetValue(position as! AXValue, .cgPoint, &point)
    AXValueGetValue(size as! AXValue, .cgSize, &value)
    return (point.x, point.y, value.width, value.height)
}

func allWindows(_ pid: pid_t) -> [AXUIElement] {
    let app = AXUIElementCreateApplication(pid)
    return attr(app, kAXWindowsAttribute) as? [AXUIElement] ?? []
}

func findElement(_ element: AXUIElement, role: String?, title: String, depth: Int = 0) -> AXUIElement? {
    if depth > 60 { return nil }
    let elementRole = str(element, kAXRoleAttribute)
    let elementTitle = str(element, kAXTitleAttribute)
    if (role == nil || elementRole == role) && elementTitle == title {
        return element
    }
    if let children = attr(element, kAXChildrenAttribute) as? [AXUIElement] {
        for child in children {
            if let found = findElement(child, role: role, title: title, depth: depth + 1) {
                return found
            }
        }
    }
    return nil
}

func findAnywhere(_ pid: pid_t, role: String?, title: String) -> AXUIElement? {
    for window in allWindows(pid) {
        if let found = findElement(window, role: role, title: title) {
            return found
        }
    }
    return nil
}

func activate(_ pid: pid_t) {
    let app = AXUIElementCreateApplication(pid)
    AXUIElementSetAttributeValue(app, kAXFrontmostAttribute as CFString, kCFBooleanTrue)
    usleep(150_000)
}

func postMouse(_ type: CGEventType, _ x: Double, _ y: Double, _ button: CGMouseButton = .left, clicks: Int64 = 1) {
    let source = CGEventSource(stateID: .hidSystemState)
    let event = CGEvent(mouseEventSource: source, mouseType: type, mouseCursorPosition: CGPoint(x: x, y: y), mouseButton: button)!
    event.setIntegerValueField(.mouseEventClickState, value: clicks)
    event.post(tap: .cghidEventTap)
    usleep(70_000)
}

func click(_ x: Double, _ y: Double, right: Bool = false, count: Int = 1) {
    let down: CGEventType = right ? .rightMouseDown : .leftMouseDown
    let up: CGEventType = right ? .rightMouseUp : .leftMouseUp
    let button: CGMouseButton = right ? .right : .left
    postMouse(.mouseMoved, x, y, button)
    for index in 1...count {
        postMouse(down, x, y, button, clicks: Int64(index))
        postMouse(up, x, y, button, clicks: Int64(index))
    }
    usleep(120_000)
}

func parseFlags(_ raw: String?) -> CGEventFlags {
    guard let raw, !raw.isEmpty else { return [] }
    var flags: CGEventFlags = []
    for part in raw.split(separator: ",") {
        switch part {
        case "cmd": flags.insert(.maskCommand)
        case "shift": flags.insert(.maskShift)
        case "alt": flags.insert(.maskAlternate)
        case "ctrl": flags.insert(.maskControl)
        case "fn": flags.insert(.maskSecondaryFn)
        default: break
        }
    }
    return flags
}

func postKey(_ code: CGKeyCode, flags: CGEventFlags) {
    let source = CGEventSource(stateID: .hidSystemState)
    let down = CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: true)!
    down.flags = flags
    down.post(tap: .cghidEventTap)
    usleep(55_000)
    let up = CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: false)!
    up.flags = flags
    up.post(tap: .cghidEventTap)
    usleep(85_000)
}

func fastKey(_ code: CGKeyCode, flags: CGEventFlags = []) {
    let source = CGEventSource(stateID: .hidSystemState)
    let down = CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: true)!
    down.flags = flags
    down.post(tap: .cghidEventTap)
    usleep(6_000)
    let up = CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: false)!
    up.flags = flags
    up.post(tap: .cghidEventTap)
    usleep(2_000)
}

func hasPopupWindow(_ pid: pid_t, minWidth: Double = 100, minHeight: Double = 24, maxHeight: Double = 600) -> Bool {
    for window in allWindows(pid) {
        if str(window, kAXTitleAttribute).isEmpty,
           let (_, _, width, height) = frame(window),
           width >= minWidth, height >= minHeight, height <= maxHeight {
            return true
        }
    }
    return false
}

func percentile(_ sorted: [Double], _ p: Double) -> Double {
    guard !sorted.isEmpty else { return 0 }
    let index = max(0, min(sorted.count - 1, Int(ceil(Double(sorted.count) * p)) - 1))
    return sorted[index]
}

func hasBreakpointRow(_ element: AXUIElement, depth: Int = 0) -> Bool {
    if depth > 60 { return false }
    if str(element, kAXRoleAttribute) == "AXRow" &&
        str(element, kAXTitleAttribute).contains("BreakpointItemViewModel") {
        return true
    }
    if let children = attr(element, kAXChildrenAttribute) as? [AXUIElement] {
        for child in children where hasBreakpointRow(child, depth: depth + 1) {
            return true
        }
    }
    return false
}

func appHasBreakpointRow(_ pid: pid_t) -> Bool {
    for window in allWindows(pid) where hasBreakpointRow(window) {
        return true
    }
    return false
}

func postMouseFast(_ type: CGEventType, _ x: Double, _ y: Double, _ button: CGMouseButton = .left) {
    let source = CGEventSource(stateID: .hidSystemState)
    let event = CGEvent(mouseEventSource: source, mouseType: type,
                        mouseCursorPosition: CGPoint(x: x, y: y), mouseButton: button)!
    event.post(tap: .cghidEventTap)
}

func postMouseToPid(_ pid: pid_t, _ type: CGEventType, _ x: Double, _ y: Double, _ button: CGMouseButton = .left) {
    let source = CGEventSource(stateID: .hidSystemState)
    let event = CGEvent(mouseEventSource: source, mouseType: type,
                        mouseCursorPosition: CGPoint(x: x, y: y), mouseButton: button)!
    event.postToPid(pid)
}

func typeText(_ text: String) {
    let source = CGEventSource(stateID: .hidSystemState)
    for character in text {
        let units = Array(String(character).utf16)
        let down = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: true)!
        down.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units)
        down.post(tap: .cghidEventTap)
        usleep(35_000)
        let up = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: false)!
        up.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units)
        up.post(tap: .cghidEventTap)
        usleep(45_000)
    }
}

func typeAscii(_ text: String) {
    let shifted: [Character: (CGKeyCode, Bool)] = [
        "A": (0, true), "S": (1, true), "D": (2, true), "F": (3, true),
        "H": (4, true), "G": (5, true), "Z": (6, true), "X": (7, true),
        "C": (8, true), "V": (9, true), "B": (11, true), "Q": (12, true),
        "W": (13, true), "E": (14, true), "R": (15, true), "Y": (16, true),
        "T": (17, true), "O": (31, true), "U": (32, true), "I": (34, true),
        "P": (35, true), "L": (37, true), "J": (38, true), "K": (40, true),
        "N": (45, true), "M": (46, true),
        "~": (50, true), "!": (18, true), "@": (19, true), "#": (20, true),
        "$": (21, true), "%": (23, true), "^": (22, true), "&": (26, true),
        "*": (28, true), "(": (25, true), ")": (29, true), "_": (27, true),
        "+": (24, true), "{": (33, true), "}": (30, true), "|": (42, true),
        ":": (41, true), "\"": (39, true), "<": (43, true), ">": (47, true),
        "?": (44, true)
    ]
    let plain: [Character: CGKeyCode] = [
        "a": 0, "s": 1, "d": 2, "f": 3, "h": 4, "g": 5, "z": 6, "x": 7,
        "c": 8, "v": 9, "b": 11, "q": 12, "w": 13, "e": 14, "r": 15,
        "y": 16, "t": 17, "1": 18, "2": 19, "3": 20, "4": 21, "6": 22,
        "5": 23, "=": 24, "9": 25, "7": 26, "-": 27, "8": 28, "0": 29,
        "]": 30, "o": 31, "u": 32, "[": 33, "i": 34, "p": 35, "l": 37,
        "j": 38, "'": 39, "k": 40, ";": 41, "\\": 42, ",": 43, "/": 44,
        "n": 45, "m": 46, ".": 47, "`": 50, " ": 49, "\n": 36, "\t": 48
    ]
    for character in text {
        if let (code, _) = shifted[character] {
            postKey(code, flags: .maskShift)
        } else if let code = plain[character] {
            postKey(code, flags: [])
        }
    }
}

func paste(_ text: String) {
    let pasteboard = NSPasteboard.general
    pasteboard.clearContents()
    pasteboard.setString(text, forType: .string)
    usleep(120_000)
    postKey(9, flags: .maskCommand)
    usleep(180_000)
}

func selectInputSource(_ id: String) -> Bool {
    let filter = [kTISPropertyInputSourceID as String: id] as CFDictionary
    guard let list = TISCreateInputSourceList(filter, false)?.takeRetainedValue() as? [TISInputSource],
          let source = list.first else { return false }
    return TISSelectInputSource(source) == noErr
}

func currentInputSource() -> String {
    guard let source = TISCopyCurrentKeyboardInputSource()?.takeRetainedValue(),
          let pointer = TISGetInputSourceProperty(source, kTISPropertyInputSourceID) else { return "" }
    return Unmanaged<CFString>.fromOpaque(pointer).takeUnretainedValue() as String
}

func emitJSON(_ object: [String: Any], prefix: String) {
    if let data = try? JSONSerialization.data(withJSONObject: object, options: []),
       let text = String(data: data, encoding: .utf8) {
        print("\(prefix) \(text)")
        fflush(stdout)
    }
}

func dumpTree(_ element: AXUIElement, depth: Int) {
    if depth > 60 { return }
    var object: [String: Any] = [
        "depth": depth,
        "role": str(element, kAXRoleAttribute),
        "title": str(element, kAXTitleAttribute),
        "value": str(element, kAXValueAttribute),
        "description": str(element, kAXDescriptionAttribute),
        "help": str(element, kAXHelpAttribute)
    ]
    if let (x, y, width, height) = frame(element) {
        object["x"] = x
        object["y"] = y
        object["width"] = width
        object["height"] = height
    }
    emitJSON(object, prefix: "AX")
    if let children = attr(element, kAXChildrenAttribute) as? [AXUIElement] {
        for child in children {
            dumpTree(child, depth: depth + 1)
        }
    }
}

func collectStaticTexts(_ element: AXUIElement, into output: inout [String], depth: Int = 0) {
    if depth > 60 { return }
    if str(element, kAXRoleAttribute) == "AXStaticText" {
        let value = str(element, kAXValueAttribute)
        if !value.isEmpty { output.append(value) }
    }
    if let children = attr(element, kAXChildrenAttribute) as? [AXUIElement] {
        for child in children {
            collectStaticTexts(child, into: &output, depth: depth + 1)
        }
    }
}

func collectAllTexts(_ element: AXUIElement, into output: inout [String], depth: Int = 0) {
    if depth > 60 { return }
    let value = str(element, kAXValueAttribute)
    let title = str(element, kAXTitleAttribute)
    if !value.isEmpty { output.append(value) }
    if !title.isEmpty { output.append(title) }
    if let children = attr(element, kAXChildrenAttribute) as? [AXUIElement] {
        for child in children {
            collectAllTexts(child, into: &output, depth: depth + 1)
        }
    }
}

func dumpAll(_ pid: pid_t) {
    for window in allWindows(pid) {
        dumpTree(window, depth: 0)
    }
}

guard AXIsProcessTrusted() else {
    print("ERROR=AX_NOT_TRUSTED")
    exit(3)
}

guard CommandLine.arguments.count >= 3 else {
    print("ERROR=usage helper pid script")
    exit(2)
}

let pid = pid_t(CommandLine.arguments[1])!
let scriptPath = CommandLine.arguments[2]
guard let script = try? String(contentsOfFile: scriptPath, encoding: .utf8) else {
    print("ERROR=script_read_failed")
    exit(2)
}

func decodeBase64(_ value: String) -> String {
    guard let data = Data(base64Encoded: value), let text = String(data: data, encoding: .utf8) else { return "" }
    return text
}

for rawLine in script.split(separator: "\n", omittingEmptySubsequences: true) {
    let line = String(rawLine)
    if line.hasPrefix("#") { continue }
    let parts = line.split(separator: " ", omittingEmptySubsequences: true).map(String.init)
    guard let command = parts.first else { continue }
    switch command {
    case "activate":
        activate(pid)
    case "click":
        click(Double(parts[1])!, Double(parts[2])!)
    case "rightclick":
        click(Double(parts[1])!, Double(parts[2])!, right: true)
    case "dblclick":
        click(Double(parts[1])!, Double(parts[2])!, count: 2)
    case "move":
        postMouse(.mouseMoved, Double(parts[1])!, Double(parts[2])!)
        usleep(80_000)
    case "key":
        let code = CGKeyCode(UInt16(parts[1])!)
        let flags = parseFlags(parts.count > 2 ? parts[2] : nil)
        postKey(code, flags: flags)
    case "type":
        typeText(decodeBase64(parts[1]))
    case "typeascii":
        typeAscii(decodeBase64(parts[1]))
    case "measurecompletion":
        // 假定编辑器已聚焦在前缀 `u` 末尾、无补全窗口，循环输入 `s` -> 等待补全窗口出现 -> Esc/退格复位。
        let count = parts.count > 1 ? Int(parts[1]) ?? 20 : 20
        var samples: [Double] = []
        for _ in 0..<count {
            if hasPopupWindow(pid) {
                fastKey(53)
                usleep(120_000)
            }
            let start = DispatchTime.now().uptimeNanoseconds
            let source = CGEventSource(stateID: .hidSystemState)
            let down = CGEvent(keyboardEventSource: source, virtualKey: 1, keyDown: true)!
            down.post(tap: .cghidEventTap)
            let up = CGEvent(keyboardEventSource: source, virtualKey: 1, keyDown: false)!
            up.post(tap: .cghidEventTap)
            var seen = false
            let deadline = DispatchTime.now().uptimeNanoseconds + 1_000_000_000
            while DispatchTime.now().uptimeNanoseconds < deadline {
                if hasPopupWindow(pid) {
                    seen = true
                    break
                }
                usleep(1_500)
            }
            let elapsed = Double(DispatchTime.now().uptimeNanoseconds - start) / 1_000_000.0
            if seen {
                samples.append(elapsed)
            }
            fastKey(53)
            let closeDeadline = Date().addingTimeInterval(0.5)
            while Date() < closeDeadline {
                if !hasPopupWindow(pid) { break }
                usleep(2_000)
            }
            fastKey(51)
            usleep(140_000)
        }
        let sorted = samples.sorted()
        let p50 = percentile(sorted, 0.50)
        let p95 = percentile(sorted, 0.95)
        let maxValue = sorted.last ?? 0
        print("COMPLETION_SAMPLES=\(samples.map { String(format: "%.1f", $0) }.joined(separator: ","))")
        print("COMPLETION_COUNT=\(samples.count) P50=\(String(format: "%.2f", p50)) P95=\(String(format: "%.2f", p95)) MAX=\(String(format: "%.2f", maxValue))")
        fflush(stdout)
    case "measuremenu":
        // measuremenu x y count：重复右键给定坐标，测量到上下文菜单窗口出现的本地首帧耗时。
        let x = Double(parts[1])!
        let y = Double(parts[2])!
        let count = Int(parts[3]) ?? 20
        var samples: [Double] = []
        for _ in 0..<count {
            if hasPopupWindow(pid, minWidth: 200, minHeight: 80, maxHeight: 800) {
                fastKey(53)
                usleep(80_000)
            }
            postMouseFast(.mouseMoved, x, y)
            usleep(10_000)
            let start = DispatchTime.now().uptimeNanoseconds
            postMouseFast(.rightMouseDown, x, y, .right)
            postMouseFast(.rightMouseUp, x, y, .right)
            var seen = false
            let deadline = DispatchTime.now().uptimeNanoseconds + 500_000_000
            while DispatchTime.now().uptimeNanoseconds < deadline {
                if hasPopupWindow(pid, minWidth: 200, minHeight: 80, maxHeight: 800) {
                    seen = true
                    break
                }
                usleep(1_000)
            }
            let elapsed = Double(DispatchTime.now().uptimeNanoseconds - start) / 1_000_000.0
            if seen { samples.append(elapsed) }
            fastKey(53)
            let closeDeadline = Date().addingTimeInterval(0.5)
            while Date() < closeDeadline {
                if !hasPopupWindow(pid, minWidth: 200, minHeight: 80, maxHeight: 800) { break }
                usleep(2_000)
            }
            usleep(60_000)
        }
        let sorted = samples.sorted()
        print("MENU_SAMPLES=\(samples.map { String(format: "%.1f", $0) }.joined(separator: ","))")
        print("MENU_COUNT=\(samples.count) P50=\(String(format: "%.2f", percentile(sorted, 0.50))) P95=\(String(format: "%.2f", percentile(sorted, 0.95))) MAX=\(String(format: "%.2f", sorted.last ?? 0))")
        fflush(stdout)
    case "measurebreakpoint":
        // measurebreakpoint x y count：交替点击断点栏坐标，测量到断点列表行出现/消失的本地首帧耗时。
        let x = Double(parts[1])!
        let y = Double(parts[2])!
        let count = Int(parts[3]) ?? 20
        var samples: [Double] = []
        for index in 0..<count {
            let expectPresent = index % 2 == 0
            if appHasBreakpointRow(pid) == expectPresent {
                print("BREAKPOINT_PRECONDITION=FAILED index=\(index)")
                break
            }
            let start = DispatchTime.now().uptimeNanoseconds
            postMouseFast(.mouseMoved, x, y)
            postMouseFast(.leftMouseDown, x, y)
            postMouseFast(.leftMouseUp, x, y)
            var matched = false
            let deadline = DispatchTime.now().uptimeNanoseconds + 500_000_000
            while DispatchTime.now().uptimeNanoseconds < deadline {
                if appHasBreakpointRow(pid) == expectPresent {
                    matched = true
                    break
                }
                usleep(500)
            }
            let elapsed = Double(DispatchTime.now().uptimeNanoseconds - start) / 1_000_000.0
            if matched { samples.append(elapsed) }
            usleep(80_000)
        }
        let sorted = samples.sorted()
        print("BREAKPOINT_SAMPLES=\(samples.map { String(format: "%.1f", $0) }.joined(separator: ","))")
        print("BREAKPOINT_COUNT=\(samples.count) P50=\(String(format: "%.2f", percentile(sorted, 0.50))) P95=\(String(format: "%.2f", percentile(sorted, 0.95))) MAX=\(String(format: "%.2f", sorted.last ?? 0))")
        fflush(stdout)
    case "waittext":
        let needle = decodeBase64(parts[1])
        let timeoutMs = parts.count > 2 ? UInt32(parts[2])! : 2000
        let deadline = Date().addingTimeInterval(Double(timeoutMs) / 1000.0)
        var found = false
        repeat {
            var texts: [String] = []
            for window in allWindows(pid) {
                collectAllTexts(window, into: &texts)
            }
            if texts.contains(where: { $0.contains(needle) }) {
                found = true
                break
            }
            usleep(100_000)
        } while Date() < deadline
        print("WAIT_TEXT=\(found ? 1 : 0)")
        fflush(stdout)
    case "paste":
        paste(decodeBase64(parts[1]))
    case "wait":
        usleep(UInt32(parts[1])! * 1000)
    case "waitwindow":
        let timeoutMs = UInt32(parts[1])!
        let deadline = Date().addingTimeInterval(Double(timeoutMs) / 1000.0)
        var ready = false
        repeat {
            if allWindows(pid).contains(where: { str($0, kAXTitleAttribute) == "Old8Lang Studio" }) {
                ready = true
                break
            }
            usleep(100_000)
        } while Date() < deadline
        print("WINDOW_READY=\(ready ? 1 : 0)")
        fflush(stdout)
    case "mark":
        print("MARK \(decodeBase64(parts[1]))")
        fflush(stdout)
    case "press":
        let role = parts[1] == "-" ? nil : parts[1]
        let title = decodeBase64(parts[2])
        if let element = findAnywhere(pid, role: role, title: title) {
            let error = AXUIElementPerformAction(element, kAXPressAction as CFString)
            print("PRESS role=\(role ?? "*") title=\(title) error=\(error.rawValue)")
        } else {
            print("PRESS role=\(role ?? "*") title=\(title) error=missing")
        }
        fflush(stdout)
        usleep(120_000)
    case "close":
        let app = AXUIElementCreateApplication(pid)
        if let windows = attr(app, kAXWindowsAttribute) as? [AXUIElement],
           let window = windows.first(where: { str($0, kAXTitleAttribute) == "Old8Lang Studio" }),
           let close = attr(window, kAXCloseButtonAttribute) {
            let error = AXUIElementPerformAction(close as! AXUIElement, kAXPressAction as CFString)
            print("CLOSE error=\(error.rawValue)")
        } else {
            print("CLOSE error=missing")
        }
        fflush(stdout)
    case "dump":
        dumpAll(pid)
    case "status":
        var texts: [String] = []
        for window in allWindows(pid) {
            collectStaticTexts(window, into: &texts)
        }
        let status = texts.first(where: { $0.hasPrefix("Ln ") }) ?? ""
        print("STATUS=\(status)")
        fflush(stdout)
    case "focus":
        let app = AXUIElementCreateApplication(pid)
        print("ACTIVE=\(str(app, kAXFrontmostAttribute))")
    case "setclipboard":
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(decodeBase64(parts[1]), forType: .string)
        print("CLIPBOARD_SET=1")
    case "readclipboard":
        let text = NSPasteboard.general.string(forType: .string) ?? ""
        let encoded = Data(text.utf8).base64EncodedString()
        print("CLIPBOARD=\(encoded)")
        fflush(stdout)
    case "selectpinyin":
        let selected = selectInputSource("com.apple.inputmethod.SCIM.ITABC")
        usleep(200_000)
        print("PINYIN_SELECTED=\(selected ? 1 : 0) CURRENT=\(currentInputSource())")
        fflush(stdout)
    case "selectinput":
        let selected = selectInputSource(parts[1])
        usleep(200_000)
        print("INPUT_SELECTED=\(selected ? 1 : 0) CURRENT=\(currentInputSource())")
        fflush(stdout)
    case "input":
        print("INPUT_SOURCE=\(currentInputSource())")
    default:
        print("ERROR=unknown_command \(command)")
        fflush(stdout)
    }
}
