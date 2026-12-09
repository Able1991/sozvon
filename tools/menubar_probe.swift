// Prints the status items of a process (its AXExtrasMenuBar) with their frames; exits 1 when it has none.
// Needs Accessibility access for the caller (granted on CI runners).
//   swift tools/menubar_probe.swift <pid>
import ApplicationServices
import Foundation

guard CommandLine.arguments.count > 1, let pid = pid_t(CommandLine.arguments[1]) else {
    print("usage: menubar_probe.swift <pid>"); exit(2)
}
print("Accessibility trusted: \(AXIsProcessTrusted())")
let app = AXUIElementCreateApplication(pid)
var bar: CFTypeRef?
let err = AXUIElementCopyAttributeValue(app, "AXExtrasMenuBar" as CFString, &bar)
guard err == .success, let bar else { print("FAIL: no menu bar extras (AX error \(err.rawValue))"); exit(1) }
var kids: CFTypeRef?
AXUIElementCopyAttributeValue(bar as! AXUIElement, kAXChildrenAttribute as CFString, &kids)
let items = (kids as? [AXUIElement]) ?? []
for item in items {
    var pos: CFTypeRef?, size: CFTypeRef?
    AXUIElementCopyAttributeValue(item, kAXPositionAttribute as CFString, &pos)
    AXUIElementCopyAttributeValue(item, kAXSizeAttribute as CFString, &size)
    var p = CGPoint.zero, s = CGSize.zero
    if let pos { AXValueGetValue(pos as! AXValue, .cgPoint, &p) }
    if let size { AXValueGetValue(size as! AXValue, .cgSize, &s) }
    print("status item at x \(Int(p.x)), y \(Int(p.y)), \(Int(s.width))x\(Int(s.height))")
}
if items.isEmpty { print("FAIL: the menu bar extras have no item"); exit(1) }
print("OK: \(items.count) status item(s)")
