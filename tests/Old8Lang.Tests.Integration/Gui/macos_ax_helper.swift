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

func find(_ element: AXUIElement, role: String, title: String? = nil) -> AXUIElement? {
    if str(element, kAXRoleAttribute) == role && (title == nil || str(element, kAXTitleAttribute) == title!) {
        return element
    }
    if let children = attr(element, kAXChildrenAttribute) as? [AXUIElement] {
        for child in children {
            if let found = find(child, role: role, title: title) { return found }
        }
    }
    return nil
}

func collectTexts(_ element: AXUIElement, into output: inout [String]) {
    if str(element, kAXRoleAttribute) == "AXStaticText" {
        let value = str(element, kAXValueAttribute)
        if !value.isEmpty { output.append(value) }
    }
    if let children = attr(element, kAXChildrenAttribute) as? [AXUIElement] {
        for child in children { collectTexts(child, into: &output) }
    }
}

func textList(_ window: AXUIElement) -> String {
    var values: [String] = []
    collectTexts(window, into: &values)
    return values.joined(separator: "|")
}

func waitForWindow(_ pid: pid_t) -> AXUIElement? {
    let app = AXUIElementCreateApplication(pid)
    for _ in 0..<80 {
        if let windows = attr(app, kAXWindowsAttribute) as? [AXUIElement], let window = windows.first {
            return window
        }
        usleep(150_000)
    }
    return nil
}

func activate(_ pid: pid_t) -> AXUIElement {
    let app = AXUIElementCreateApplication(pid)
    AXUIElementSetAttributeValue(app, kAXFrontmostAttribute as CFString, kCFBooleanTrue)
    usleep(200_000)
    return app
}

func focusedDescription(_ app: AXUIElement) -> String {
    var value: CFTypeRef?
    let error = AXUIElementCopyAttributeValue(app, kAXFocusedUIElementAttribute as CFString, &value)
    if error == .success, let element = value {
        let ax = element as! AXUIElement
        return "\(str(ax, kAXRoleAttribute))/\(str(ax, kAXTitleAttribute))/\(str(ax, kAXValueAttribute))"
    }
    return "ERR/\(error.rawValue)"
}

func postKey(_ keyCode: CGKeyCode, flags: CGEventFlags = []) {
    let source = CGEventSource(stateID: .hidSystemState)
    let down = CGEvent(keyboardEventSource: source, virtualKey: keyCode, keyDown: true)!
    down.flags = flags
    down.post(tap: .cghidEventTap)
    usleep(70_000)
    let up = CGEvent(keyboardEventSource: source, virtualKey: keyCode, keyDown: false)!
    up.flags = flags
    up.post(tap: .cghidEventTap)
    usleep(140_000)
}

func postUnicode(_ text: String) {
    let source = CGEventSource(stateID: .hidSystemState)
    for char in text {
        let units = Array(String(char).utf16)
        let down = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: true)!
        down.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units)
        down.post(tap: .cghidEventTap)
        usleep(60_000)
        let up = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: false)!
        up.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units)
        up.post(tap: .cghidEventTap)
        usleep(120_000)
    }
}

func pressButton(_ pid: pid_t, _ title: String) {
    _ = activate(pid)
    guard let window = waitForWindow(pid), let button = find(window, role: "AXButton", title: title) else {
        print("ERROR=missing button \(title)")
        exit(2)
    }
    let error = AXUIElementPerformAction(button, kAXPressAction as CFString)
    if error != .success {
        print("ERROR=press \(title) failed \(error.rawValue)")
        exit(2)
    }
    usleep(300_000)
}

func closeWindow(_ pid: pid_t) {
    if let window = waitForWindow(pid), let close = attr(window, kAXCloseButtonAttribute) {
        let error = AXUIElementPerformAction(close as! AXUIElement, kAXPressAction as CFString)
        print("CLOSE_PRESSED=\(error == .success ? 1 : 0)")
    } else {
        print("CLOSE_PRESSED=0")
    }
}

func sourceId(_ source: TISInputSource) -> String {
    guard let pointer = TISGetInputSourceProperty(source, kTISPropertyInputSourceID) else { return "" }
    return Unmanaged<CFString>.fromOpaque(pointer).takeUnretainedValue() as String
}

func currentInputSource() -> String? {
    guard let source = TISCopyCurrentKeyboardInputSource()?.takeRetainedValue() else { return nil }
    return sourceId(source)
}

func selectInputSource(_ id: String) -> Bool {
    let filter = [kTISPropertyInputSourceID as String: id] as CFDictionary
    guard let list = TISCreateInputSourceList(filter, false)?.takeRetainedValue() as? [TISInputSource],
          let source = list.first else { return false }
    return TISSelectInputSource(source) == noErr
}

func ensurePinyinInput() -> String? {
    let original = currentInputSource()
    if let current = original, current.contains("SCIM") || current.contains("wetype") { return original }
    _ = selectInputSource("com.apple.inputmethod.SCIM.ITABC")
    usleep(250_000)
    return original
}

func restoreInputSource(_ original: String?) {
    if let id = original, !id.isEmpty { _ = selectInputSource(id) }
}

guard AXIsProcessTrusted() else {
    print("AX_TRUSTED=0")
    exit(3)
}
print("AX_TRUSTED=1")

let scenario = CommandLine.arguments[1]
let pid = pid_t(CommandLine.arguments[2])!
let app = activate(pid)
guard let window = waitForWindow(pid) else {
    print("ERROR=window not found")
    exit(4)
}

switch scenario {
case "counter":
    print("WINDOW_TITLE=\(str(window, kAXTitleAttribute))")
    print("INITIAL_TEXTS=\(textList(window))")
    pressButton(pid, "加一")
    print("CLICK1_TEXTS=\(textList(window))")
    pressButton(pid, "加一")
    print("CLICK2_TEXTS=\(textList(window))")
    pressButton(pid, "清零")
    print("CLEAR_TEXTS=\(textList(window))")
    postKey(48)
    print("KEYBOARD_FOCUSED=\(focusedDescription(app))")
    postKey(49)
    print("KEYBOARD_TEXTS=\(textList(window))")
    var size = CGSize(width: 820, height: 610)
    let sizeValue = AXValueCreate(.cgSize, &size)!
    let resizeError = AXUIElementSetAttributeValue(window, kAXSizeAttribute as CFString, sizeValue)
    usleep(300_000)
    var actual = CGSize.zero
    if let value = attr(window, kAXSizeAttribute) {
        AXValueGetValue(value as! AXValue, .cgSize, &actual)
    }
    print("RESIZE_ERROR=\(resizeError.rawValue)")
    print("RESIZED=\(Int(actual.width))x\(Int(actual.height))")
    closeWindow(pid)
case "form":
    print("WINDOW_TITLE=\(str(window, kAXTitleAttribute))")
    print("INITIAL_TEXTS=\(textList(window))")
    guard let field = find(window, role: "AXTextField") else {
        print("ERROR=text field not found")
        exit(4)
    }
    let originalInput = ensurePinyinInput()
    let focusError = AXUIElementSetAttributeValue(field, kAXFocusedAttribute as CFString, kCFBooleanTrue)
    usleep(250_000)
    print("FOCUS_ERROR=\(focusError.rawValue)")
    print("FOCUSED=\(focusedDescription(app))")

    for key in [CGKeyCode(45), 34, 4, 0, 31] { postKey(key) }
    print("COMPOSING_TEXTS=\(textList(window))")
    pressButton(pid, "刷新")
    print("COMPOSING_FOCUSED_AFTER_REFRESH=\(focusedDescription(app))")
    print("REFRESH_DURING_COMPOSING_TEXTS=\(textList(window))")
    postKey(49)
    usleep(250_000)
    print("COMMITTED_FIELD=\(str(field, kAXValueAttribute))")
    print("COMMITTED_FOCUSED=\(focusedDescription(app))")
    print("COMMITTED_TEXTS=\(textList(window))")

    postUnicode("abcd")
    usleep(200_000)
    postKey(123, flags: [.maskShift])
    postKey(123, flags: [.maskShift])
    pressButton(pid, "刷新")
    print("SELECTION_REFRESH_FOCUSED=\(focusedDescription(app))")
    print("SELECTION_REFRESH_TEXTS=\(textList(window))")
    postUnicode("X")
    usleep(200_000)
    print("SELECTION_FIELD=\(str(field, kAXValueAttribute))")
    print("SELECTION_TEXTS=\(textList(window))")

    pressButton(pid, "外部写入")
    print("DEFERRED_FIELD=\(str(field, kAXValueAttribute))")
    print("DEFERRED_FOCUSED=\(focusedDescription(app))")
    print("EXTERNAL_WRITE_TEXTS=\(textList(window))")
    postKey(48)
    usleep(250_000)
    print("BLURRED_FIELD=\(str(field, kAXValueAttribute))")
    print("BLUR_FOCUSED=\(focusedDescription(app))")
    print("BLURRED_TEXTS=\(textList(window))")
    restoreInputSource(originalInput)
    closeWindow(pid)
case "reorder":
    print("WINDOW_TITLE=\(str(window, kAXTitleAttribute))")
    print("INITIAL_TEXTS=\(textList(window))")
    guard let reorderField = find(window, role: "AXTextField") else {
        print("ERROR=text field not found")
        exit(4)
    }
    let focusError = AXUIElementSetAttributeValue(reorderField, kAXFocusedAttribute as CFString, kCFBooleanTrue)
    usleep(250_000)
    print("REORDER_FOCUS_ERROR=\(focusError.rawValue)")
    postUnicode("keep")
    usleep(250_000)
    print("TYPED_FOCUSED=\(focusedDescription(app))")
    print("TYPED_TEXTS=\(textList(window))")
    pressButton(pid, "交换")
    print("SWAPPED_FOCUSED=\(focusedDescription(app))")
    print("SWAPPED_FIELD=\(str(reorderField, kAXValueAttribute))")
    print("SWAPPED_TEXTS=\(textList(window))")
    pressButton(pid, "交换")
    print("RESTORED_FOCUSED=\(focusedDescription(app))")
    print("RESTORED_FIELD=\(str(reorderField, kAXValueAttribute))")
    print("RESTORED_TEXTS=\(textList(window))")
    closeWindow(pid)
case "error":
    print("WINDOW_TITLE=\(str(window, kAXTitleAttribute))")
    pressButton(pid, "炸")
    print("PRESSED=1")
default:
    print("ERROR=unknown scenario")
    exit(2)
}
