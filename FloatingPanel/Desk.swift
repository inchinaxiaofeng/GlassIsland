import SwiftUI
import AppKit

// Use the property wrapper on SDKs that also export a State macro.
private typealias LocalState<Value> = SwiftUI.State<Value>

// Keep the original HTTPS URL for copying or an explicit web fallback.
enum MessageLink {
    // Match the two canonical link formats produced by Kit, including the
    // repeated chat and thread IDs. Validate before changing the scheme.
    private static let pattern = try! NSRegularExpression(pattern:
        #"\Ahttps://applink\.feishu\.cn/client/(?:chat/open\?openChatId=oc_[a-zA-Z0-9_-]+&position=[0-9]+|thread/open\?open_chat_id=(oc_[a-zA-Z0-9_-]+)&open_thread_id=(omt_[a-zA-Z0-9_-]+)&openchatid=\1&openthreadid=\2&thread_position=[0-9]+)\z"#)

    static func direct(_ url: URL) -> URL? {
        let address = url.absoluteString
        guard address.utf8.count <= 2048,
              pattern.firstMatch(in:address, range:NSRange(address.startIndex..., in:address)) != nil,
              var parts = URLComponents(url: url, resolvingAgainstBaseURL: false) else { return nil }
        parts.scheme = "feishu"
        return parts.url
    }

    static func source(_ address: String, allowLocal: Bool = false) -> URL? {
        guard let url = URL(string:address) else { return nil }
        if allowLocal && url.isFileURL && ["html","htm"].contains(url.pathExtension.lowercased()) {
            return url
        }
        guard url.absoluteString == address, direct(url) != nil else { return nil }
        return url
    }
}

struct SourceButton: View {
    @ObservedObject var board: Board
    let url: URL
    let label: String
    var body: some View {
        Button(label) {
            if let direct = MessageLink.direct(url) {
                if !board.openDocument(direct) { board.hint("无法打开飞书，请右键选择网页版") }
            } else if !url.isFileURL || !["html","htm"].contains(url.pathExtension.lowercased()) || !board.openDocument(url) {
                board.hint("无法打开原始记录")
            }
        }
        .buttonStyle(.plain).foregroundStyle(.blue)
        .contextMenu {
            if MessageLink.direct(url) != nil {
                Button("用网页版打开") {
                    if !board.openDocument(url) { board.hint("无法打开原文网页") }
                }
                Button("复制原文链接") {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(url.absoluteString, forType:.string)
                }
            }
        }
    }
}

struct Suggestion: Decodable, Identifiable, Equatable {
    let source,version,title,level,project,origin,note,due,url,previous:String
    let closed:Bool
    var boardURL:String? = nil
    var id:String { source + ":" + version }
}
struct DeskItem: Decodable, Identifiable, Equatable {
    let id:Int
    let title,priority,due,origin,project,url,status,note,created:String
    let following:Bool
}
struct Finished: Decodable, Equatable { let title,finished:String }
struct DeskData: Decodable, Equatable {
    var items:[Suggestion] = []
    var tasks:[DeskItem] = []
    var done:[Finished] = []
    var sync = "正在读取同步状态"
    var date = ""
    var path = ""
}
enum DeskFilter:String,CaseIterable {case all="未完成", today="今天", follow="跟进中", done="已完成"}
extension Board {
    func meta(_ id:Int) -> DeskItem? { desk.tasks.first{$0.id==id} }
    func sourceURL(for todo: Todo) -> URL? {
        if let address = meta(todo.id)?.url, let url = MessageLink.source(address, allowLocal:true) {
            return url
        }
        return todo.inbox_url.flatMap { MessageLink.source($0) }
    }
    var visibleRows:[Todo] {
        rows.filter { row in
            switch deskFilter {
            case .all: return !row.done
            case .done: return row.done
            case .today:
                guard let m = meta(row.id) else { return !row.done }
                return !row.done && (m.due.isEmpty ? m.created.hasPrefix(desk.date) || row.is_daily != 0 : String(m.due.prefix(10)) <= desk.date)
            case .follow: return !row.done && meta(row.id)?.following == true
            }
        }
    }
    #if TEST
    // Opt in only for the bridge test. Other UI fixtures supply DeskData directly.
    static var testDeskScript: URL?
    #else
    static var deskScript: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".gemini/config/scripts/clawd_desk.py")
    }
    #endif
    func toggleFollow(_ todo: Todo) async {
        // Desk exposes a toggle, so a missing or stale flag cannot be treated as false.
        guard hasDesk, !saving, !deskError, !todo.done,
              state.todos.contains(where: { $0.id == todo.id && !$0.done }),
              meta(todo.id)?.status == "todo" else { return }
        await refreshDesk(force:true, request:["action":"follow", "id":String(todo.id)])
    }
    func refreshDesk(force:Bool = false, request:[String:String] = [:]) async {
        guard hasDesk else { return }
        #if TEST
        guard let file = Self.testDeskScript else { return }
        #else
        let file = Self.deskScript
        #endif
        let writing = !request.isEmpty
        guard force || (!deskReading && !saving && Date().timeIntervalSince(lastDesk) > (mode == .compact ? 55 : 12)) else { return }
        if writing && saving { return }
        if deskReading && !writing { if force { lastDesk = .distantPast }; return }
        if writing { saving = true }
        deskVersion += 1
        let stamp = deskVersion
        deskReading = true
        lastDesk = Date()
        defer { if stamp == deskVersion { deskReading = false }; if writing { saving = false } }
        do {
            let data = try await Task.detached(priority:.utility) {
                let p=Process(), input=Pipe(), output=Pipe()
                p.executableURL=URL(fileURLWithPath:"/usr/bin/python3")
                p.arguments=["-IB",file.path]
                p.standardInput=input
                p.standardOutput=output
                p.standardError=FileHandle.nullDevice
                try p.run()
                let timeout=DispatchWorkItem { if p.isRunning { p.terminate() } }
                DispatchQueue.global().asyncAfter(deadline:.now()+12,execute:timeout)
                defer { timeout.cancel() }
                var line=try JSONEncoder().encode(request)
                line.append(10)
                try input.fileHandleForWriting.write(contentsOf:line)
                try input.fileHandleForWriting.close()
                let data=output.fileHandleForReading.readDataToEndOfFile()
                p.waitUntilExit()
                guard p.terminationStatus==0 else { throw URLError(.cannotParseResponse) }
                return data
            }.value
            guard stamp == deskVersion else { return }
            if let error=(try JSONSerialization.jsonObject(with:data) as? [String:Any])?["error"] as? String {
                hint(error); lastDesk = .distantPast; return
            }
            let next = try JSONDecoder().decode(DeskData.self,from:data)
            // Following only changes Desk metadata. Use the returned snapshot
            // directly, without delaying the flag on a second HUD round trip.
            if writing && request["action"] != "follow" {
                revision += 1
                if let snapshot = try? await service.snapshot() { apply(snapshot) }
                if request["action"] == "accept" { deskFilter = .all; hint("已保存到我的待办") }
            }
            if desk != next {
                let previous = Set(desk.items.map(\.id))
                if !desk.date.isEmpty && next.items.contains(where:{ !previous.contains($0.id) }) {
                    announce("AI 收件箱 · \(next.items.count) 条待确认")
                }
                desk = next
                layout()
            }
            #if !TEST
            let hour = Calendar.current.component(.hour,from:Date())
            let today = next.date
            let defaults = UserDefaults.standard
            if hour >= 18 && defaults.string(forKey:"summaryEvening") != today {
                defaults.set(today,forKey:"summaryEvening")
                announce("今日完成 \(next.done.filter{$0.finished.hasPrefix(today)}.count) 项 · 还有 \(next.tasks.filter{$0.status=="todo"}.count) 项")
            } else if (9..<18).contains(hour) && defaults.string(forKey:"summaryMorning") != today {
                defaults.set(today,forKey:"summaryMorning")
                let yesterday = DeskSummary.day(Calendar.current.date(byAdding:.day,value:-1,to:Date())!)
                announce("昨日完成 \(next.done.filter{$0.finished.hasPrefix(yesterday)}.count) 项 · 今日及逾期待办 \(next.tasks.filter{$0.status=="todo" && !$0.due.isEmpty && String($0.due.prefix(10)) <= today}.count) 项")
            }
            #endif
            if deskError { deskError=false }
        } catch {
            guard stamp == deskVersion else { return }
            if !deskError { deskError=true }
            if writing { lastDesk = .distantPast; hint("操作未确认，请刷新后查看") }
        }
    }
    func openFull() {
        let page = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".local/share/clawd-daily/我的待办.html")
        guard desk.path == page.path, openDocument(page) else { hint("待办页面尚未就绪"); return }
        dismiss()
    }
}

private struct SuggestionTile:View {
    @ObservedObject var board:Board
    let item:Suggestion
    @LocalState private var expanded=false
    @LocalState private var title=""
    @LocalState private var level="P1"
    @LocalState private var due=""
    func act(_ action:String) {
        var request=["action":action,"source":item.source,"version":item.version]
        if expanded { request["title"]=title;request["level"]=level;request["due"]=due }
        Task { await board.refreshDesk(force:true,request:request) }
    }
    var body: some View {
        VStack(alignment:.leading,spacing:7) {
            HStack {
                Text(item.project.isEmpty ? "飞书" : item.project).foregroundStyle(SignalColor.projectName(item.project))
                Text(item.origin).lineLimit(1).foregroundStyle(.secondary)
                Spacer()
                Text(item.level)
            }.font(.system(size:11,weight:.medium))
            if !item.previous.isEmpty {
                Text((item.closed ? "原文有变动，保留原记录 · " : "更新建议 · ")+item.previous).lineLimit(2).foregroundStyle(.orange)
            }
            Button {
                if !expanded { title=item.title;level=item.level;due=item.due }
                expanded.toggle(); board.focusPanel()
            } label:{
                HStack {
                    Text(item.title).font(.system(size:13,weight:.semibold)).multilineTextAlignment(.leading).lineLimit(expanded ? nil : 2)
                    Spacer()
                    Image(systemName:expanded ? "chevron.up" : "pencil").foregroundStyle(.secondary)
                }.contentShape(Rectangle())
            }.buttonStyle(.plain)
            if expanded {
                Text(item.note).foregroundStyle(.secondary).textSelection(.enabled)
                if !item.closed { Text("修改后点下方按钮保存").font(.caption2).foregroundStyle(.secondary) }
                if !item.closed {
                    TextField("任务名称",text:$title)
                    HStack {
                        Picker("",selection:$level) { ForEach(["P0","P1","P2"],id:\.self) { Text($0) } }.labelsHidden().frame(width:70)
                        TextField("YYYY-MM-DD 或加 HH:mm",text:$due)
                    }
                }
            } else if !item.due.isEmpty { Text("期限  "+item.due).foregroundStyle(.secondary) }
            HStack {
                if let url=MessageLink.source(item.url, allowLocal:item.source.hasPrefix("board_")) {
                    SourceButton(board:board, url:url, label:item.source.hasPrefix("board_") ? "看板原项 ↗" : "飞书原文 ↗")
                }
                if let address=item.boardURL, !address.isEmpty, let url=URL(string:address), url.isFileURL, ["html","htm"].contains(url.pathExtension.lowercased()) {
                    Button("看板原项 ↗") { if !board.openDocument(url) { board.hint("无法打开历史看板") } }.buttonStyle(.plain).foregroundStyle(.blue)
                }
                Spacer()
                Button(item.closed ? "知道了" : "忽略") { act("ignore") }.buttonStyle(.bordered)
                if !item.closed {
                    Button(item.previous.isEmpty ? "加入待办" : "确认更新") { act("accept") }
                        .buttonStyle(.borderedProminent).tint(.blue)
                }
            }.controlSize(.small)
        }.font(.system(size:12)).padding(11).background(Color.blue.opacity(0.065),in:RoundedRectangle(cornerRadius:12))
    }
}

struct DeskTop:View {
    @ObservedObject var board:Board
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        let items=board.desk.items
        let ink = scheme == .dark ? Color.white : Color.black
        let selection = scheme == .dark ? Color.white.opacity(0.16) : Color.white.opacity(0.9)
        if !items.isEmpty {
            Button { board.inboxOpen.toggle() } label:{
                HStack {
                    Label("AI 收件箱 · \(items.count)",systemImage:"tray.full").fontWeight(.semibold)
                    Spacer()
                    Image(systemName:board.inboxOpen ? "chevron.up" : "chevron.down")
                }.contentShape(Rectangle())
            }.buttonStyle(.plain).font(.system(size:13)).padding(.horizontal,5)
            if board.inboxOpen {
                ForEach(Array(items.prefix(board.moreInbox ? items.count : 2))) { item in
                    SuggestionTile(board:board,item:item)
                }
                if items.count>2 {
                    Button(board.moreInbox ? "收起为两条" : "查看其余 \(items.count-2) 条"){ board.moreInbox.toggle() }
                        .buttonStyle(.plain).foregroundStyle(.blue)
                }
            }
        }
        HStack {
            Text("我的待办").fontWeight(.semibold)
            Button("展开全部") { board.openFull() }.buttonStyle(.plain).foregroundStyle(SignalColor.mail)
            Spacer()
            Text(board.deskError ? "读取失败，保留上次结果" : board.desk.sync).lineLimit(2).foregroundStyle(.secondary)
            Button { Task { await board.refreshDesk(force:true) } } label:{Image(systemName:"arrow.clockwise")}
                .buttonStyle(.plain).help("刷新本地收件箱")
        }.font(.system(size:11)).padding(.horizontal,3)
        HStack(spacing:3) {
            ForEach(DeskFilter.allCases,id:\.self) { filter in
                Button { board.deskFilter=filter } label: {
                    Text(filter.rawValue).font(.system(size:12,weight:board.deskFilter==filter ? .semibold : .regular))
                        .frame(maxWidth:.infinity).frame(height:24)
                        .foregroundStyle(ink.opacity(board.deskFilter == filter ? 1 : 0.72))
                        .background(board.deskFilter == filter ? selection : .clear,in:RoundedRectangle(cornerRadius:7))
                        .contentShape(Rectangle())
                }.buttonStyle(.plain)
                 .accessibilityAddTraits(board.deskFilter == filter ? .isSelected : [])
            }
        }.padding(3).background(ink.opacity(0.06),in:RoundedRectangle(cornerRadius:10))
    }
}

struct DeskSummary:View {
    @ObservedObject var board:Board
    static func day(_ date:Date)->String { let f=DateFormatter(); f.locale=Locale(identifier:"en_US_POSIX"); f.dateFormat="yyyy-MM-dd";return f.string(from:date) }
    @LocalState private var period="今天"
    var body:some View {
        let cal=Calendar(identifier:.iso8601)
        let start=cal.startOfDay(for:Date())
        let since = period=="昨天" ? cal.date(byAdding:.day,value:-1,to:start)! :
            period=="本周" ? cal.dateInterval(of:.weekOfYear,for:start)!.start :
            period=="本月" ? cal.dateInterval(of:.month,for:start)!.start : start
        let first=Self.day(since)
        let done=board.desk.done.filter{ String($0.finished.prefix(10)) >= first && (period != "昨天" || $0.finished < board.desk.date) }
        let pending=board.desk.tasks.filter{$0.status=="todo"}
        let following=pending.filter{$0.following}
        let tomorrow=Self.day(cal.date(byAdding:.day,value:1,to:start)!)
        let near=pending.filter{ !$0.due.isEmpty && String($0.due.prefix(10))<=tomorrow }
        ScrollView {
            VStack(alignment:.leading,spacing:10) {
                if board.deskError { Text("读取失败，保留上次结果").foregroundStyle(.secondary) }
                Picker("期间",selection:$period){ForEach(["今天","昨天","本周","本月"],id:\.self){Text($0).tag($0)}}
                    .pickerStyle(.segmented).labelsHidden()
                Text("已完成 · \(done.count)").font(.headline).foregroundStyle(.green)
                if done.isEmpty { Text("这段时间还没有勾选完成的任务").foregroundStyle(.secondary) }
                ForEach(done.indices,id:\.self) { i in
                    HStack(alignment:.top){Text(String(done[i].finished.dropFirst(5).prefix(11))).foregroundStyle(.secondary);Text(done[i].title)}
                }
                Divider()
                Text("截至明天到期 · \(near.count)").font(.headline)
                ForEach(near) { t in Text(t.due+"  "+t.title) }
                Text("当前跟进中 · \(following.count)").font(.headline)
                ForEach(following) { t in Text("• "+t.title) }
                Text("其他待办 · \(pending.filter{!$0.following && !near.contains($0)}.count)").font(.headline)
                ForEach(pending.filter{!$0.following && !near.contains($0)}) { t in Text("• "+t.title) }
                Text("按手动完成时间自动更新，跨天后可在「昨天」查看。").font(.caption).foregroundStyle(.secondary)
            }.font(.system(size:12)).frame(maxWidth:.infinity,alignment:.leading).padding(6)
        }
    }
}
