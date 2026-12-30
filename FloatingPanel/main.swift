import AppKit
import SwiftUI
import OSLog

struct PanelResize {
    let edge: NSCursor.FrameResizePosition
    let initial: NSRect
    let pointer: NSPoint
    let bounds: NSRect

    static func edge(at point: NSPoint, size: NSSize) -> NSCursor.FrameResizePosition? {
        let left = point.x < 8, right = point.x > size.width - 8
        if point.y > size.height - 8 { return left ? .topLeft : right ? .topRight : .top }
        if point.y < 8 { return left ? .bottomLeft : right ? .bottomRight : .bottom }
        if left { return .left }
        if right { return .right }
        return nil
    }

    func frame(at point: NSPoint) -> NSRect {
        let dx = (point.x - pointer.x).rounded(), dy = (point.y - pointer.y).rounded()
        let minWidth = min(Board.minimumSize.width, bounds.width)
        let minHeight = min(Board.minimumSize.height, bounds.height)
        var left = initial.minX, right = initial.maxX, bottom = initial.minY, top = initial.maxY
        switch edge {
        case .left, .topLeft, .bottomLeft: left = max(bounds.minX, min(left + dx, right - minWidth))
        case .right, .topRight, .bottomRight: right = min(bounds.maxX, max(right + dx, left + minWidth))
        default: break
        }
        switch edge {
        case .bottom, .bottomLeft, .bottomRight: bottom = max(bounds.minY, min(bottom + dy, top - minHeight))
        case .top, .topLeft, .topRight: top = min(bounds.maxY, max(top + dy, bottom + minHeight))
        default: break
        }
        return NSRect(x: left, y: bottom, width: right - left, height: top - bottom)
    }
}

final class HUD: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
    weak var board: Board?
    var hidePanel: () -> Void = {}
    var resizePanel: (NSRect, Bool) -> Void = { _,_ in }
    private var resizing: PanelResize?
    private var resizingCursor = false

    weak var shortcuts: IslandShortcuts?
    private var selected = false
    var islandFocused: Bool { selected && isVisible && isKeyWindow }
    func focusIsland() {
        guard isVisible, board?.mode == .expanded else { return }
        makeKey()
        selected = isKeyWindow
    }
    override func sendEvent(_ event: NSEvent) {
        if event.type == .leftMouseDown { focusIsland() }
        if handleResize(event) { return }
        if shortcuts?.handleLocal(event) == true { return }
        super.sendEvent(event)
    }
    private func handleResize(_ event: NSEvent) -> Bool {
        guard let board, board.mode == .expanded else {
            resizing = nil
            if resizingCursor { NSCursor.arrow.set(); resizingCursor = false }
            return false
        }
        let location = event.locationInWindow
        if let resizing, event.type == .leftMouseDragged || event.type == .leftMouseUp {
            let finished = event.type == .leftMouseUp
            let next = resizing.frame(at: convertPoint(toScreen: location))
            if finished { self.resizing = nil }
            if next != resizing.initial || board.manualSize != nil { resizePanel(next, finished) }
            return true
        }
        guard event.type == .mouseMoved || event.type == .leftMouseDown || event.type == .cursorUpdate else { return false }
        guard let edge = PanelResize.edge(at: location, size: frame.size) else {
            if resizingCursor { NSCursor.arrow.set(); resizingCursor = false }
            return false
        }
        NSCursor.frameResize(position: edge, directions: .all).set()
        resizingCursor = true
        guard event.type == .leftMouseDown else { return true }
        if event.clickCount == 2 {
            board.resetSize()
        } else if let screen {
            resizing = PanelResize(edge: edge, initial: frame, pointer: convertPoint(toScreen: location),
                                   bounds: screen.visibleFrame.insetBy(dx: 6, dy: 6))
        }
        return true
    }
    override func resignKey() {
        selected = false
        super.resignKey()
    }
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        guard islandFocused, let board, event.modifierFlags.intersection(.deviceIndependentFlagsMask) == .command else {
            return super.performKeyEquivalent(with:event)
        }
        switch event.charactersIgnoringModifiers {
        case "w": hidePanel()
        case "q": NSApp.terminate(nil)
        case "n": board.edit()
        case "1": board.select(.sessions)
        case "2": board.select(.todos)
        case "k": board.dismiss()
        case "3": board.toggleMail()
        case "4" where board.mail?.hasReviews == true && board.draft == nil:
            if !event.isARepeat { board.showReviews() }
        default:
            if let editor = firstResponder as? NSTextView {
                switch event.charactersIgnoringModifiers {
                case "a": editor.selectAll(nil)
                case "v": editor.paste(nil)
                case "c": editor.copy(nil)
                case "x": editor.cut(nil)
                case "z": editor.undoManager?.undo()
                default: return super.performKeyEquivalent(with:event)
                }
            } else { return super.performKeyEquivalent(with:event) }
        }
        return true
    }
    override func cancelOperation(_ sender:Any?) {
        if islandFocused && board?.mode == .expanded { board?.dismiss() }
    }
}

final class FirstClick: NSHostingView<BoardView> {
    override func acceptsFirstMouse(for event:NSEvent?) -> Bool { true }
}

// AppKit global coordinates can still be on-screen after a display change
// while referring to a completely different location. Persist a relative anchor.
struct IslandPlacement: Codable, Equatable {
    struct Display {
        let id: String
        let visible: NSRect
    }

    static let key = "islandPlacement"
    static let primary = IslandPlacement(display:nil, x:0.5, y:1)
    let display: String?
    let x: CGFloat
    let y: CGFloat

    @MainActor static func describe(_ screen: NSScreen) -> Display {
        let number = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber
        let uuid = number.flatMap { CGDisplayCreateUUIDFromDisplayID($0.uint32Value)?.takeRetainedValue() }
        let id = uuid.map { CFUUIDCreateString(nil,$0) as String } ?? screen.localizedName
        return Display(id:id,visible:screen.visibleFrame)
    }

    static func dragged(_ frame: NSRect, on screen: Display, primary: Bool, snap: Bool = true) -> Self {
        let b = screen.visible.insetBy(dx:7,dy:7)
        var x = (frame.midX - b.minX) / max(1,b.width)
        var y = (frame.maxY - b.minY - IslandMetrics.height) / max(1,b.height - IslandMetrics.height)
        if snap {
            // A small correction is enough for deliberate centering. Top docking
            // must not pull a horizontal adjustment back to the middle.
            if abs(frame.midX - b.midX) < 6 { x = 0.5 }
            if frame.minX < b.minX + 20 { x = 0 }
            if frame.maxX > b.maxX - 20 { x = 1 }
            if frame.maxY > b.maxY - 12 { y = 1 }
            if frame.minY < b.minY + 20 { y = 0 }
        }
        if primary && x == 0.5 && y == 1 { return .primary }
        return Self(display:screen.id,x:min(1,max(0,x)),y:min(1,max(0,y)))
    }

    func resolve(_ screens: [Display]) -> (bounds: NSRect, anchor: NSPoint)? {
        guard let first = screens.first else { return nil }
        let preferred = screens.first { $0.id == display }
        let visible = (preferred ?? first).visible
        guard visible.width > 14, visible.height > IslandMetrics.height + 14 else { return nil }
        let b = visible.insetBy(dx:7,dy:7)
        let position = preferred == nil ? Self.primary : self
        let anchor = NSPoint(x:b.minX + b.width * position.x,
                             y:b.maxY - (1 - position.y) * (b.height - IslandMetrics.height))
        return (visible.insetBy(dx:6,dy:6), anchor)
    }
}

// A fallback during undocking must neither replace the preferred display nor
// forget where the island was last dropped on the laptop.
struct IslandPlacements: Codable {
    private var preferred: String?
    private var positions: [String:IslandPlacement] = [:]

    static func restore(_ data: Data?) -> Self {
        guard let data else { return Self() }
        let decoder = JSONDecoder()
        if let saved = try? decoder.decode(Self.self, from:data) { return saved }
        // The previous single-display record stays readable until the next drop.
        var result = Self()
        if let old = try? decoder.decode(IslandPlacement.self, from:data), let id = old.display {
            result.preferred = id
            result.positions[id] = old
        }
        return result
    }

    mutating func remember(_ placement: IslandPlacement, on screen: IslandPlacement.Display) {
        preferred = placement.display
        // Dropping at the primary's top center restores automatic positioning.
        positions[screen.id] = placement.display == nil ? nil : placement
    }

    func position(on screens: [IslandPlacement.Display]) -> IslandPlacement {
        guard let first = screens.first else { return .primary }
        let id = screens.first { $0.id == preferred }?.id ?? first.id
        guard let saved = positions[id], saved.display == id,
              (0...1).contains(saved.x), (0...1).contains(saved.y) else { return .primary }
        return saved
    }
}

@MainActor
final class PanelApp: NSObject, NSApplicationDelegate, NSMenuDelegate {
    let panel = HUD(contentRect:NSRect(x:0,y:0,width:IslandMetrics.status,height:IslandMetrics.height),styleMask:[.borderless,.nonactivatingPanel],
                    backing:.buffered,defer:false)
    let board = Board()
    lazy var bridge = SharedIsland(self)
    lazy var shortcuts = IslandShortcuts(self)
    private let glass = NSGlassEffectView()
    // A window ordered out for a peer still owns the shared island.
    private(set) var manuallyHidden = false
    private var peerSize: NSSize?
    private var hadSharedBar = false
    let item = NSStatusBar.system.statusItem(withLength:NSStatusItem.squareLength)
    private var placements = IslandPlacements()
    private var dragging: IslandPlacement?
    private var lastMode: Mode = .compact
    private let agentAccess = NSMenuItem()
    func menuNeedsUpdate(_ menu: NSMenu) {
        agentAccess.title = AXIsProcessTrusted() ? "AGY 定位 · 辅助功能已授权" : "AGY 定位 · 辅助功能未授权"
    }
    func applicationDidFinishLaunching(_ notification:Notification) {
        let menu = NSMenu()
        #if !TEST
        // The running host is the authority. A shell-launched copy may
        // inherit the terminal's accessibility attribution instead.
        menu.delegate = self
        menu.addItem(agentAccess)
        menu.addItem(.separator())
        menuNeedsUpdate(menu)
        Logger(subsystem:"local.clawdstudio.float",category:"Navigation")
            .notice("Host preflight: \(self.agentAccess.title, privacy: .public)")
        #endif
        for (title, action) in [("显示 / 隐藏",#selector(toggle)),("展开 Clawd Studio Kit",#selector(expand)),("收成灵动岛",#selector(fold)),
                                ("移回屏幕顶部",#selector(reset)),("恢复面板自动大小",#selector(resetSize)),("添加任务…",#selector(add)),
                                ("打开 Clawd Studio Kit 网页版",#selector(browser)),("退出 Glass Island",#selector(quit))] {
            if action == #selector(add) || action == #selector(quit) { menu.addItem(.separator()) }
            menu.addItem(withTitle:title,action:action,keyEquivalent:"").target = self
        }
        item.button?.image = NSImage(systemSymbolName:"rectangle.on.rectangle",accessibilityDescription:"Glass Island")
        item.button?.toolTip = "Glass Island"
        item.menu = menu
        panel.title = "Glass Island"
        panel.board = board
        panel.isFloatingPanel = true
        panel.level = .floating
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces,.fullScreenAuxiliary,.ignoresCycle]
        panel.isOpaque = false
        panel.hasShadow = false // WindowServer adds a dark outer stroke with the shadow.
        panel.backgroundColor = .clear
        panel.isReleasedWhenClosed = false
        panel.acceptsMouseMovedEvents = true
        panel.shortcuts = shortcuts
        let root = FirstClick(rootView:BoardView(board:board))
        root.sizingOptions = []
        root.wantsLayer = true
        glass.wantsLayer = true
        glass.layer?.cornerCurve = .continuous
        glass.layer?.masksToBounds = true
        // Use the system glass for its background separation in both focus
        // states. Let AppKit supply the appearance instead of forcing dark mode.
        glass.style = .regular
        glass.cornerRadius = 19
        #if compiler(>=6.4)
        if #available(macOS 27.0, *) { glass.effectIsInteractive = true }
        #endif
        glass.contentView = root
        panel.contentView = glass
        board.showRelay = { [weak self] in self?.bridge.showRelay() }
        board.toggleMail = { [weak self] in self?.bridge.toggleMail() }
        board.showReviews = { [weak self] in self?.bridge.toggleMail(review:true) }
        board.openingClawd = { [weak self] in
            self?.bridge.yieldMailIfNeeded()
            self?.bridge.closeRelay()
        }
        panel.hidePanel = { [weak self] in self?.hide() }
        panel.resizePanel = { [weak self] frame, finished in
            guard let self, let screen = self.panel.screen else { return }
            self.board.enlarged = false
            self.board.manualSize = frame.size
            if finished { self.board.saveSize() }
            self.place(frame, on: screen, finished: finished, snap: false)
        }
        board.layout = { [weak self] in self?.layout() }
        board.focusPanel = { [weak self] in self?.panel.focusIsland() }
        board.releasePanelFocus = { [weak self] in self?.releasePanelFocus() }
        board.dismiss = { [weak self] in self?.fold() }
        board.reposition = { [weak self] in self?.reset() }
        board.drag = { [weak self] pointer,offset,finished in
            self?.drag(pointer,offset:offset,finished:finished)
        }
        #if TEST
        panel.alphaValue = 0
        layout()
        runChecks()
        #else
        // The old islandAnchor has no display identity or source dimensions.
        placements = .restore(UserDefaults.standard.data(forKey:IslandPlacement.key))
        layout()
        bridge.start()
        Task {
            while !Task.isCancelled {
                await board.tick()
                await board.refresh()
                if board.hasDesk { Task { await board.refreshDesk() } }
                try? await Task.sleep(for:.seconds(!manuallyHidden || board.focus != nil ? 1 : 5))
            }
        }
        #endif
    }

    func layout() {
        layout(on:NSScreen.screens.map { IslandPlacement.describe($0) })
    }

    func layout(on screens: [IslandPlacement.Display], publish: Bool = true) {
        let placement = dragging ?? placements.position(on:screens)
        guard let (b,anchor) = placement.resolve(screens) else { return }
        board.availableSize = b.size
        let size = board.size
        let raised = board.mode == .expanded
        glass.cornerRadius = board.mode == .compact ? min(25,size.height / 2) : 26
        // Clip the backdrop in both sizes.
        glass.layer?.cornerRadius = glass.cornerRadius
        let peerExpanded = (board.mail?.expanded == true && !bridge.closingMail)
            || (board.relay?.expanded == true && !bridge.closingRelay)
        let yielding = !manuallyHidden && !raised && peerExpanded
        // Freeze the bar size during handoff, but reproject its position on
        // the current display so Mail and Relay never inherit a stale frame.
        if !yielding {
            peerSize = nil
        } else if peerSize == nil {
            peerSize = hadSharedBar ? panel.frame.size : size
        }
        let requested = peerSize ?? size
        let frameSize = NSSize(width:min(requested.width,b.width),height:min(requested.height,b.height))
        let x = max(b.minX,min(anchor.x - frameSize.width/2,b.maxX - frameSize.width))
        let y = max(b.minY,min(anchor.y,b.maxY) - frameSize.height)
        let frame = NSRect(origin:NSPoint(x:x.rounded(),y:y.rounded()),size:frameSize)
        let showPanel = !manuallyHidden && !yielding
        if !showPanel && panel.isVisible { panel.orderOut(nil) }
        if panel.frame != frame {
            panel.setFrame(frame,display:true)
        }
        if (board.mode == .compact) != (lastMode == .compact) && panel.isVisible &&
            !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
            let effect = CABasicAnimation(keyPath:"opacity")
            effect.fromValue = 0.48
            effect.toValue = 1
            effect.duration = 0.16
            panel.contentView?.layer?.add(effect,forKey:"reveal")
            if board.mode != .compact {
                let reveal = CABasicAnimation(keyPath:"transform")
                let origin = CATransform3DMakeTranslation(size.width * 0.055, panel.contentView?.isFlipped == true ? 0 : size.height * 0.11, 0)
                reveal.fromValue = CATransform3DScale(origin,0.89,0.89,1)
                reveal.toValue = CATransform3DIdentity
                reveal.duration = 0.19
                reveal.timingFunction = CAMediaTimingFunction(name:.easeOut)
                panel.contentView?.layer?.add(reveal,forKey:"expand")
            }
        }
        hadSharedBar = !raised && (board.mail != nil || board.relay != nil)
        lastMode = board.mode
        if showPanel && !panel.isVisible { panel.orderFrontRegardless() }
        if publish { bridge.publish() }
    }
    private func drag(_ pointer:NSPoint, offset:NSPoint, finished:Bool) {
        // System window dragging can tile a panel at the menu bar. Track the
        // pointer directly and keep its grab point relative to the top center.
        let screens = NSScreen.screens
        guard let first = screens.first else { return }
        let screen = screens.first { NSMouseInRect(pointer,$0.frame,false) } ?? panel.screen ?? first
        let size = panel.frame.size
        let proposed = NSRect(x:pointer.x-offset.x-size.width/2, y:pointer.y-offset.y-size.height,
                              width:size.width, height:size.height)
        place(proposed,on:screen,finished:finished)
    }
    func place(_ proposed:NSRect, on screen:NSScreen, finished:Bool, snap:Bool = true) {
        let target = IslandPlacement.describe(screen)
        let placement = IslandPlacement.dragged(proposed,on:target,primary:screen == NSScreen.screens.first,snap:finished && snap)
        dragging = finished ? nil : placement
        if finished {
            placements.remember(placement,on:target)
            #if !TEST
            if let data = try? JSONEncoder().encode(placements) {
                UserDefaults.standard.set(data,forKey:IslandPlacement.key)
            }
            #endif
        }
        // Only the drop needs a new shared anchor, not every pointer sample.
        layout(on:[target],publish:finished)
    }
    func applicationWillTerminate(_ notification:Notification) {
        bridge.stop()
    }
    func applicationDidChangeScreenParameters(_ notification:Notification) {
        dragging = nil
        layout()
    }
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows flag:Bool) -> Bool {
        expand()
        return true
    }
    @objc func fold() {
        board.setMode(.compact)
        releasePanelFocus()
    }
    private func releasePanelFocus() {
        // Relinquish the nonactivating panel's keyboard grab through the
        // window server. Calling resignKey() alone only updates AppKit state.
        if panel.isVisible && panel.isKeyWindow {
            panel.orderOut(nil)
            panel.orderFrontRegardless()
        }
    }
    @objc func expand() {
        manuallyHidden = false
        board.setMode(.expanded)
    }
    @objc func reset() {
        placements = IslandPlacements()
        dragging = nil
        UserDefaults.standard.removeObject(forKey:IslandPlacement.key)
        UserDefaults.standard.removeObject(forKey:"islandAnchor")
        manuallyHidden = false
        bridge.yieldMailIfNeeded()
        layout()
    }
    private func hide() {
        manuallyHidden = true
        bridge.closeRelay()
        layout()
    }
    @objc func toggle() {
        if !manuallyHidden { hide(); return }
        manuallyHidden = false
        bridge.yieldMailIfNeeded()
        layout()
    }
    @objc func add() { expand(); board.edit() }
    @objc func resetSize() { board.resetSize() }
    @objc func browser() { NSWorkspace.shared.open(Service.base) }
    @objc func quit() { NSApp.terminate(nil) }
}

// A non-interactive check for local installation diagnostics. Never prompts.
if CommandLine.arguments.contains("--check-accessibility") {
    guard getppid() == 1 else {
        print("unverified: check the running Glass Island status menu or launch this check via open -n")
        exit(2)
    }
    print(AXIsProcessTrusted() ? "allowed" : "not granted")
    exit(0)
}
let app = NSApplication.shared
let delegate = MainActor.assumeIsolated { PanelApp() }
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()
