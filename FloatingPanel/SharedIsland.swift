import AppKit

/// The bridge only accepts counters and presentation state. It has no
/// credential, mail content, action URL or arbitrary command channel.
struct MailPresence: Equatable {
    let unread: Int
    let reviews: Int
    let confirmations: Int
    var hasReviews: Bool { online && reviews > 0 }
    var reviewLabel: String { "Agent Mail 待审 \(reviews) 封，其中 \(confirmations) 封待确认" }
    let expanded: Bool
    let online: Bool

    init?(_ info: [AnyHashable:Any]) {
        func count(_ key: String) -> Int? {
            guard let raw = info[key] as? NSNumber, CFGetTypeID(raw) != CFBooleanGetTypeID(),
                  !CFNumberIsFloatType(raw), let n = raw as? Int,
                  (0...Int(Int32.max)).contains(n) else { return nil }
            return n
        }
        guard let unread = count("unread"),
              let reviews = info["reviews"] == nil ? 0 : count("reviews"),
              let confirmations = info["confirmations"] == nil ? 0 : count("confirmations"),
              confirmations <= reviews,
              let expansion = info["expanded"] as? NSNumber, CFGetTypeID(expansion) == CFBooleanGetTypeID(),
              let connection = info["online"] as? NSNumber, CFGetTypeID(connection) == CFBooleanGetTypeID()
        else { return nil }
        self.unread = unread
        self.reviews = reviews
        self.confirmations = confirmations
        self.expanded = expansion.boolValue
        self.online = connection.boolValue
    }
}

// Relay owns its own panel. No job ID, model name, prompt or control request
// is accepted over distributed notifications.
struct RelayPresence: Equatable {
    let expanded: Bool
    let phase: String
    let calls: Int
    let limit: Int
    var label: String {
        switch phase {
        case "running": return limit > 0 ? String(calls) + "/" + String(limit) : "准备中"
        case "pausing": return "暂停中"
        case "paused": return "已暂停"
        case "stopping": return "停止中"
        case "stopped": return "已停止"
        case "done": return "已完成"
        case "error": return "出错"
        default: return "Relay"
        }
    }
    init?(_ info: [AnyHashable:Any]) {
        func count(_ key:String) -> Int? {
            guard let n = info[key] as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID(),
                  let v = n as? Int, (0...500).contains(v) else { return nil }
            return v
        }
        guard let e = info["expanded"] as? NSNumber, CFGetTypeID(e) == CFBooleanGetTypeID(),
              let p = info["phase"] as? String,
              ["idle","running","pausing","paused","stopping","stopped","done","error"].contains(p),
              let c = count("calls"), let l = count("limit"), c <= l else { return nil }
        expanded = e.boolValue
        phase = p
        calls = c
        limit = l
    }
}

@MainActor
final class SharedIsland: NSObject {
    static let hostName = Notification.Name("local.clawdstudio.island.host.v1")
    static let relayName = Notification.Name("local.clawdstudio.island.relay.v1")
    private var relaySeen: TimeInterval?
    private var relaySuppress: TimeInterval = 0
    private var relayPending: Task<Void,Never>?
    var closingRelay: Bool { now < relaySuppress }
    static let mailName = Notification.Name("local.clawdstudio.island.mail.v1")
    static let moveName = Notification.Name("local.clawdstudio.island.move.v1")
    static let navigationName = Notification.Name("local.clawdstudio.island.navigate.v1")
    static let commandName = Notification.Name("local.clawdstudio.island.command.v1")
    private let center = DistributedNotificationCenter.default()
    private weak var app: PanelApp?
    private var timer: Timer?
    private var started = false
    private var received: TimeInterval?
    private var previousFrame: NSRect?
    private var previousVisible = false
    private var previousExpanded = false
    private var pendingShow: Task<Void,Never>?
    private var suppressUntil: TimeInterval = 0
    var closingMail: Bool { now < suppressUntil }
    private var now: TimeInterval { ProcessInfo.processInfo.systemUptime }

    #if TEST
    var events: [(Notification.Name,[String:Any])] = []
    #endif
    init(_ app: PanelApp) { self.app = app }

    func start() {
        guard !started else { return }
        started = true
        #if !TEST
        center.addObserver(self,selector:#selector(move(_:)),name:Self.moveName,object:nil,suspensionBehavior:.deliverImmediately)
        center.addObserver(self,selector:#selector(navigate(_:)),name:Self.navigationName,object:nil,suspensionBehavior:.deliverImmediately)
        center.addObserver(self,selector:#selector(arrived(_:)),name:Self.mailName,object:nil,suspensionBehavior:.deliverImmediately)
        center.addObserver(self,selector:#selector(relayArrived(_:)),name:Self.relayName,object:nil,suspensionBehavior:.deliverImmediately)
        let heartbeat = Timer(timeInterval:2,repeats:true) { [weak self] _ in
            MainActor.assumeIsolated { self?.pulse() }
        }
        timer = heartbeat
        RunLoop.main.add(heartbeat,forMode:.common)
        #endif
        publish(force:true)
    }
    func stop() {
        pendingShow?.cancel()
        relayPending?.cancel()
        timer?.invalidate()
        center.removeObserver(self)
        publish(force:true,exiting:true)
        started = false
    }
    private func send(_ name:Notification.Name, _ info:[String:Any]) {
        #if TEST
        events.append((name,info))
        #else
        center.postNotificationName(name,object:nil,userInfo:info,deliverImmediately:true)
        #endif
    }
    func publish(force:Bool = false,exiting:Bool = false) {
        guard started, let app else { return }
        let frame = app.panel.frame
        let visible = !app.manuallyHidden && !exiting
        let expanded = app.board.mode != .compact
        guard force || frame != previousFrame || visible != previousVisible || expanded != previousExpanded else { return }
        previousFrame = frame
        previousVisible = visible
        previousExpanded = expanded
        send(Self.hostName,["visible":visible,"expanded":expanded,"frame":NSStringFromRect(frame),
                            "panelDrag":true,"mailReplacesIsland":true,"relaySlot":true,"focusNavigation":true,"exiting":exiting])
    }
    private func pulse() {
        expire(at:now)
        publish(force:true)
    }
    func expire(at time:TimeInterval) {
        if let relaySeen, time - relaySeen > 6 { removeRelay() }
        guard let received, time - received > 6, let app else { return }
        self.received = nil
        suppressUntil = 0
        app.board.mail = nil
        app.layout()
    }
    private func removeRelay() {
        relaySeen = nil
        relaySuppress = 0
        relayPending?.cancel()
        relayPending = nil
        if let app, app.board.relay != nil {
            app.board.relay = nil
            app.layout()
        }
    }
    // Accept only a drop from the panel currently occupying our slot.
    @objc func move(_ note: Notification) {
        guard let app, app.board.mode == .compact, !app.manuallyHidden,
              let info = note.userInfo, let source = info["source"] as? String,
              (source == "mail" && app.shortcuts.surface == .mail && !closingMail) ||
              (source == "relay" && app.shortcuts.surface == .relay && !closingRelay),
              let text = info["frame"] as? String, text.utf8.count < 180,
              text.hasPrefix("{{"), text.hasSuffix("}}") else { return }
        let frame = NSRectFromString(text)
        guard [frame.origin.x,frame.origin.y,frame.width,frame.height].allSatisfy({ $0.isFinite }),
              (120...800).contains(frame.size.width), (52...900).contains(frame.size.height),
              let screen = NSScreen.screens.first(where:{
                  $0.visibleFrame.contains(NSPoint(x:frame.midX,y:frame.maxY-1))
              }) else { return }
        app.place(frame,on:screen,finished:true)
    }

    @objc private func navigate(_ note: Notification) {
        if let info = note.userInfo { app?.shortcuts.navigate(info) }
    }
    @objc private func relayArrived(_ note:Notification) {
        if let info = note.userInfo { receiveRelay(info,at:now) }
    }
    func receiveRelay(_ info:[AnyHashable:Any], at time:TimeInterval) {
        guard let app, let visible = info["visible"] as? NSNumber,
              CFGetTypeID(visible) == CFBooleanGetTypeID() else { return }
        guard visible.boolValue else { removeRelay(); return }
        guard let next = RelayPresence(info) else { return }
        relaySeen = time
        let prior = app.board.relay
        if next.expanded { relayPending?.cancel(); relayPending = nil }
        guard prior != next else { return }
        app.board.relay = next
        if next.expanded && prior?.expanded != true && time >= relaySuppress {
            if app.manuallyHidden { closeRelay() }
            else {
                yieldMailIfNeeded()
                if app.board.mode == .expanded { app.fold() }
            }
        }
        app.layout()
    }
    func showRelay() {
        guard let app, !app.manuallyHidden, app.board.relay != nil else { return }
        yieldMailIfNeeded()
        if app.board.mode == .expanded { app.fold() }
        relaySuppress = 0
        relayPending?.cancel()
        relayPending = Task { [weak self] in
            try? await Task.sleep(for:.seconds(2.5))
            guard !Task.isCancelled, let self, let app = self.app,
                  app.board.relay?.expanded != true else { return }
            self.relayPending = nil
            app.board.feedback("Relay 未响应，请检查 Relay.app")
        }
        publish(force:true)
        send(Self.commandName,["target":"relay","action":"show","focus":true,"frame":NSStringFromRect(app.panel.frame)])
    }
    func closeRelay() {
        guard let app, app.board.relay?.expanded == true || relayPending != nil else { return }
        relayPending?.cancel()
        relayPending = nil
        relaySuppress = now + 1.5
        send(Self.commandName,["target":"relay","action":"hide","frame":NSStringFromRect(app.panel.frame)])
    }
    @objc private func arrived(_ note:Notification) {
        guard let info = note.userInfo else { return }
        receive(info,at:now)
    }
    func receive(_ info:[AnyHashable:Any], at time:TimeInterval) {
        guard let app, let next = MailPresence(info) else { return }
        if next.expanded { pendingShow?.cancel(); pendingShow = nil }
        received = time
        let prior = app.board.mail
        guard next != prior else { return }
        app.board.mail = next
        if next.expanded && prior?.expanded != true && time >= suppressUntil { closeRelay() }
        // An explicit request to reveal Clawd takes precedence over a stale
        // heartbeat from the other process while it is closing its window.
        if next.expanded && prior?.expanded != true && !app.manuallyHidden &&
           app.board.mode != .compact && time >= suppressUntil {
            app.fold()
        } else {
            app.layout()
        }
        if let prior, prior.online && next.online && next.unread > prior.unread {
            app.board.signal(.mail)
            app.board.announce("Agent Mail · 新增 \(next.unread - prior.unread) 封未读")
        }
        if let prior, prior.online && next.online &&
           (next.reviews > prior.reviews || next.confirmations > prior.confirmations) {
            app.board.signal(.review)
        }
    }
    func toggleMail(forceShow: Bool = false, review: Bool = false) {
        guard let app, !app.manuallyHidden, let mail = app.board.mail,
              !review || mail.hasReviews else { return }
        closeRelay()
        let fromPanel = app.board.mode != .compact
        if fromPanel { app.fold() }
        let show = review || forceShow || fromPanel || !mail.expanded
        command(show:show, review:review)
        if show {
            pendingShow = Task { [weak self] in
                try? await Task.sleep(for:.seconds(2.5))
                guard !Task.isCancelled, let self, let app = self.app, app.board.mail?.expanded != true else { return }
                self.pendingShow = nil
                if fromPanel && app.panel.isVisible && app.board.mode == .compact { app.board.setMode(.expanded) }
                app.board.feedback("邮箱未响应，请检查 Agent Mail Float")
            }
        }
    }
    func yieldMailIfNeeded() {
        guard app?.board.mail?.expanded == true || pendingShow != nil else { return }
        command(show:false)
    }
    private func command(show:Bool, review:Bool = false) {
        guard let app else { return }
        pendingShow?.cancel()
        pendingShow = nil
        suppressUntil = show ? 0 : now + 1.5
        publish(force:true)
        var info: [String:Any] = ["target":"mail","action":show ? "show":"hide","focus":show,
                                  "mailReplacesIsland":true,"frame":NSStringFromRect(app.panel.frame)]
        if show && review { info["review"] = true }
        send(Self.commandName,info)
    }
}
