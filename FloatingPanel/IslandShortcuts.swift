import AppKit
import Carbon.HIToolbox

enum IslandKey: UInt32, CaseIterable {
    case escape = 1, next, previous

    var code: Int { self == .escape ? kVK_Escape : kVK_Tab }
    var modifiers: NSEvent.ModifierFlags { self == .previous ? .shift : [] }

    static func match(_ event: NSEvent) -> Self? {
        let flags = event.modifierFlags.intersection([.command,.option,.control,.shift,.function])
        return allCases.first { event.keyCode == $0.code && flags == $0.modifiers }
    }
}

// The three panels are separate processes. The host only switches their
// visibility, using the same bridge commands as a click on the shared bar.
@MainActor
final class IslandShortcuts {
    enum Surface { case bar, clawd, mail, relay }
    private unowned let app: PanelApp

    init(_ app: PanelApp) { self.app = app }

    var surface: Surface? {
        guard !app.manuallyHidden else { return nil }
        if app.panel.isVisible { return app.board.mode == .expanded ? .clawd : .bar }
        if app.board.mail?.expanded == true && !app.bridge.closingMail { return .mail }
        if app.board.relay?.expanded == true && !app.bridge.closingRelay { return .relay }
        return nil
    }

    func keys(for current: Surface) -> Set<IslandKey> {
        guard current != .bar else { return [] }
        var result: Set<IslandKey> = [.escape]
        if (app.board.mail != nil || app.board.relay != nil) &&
            !(current == .clawd && app.board.draft != nil) {
            result.formUnion([.next,.previous])
        }
        return result
    }

    @discardableResult func perform(_ key: IslandKey, on current: Surface) -> Bool {
        guard current == surface, keys(for:current).contains(key) else { return false }
        if key == .escape {
            switch current {
            case .clawd: app.fold()
            case .mail: app.bridge.yieldMailIfNeeded()
            case .relay: app.bridge.closeRelay()
            case .bar: return false
            }
        } else {
            var slots: [Surface] = [.clawd]
            if app.board.mail != nil { slots.append(.mail) }
            if app.board.relay != nil { slots.append(.relay) }
            let step = key == .next ? 1 : -1
            guard let index = slots.firstIndex(of:current) else { return false }
            switch slots[(index + step + slots.count) % slots.count] {
            case .clawd: app.expand(); app.panel.focusIsland()
            case .mail: app.bridge.toggleMail(forceShow:true)
            case .relay: app.bridge.showRelay()
            case .bar: return false
            }
        }
        return true
    }

    // Peers can request only a relative switch from their own visible panel.
    func navigate(_ info: [AnyHashable:Any]) {
        guard let current = surface, let source = info["source"] as? String,
              (current == .mail && source == "mail") || (current == .relay && source == "relay") else { return }
        switch info["direction"] as? String {
        case "next": perform(.next,on:current)
        case "previous": perform(.previous,on:current)
        default: break
        }
    }

    // Match only the initial press in the clicked window. A release or
    // auto-repeat may arrive at a different panel after a transfer.
    func handleLocal(_ event: NSEvent) -> Bool {
        guard event.type == .keyDown, app.panel.islandFocused, surface == .clawd,
              let key = IslandKey.match(event), keys(for:.clawd).contains(key),
              (app.panel.firstResponder as? NSTextView)?.hasMarkedText() != true else { return false }
        if !event.isARepeat { perform(key,on:.clawd) }
        return true
    }
}
