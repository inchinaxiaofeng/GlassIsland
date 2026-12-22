import AppKit
import ApplicationServices
import SQLite3

/// Follow only the application's own sidebar links, never a constructed chat URL.
enum Antigravity {
    enum Failure: String, Error {
        case unavailable = "无法连接 Antigravity，请检查安装或登录"
        case missing = "侧栏未找到会话，请展开项目或显示更多后重试"
        case terminal = "命令行会话未在侧栏显示，请回到原终端查看"
        case unconfirmed = "未能确认会话切换，已保留未读状态"
    }

    static func destination(_ id: UUID, database: URL) -> (id: UUID, terminal: Bool) {
        var db: OpaquePointer?
        defer { sqlite3_close(db) }
        let flags = SQLITE_OPEN_READONLY | SQLITE_OPEN_URI
        // When the writer closes, its WAL and shared-memory sidecars disappear.
        // Read a short-lived snapshot in that case without creating sidecars.
        let wal = database.path + "-wal"
        let path = FileManager.default.fileExists(atPath:wal)
            ? database.path : database.absoluteString + "?mode=ro&immutable=1"
        guard sqlite3_open_v2(path, &db, flags, nil) == SQLITE_OK else { return (id,false) }
        var stmt: OpaquePointer?
        defer { sqlite3_finalize(stmt) }
        // Older indexes have no source column but can still resolve parents.
        let query = " FROM conversation_summaries WHERE conversation_id = ?"
        guard sqlite3_prepare_v2(db, "SELECT parent_conversation_id, source" + query, -1, &stmt, nil) == SQLITE_OK ||
              sqlite3_prepare_v2(db, "SELECT parent_conversation_id" + query, -1, &stmt, nil) == SQLITE_OK
        else { return (id,false) }
        var visited: Set<UUID> = [id]
        var current = id
        for _ in 0..<16 {
            sqlite3_reset(stmt)
            sqlite3_bind_text(stmt, 1, current.uuidString.lowercased(), -1, unsafeBitCast(-1, to: sqlite3_destructor_type.self))
            guard sqlite3_step(stmt) == SQLITE_ROW else { return (current,false) }
            guard let raw = sqlite3_column_text(stmt, 0), let parent = UUID(uuidString:String(cString:raw)) else {
                let cli = sqlite3_column_count(stmt) > 1 &&
                    sqlite3_column_text(stmt,1).map { String(cString:$0) } == "CORTEX_TRAJECTORY_SOURCE_CLI"
                return (current,cli)
            }
            guard visited.insert(parent).inserted else { return (id,false) }
            current = parent
        }
        return (id,false)
    }

    static func conversation(_ url: URL, on page: URL) -> UUID? {
        guard page.scheme == "http", page.host == "127.0.0.1", page.port != nil,
              url.scheme == page.scheme, url.host == page.host, url.port == page.port,
              url.user == nil, url.password == nil else { return nil }
        let parts = url.pathComponents
        guard parts.count == 3, parts[1] == "c" else { return nil }
        return UUID(uuidString:parts[2])
    }

    private static func attribute(_ node: AXUIElement, _ name: String) -> AnyObject? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, name as CFString, &value) == .success else { return nil }
        return value
    }
    private static func children(_ node: AXUIElement) -> [AXUIElement] {
        attribute(node,"AXChildren") as? [AXUIElement] ?? []
    }
    private static func address(_ node: AXUIElement) -> URL? {
        let value = attribute(node,"AXURL")
        return (value as? URL) ?? (value as? String).flatMap(URL.init(string:))
    }
    // Electron has a data: shell and a separate loopback hub. Ignore the
    // shell and never descend into a web page nested inside the hub.
    private static func hub(_ node: AXUIElement, depth: Int = 14) -> (AXUIElement, URL)? {
        guard depth > 0, let role = attribute(node,"AXRole") as? String else { return nil }
        if role == "AXWebArea" {
            guard let page = address(node), page.scheme == "http", page.host == "127.0.0.1",
                  page.port != nil, page.user == nil, page.password == nil else { return nil }
            return (node,page)
        }
        guard ["AXWindow","AXGroup","AXScrollArea","AXSplitGroup"].contains(role) else { return nil }
        for child in children(node).prefix(12) {
            if let result = hub(child,depth:depth-1) { return result }
        }
        return nil
    }

    // Electron virtualizes the sidebar. Re-read the links after each scroll
    // instead of holding on to stale AX elements or searching the chat body.
    struct SidebarSearch {
        private var down = Set<UUID>()
        private var up = Set<UUID>()
        private var forward = true
        private var initialConversation: UUID?

        mutating func checkPage(_ current: UUID?) throws {
            if let initialConversation, initialConversation != current { throw Failure.unconfirmed }
            initialConversation = current
        }

        mutating func next(first: UUID, last: UUID) -> UUID? {
            if forward && down.count < 10 && down.insert(last).inserted { return last }
            forward = false
            return up.count < 20 && up.insert(first).inserted ? first : nil
        }
    }

    private static func sidebar(_ node: AXUIElement, depth: Int = 12) -> AXUIElement? {
        guard depth > 0, let role = attribute(node,"AXRole") as? String,
              ["AXGroup","AXList","AXScrollArea","AXLandmarkNavigation"].contains(role) else { return nil }
        if role == "AXLandmarkNavigation" || ["AXTitle","AXDescription"].contains(where: {
            ["Sidebar","侧边栏","側邊欄"].contains(attribute(node,$0) as? String ?? "")
        }) { return node }
        for child in children(node).prefix(12) {
            if let result = sidebar(child,depth:depth-1) { return result }
        }
        return nil
    }

    private struct Links {
        var first: (UUID,AXUIElement)?
        var last: (UUID,AXUIElement)?

        mutating func find(_ wanted: UUID, in node: AXUIElement, page: URL, depth: Int = 26) -> AXUIElement? {
            let role = attribute(node,"AXRole") as? String
            if role == "AXLink", let url = address(node), let id = conversation(url,on:page) {
                if id == wanted { return node }
                if first == nil { first = (id,node) }
                last = (id,node)
            }
            guard depth > 0, ["AXGroup","AXList","AXScrollArea","AXLandmarkNavigation"].contains(role ?? "") else { return nil }
            for item in children(node) {
                if let hit = find(wanted,in:item,page:page,depth:depth-1) { return hit }
            }
            return nil
        }
    }

    static func select(pid: pid_t, target: UUID) async throws {
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app,0.8)
        // Electron lazily creates its accessibility tree.
        AXUIElementSetAttributeValue(app,"AXManualAccessibility" as CFString,kCFBooleanTrue)
        var pressed = false
        var sawHub = false
        var searches: [AXUIElement:SidebarSearch] = [:]
        for attempt in 0..<40 {
            var scrolled = false
            try Task.checkCancellation()
            let windows = attribute(app,"AXWindows") as? [AXUIElement] ?? []
            for window in windows {
                guard let (web,page) = hub(window) else { continue }
                sawHub = true
                if conversation(page,on:page) == target {
                    if windows.count > 1 { AXUIElementPerformAction(window,kAXRaiseAction as CFString) }
                    return
                }
                guard !pressed, let root = children(web).first, let pane = children(root).first else { continue }
                // A manual conversation switch takes precedence over a pending search.
                try searches[window,default:SidebarSearch()].checkPage(conversation(page,on:page))
                let navigation = sidebar(pane)
                var links = Links()
                // Older builds have an unlabelled pane. Preserve exact matches
                // there, but only ever scroll a positively identified sidebar.
                guard let link = links.find(target,in:navigation ?? pane,page:page) else {
                    if navigation != nil, let first = links.first, let last = links.last,
                       let edge = searches[window,default:SidebarSearch()].next(first:first.0,last:last.0) {
                        let anchor = edge == last.0 ? last.1 : first.1
                        if AXUIElementPerformAction(anchor,"AXScrollToVisible" as CFString) == .success {
                            scrolled = true
                        }
                    }
                    continue
                }
                if windows.count > 1 { AXUIElementPerformAction(window,kAXRaiseAction as CFString) }
                guard AXUIElementPerformAction(link,kAXPressAction as CFString) == .success else {
                    throw Failure.unconfirmed
                }
                pressed = true
            }
            if !pressed && !scrolled && sawHub && attempt >= 6 { throw Failure.missing }
            try await Task.sleep(for:.milliseconds(scrolled ? 240 : 150))
        }
        throw pressed ? Failure.unconfirmed : (sawHub ? Failure.missing : Failure.unavailable)
    }

    static let bundleID = "com.google.antigravity"

    @MainActor static func launchStandalone() async throws -> pid_t {
        let desktop = NSWorkspace.shared
        let standard = URL(fileURLWithPath:"/Applications/Antigravity.app",isDirectory:true)
        let installed = Bundle(url:standard)?.bundleIdentifier == bundleID
            ? standard : desktop.urlForApplication(withBundleIdentifier:bundleID)
        guard let installed, Bundle(url:installed)?.bundleIdentifier == bundleID else {
            throw Failure.unavailable
        }
        let configuration = NSWorkspace.OpenConfiguration()
        configuration.activates = true
        let client = try await desktop.openApplication(at:installed,configuration:configuration)
        guard client.bundleIdentifier == bundleID else { throw Failure.unavailable }
        return client.processIdentifier
    }

    // Activation succeeds independently of optional sidebar navigation.
    // A nil result means the visible conversation could not be verified.
    @MainActor static func selectIfAllowed(_ id: UUID, pid: pid_t,
                                          trusted: @MainActor () -> Bool = { AXIsProcessTrusted() }) async throws -> UUID? {
        guard trusted() else { return nil }
        let database = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".gemini/antigravity/conversation_summaries.db")
        let target = destination(id,database:database)
        do { try await select(pid:pid,target:target.id) }
        catch Failure.missing where target.terminal { throw Failure.terminal }
        return target.id
    }
}
