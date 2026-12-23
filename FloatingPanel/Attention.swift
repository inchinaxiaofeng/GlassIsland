import Foundation

/// Monitor just the current turn. Retain byte offsets and request IDs, never
/// question text, replies or tool arguments. Async calls return before the user replies.
actor InputMonitor {
    private struct Cursor {
        let turn: String
        let path: String
        var offset: UInt64
        var confirmed = false
        var requests = [String:Bool]() // true for async
        mutating func consume(_ line: Data) {
            guard line.count < 1_048_576,
                  line.range(of:Data("task_started".utf8)) != nil ||
                  line.range(of:Data("request_user_input".utf8)) != nil ||
                  (!requests.isEmpty && (line.range(of:Data("function_call_output".utf8)) != nil ||
                    line.range(of:Data("send_user_message_question_reply".utf8)) != nil)),
                  let obj = try? JSONSerialization.jsonObject(with:line) as? [String:Any],
                  let payload = obj["payload"] as? [String:Any],
                  let type = payload["type"] as? String else { return }
            if type == "task_started", obj["type"] as? String == "event_msg" {
                confirmed = payload["turn_id"] as? String == turn
                requests.removeAll()
                return
            }
            guard confirmed, obj["type"] as? String == "response_item" else { return }
            if type == "message", payload["role"] as? String == "user",
               let content = payload["content"] as? [[String:Any]] {
                for part in content {
                    guard let text = part["text"] as? String,
                          text.hasPrefix("<send_user_message_question_reply>") else { continue }
                    requests = requests.filter { !text.contains($0.key) }
                }
            } else if let id = payload["call_id"] as? String, !id.isEmpty {
                if type == "function_call", let name = payload["name"] as? String,
                   ["request_user_input","request_user_input_async"].contains(name) {
                    requests[id] = name.hasSuffix("_async")
                } else if type == "function_call_output", requests[id] == false {
                    requests.removeValue(forKey:id)
                }
            }
        }

        mutating func scan() throws -> Bool {
            let file = try FileHandle(forReadingFrom:URL(fileURLWithPath:path))
            defer { try? file.close() }
            let end = try file.seekToEnd()
            guard offset <= end else { confirmed = false; requests.removeAll(); return false }
            try file.seek(toOffset:offset)
            // Do not treat a partially written record as an answer. Large turns
            // catch up over multiple refreshes without blocking the main thread.
            let remaining = end-offset
            let limit = min(remaining, 4_194_304)
            if limit > 0, let data = try file.read(upToCount:Int(limit)) {
                var start = data.startIndex
                while let newline = data[start...].firstIndex(of:10) {
                    consume(data[start..<newline])
                    start = newline + 1
                }
                offset += UInt64(start)
                if start == 0 && limit == 4_194_304 { offset += limit }
                if limit < remaining { return false }
            }
            return confirmed && !requests.isEmpty
        }
    }

    private var cursors = [String:Cursor]()
    func enrich(_ input:[Session]) -> [Session] {
        let state = CodexThreads()
        let history = CodexThreads(history:true)
        var rows = input
        lazy var agents = Antigravity.Index()
        for i in rows.indices {
            if rows[i].isCodex {
                rows[i].target = state.resolve(rows[i])
            } else if let id = rows[i].agentID {
                rows[i].agentTarget = agents.destination(id,isCLI:rows[i].isCLI == true)
            }
        }
        // The HUD returns only ten cards. Include waiting desktop conversations
        // even if no hook was installed, or newer events pushed them off the list.
        var current = [String:Cursor]()
        let sql = """
            SELECT thread_id, turn_id, rollout_byte_offset, started_at FROM thread_turns t
            WHERE status = 'inProgress' AND started_at >= ?
              AND NOT EXISTS (SELECT 1 FROM thread_turns t2 WHERE t2.thread_id = t.thread_id
                AND t2.rollout_ordinal > t.rollout_ordinal)
            """
        for row in history.query(sql,String(Int(Date().timeIntervalSince1970)-86400)) ?? [] {
            guard let offset = UInt64(row[2]), let saved = state.desktopThread(historyID:row[0]) else { continue }
            let id = saved.id
            var cursor = cursors[id].flatMap { $0.turn == row[1] && $0.path == saved.path ? $0 : nil }
                ?? Cursor(turn:row[1],path:saved.path,offset:offset)
            let waiting = (try? cursor.scan()) == true
            current[id] = cursor
            guard waiting else { continue }
            if let i = rows.firstIndex(where: { $0.isCodex && $0.conversationID == id }) {
                rows[i].inputRequested = true
            } else {
                let name = state.query("SELECT name FROM threads WHERE id = ?",id)?.first?.first
                var card = Session(id:"codex:"+id,status:"RUNNING",source:"codex",
                    workspace:(saved.cwd as NSString).lastPathComponent, workspacePath:saved.cwd,
                    conversationTitle:name.flatMap { $0.isEmpty ? nil : $0 } ?? saved.title,
                    requestPreview:"", statusSince:Double(row[3]))
                card.target = state.resolve(card)
                if card.target == .exact(id) { card.inputRequested = true; rows.append(card) }
            }
        }
        cursors = current
        return rows.filter(\.waiting) + rows.filter { !$0.waiting }
    }
}
