import AppKit
import Carbon
import Darwin

// A lock file can outlive a session. Only a live foreground owner with a
// controlling terminal can identify a tab. Never match project names or titles.
enum TerminalNavigation {
    enum Target: Equatable {
        case running(String), stopped, unavailable
    }

    static func locate(_ session: Session, resume: Bool) async -> Target {
        await Task.detached {
            guard let id = session.conversationID else { return Target.unavailable }
            let home = FileManager.default.homeDirectoryForCurrentUser
            if session.isClaude {
                return claude(id, home: home)
            }
            let path: URL
            let client: String
            if session.isCodex {
                guard case .terminal(let owner) = session.target,
                      CodexThreads().resolve(session) == session.target else { return .unavailable }
                path = CodexThreads.home.appendingPathComponent("thread-writer-locks/\(owner).lock")
                client = "codex"
            } else {
                let index = Antigravity.Index()
                guard let agent = session.agentID, let target = session.terminalAgentID,
                      index.destination(agent, isCLI: session.isCLI == true).id == target,
                      index.destination(target).terminal else { return .unavailable }
                path = home.appendingPathComponent(".gemini/antigravity-cli/presence/\(target.uuidString.lowercased()).lock")
                client = "agy"
            }
            let result = owner(of: path, client: client)
            if result == .stopped && (!resume || session.active || session.waiting) { return .unavailable }
            return result
        }.value
    }

    static func owner(of lock: URL, client: String) -> Target {
        var file = stat()
        guard lstat(lock.path, &file) == 0, file.st_mode & S_IFMT == S_IFREG,
              file.st_uid == getuid() else { return .unavailable }
        var pids = [pid_t](repeating: 0, count: 8)
        let count = proc_listpidspath(UInt32(PROC_ALL_PIDS), 0, lock.path, 0, &pids,
                                      Int32(pids.count * MemoryLayout<pid_t>.size))
        if count == 0 { return .stopped }
        guard count == MemoryLayout<pid_t>.size else { return .unavailable }
        return terminal(pid: pids[0], client: client)
    }

    // Claude registers interactive sessions by PID. Reject stale registrations
    // and background workers without a terminal, including recycled PIDs.
    private static func claude(_ id: String, home: URL) -> Target {
        struct Record: Decodable {
            let pid: pid_t
            let sessionId: String
            let kind: String
            let entrypoint: String
        }
        let root = home.appendingPathComponent(".claude/sessions")
        let files = (try? FileManager.default.contentsOfDirectory(at: root, includingPropertiesForKeys: nil)) ?? []
        var matches = [Target]()
        for url in files where url.pathExtension == "json" {
            var file = stat()
            guard lstat(url.path, &file) == 0, file.st_mode & S_IFMT == S_IFREG,
                  file.st_uid == getuid(), file.st_size <= 256 * 1024,
                  let data = try? Data(contentsOf: url), let row = try? JSONDecoder().decode(Record.self, from: data),
                  row.sessionId.lowercased() == id, row.kind == "interactive", row.entrypoint == "cli",
                  url.lastPathComponent == "\(row.pid).json" else { continue }
            matches.append(terminal(pid: row.pid, client: "claude", registered: file.st_birthtimespec.tv_sec))
        }
        return matches.count == 1 ? matches[0] : .unavailable
    }

    private static func terminal(pid: pid_t, client: String, registered: Int? = nil) -> Target {
        var info = proc_bsdinfo()
        let size = Int32(MemoryLayout<proc_bsdinfo>.size)
        var path = [CChar](repeating: 0, count: 4096)
        guard pid > 0, proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &info, size) == size,
              info.pbi_uid == getuid(), info.pbi_flags & UInt32(PROC_FLAG_CTTY) != 0,
              info.pbi_pgid == info.e_tpgid, info.pbi_pgid != 0,
              proc_pidpath(pid, &path, UInt32(path.count)) > 0,
              (String(cString: path) as NSString).lastPathComponent == client,
              let device = devname(Int32(bitPattern: info.e_tdev), S_IFCHR) else { return .unavailable }
        if let registered, Int(info.pbi_start_tvsec) > registered { return .unavailable }
        let tty = String(cString: device)
        guard tty.range(of: #"^ttys[0-9]+$"#, options: .regularExpression) != nil else { return .unavailable }
        return .running("/dev/" + tty)
    }

    static func focusScript(_ tty: String) -> String? {
        guard tty.range(of: #"^/dev/ttys[0-9]+$"#, options: .regularExpression) != nil else { return nil }
        return """
        tell application id "com.apple.Terminal"
            with timeout of 2 seconds
                set hits to 0
                repeat with w in windows
                    repeat with t in tabs of w
                        if tty of t is "\(tty)" then
                            set hits to hits + 1
                            set destination to contents of t
                            set hostWindow to contents of w
                        end if
                    end repeat
                end repeat
                if hits is not 1 then return false
                if tty of destination is not "\(tty)" then return false
                set miniaturized of hostWindow to false
                set selected of destination to true
                set index of hostWindow to 1
                activate
                return (selected of destination and frontmost of hostWindow and tty of destination is "\(tty)")
            end timeout
        end tell
        """
    }

    @MainActor static func focus(_ tty: String) -> Bool {
        guard let script = focusScript(tty) else { return false }
        return run(script)
    }

    // The command consists of a fixed client and validated UUID. Only the
    // explicit restore action can start a new terminal, with a quoted directory.
    static func restoreScript(_ command: String, directory: String) -> String? {
        let parts = command.split(separator: " ")
        guard parts.count == 3, let id = UUID(uuidString: String(parts[2])),
              id.uuidString.lowercased() == parts[2], directory.hasPrefix("/"), directory != "/",
              !directory.unicodeScalars.contains(where: { CharacterSet.controlCharacters.contains($0) }) else { return nil }
        let executable: String
        switch (parts[0], parts[1]) {
        case ("codex", "resume"): executable = "/opt/homebrew/bin/codex"
        case ("agy", "--conversation"): executable = FileManager.default.homeDirectoryForCurrentUser.path + "/.local/bin/agy"
        default: return nil
        }
        var isDirectory: ObjCBool = false
        guard FileManager.default.isExecutableFile(atPath: executable),
              FileManager.default.fileExists(atPath: directory, isDirectory: &isDirectory), isDirectory.boolValue else { return nil }
        func quote(_ text: String) -> String { "'" + text.replacingOccurrences(of: "'", with: "'\\''") + "'" }
        let shell = "cd -- " + quote(directory) + " && " + quote(executable) + " \(parts[1]) \(parts[2])"
        let escaped = shell.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"")
        return """
        tell application id "com.apple.Terminal"
            with timeout of 2 seconds
                do script "\(escaped)"
                activate
                return true
            end timeout
        end tell
        """
    }

    @MainActor static func start(_ command: String, directory: String) -> Bool {
        guard let script = restoreScript(command, directory: directory) else { return false }
        return run(script, requestPermission: true)
    }

    @MainActor private static func run(_ script: String, requestPermission: Bool = false) -> Bool {
        #if TEST
        return false
        #else
        guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.Terminal").first,
              !app.isTerminated else { return false }
        let target = NSAppleEventDescriptor(processIdentifier: app.processIdentifier)
        guard AEDeterminePermissionToAutomateTarget(target.aeDesc, typeWildCard, typeWildCard, requestPermission) == noErr,
              let result = NSAppleScript(source: script)?.executeAndReturnError(nil) else { return false }
        return result.booleanValue && app.isActive
        #endif
    }
}
