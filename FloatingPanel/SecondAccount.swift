import AppKit
import Carbon

// A secondary profile must resolve to exactly one running desktop.
enum SecondAccount {
    private static let env = ProcessInfo.processInfo.environment
    #if TEST
    static let enabled = false
    #else
    static let enabled = env["GLASS_CODEX_DESKTOP"]?.isEmpty == false
    #endif
    static let desktop = URL(fileURLWithPath:env["GLASS_CODEX_DESKTOP"] ?? "/")
    static let executable = env["GLASS_CODEX_EXECUTABLE"] ?? "/Applications/ChatGPT.app/Contents/MacOS/ChatGPT"
    static let bundleID = env["GLASS_CODEX_BUNDLE_ID"] ?? "com.openai.codex"

    static func thread(_ url:URL, scheme:String) -> String? {
        guard let id = UUID(uuidString:url.lastPathComponent)?.uuidString.lowercased(),
              url.absoluteString == scheme + "://threads/" + id else { return nil }
        return id
    }
    static func matches(_ args:String) -> Bool {
        args == executable + " --user-data-dir=" + desktop.path
    }
    static func uniquePID(_ candidates:[pid_t]) -> pid_t? {
        candidates.count == 1 ? candidates.first : nil
    }
    private static func matchesInstance(_ pid:pid_t) -> Bool {
        let p = Process(), out = Pipe()
        p.executableURL = URL(fileURLWithPath:"/bin/ps")
        p.arguments = ["-ww","-p",String(pid),"-o","args="]
        p.standardOutput = out
        p.standardError = FileHandle.nullDevice
        do { try p.run() } catch { return false }
        let data = out.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        return p.terminationStatus == 0 && matches(String(decoding:data,as:UTF8.self).trimmingCharacters(in:.newlines))
    }
    enum Failure: Error {
        case invalid, unavailable, refused
        var message:String {
            switch self {
            case .invalid: return "没有可打开的目标对话"
            case .unavailable: return "请先启动对应桌面，并核对第二账号目录"
            case .refused: return "第二账号未确认打开，请稍后重试"
            }
        }
    }
    // GURL is addressed to the one verified running instance. There is no
    // generic open fallback and no saved PID across clicks or app restarts.
    @MainActor static func open(_ url:URL) async throws {
        guard thread(url,scheme:"codex") != nil else { throw Failure.invalid }
        guard enabled, env["GLASS_CODEX_DESKTOP"]?.hasPrefix("/") == true else { throw Failure.unavailable }
        let candidates = NSRunningApplication.runningApplications(withBundleIdentifier:bundleID)
            .filter { !$0.isTerminated && $0.executableURL?.path == executable }
        let ids = candidates.map { $0.processIdentifier }
        let match = await Task.detached { uniquePID(ids.filter { matchesInstance($0) }) }.value
        guard let pid = match, let app = candidates.first(where: { $0.processIdentifier == pid }),
              !app.isTerminated, app.isFinishedLaunching else { throw Failure.unavailable }
        let delivered = await Task.detached {
            let event = NSAppleEventDescriptor(eventClass:AEEventClass(kInternetEventClass),
                eventID:AEEventID(kAEGetURL),targetDescriptor:NSAppleEventDescriptor(processIdentifier:pid),
                returnID:AEReturnID(kAutoGenerateReturnID),transactionID:AETransactionID(kAnyTransactionID))
            event.setParam(NSAppleEventDescriptor(string:url.absoluteString),forKeyword:AEKeyword(keyDirectObject))
            guard let reply = try? event.sendEvent(options:[.waitForReply,.neverInteract],timeout:4) else { return false }
            return (reply.paramDescriptor(forKeyword:AEKeyword(keyErrorNumber))?.int32Value ?? 0) == 0
        }.value
        guard delivered, !app.isTerminated else { throw Failure.refused }
        _ = app.activate(options:[])
    }
}
