import AppKit
import SwiftUI

struct Session: Decodable, Identifiable, Equatable {
    let id: String
    let status: String
    var source: String?
    var workspace: String?
    var workspacePath: String?
    var createdAt: Double?
    var lastEvent: String?
    var target: CodexTarget?
    var agentTarget: Antigravity.Destination?
    var inputRequested = false
    var waiting: Bool {
        inputRequested || ["ATTENTION","WAITING_FOR_INPUT","WAITING_FOR_USER","WAITING_INPUT","AWAITING_USER_INPUT","WAITING_FOR_APPROVAL"].contains(status)
            || lastEvent == "PermissionRequest"
    }
    enum CodingKeys: String, CodingKey {
        case id, status, source, workspace, workspacePath, createdAt, lastEvent, task, unread, statusSince, updatedAt
        case conversationTitle, summarizedTitle, requestPreview, isCLI
    }
    var task: String?
    var conversationTitle: String?
    var summarizedTitle: Bool?
    var requestPreview: String?
    var isCLI: Bool?
    var unread: Bool?
    var statusSince: Double?
    var updatedAt: Double?
    var active: Bool { !waiting && (status == "RUNNING" || status == "BG_WAIT") }
    var label: String {
        if waiting { return lastEvent == "PermissionRequest" || status == "WAITING_FOR_APPROVAL" ? "待批准" : "待回复" }
        switch status {
        case "RUNNING": return "运行中"
        case "BG_WAIT": return "后台中"
        case "DONE": return "已完成"
        case "ERROR": return "出错"
        case "CANCELED": return "已中断"
        default: return "空闲"
        }
    }
    var project: String {
        ProjectColor.shortName(workspace:workspace, workspacePath:workspacePath)
    }
    var isCodex: Bool { source == "codex" || (source == nil && id.hasPrefix("codex:")) }
    var isClaude: Bool { source == "claude" || (source == nil && id.hasPrefix("claude:")) }
    var client: String { isCodex ? "Codex" : isClaude ? "Claude Code" : "Antigravity" }

    struct CardText {
        let title: String
        let preview: String?
        let summarized: Bool
        var rowHeight: Int { preview == nil ? 60 : 78 }

        private static let metadata = #"(?i)</?(?:task-notification|task-id|tool-use-id|system-reminder|local-command-\w+|command-\w+|image|hook_event|send_user_message_question_reply|environment_context|instructions|teammate-message|user-prompt-submit-hook)\b"# +
            #"|\[Image #\d+\]|(?:^|\n)(?:# Files mentioned by the user:|## codex-clipboard-|Image attachment:)"#
        private static let briefReply = #"(?i)^(?:好(?:的|了)?|嗯+|行|可以(?:了)?|没问题|确认|同意|收到|谢谢|对|是的?|不用了|"# +
            #"已(?:经)?(?:授权|审核|完成)(?:了)?|继续(?:吧|做|执行|完成|加油)?|再试(?:一下|一次)?|推(?:上去|一下|送)|加一下|"# +
            #"ok(?:ay)?|yes|no|thanks?|continue|go ahead|keep going|retry|push)[！!。.，,]*$"#

        // Older HUDs send raw attachment preambles in task. Never surface
        // those paths, even when the marker was lost to upstream truncation.
        private static func clean(_ raw:String?) -> String {
            guard var text = raw?.trimmingCharacters(in:.whitespacesAndNewlines), !text.isEmpty else { return "" }
            if text.hasPrefix("# Files mentioned by the user:") || text.hasPrefix("# AGENTS.md instructions") {
                guard let marker = text.range(of:"## My request(?: for Codex)?:",options:.regularExpression) else { return "" }
                text = String(text[marker.upperBound...])
            }
            if let start = text.range(of:metadata,options:.regularExpression) {
                text = String(text[..<start.lowerBound])
            }
            if text.contains("://") || text.localizedCaseInsensitiveContains("www.") {
                text = text.replacingOccurrences(of:#"(?i)\[([^\]]+)\]\((?:https?|file|ftp|vscode|codex)://[^)]+\)"#,
                                                 with:"$1",options:.regularExpression)
                text = text.replacingOccurrences(of:#"(?i)(?:https?|file|ftp|vscode|codex)://[^\s，。！？；、（）<>\]]+|www\.[^\s，。！？；、（）<>\]]+"#,
                                                 with:" ",options:.regularExpression)
                text = text.trimmingCharacters(in:CharacterSet(charactersIn:" \t\r\n[]()<>，。…"))
            }
            if text.range(of:#"(?i)^(?:https?[-_]github[-_]|# Environment|# AGENTS\.md)"#,options:.regularExpression) != nil {
                return ""
            }
            if text.contains("/") || text.contains("\\") {
                text = text.replacingOccurrences(of:#"(?i)(?<![\w.])(?:[a-z]:[/\\]|[/\\]{2}|(?:~|\.{1,2})?/)[^\s，。！？；、（）<>"'\]]+"#,
                                                 with:" ",options:.regularExpression)
                text = text.trimmingCharacters(in:CharacterSet(charactersIn:" \t\r\n[]()<>\"'，。…"))
            }
            let value = text.split(whereSeparator:{ $0.isWhitespace }).joined(separator:" ")
            return value == "等待新任务" ? "" : value
        }

        init(_ session:Session) {
            var name = Self.clean(session.conversationTitle)
            summarized = session.summarizedTitle == true && !name.isEmpty
            // An explicit empty preview suppresses the raw task.
            var request = Self.clean(session.requestPreview ?? session.task)
            if request.range(of:Self.briefReply,options:.regularExpression) != nil {
                request = ""
            }
            if name.isEmpty, session.commandLine,
               let path = session.workspacePath ?? session.workspace {
                let parts = path.split(separator:"/")
                if parts.count >= 3, parts[parts.count-2] == "workspaces",
                   let leaf = parts.last, leaf.allSatisfy({ $0.isNumber }) {
                    name = "\(parts[parts.count-3]) · \(leaf)"
                }
            }
            if name.isEmpty {
                let prefix = session.project.isEmpty ? "会话 " : session.project + " · "
                title = request.isEmpty ? prefix + String((session.conversationID ?? session.id).suffix(8)) : request
                preview = nil
            } else {
                title = name
                preview = request.isEmpty || request == name ? nil : request
            }
        }
    }
    var cardText: CardText { CardText(self) }
    var targetBadge: String? {
        if case .terminal = target { return nil } // Already identified by the CLI label.
        return target?.badge
    }
    var agentID: UUID? {
        guard !isCodex, !isClaude, source == "antigravity" || source == nil,
              let raw = conversationID else { return nil }
        return UUID(uuidString:raw)
    }
    var terminalAgentID: UUID? {
        if let agentTarget { return agentTarget.terminal ? agentTarget.id : nil }
        return isCLI == true ? agentID : nil
    }
    var commandLine: Bool {
        if isClaude { return true }
        if agentTarget != nil { return terminalAgentID != nil }
        if case .terminal = target { return true }
        return isCLI == true
    }
    var hasTerminal: Bool {
        if isClaude || terminalAgentID != nil { return true }
        if case .terminal = target { return true }
        return false
    }

    // Only the local tracker prefix is stripped. Never use a URL supplied by
    // the event itself, or substitute a potentially ambiguous project name.
    var conversationID: String? {
        let prefix = isCodex ? "codex:" : isClaude ? "claude:" : "antigravity:"
        let raw = id.hasPrefix(prefix) ? String(id.dropFirst(prefix.count)) : id
        guard let uuid = UUID(uuidString:raw), uuid.uuidString.lowercased() == raw.lowercased(),
              uuid.uuidString != "00000000-0000-0000-0000-000000000000"
        else { return nil }
        return uuid.uuidString.lowercased()
    }
    var link: URL? {
        guard isCodex, let uuid = target?.id else { return nil }
        return URL(string:"codex://threads/" + uuid)
    }
    var resumeCommand: String? {
        if isClaude, let id = conversationID { return "claude --resume " + id }
        if let terminalAgentID { return "agy --conversation " + terminalAgentID.uuidString.lowercased() }
        guard isCodex, conversationID != nil else { return nil }
        if case .terminal(let id) = target { return "codex resume " + id }
        return target?.id.map { "codex resume " + $0 }
    }
}

struct Todo: Codable, Identifiable, Equatable {
    let id: Int
    var title: String
    var priority: String
    var status: String
    var due_time: String
    var is_daily: Int
    var pomo_count: Int
    var due_state: String?
    var inbox_url: String?
    var done: Bool { status == "done" }
}

extension Todo {
    init(from decoder: Decoder) throws {
        let fields = try decoder.container(keyedBy: CodingKeys.self)
        id = try fields.decode(Int.self, forKey: .id)
        title = try fields.decode(String.self, forKey: .title)
        priority = try fields.decode(String.self, forKey: .priority)
        status = try fields.decode(String.self, forKey: .status)
        due_time = try fields.decode(String.self, forKey: .due_time)
        is_daily = try fields.decode(Int.self, forKey: .is_daily)
        pomo_count = try fields.decode(Int.self, forKey: .pomo_count)
        due_state = try fields.decodeIfPresent(String.self, forKey: .due_state)
        // A malformed optional link must not discard the rest of the HUD.
        inbox_url = try? fields.decode(String.self, forKey: .inbox_url)
    }
}

struct Snapshot: Decodable, Equatable {
    var sessions: [Session] = []
    var todos: [Todo] = []
    var waiting: Int { sessions.filter(\.waiting).count }
    var running: Int { sessions.filter(\.active).count }
    var unread: Int { sessions.filter { $0.unread == true }.count }
    var remaining: Int { todos.filter { !$0.done }.count }
}

struct Draft: Equatable {
    var original: Todo?
    var title = ""
    var priority = "P1"
    var due = ""
    var daily = false
    init(_ todo: Todo? = nil) {
        original = todo
        if let todo {
            title = todo.title
            priority = todo.priority
            due = todo.due_time
            daily = todo.is_daily != 0
        }
    }
    var valid: Bool {
        !title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty &&
        (due.isEmpty || due.range(of: #"^([01][0-9]|2[0-3]):[0-5][0-9]$"#, options: .regularExpression) != nil)
    }
}

enum Tab: String { case sessions = "会话", todos = "待办", summary = "工作总结" }
enum Mode { case compact, expanded }

enum IslandMetrics {
    static let status: CGFloat = 176
    static let mail: CGFloat = 62
    static let review: CGFloat = 68
    static let compactReview: CGFloat = 52
    static let timer: CGFloat = 54
    static let relay: CGFloat = 42
    static let height: CGFloat = 38
}

struct Focus {
    let id: Int
    let end: Date
    func clock(_ now: Date) -> String {
        let secs = max(0, Int(ceil(end.timeIntervalSince(now))))
        return String(format: "%02d:%02d", secs / 60, secs % 60)
    }
}

final class LocalOnly: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

struct Service {
    private let monitor = InputMonitor()
    #if TEST
    static let base = URL(string: "http://127.0.0.1:\(CommandLine.arguments[1])/")!
    #else
    static let base = URL(string: "http://127.0.0.1:23338/")!
    #endif
    private let client = URLSession(configuration: .ephemeral, delegate: LocalOnly(), delegateQueue: nil)

    func request(_ path: String, _ payload: [String:Any]? = nil, timeout: TimeInterval = 5) async throws -> Data {
        var req = URLRequest(url: Self.base.appendingPathComponent("api/" + path),
                             cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: timeout)
        if let payload {
            req.httpMethod = "POST"
            req.setValue("application/json", forHTTPHeaderField: "Content-Type")
            req.httpBody = try JSONSerialization.data(withJSONObject: payload)
        }
        let (data, response) = try await client.data(for: req)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        return data
    }
    func reportPage() async -> URL? {
        guard let data = try? await request("reports", timeout: 0.7),
              let index = try? JSONSerialization.jsonObject(with:data) as? [String:Any],
              index["reports"] is [Any] else { return nil }
        return Self.base.appendingPathComponent("reports", isDirectory:true)
    }
    func snapshot() async throws -> Snapshot {
        var snapshot = try JSONDecoder().decode(Snapshot.self, from: await request("state"))
        snapshot.sessions = await monitor.enrich(snapshot.sessions)
        return snapshot
    }
    func post(_ path: String, _ payload: [String:Any]) async throws {
        struct Reply: Decodable { let ok: Bool }
        guard try JSONDecoder().decode(Reply.self, from: await request(path, payload)).ok
        else { throw URLError(.badServerResponse) }
    }

    // The existing HUD has no edit endpoint. Reuse the installed backend's
    // update_task, passing data via stdin so titles never appear in process lists.
    func update(_ todo: Todo) async throws {
        let input = try JSONEncoder().encode(todo)
        try await Task.detached {
            let p = Process()
            let pipe = Pipe()
            let paths = ["/opt/homebrew/bin/python3", "/usr/local/bin/python3", "/usr/bin/python3"]
            guard let python = paths.first(where: { FileManager.default.isExecutableFile(atPath: $0) })
            else { throw URLError(.fileDoesNotExist) }
            p.executableURL = URL(fileURLWithPath: python)
            p.arguments = ["-IB", "-c", """
                import json, sys
                from pathlib import Path
                sys.path.insert(0, str(Path.home()/'.gemini/config/scripts'))
                import clawd_daily_db as db
                t = json.load(sys.stdin)
                db.update_task(t['id'], t['title'], t['priority'], t['due_time'], bool(t['is_daily']))
                """]
            p.standardInput = pipe
            p.standardError = FileHandle.nullDevice
            try p.run()
            try pipe.fileHandleForWriting.write(contentsOf: input)
            try pipe.fileHandleForWriting.close()
            p.waitUntilExit()
            guard p.terminationStatus == 0 else { throw URLError(.cannotWriteToFile) }
        }.value
    }
}

@MainActor
final class Board: ObservableObject {
    let service = Service()
    @Published var state = Snapshot()
    @Published var enlarged = false
    @Published var reportPrompt = false
    @Published var generating = false
    @Published var mode: Mode = .compact
    @Published var tab: Tab = .sessions
    @Published var online: Bool?
    @Published var saving = false
    @Published var draft: Draft?
    @Published var deleteTarget: Todo?
    @Published var focus: Focus?
    @Published var message: String?
    @Published var notice: String?
    struct Highlight: Equatable {
        enum Source { case session, waiting, mail, review }
        let source: Source
        let id = UUID()
    }
    @Published private(set) var highlight: Highlight?
    // The native feed can evict a still-waiting card. Keep a bounded history
    // of absent IDs so a change of list order cannot replay a request.
    private var waitingIDs: [String] = []

    private func enteredWaiting(_ sessions: [Session]) -> Bool {
        let current = sessions.filter(\.waiting).map(\.id)
        let visible = Set(sessions.map(\.id))
        let entered = current.contains { !waitingIDs.contains($0) }
        waitingIDs = current + waitingIDs.filter { !visible.contains($0) }.prefix(128)
        return entered
    }

    func pulse(for source: Highlight.Source) -> Highlight? {
        highlight?.source == source ? highlight : nil
    }

    func signal(_ source: Highlight.Source) {
        guard mode == .compact, mail?.expanded != true, relay?.expanded != true else { return }
        highlight = Highlight(source:source)
    }
    var availableSize = NSSize(width: 1000, height: 630)
    @Published var manualSize: NSSize?
    private static let sizeKey = "expandedPanelSize"
    nonisolated static let minimumSize = NSSize(width: 380, height: 350)

    static func restoredSize(_ values: [Double]?) -> NSSize? {
        guard let values, values.count == 2, values.allSatisfy({ $0.isFinite && $0 <= 16384 }),
              values[0] >= minimumSize.width, values[1] >= minimumSize.height else { return nil }
        return NSSize(width: values[0], height: values[1])
    }
    #if TEST
    var openConversation: (URL) -> Bool = { _ in false }
    var launchAgent: () async throws -> pid_t = { throw Antigravity.Failure.unavailable }
    var selectAgent: (UUID, pid_t) async throws -> UUID? = { _, _ in nil }
    #else
    var launchAgent: () async throws -> pid_t = { try await Antigravity.launchStandalone() }
    var selectAgent: (UUID, pid_t) async throws -> UUID? = { try await Antigravity.selectIfAllowed($0, pid:$1) }
    var openConversation: (URL) -> Bool = { url in
        let desktop = NSWorkspace.shared
        guard let handler = desktop.urlForApplication(toOpen:url),
              let bundleID = Bundle(url:handler)?.bundleIdentifier else { return false }
        return url.scheme == "codex" && bundleID == "com.openai.codex" && desktop.open(url)
    }
    #endif
    var layout: () -> Void = {}
    var focusPanel: () -> Void = {}
    var releasePanelFocus: () -> Void = {}
    var dismiss: () -> Void = {}
    @Published var relay: RelayPresence?
    var showRelay: () -> Void = {}
    @Published var mail: MailPresence?
    var toggleMail: () -> Void = {}
    var showReviews: () -> Void = {}
    var openingClawd: () -> Void = {}
    private var notices: [String] = []
    var reposition: () -> Void = {}
    var drag: (_ pointer:NSPoint, _ offset:NSPoint, _ finished:Bool) -> Void = { _,_,_ in }
    private var messageTask: Task<Void, Never>?
    private var noticeTask: Task<Void, Never>?
    private var loading = false
    var revision = 0
    @Published var desk = DeskData()
    @Published var deskFilter: DeskFilter = .all
    @Published var inboxOpen = true
    @Published var moreInbox = false
    @Published var deskError = false
    var deskReading = false
    var lastDesk = Date.distantPast
    var deskVersion = 0
    #if TEST
    var hasDesk = false
    #else
    let hasDesk = FileManager.default.isReadableFile(atPath:Board.deskScript.path)
    #endif
    let token = UUID().uuidString
    private let prefs = UserDefaults.standard
    private var ranks: [Int] = []
    init() {
        #if !TEST
        manualSize = Self.restoredSize(prefs.array(forKey: Self.sizeKey) as? [Double])
        ranks = prefs.array(forKey: "todoOrder") as? [Int] ?? []
        if let raw = prefs.string(forKey: "tab"), let saved = Tab(rawValue: raw) { tab = saved == .summary && !hasDesk ? .todos : saved }
        #endif
    }

    var rows: [Todo] {
        state.todos.sorted { a,b in
            if a.done != b.done { return b.done }
            if a.priority != b.priority { return a.priority < b.priority }
            return (ranks.firstIndex(of:a.id) ?? Int.max) < (ranks.firstIndex(of:b.id) ?? Int.max)
        }
    }
    var size: NSSize {
        if mode == .compact {
            // Reserve one fixed slot for each participant, keeping the
            // envelope stationary even during a completion announcement.
            var width = IslandMetrics.status + (mail == nil ? 0 : IslandMetrics.mail)
                + (focus == nil ? 0 : IslandMetrics.timer)
                + (relay == nil ? 0 : IslandMetrics.relay)
            if mail?.hasReviews == true {
                width += availableSize.width - width >= IslandMetrics.review
                    ? IslandMetrics.review : IslandMetrics.compactReview
            }
            return NSSize(width:width, height:notice == nil || mail?.expanded == true || relay?.expanded == true ? IslandMetrics.height : 60)
        }
        if let manualSize {
            return NSSize(width: min(availableSize.width, manualSize.width),
                          height: min(availableSize.height, manualSize.height))
        }
        let maxHeight = min(630, availableSize.height)
        let rowHeight: Int
        if tab == .sessions {
            rowHeight = state.sessions.reduce(0) { $0 + $1.cardText.rowHeight }
                + max(0, state.sessions.count - 1) * 7 + 2
        } else {
            rowHeight = state.todos.reduce(0) { $0 + ($1.title.count > 18 ? 79 : 62) }
        }
        let extra = hasDesk && tab == .todos ? 95 + (desk.items.isEmpty ? 0 : 310) : 0
        let list = tab == .summary ? 395 : max(110, min(435, rowHeight + extra))
        var h = CGFloat(list + 120 + (tab == .todos ? 33 : 0))
        if draft != nil { h += 94 }
        if focus != nil { h += 38 }
        if deleteTarget != nil { h += 45 }
        if message != nil || notice != nil || online == false { h += 35 }
        if reportPrompt { h += 90 }
        if enlarged { return NSSize(width: min(540, availableSize.width), height: maxHeight) }
        return NSSize(width: min(380, availableSize.width), height: min(h, maxHeight))
    }
    func reveal() {
        if state.waiting > 0 && draft == nil && deleteTarget == nil { select(.sessions) }
        else { setMode(.expanded) }
        focusPanel()
    }
    func saveSize() {
        #if !TEST
        if let manualSize {
            prefs.set([Double(manualSize.width), Double(manualSize.height)], forKey: Self.sizeKey)
        } else {
            prefs.removeObject(forKey: Self.sizeKey)
        }
        #endif
    }
    func resetSize() {
        manualSize = nil
        enlarged = false
        saveSize()
        layout()
    }
    func toggleSize() {
        if manualSize != nil || enlarged { resetSize() }
        else { enlarged = true; layout() }
    }
    func select(_ tab: Tab) {
        if tab != self.tab && draft != nil { hint("请先保存或取消编辑"); return }
        self.tab = tab
        if hasDesk && tab != .sessions { Task { await refreshDesk(force:true) } }
        deleteTarget = nil
        #if !TEST
        prefs.set(tab.rawValue, forKey: "tab")
        #endif
        setMode(.expanded)
    }
    func setMode(_ value: Mode) {
        if value == .compact {
            reportPrompt = false
            reportLookup?.cancel()
            reportLookup = nil
        }
        if mode == .compact && value != .compact { openingClawd() }
        mode = value
        layout()
    }
    func hint(_ value: String) {
        message = value
        layout()
        messageTask?.cancel()
        messageTask = Task {
            try? await Task.sleep(for: .seconds(3))
            guard !Task.isCancelled else { return }
            message = nil
            layout()
        }
    }
    func announce(_ value: String) {
        guard value != notice && !notices.contains(value) else { return }
        if notice != nil {
            if notices.count == 4 { notices.removeFirst() }
            notices.append(value)
            return
        }
        notice = value
        layout()
        noticeTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(3))
            guard !Task.isCancelled else { return }
            self?.advanceNotice()
        }
    }
    func advanceNotice() {
        noticeTask?.cancel()
        notice = nil
        if notices.isEmpty { layout() } else { announce(notices.removeFirst()) }
    }
    func apply(_ next: Snapshot) {
        // Coalesce transitions in one snapshot, including a new unread replacing
        // an old one without changing the count. Initial load is only a baseline.
        guard next != state || online != true else { return }
        // No waiting banner or resize. The counter stays visible until answered.
        var attention: Highlight.Source? = enteredWaiting(next.sessions) ? .waiting : nil
        for finished in next.sessions.filter({ s in
            online == true && !s.waiting && (s.status == "DONE" || s.status == "ERROR") &&
            state.sessions.contains(where: { $0.id == s.id && ($0.active || $0.waiting) })
        }) {
            attention = attention ?? .session
            announce("\(finished.client) · \(finished.project) \(finished.label)")
        }
        if next != state {
            if online == true && (attention != nil || next.sessions.contains(where: { item in
                item.unread == true && !state.sessions.contains { $0.id == item.id && $0.unread == true }
            })) { signal(attention ?? .session) }
            state = next
            if let f = focus, !next.todos.contains(where: { $0.id == f.id }) { focus = nil }
            layout()
        }
        if online != true { online = true; layout() }
    }
    func refresh() async {
        guard !loading, !saving else { return }
        loading = true
        defer { loading = false }
        let version = revision
        do {
            let next = try await service.snapshot()
            if version == revision { apply(next) }
        } catch {
            if version == revision && online != false { online = false; layout() }
        }
    }
    func mutate(_ action: @escaping @MainActor () async throws -> Void) async {
        guard !saving else { return }
        saving = true
        revision += 1
        defer { saving = false; layout() }
        do {
            try await action()
            if hasDesk { await refreshDesk(force:true) }
            do { apply(try await service.snapshot()) } catch { online = false }
        } catch { hint("操作未确认，请检查连接和列表状态") }
    }

    func edit(_ todo: Todo? = nil) {
        guard draft == nil, !saving, deleteTarget == nil else { return }
        if todo == nil && hasDesk { deskFilter = .all }
        select(.todos)
        draft = Draft(todo)
        layout()
        focusPanel()
    }
    func cancel() { draft = nil; deleteTarget = nil; layout() }
    func save() async {
        guard let d = draft, d.valid else { return }
        let title = d.title.trimmingCharacters(in: .whitespacesAndNewlines)
        await mutate { [self] in
            if var t = d.original {
                guard state.todos.contains(t) else { hint("待办已变更，请重新打开编辑"); return }
                t.title = title; t.priority = d.priority; t.due_time = d.due; t.is_daily = d.daily ? 1 : 0
                try await service.update(t)
            } else {
                let text = d.due.isEmpty ? title : "\(d.due) \(title)"
                try await service.post("todo/add", ["title":text, "prio":d.priority, "is_daily":d.daily])
            }
            draft = nil
        }
    }
    func toggle(_ t: Todo) async {
        await mutate { [self] in try await service.post("todo/toggle", ["id":t.id]) }
    }
    func remove() async {
        guard let t = deleteTarget else { return }
        await mutate { [self] in
            try await service.post("todo/delete", ["id":t.id])
            deleteTarget = nil
        }
    }
    private func foldAfterLaunch() {
        messageTask?.cancel()
        message = nil
        dismiss()
    }
    private var navigating = false
    func jump(_ s: Session, resume: Bool = false) async {
        guard !saving, !navigating else { return }
        navigating = true
        defer { navigating = false }
        var parent = false
        if s.hasTerminal {
            guard let command = s.resumeCommand else { hint("无法识别终端会话"); return }
            let result = await TerminalNavigation.locate(s, resume: resume)
            guard !Task.isCancelled else { return }
            switch result {
            case .unavailable:
                hint(s.isCodex ? s.target?.title ?? "无法定位终端" : Antigravity.Failure.terminal.rawValue)
                return
            case .running(let tty):
                releasePanelFocus()
                guard TerminalNavigation.focus(tty) else { hint("未确认终端切换，请右键复制恢复命令"); return }
                foldAfterLaunch()
            case .stopped:
                guard resume, let path = s.workspacePath,
                      TerminalNavigation.start(command, directory: path) else {
                    hint("无法恢复，请右键复制命令到原项目终端")
                    return
                }
                hint("已启动终端，请确认会话恢复")
                return
            }
        } else if s.isCodex {
            let target = CodexThreads().resolve(s)
            guard target == s.target else { hint("会话状态已变化，请刷新后重试"); await refresh(); return }
            guard let url = s.link else { hint(target.title); return }
            if SecondAccount.enabled {
                saving = true
                defer { saving = false }
                do { try await SecondAccount.open(url) }
                catch {
                    hint((error as? SecondAccount.Failure)?.message ?? "未能打开对应桌面")
                    return
                }
            } else if !openConversation(url) {
                hint("未能打开会话，请右键复制恢复命令")
                return
            }
            foldAfterLaunch()
        } else if let id = s.agentID {
            // Recheck before activating the desktop or requesting accessibility.
            let target = await Task.detached {
                Antigravity.Index().destination(id,isCLI:s.isCLI == true)
            }.value
            guard !Task.isCancelled else { return }
            if let prior = s.agentTarget, prior != target {
                hint("会话状态已变化，请刷新后重试")
                return
            }
            guard !target.terminal else {
                hint(Antigravity.Failure.terminal.rawValue)
                return
            }
            releasePanelFocus()
            let pid: pid_t
            do { pid = try await launchAgent() }
            catch {
                hint("未能打开 Antigravity，请检查应用是否可用")
                return
            }
            foldAfterLaunch()
            do {
                guard let selected = try await selectAgent(target.id, pid) else { return }
                guard selected == target.id else { throw Antigravity.Failure.unconfirmed }
                parent = selected != id
            } catch let reason as Antigravity.Failure {
                announce(reason.rawValue)
                return
            } catch {
                announce(Antigravity.Failure.unconfirmed.rawValue)
                return
            }
        } else {
            hint("无法识别会话 ID")
            return
        }
        if case .project = s.target {
            announce("已请求打开同项目会话，原卡片保留未读")
            return
        }
        if case .parent = s.target { announce("已请求打开所属主会话") }
        if parent { announce("已定位到子任务所属的主会话") }
        // An empty workspace marks just this card read without invoking the
        // server's title-based AppleScript, which could steal focus back.
        if s.unread == true { await markRead(s) }
    }
    func markRead(_ s: Session) async {
        await mutate { [self] in
            try await service.post("session/focus", ["id":s.id, "workspace":""])
        }
    }
    func focusProject(_ s: Session) async {
        await mutate { [self] in
            try await service.post("session/focus", ["id":s.id, "workspace":s.workspace ?? ""])
        }
    }
    func move(_ id: Int, to priority: String, before: Int? = nil, after: Bool = false) async {
        guard var t = state.todos.first(where: { $0.id == id }), before != id, !saving, draft == nil else { return }
        await mutate { [self] in
            if t.priority != priority {
                t.priority = priority
                try await service.update(t)
            }
            ranks = rows.map(\.id).filter { $0 != id }
            let index = before.flatMap { ranks.firstIndex(of:$0) } ?? 0
            ranks.insert(id, at:min(index + (after ? 1 : 0), ranks.count))
            #if !TEST
            prefs.set(ranks, forKey:"todoOrder")
            #endif
            objectWillChange.send()
        }
    }
    func drop(_ items: [String], priority: String, before: Int? = nil, after: Bool = false) -> Bool {
        guard let item = items.first, item.hasPrefix(token + ":"), let id = Int(item.dropFirst(token.count+1)),
              let t = state.todos.first(where: { $0.id == id }), !t.done, draft == nil else { return false }
        Task { await move(id, to: priority, before: before, after: after) }
        return true
    }
    func tick() async {
        guard !saving, let f = focus, f.end <= Date() else { return }
        focus = nil
        announce("专注完成 · 休息一下")
        await mutate { [self] in try await service.post("todo/pomo", ["id":f.id]) }
    }
    #if TEST
    var openDocument: (URL) -> Bool = { _ in false }
    var generate: (String) async -> Bool = { _ in false }
    #else
    var openDocument: (URL) -> Bool = { NSWorkspace.shared.open($0) }
    var generate: (String) async -> Bool = { day in
        await Task.detached(priority:.utility) {
            let process = Process()
            process.executableURL = FileManager.default.homeDirectoryForCurrentUser
                .appendingPathComponent(".local/bin/clawd-daily-recap")
            process.arguments = ["--date",day,"--skip-if-exists","--no-notify"]
            var env = ProcessInfo.processInfo.environment
            env["PATH"] = "/opt/homebrew/bin:/usr/local/bin:" + (env["PATH"] ?? "/usr/bin:/bin")
            process.environment = env
            process.standardInput = FileHandle.nullDevice
            process.standardOutput = FileHandle.nullDevice
            process.standardError = FileHandle.nullDevice
            do { try process.run() } catch { return false }
            process.waitUntilExit()
            return process.terminationStatus == 0
        }.value
    }
    #endif
    var reportDirectory: URL {
        #if TEST
        return URL(fileURLWithPath:ProcessInfo.processInfo.environment["CLAWD_DAILY_DIR"]!)
        #else
        struct Settings: Decodable { let daily_dir: String? }
        let config = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".config/clawd-studio/config.json")
        let settings = try? JSONDecoder().decode(Settings.self, from: Data(contentsOf: config))
        let dir = ((settings?.daily_dir ?? "~/clawd-daily") as NSString).expandingTildeInPath
        return URL(fileURLWithPath:dir)
        #endif
    }
    var todayReport: URL {
        let format = DateFormatter()
        format.locale = Locale(identifier:"en_US_POSIX")
        format.dateFormat = "yyyy-MM-dd"
        return reportDirectory.appendingPathComponent(format.string(from:Date()) + ".html")
    }
    func feedback(_ text:String) {
        if mode == .compact { announce(text) } else { hint(text) }
    }
    private var reportLookup: Task<Void,Never>?
    func openReport() {
        guard !generating, reportLookup == nil else { return }
        reportLookup = Task {
            let page = await service.reportPage()
            guard !Task.isCancelled else { return }
            reportLookup = nil
            guard mode == .expanded else { return }
            if let page, openDocument(page) { dismiss(); return }
            openLocalReport()
        }
    }
    private func openLocalReport() {
        let file = todayReport
        if FileManager.default.fileExists(atPath:file.path) {
            reportPrompt = false
            if openDocument(file) { dismiss() } else { hint("日报打开失败，请检查浏览器设置") }
        } else {
            reportPrompt.toggle()
            layout()
        }
    }
    func generateReport() async {
        guard reportPrompt, !generating else { return }
        reportPrompt = false
        generating = true
        layout()
        defer { generating = false; layout() }
        let file = todayReport
        guard await generate(file.deletingPathExtension().lastPathComponent) else {
            feedback("生成失败，请检查日报脚本和 Codex 登录状态")
            return
        }
        let md = file.deletingPathExtension().appendingPathExtension("md")
        let result = FileManager.default.fileExists(atPath:file.path) ? file : md
        guard FileManager.default.fileExists(atPath:result.path), openDocument(result) else {
            feedback("未能打开日报，请检查日报目录")
            return
        }
        feedback("日报已打开")
    }
}
