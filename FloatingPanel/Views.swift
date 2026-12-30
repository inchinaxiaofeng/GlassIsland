import SwiftUI
import AppKit

// Use the property wrapper even on SDKs that also export a State macro.
private typealias LocalState<Value> = SwiftUI.State<Value>

private let coral = Color(red:0.94, green:0.39, blue:0.22)
private let mint = Color(red:0.13, green:0.71, blue:0.52)
private let gold = Color(red:0.92, green:0.60, blue:0.12)
private let levels = ["P0", "P1", "P2"]
private func ink(_ priority: String) -> Color {
    priority == "P0" ? SignalColor.urgent : (priority == "P1" ? SignalColor.review : SignalColor.detail)
}

private struct ClawdMark: View {
    var body: some View {
        Canvas { context, size in
            context.scaleBy(x: size.width/24, y: size.height/18)
            func block(_ x:CGFloat, _ y:CGFloat, _ w:CGFloat, _ h:CGFloat, _ r:CGFloat, _ color:Color = coral) {
                context.fill(Path(roundedRect: CGRect(x:x,y:y,width:w,height:h),cornerRadius:r), with:.color(color))
            }
            block(3,1,18,12,3)
            block(0,4,3,6,1); block(21,4,3,6,1)
            for i in [5,9,13,17] { block(CGFloat(i),12,2.4,5,1) }
            for i in [8,14] { block(CGFloat(i),5,2,3,1,.black) }
        }.frame(width:22,height:17)
    }
}

private struct Handle: NSViewRepresentable {
    var board: Board
    var click: () -> Void = {}
    final class Zone: NSView {
        var handle: Handle?
        private var press: (point: NSPoint, offset: NSPoint)?
        private var moving = false
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
        override func resetCursorRects() { addCursorRect(bounds, cursor:.openHand) }
        override func mouseDown(with event:NSEvent) {
            guard let window else { return }
            let point = window.convertPoint(toScreen:event.locationInWindow)
            let frame = window.frame
            press = (point, NSPoint(x:point.x-frame.midX, y:point.y-frame.maxY))
            moving = false
        }
        override func mouseDragged(with event:NSEvent) {
            guard let press, let window else { return }
            let point = window.convertPoint(toScreen:event.locationInWindow)
            guard moving || hypot(point.x-press.point.x,point.y-press.point.y) > 3 else { return }
            moving = true
            handle?.board.drag(point,press.offset,false)
        }
        override func mouseUp(with event:NSEvent) {
            defer { press = nil; moving = false }
            guard let press, let window else { return }
            if moving {
                handle?.board.drag(window.convertPoint(toScreen:event.locationInWindow),press.offset,true)
            } else {
                handle?.click()
            }
        }
    }
    func makeNSView(context:Context) -> Zone { Zone() }
    func updateNSView(_ view:Zone, context:Context) { view.handle = self }
}

private struct ClockLabel: View {
    var focus: Focus
    var body: some View {
        TimelineView(.periodic(from:.now,by:1)) { t in
            Text(focus.clock(t.date)).monospacedDigit()
        }
    }
}

private func countText(_ value:Int) -> String { value > 99 ? "99+" : String(value) }

enum SignalColor {
    private static func adaptive(_ light: NSColor, _ dark: NSColor) -> Color {
        Color(nsColor:NSColor(name:nil) { appearance in
            appearance.bestMatch(from:[.aqua,.darkAqua]) == .darkAqua ? dark : light
        })
    }
    static let quiet = Color.primary.opacity(0.66)
    static let detail = adaptive(NSColor(white:0.34,alpha:1), NSColor(white:0.77,alpha:1))
    static let urgent = adaptive(NSColor(srgbRed:0.74,green:0.12,blue:0.13,alpha:1),
                                 NSColor(srgbRed:1,green:0.56,blue:0.54,alpha:1))
    // Keep project names independent of status and unread indicators.
    static func project(_ session: Session) -> Color { projectName(session.project) }
    static func projectName(_ value:String) -> Color { ProjectColor.label(value) }
    static let unread = adaptive(NSColor(srgbRed:1,green:0.50,blue:0.02,alpha:1),
                               NSColor(srgbRed:1,green:0.64,blue:0.16,alpha:1))
    static let review = adaptive(NSColor(srgbRed:0.70,green:0.28,blue:0,alpha:1),
                                 NSColor(srgbRed:1,green:0.74,blue:0.32,alpha:1))
    static let mail = adaptive(NSColor(srgbRed:0,green:0.44,blue:0.95,alpha:1),
                               NSColor(srgbRed:0.36,green:0.76,blue:1,alpha:1))
}

// A highlight sits behind the intrinsic label, outside the bar's layout
// calculation. Changing unread state never moves a divider or a hit target.
private struct SignalCapsule: View {
    let color: Color
    let lit: Bool
    let pulse: Board.Highlight?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let shape = Capsule()
        ZStack {
            if lit {
                shape.fill(color.opacity(0.16))
                shape.fill(LinearGradient(colors:[.white.opacity(0.22),.clear,color.opacity(0.07)],
                                          startPoint:.top,endPoint:.bottom))
                shape.strokeBorder(LinearGradient(colors:[.white.opacity(0.72),color.opacity(0.22),.white.opacity(0.38)],
                                                  startPoint:.top,endPoint:.bottom),lineWidth:0.7)
            }
            if !reduceMotion {
                shape.strokeBorder(color,lineWidth:1.4)
                    .shadow(color:color.opacity(0.7),radius:2)
                    .keyframeAnimator(initialValue:0.0,trigger:pulse) { view, amount in
                        view.opacity(pulse == nil ? 0 : amount)
                    } keyframes: { _ in
                        LinearKeyframe(0.95,duration:0.14)
                        CubicKeyframe(0.0,duration:0.72)
                    }
            }
        }
        .frame(height:24).padding(.horizontal,-5)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

private struct MailSlot: View {
    @ObservedObject var board: Board
    @LocalState private var over = false
    var body: some View {
        if let mail = board.mail {
            let unread = mail.online && mail.unread > 0
            let tint = unread ? SignalColor.mail : SignalColor.quiet
            Button { board.toggleMail() } label: {
                HStack(spacing:5) {
                    Image(systemName:mail.online ? (mail.unread > 0 ? "envelope.fill" : "envelope") : "wifi.slash")
                        .foregroundStyle(tint)
                    Text(mail.online ? countText(mail.unread) : "—").foregroundStyle(.primary)
                }
                .background {
                    SignalCapsule(color:SignalColor.mail,lit:unread,pulse:board.pulse(for:.mail))
                }
                .frame(minWidth:52,minHeight:26).padding(.horizontal,2)
                .background(Color.blue.opacity(mail.expanded ? 0.23 : (over ? 0.15 : 0)),in:Capsule())
                .contentShape(Rectangle())
            }.buttonStyle(.plain)
            .font(.system(size:12,weight:.semibold,design:.rounded)).monospacedDigit()
            .onHover { over = $0 }
            .help(mail.expanded ? "收起 Agent Mail" : "打开 Agent Mail · ⌘3")
            .accessibilityLabel("Agent Mail，未读 \(mail.unread)")
        }
    }
}

private struct MailReviewSlot: View {
    @ObservedObject var board: Board
    let mail: MailPresence
    @LocalState private var over = false

    var body: some View {
        Button { board.showReviews() } label: {
            ViewThatFits(in:.horizontal) {
                HStack(spacing:4) {
                    Text("待审")
                    Text(countText(mail.reviews))
                }
                HStack(spacing:2) {
                    Image(systemName:"doc.text.magnifyingglass")
                    Text(countText(mail.reviews))
                }.font(.system(size:10,weight:.bold,design:.rounded))
                    .fixedSize(horizontal:true,vertical:false)
            }
            .foregroundStyle(SignalColor.review)
            .lineLimit(1)
            .background {
                SignalCapsule(color:SignalColor.unread,lit:true,pulse:board.pulse(for:.review))
            }
            .padding(.horizontal,6)
            .frame(maxWidth:.infinity,minHeight:28)
            .background(Color.orange.opacity(over ? 0.14 : 0),in:Capsule())
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { over = $0 }
        .help("\(mail.reviewLabel) · 查看待审 · ⌘4")
        .accessibilityLabel(mail.reviewLabel)
        .accessibilityHint("打开 Agent Mail 待审列表")
    }
}

// AppKit dims the native reflections when the panel resigns key. Keep a
// narrow inner highlight even then, without taking keyboard focus.
private struct GlassRim: View {
    @Environment(\.appearsActive) private var active
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let waiting: Board.Highlight?

    var body: some View {
        let shape = RoundedRectangle(cornerRadius:25,style:.continuous)
        let glint = LinearGradient(colors:[
            .white.opacity(0.94), .black.opacity(0.17), .black.opacity(0.28),
            .white.opacity(0.35), .white.opacity(0.97)
        ],startPoint:.top,endPoint:.bottom)
        ZStack {
            shape.stroke(glint,lineWidth:5).blur(radius:3).opacity(active ? 0.22 : 0.48)
                .clipShape(shape)
            shape.inset(by:1.4).stroke(.black.opacity(0.12),lineWidth:1.3).blur(radius:1.4)
            shape.strokeBorder(glint,lineWidth:0.8)
            if !reduceMotion {
                // One soft sweep of light inside the glass. No window resize,
                // focus change or animation loop while the request stays open.
                shape.fill(SignalColor.unread.opacity(0.10))
                    .overlay(shape.strokeBorder(SignalColor.unread,lineWidth:1.6))
                    .keyframeAnimator(initialValue:0.0,trigger:waiting) { view, amount in
                        view.opacity(waiting == nil ? 0 : amount)
                    } keyframes: { _ in
                        CubicKeyframe(0.86,duration:0.20)
                        CubicKeyframe(0.0,duration:0.85)
                    }
            }
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

private struct Island: View {
    @ObservedObject var board: Board
    @Environment(\.colorScheme) private var scheme
    @Environment(\.colorSchemeContrast) private var contrast

    private var statusTip: String {
        guard let pending = board.state.sessions.first(where:\.waiting) else {
            return "Clawd Studio Kit · 运行、未读、待办 · 单击展开"
        }
        let name = pending.project.isEmpty ? pending.client : pending.project
        return "\(name) · \(pending.label) · 共 \(board.state.waiting) 个会话等你处理，点击查看"
    }

    private func status(spacing:CGFloat = 4) -> some View {
        HStack(spacing:0) {
            ZStack {
                if board.state.waiting > 0 {
                    Label(countText(board.state.waiting),systemImage:"questionmark.bubble.fill")
                        .labelStyle(IslandLabel(spacing:spacing,tint:SignalColor.unread))
                } else { ClawdMark() }
            }
            .background {
                SignalCapsule(color:SignalColor.unread,lit:board.state.waiting > 0,pulse:board.pulse(for:.waiting))
            }
            if board.online == false {
                Spacer().frame(width:12)
                Label("重连中",systemImage:"wifi.slash").foregroundStyle(.orange)
            } else {
                Spacer(minLength:5)
                Label(countText(board.state.running),systemImage:"waveform")
                    .labelStyle(IslandLabel(spacing:spacing))
                Spacer(minLength:5)
                Label(countText(board.state.unread),systemImage:board.state.unread > 0 ? "tray.fill" : "tray")
                    .labelStyle(IslandLabel(spacing:spacing,tint:board.state.unread > 0 ? SignalColor.unread : SignalColor.quiet))
                    .background {
                        SignalCapsule(color:SignalColor.unread,lit:board.state.unread > 0,pulse:board.pulse(for:.session))
                    }
                Spacer(minLength:5)
                Label(countText(board.state.remaining),systemImage:"checklist")
                    .labelStyle(IslandLabel(spacing:spacing))
            }
            if let f = board.focus {
                Spacer(minLength:5)
                ClockLabel(focus:f).foregroundStyle(.orange)
            }
        }
    }

    var body: some View {
        VStack(spacing:0) {
            HStack(spacing:0) {
                // Keep the divider fixed. Only tighten the type when larger
                // counts no longer fit at the standard size.
                ViewThatFits(in:.horizontal) {
                    status().padding(.horizontal,16)
                    status().font(.system(size:10,weight:.semibold,design:.rounded))
                        .padding(.horizontal,11)
                    status(spacing:2).font(.system(size:9,weight:.semibold,design:.rounded))
                        .padding(.horizontal,11)
                }
                .lineLimit(1)
                .frame(width:IslandMetrics.status + (board.focus == nil ? 0 : IslandMetrics.timer))
                .frame(maxHeight:.infinity)
                .overlay(Handle(board:board) { board.reveal() })
                .help(statusTip)
                .accessibilityElement(children:.ignore)
                .accessibilityLabel("等你处理 \(board.state.waiting)，运行 \(board.state.running)，未读 \(board.state.unread)，待办 \(board.state.remaining)")
                .accessibilityAction { board.reveal() }
                if board.mail != nil {
                    MailSlot(board:board)
                        .frame(width:IslandMetrics.mail)
                        .overlay(alignment:.leading) {
                            Divider().frame(height:16).allowsHitTesting(false)
                        }
                }
                if let mail = board.mail, mail.hasReviews {
                    MailReviewSlot(board:board,mail:mail)
                }
                if let relay = board.relay {
                    Button { board.showRelay() } label: {
                        Image(systemName:"arrow.triangle.branch")
                            .font(.system(size:13,weight:.semibold))
                            .foregroundStyle(relay.phase == "error" ? Color.red : SignalColor.quiet)
                            .frame(width:IslandMetrics.relay,height:32).contentShape(Rectangle())
                    }.buttonStyle(.plain)
                        .overlay(alignment:.leading) { Divider().frame(height:16).allowsHitTesting(false) }
                        .help(relay.phase == "idle" ? "展开 Relay 工作台" : "Relay · \(relay.label) · 点击展开")
                        .accessibilityLabel("Relay")
                        .accessibilityValue(relay.phase == "idle" ? "空闲" : relay.label)
                }
            }.frame(height:IslandMetrics.height)
            if let text = board.notice, board.mail?.expanded != true, board.relay?.expanded != true {
                Text(text).font(.system(size:11,weight:.medium)).lineLimit(1).truncationMode(.middle)
                    .padding(.horizontal,14).padding(.bottom,8)
                    .frame(maxWidth:.infinity)
                    .overlay(Handle(board:board) { board.reveal() })
            }
        }
        .font(.system(size:12,weight:.semibold,design:.rounded)).monospacedDigit()
        .foregroundStyle(.primary)
        .compositingGroup()
        .shadow(color:scheme == .dark ? .black.opacity(0.74) : .clear,radius:0.7,y:0.5)
        .background {
            if contrast == .increased {
                Color(nsColor:.windowBackgroundColor).opacity(0.82)
            } else if scheme == .light {
                Color(white:0.46).opacity(0.31)
            }
        }
    }
}

private struct IslandLabel: LabelStyle {
    let spacing: CGFloat
    var tint:Color = SignalColor.quiet
    func makeBody(configuration:Configuration) -> some View {
        HStack(spacing:spacing) {
            configuration.icon.foregroundStyle(tint)
            configuration.title.contentTransition(.numericText())
        }.fixedSize()
    }
}

private struct CompactLabel: LabelStyle {
    func makeBody(configuration:Configuration) -> some View {
        HStack(spacing:4) { configuration.icon; configuration.title }
    }
}

private struct Glyph: View {
    let icon: String
    let tip: String
    var color: Color = .secondary
    let action: () -> Void
    @Environment(\.colorScheme) private var scheme
    @LocalState private var over = false
    private var ink: Color {
        let foreground = scheme == .dark ? Color.white : Color.black
        if color == .primary { return foreground }
        if color == .secondary { return foreground.opacity(0.62) }
        return color
    }
    var body: some View {
        Button(action:action) {
            Image(systemName:icon).font(.system(size:12,weight:.semibold))
                .foregroundStyle(ink)
                .frame(width:25,height:25)
                .background(.primary.opacity(over ? 0.09 : 0),in:RoundedRectangle(cornerRadius:7))
                .contentShape(Rectangle())
        }.buttonStyle(.plain).onHover { over = $0 }.help(tip).accessibilityLabel(tip)
    }
}

private struct Heading: View {
    @ObservedObject var board: Board
    @Environment(\.colorScheme) private var scheme
    func segment(_ tab: Tab, _ n: Int) -> some View {
        let ink = scheme == .dark ? Color.white : Color.black
        return Button { board.select(tab) } label: {
            Text(tab == .sessions && board.state.waiting > 0 ? "待处理 \(countText(board.state.waiting))" : (tab == .summary ? tab.rawValue : "\(tab.rawValue) \(n)")).monospacedDigit()
                .font(.system(size:12,weight:board.tab == tab ? .semibold : .regular))
                .foregroundStyle(ink.opacity(board.tab == tab ? 1 : 0.72))
                .frame(width:63,height:25)
                .background(board.tab == tab ? Color(nsColor:.controlBackgroundColor).opacity(0.62) : .clear,
                            in:RoundedRectangle(cornerRadius:8))
                .contentShape(Rectangle())
        }.buttonStyle(.plain)
    }
    var body: some View {
        HStack(spacing:5) {
            HStack(spacing:6) {
                ClawdMark()
                Text("Clawd Studio Kit").font(.system(size:11,weight:.bold,design:.rounded))
                    .lineLimit(1).minimumScaleFactor(0.85)
                Spacer(minLength:0)
            }.frame(height:34).overlay(Handle(board:board,click:board.dismiss)).help("Clawd Studio Kit · 单击收起 · 拖动共享岛")
            HStack(spacing:1) {
                segment(.sessions, board.state.running)
                segment(.todos, board.state.remaining)
                if board.hasDesk { segment(.summary, 0) }
            }.padding(3).background(.primary.opacity(0.055),in:RoundedRectangle(cornerRadius:11))
            Glyph(icon:"chevron.up",tip:"收起  Esc · 切换应用  Tab / ⇧Tab") { board.dismiss() }
        }
    }
}

private struct Tile: ViewModifier {
    var accent: Color? = nil
    var wash: Color? = nil
    @LocalState private var over = false
    @Environment(\.colorScheme) var scheme
    func body(content: Content) -> some View {
        content.padding(.horizontal,11).padding(.vertical,9)
            .frame(maxWidth:.infinity,alignment:.leading)
            .background(Color(nsColor:.controlBackgroundColor).opacity(scheme == .dark ? 0.33 : 0.44),in:RoundedRectangle(cornerRadius:13))
            .background {
                if let wash {
                    RoundedRectangle(cornerRadius:13)
                        .fill(LinearGradient(colors:[wash.opacity(over ? 0.22 : 0.13),.clear],
                                             startPoint:.leading,endPoint:.trailing))
                }
            }
            .overlay(RoundedRectangle(cornerRadius:13).strokeBorder(accent ?? (over ? coral.opacity(0.6) : .primary.opacity(0.09))))
            .contentShape(Rectangle()).onHover { over = $0 }
    }
}

private struct SessionTile: View {
    let session: Session
    let board: Board
    @Environment(\.colorScheme) private var scheme
    private var ink: Color { scheme == .dark ? .white : .black }
    private var detail: Color { ink.opacity(0.7) }

    // Load each bundled mark once. A missing asset still leaves a usable card.
    private struct Agent {
        let icon: NSImage?
        let light: Color
        let dark: Color
        let background: Color
        let size: CGFloat

        init(_ name:String, light:Color, dark:Color, background:Color, size:CGFloat) {
            icon = Bundle.main.url(forResource:name,withExtension:"png").flatMap { NSImage(contentsOf:$0) }
            self.light = light
            self.dark = dark
            self.background = background
            self.size = size
        }
    }
    private static let codex = Agent("codex",light:Color(red:0,green:0.41,blue:0.36),
                                     dark:Color(red:0.44,green:0.88,blue:0.79),
                                     background:Color(red:0.13,green:0.23,blue:0.22),size:42)
    private static let claude = Agent("claude",light:Color(red:0.68,green:0.26,blue:0.12),
                                      dark:Color(red:1,green:0.68,blue:0.53),
                                      background:Color(red:1,green:0.96,blue:0.93),size:23)
    private static let antigravity = Agent("antigravity",light:Color(red:0.08,green:0.36,blue:0.72),
                                           dark:Color(red:0.52,green:0.77,blue:1),
                                           background:Color(red:0.96,green:0.98,blue:1),size:25)

    private var agent: Agent {
        if session.isCodex { return Self.codex }
        return session.isClaude ? Self.claude : Self.antigravity
    }

    private var mark: some View {
        ZStack {
            if let icon = agent.icon {
                Image(nsImage:icon).resizable().scaledToFit().frame(width:agent.size,height:agent.size)
            } else {
                Image(systemName:"terminal").foregroundStyle(agent.light)
            }
        }.frame(width:28,height:28)
         .background(agent.background,in:RoundedRectangle(cornerRadius:9))
         .accessibilityHidden(true)
    }

    var tint: Color {
        if session.waiting { return SignalColor.review }
        switch session.status {
        case "ERROR": return .red
        case "DONE": return mint
        default: return session.active ? coral : detail
        }
    }
    private var timeLabel: some View {
        Group {
            if let since = session.active ? (session.statusSince ?? session.createdAt ?? session.updatedAt)
                                          : (session.updatedAt ?? session.statusSince) {
                let date = Date(timeIntervalSince1970:since)
                Text(date,style:session.active ? .timer : .time)
                    .font(.system(size:10,design:.monospaced)).foregroundStyle(detail)
                    .frame(width:57,alignment:.trailing).lineLimit(1)
            }
        }
    }
    var body: some View {
        let text = session.cardText
        let title = text.summarized ? "会话目标 · " + text.title : text.title
        let description = [title,text.preview.map { "最近要求 · " + $0 }].compactMap { $0 }.joined(separator:"\n")
        let terminal = session.hasTerminal
        let action = terminal ? "切回原终端" : session.target?.title ?? "在 Antigravity 中打开"
        let project = session.project
        let color = scheme == .dark ? agent.dark : agent.light
        Button { Task { await board.jump(session) } } label: {
            HStack(alignment:.top,spacing:9) {
                mark.padding(.top,2)
                VStack(alignment:.leading,spacing:3) {
                    HStack(spacing:5) {
                        Text(text.title).font(.system(size:13,weight:.bold)).foregroundStyle(ink)
                            .frame(maxWidth:.infinity,alignment:.leading)
                        if session.unread == true { Circle().fill(coral).frame(width:6,height:6) }
                        Text(session.label).foregroundStyle(tint).fontWeight(.medium).fixedSize()
                        Image(systemName:terminal || (session.isCodex && session.link == nil) ? "info.circle" : "arrow.up.right")
                            .font(.system(size:10,weight:.medium)).foregroundStyle(detail)
                    }.font(.system(size:11))
                    HStack(spacing:5) {
                        Text(session.client).fontWeight(.semibold).foregroundStyle(color).fixedSize()
                        if session.commandLine {
                            Text("命令行").foregroundStyle(detail).fixedSize()
                        }
                        if let badge = session.targetBadge {
                            Text(badge).foregroundStyle(detail).fixedSize()
                        }
                        if !project.isEmpty {
                            HStack(spacing:4) {
                                Circle().fill(ProjectColor.mark(project)).frame(width:6,height:6)
                                    .accessibilityHidden(true)
                                if project != text.title && !text.title.hasSuffix(" · " + project) {
                                    Text(project).truncationMode(.middle).fontWeight(.medium)
                                        .foregroundStyle(SignalColor.project(session))
                                }
                            }
                            .help(project)
                        }
                        Spacer(minLength:2)
                        timeLabel
                    }.font(.system(size:11))
                    if let preview = text.preview {
                        HStack(spacing:4) {
                            Text("最近要求").foregroundStyle(detail).fixedSize()
                            Text(preview).font(.system(size:12)).foregroundStyle(ink.opacity(0.85))
                                .frame(maxWidth:.infinity,alignment:.leading)
                        }.font(.system(size:11))
                    }
                }.lineLimit(1)
            }.frame(height:CGFloat(text.rowHeight - 18),alignment:.top)
             .modifier(Tile(accent:session.waiting ? gold : session.unread == true ? color.opacity(0.65) : nil,
                            wash:color))
        }.buttonStyle(.plain)
         .help("\(description)\n\(action) · 右键查看更多操作")
         .contextMenu {
             Button(action) { Task { await board.jump(session) } }
                 .disabled(terminal ? session.resumeCommand == nil : session.isCodex && session.link == nil)
             if terminal && !session.isClaude && session.workspacePath?.hasPrefix("/") == true {
                 Button("打开终端，已退出时恢复会话") { Task { await board.jump(session, resume:true) } }
             }
             if session.unread == true {
                 Button("标为已读") { Task { await board.markRead(session) } }
             }
             if let link = session.link {
                 Button("复制目标会话链接") {
                     NSPasteboard.general.clearContents()
                     NSPasteboard.general.setString(link.absoluteString,forType:.string)
                 }
             }
             if let id = session.conversationID {
                 Button("复制会话 ID") {
                     NSPasteboard.general.clearContents()
                     NSPasteboard.general.setString(id,forType:.string)
                 }
             }
             if let command = session.resumeCommand {
                 Button("复制恢复命令") {
                     NSPasteboard.general.clearContents()
                     NSPasteboard.general.setString(command,forType:.string)
                 }
             }
             if !session.isCodex && !terminal {
                 Button("打开辅助功能设置") {
                     if let page = URL(string:"x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
                         NSWorkspace.shared.open(page)
                     }
                 }
             } else if !terminal, session.isCodex, let workspace = session.workspace, !workspace.isEmpty, workspace != "-" {
                 Button("切换到项目窗口") { Task { await board.focusProject(session) } }
             }
             Divider()
             Button("复制任务") {
                 NSPasteboard.general.clearContents()
                 NSPasteboard.general.setString(session.task ?? "",forType:.string)
             }
         }
    }
}

private struct Priority: View {
    let level: String
    var body: some View {
        Text(level).font(.system(size:10,weight:.bold,design:.rounded))
            .foregroundStyle(ink(level)).padding(.horizontal,6).padding(.vertical,2)
            .background(ink(level).opacity(0.12),in:RoundedRectangle(cornerRadius:5))
    }
}

private struct TodoTile: View {
    let todo: Todo
    @ObservedObject var board: Board
    @LocalState private var targeted = false
    @LocalState private var over = false
    var late: Bool { !todo.done && todo.due_state == "overdue" }
    private var following: Bool { board.meta(todo.id)?.following == true }
    private var followDisabled: Bool {
        board.saving || board.deskError || board.meta(todo.id)?.status != "todo"
    }
    private var followAction: String { following ? "移出跟进中" : "标为跟进中" }
    private func toggleFollow() { Task { await board.toggleFollow(todo) } }
    var body: some View {
        HStack(spacing:9) {
            Button { Task { await board.toggle(todo) } } label: {
                Image(systemName:todo.done ? "checkmark.circle.fill" : "circle")
                    .font(.system(size:19,weight:.medium))
                    .foregroundStyle(todo.done ? mint : Color.secondary.opacity(0.55))
                    .frame(width:23,height:30).contentShape(Rectangle())
            }.buttonStyle(.plain).help(todo.done ? "恢复任务" : "完成任务")
            VStack(alignment:.leading,spacing:4) {
                Text(todo.title).font(.system(size:13,weight:.medium)).lineLimit(3)
                    .strikethrough(todo.done).foregroundStyle(todo.done ? .secondary : .primary)
                HStack(spacing:7) {
                    Priority(level:todo.priority)
                    if let meta=board.meta(todo.id) {
                        if meta.following && !todo.done { Text("跟进中").foregroundStyle(SignalColor.review).fixedSize() }
                        if !meta.project.isEmpty { Text(meta.project).lineLimit(1).foregroundStyle(SignalColor.projectName(meta.project)) }
                        if todo.due_time.isEmpty && !meta.due.isEmpty { Text(meta.due).foregroundStyle(String(meta.due.prefix(10)) < board.desk.date ? SignalColor.urgent : SignalColor.detail) }
                    }
                    if let url=board.sourceURL(for:todo) {
                        SourceButton(board:board, url:url, label:url.isFileURL ? "原文 ↗" : "飞书原文 ↗")
                            .fixedSize()
                    }
                    if !todo.due_time.isEmpty {
                        Label(todo.due_time,systemImage:"clock").foregroundStyle(late ? SignalColor.urgent : (todo.due_state == "soon" ? SignalColor.review : SignalColor.detail))
                    }
                    if todo.is_daily != 0 { Label("每日",systemImage:"repeat") }
                    if todo.pomo_count > 0 { Label("\(todo.pomo_count)",systemImage:"timer") }
                }.font(.system(size:10.5)).foregroundStyle(.secondary).labelStyle(CompactLabel())
            }.frame(maxWidth:.infinity,alignment:.leading).contentShape(Rectangle())
             .onTapGesture(count:2) { board.edit(todo) }
            if over {
                Glyph(icon:"pencil",tip:"编辑任务") { board.edit(todo) }
            }
            if !todo.done {
                if board.hasDesk {
                    Glyph(icon:following ? "flag.fill" : "flag",tip:followAction,
                          color:following ? SignalColor.review : .secondary,action:toggleFollow)
                        .disabled(followDisabled)
                }
                Image(systemName:"line.3.horizontal").foregroundStyle(.tertiary)
                    .font(.system(size:12,weight:.medium)).frame(width:18,height:28)
                    .contentShape(Rectangle()).draggable(board.token + ":" + String(todo.id)) {
                        Text(todo.title).lineLimit(1).padding(8).background(.regularMaterial,in:Capsule())
                    }.help("拖到另一项的上半或下半部排序，或拖到上方的优先级")
            }
        }
        .modifier(Tile(accent:targeted ? coral : (late ? Color.red.opacity(0.42) : nil)))
        .onHover { over = $0 }
        .dropDestination(for:String.self) { items,point in
            !todo.done && board.drop(items,priority:todo.priority,before:todo.id,after:point.y > 28)
        } isTargeted: { targeted = $0 }
        .contextMenu {
            if board.hasDesk && !todo.done {
                Button(followAction,action:toggleFollow).disabled(followDisabled)
            }
            Button("编辑任务") { board.edit(todo) }
            Button(todo.done ? "恢复任务" : "标为完成") { Task { await board.toggle(todo) } }
            if !todo.done {
                Menu("优先级") {
                    ForEach(levels,id:\.self) { p in
                        Button(p) { Task { await board.move(todo.id,to:p) } }
                    }
                }
                Button("开始 25 分钟专注") {
                    board.focus = Focus(id:todo.id,end:Date().addingTimeInterval(1500))
                    board.layout()
                }.disabled(board.focus != nil)
            }
            Divider()
            Button("删除任务…",role:.destructive) {
                board.deleteTarget = todo
                board.setMode(.expanded)
            }.disabled(board.draft != nil)
        }
    }
}

private struct Editor: View {
    @ObservedObject var board: Board
    @Binding var draft: Draft
    @FocusState private var editing: Bool
    var body: some View {
        VStack(spacing:10) {
            TextField("任务名称", text:$draft.title)
                .textFieldStyle(.plain).font(.system(size:14))
                .focused($editing).onSubmit { Task { await board.save() } }
            Divider()
            HStack(spacing:8) {
                Picker("优先级",selection:$draft.priority) {
                    ForEach(levels,id:\.self) { Text($0).tag($0) }
                }.labelsHidden().frame(width:60)
                TextField("HH:mm", text:$draft.due).frame(width:61)
                    .help("可选，24 小时制，如 18:00")
                    .onSubmit { Task { await board.save() } }
                Toggle("每日",isOn:$draft.daily).toggleStyle(.checkbox)
                Spacer(minLength:0)
                Button("取消") { board.cancel() }.buttonStyle(.plain)
                Button(draft.original == nil ? "添加" : "保存") { Task { await board.save() } }
                    .buttonStyle(.borderedProminent).disabled(!draft.valid)
            }.controlSize(.small)
        }.padding(12)
        .background(.background,in:RoundedRectangle(cornerRadius:12))
        .overlay(RoundedRectangle(cornerRadius:12).strokeBorder(coral.opacity(0.65)))
        #if !TEST
        .onAppear { DispatchQueue.main.async { editing = true } }
        #endif
    }
}

private struct ProgressLine: View {
    @ObservedObject var board: Board
    @LocalState private var target: String?
    var body: some View {
        let total = board.state.todos.count
        let done = total - board.state.remaining
        HStack(spacing:8) {
            Text("今日完成").foregroundStyle(.secondary)
            Text("\(done)/\(total)").fontWeight(.semibold).monospacedDigit()
            GeometryReader { g in
                Capsule().fill(.primary.opacity(0.10)).overlay(alignment:.leading) {
                    Capsule().fill(LinearGradient(colors:[coral,gold],startPoint:.leading,endPoint:.trailing))
                        .frame(width:g.size.width * CGFloat(done) / CGFloat(max(1,total)))
                        .animation(.easeOut(duration:0.2),value:done)
                }
            }.frame(height:5).accessibilityHidden(true)
            ForEach(levels,id:\.self) { level in
                Priority(level:level).padding(.vertical,4)
                    .overlay(RoundedRectangle(cornerRadius:6).strokeBorder(target == level ? coral : .clear))
                    .dropDestination(for:String.self) { items,_ in
                        board.drop(items,priority:level)
                    } isTargeted: { target = $0 ? level : nil }
            }
        }.font(.system(size:11))
    }
}

struct BoardView: View {
    @ObservedObject var board: Board
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        Group {
            if board.mode == .compact {
                Island(board:board)
                    .overlay { GlassRim(waiting:board.state.waiting > 0 ? board.pulse(for:.waiting) : nil) }
            } else { expanded }
        }.frame(maxWidth:.infinity,maxHeight:.infinity).tint(coral)
    }
    private var expanded: some View {
        VStack(spacing:9) {
            Heading(board:board)
            if let text = board.message ?? (board.online == false ? "本机服务未连接，正在重试…" : board.notice) {
                Text(text).lineLimit(1).font(.system(size:12,weight:.medium)).foregroundStyle(coral)
            }
            if let f = board.focus {
                HStack {
                    Image(systemName:"timer").foregroundStyle(coral)
                    Text(board.state.todos.first { $0.id == f.id }?.title ?? "专注中").lineLimit(1)
                    Spacer()
                    ClockLabel(focus:f)
                    Glyph(icon:"stop.fill",tip:"结束专注") { board.focus = nil; board.layout() }
                }.font(.system(size:12,weight:.semibold))
            }
            if board.tab == .todos { ProgressLine(board:board) }
            if let d = board.draft {
                Editor(board:board,draft:Binding(get:{ board.draft ?? d }, set:{ if board.draft != nil { board.draft = $0 } }))
                    .disabled(board.saving)
            }
            if let target = board.deleteTarget {
                HStack {
                    Text("删除「\(target.title)」？").lineLimit(1).truncationMode(.middle)
                    Spacer()
                    Button("取消") { board.cancel() }
                    Button("删除",role:.destructive) { Task { await board.remove() } }
                }.controlSize(.small).disabled(board.saving)
            }
            content.frame(maxHeight:.infinity)
                .disabled(board.saving || board.draft != nil || board.deleteTarget != nil || board.online == false)
            if board.reportPrompt {
                VStack(alignment:.leading,spacing:6) {
                    Text("今天还没有日报").font(.system(size:12,weight:.semibold))
                    Text("生成时会将今天的会话片段和待办交给 Codex 处理。")
                        .font(.system(size:11)).foregroundStyle(.secondary)
                    HStack {
                        Button("打开目录") {
                            if !board.openDocument(board.reportDirectory) { board.hint("未能打开日报目录") }
                        }
                        Spacer()
                        Button("取消") { board.reportPrompt = false; board.layout() }
                        Button("生成并打开") { Task { await board.generateReport() } }
                            .buttonStyle(.borderedProminent)
                    }.controlSize(.small)
                }.padding(9).background(.primary.opacity(0.055),in:RoundedRectangle(cornerRadius:12))
            }
            Divider()
            HStack(spacing:8) {
                Button { board.edit() } label: {
                    Label("添加任务",systemImage:"plus").font(.system(size:12,weight:.semibold))
                        .padding(.horizontal,12).frame(height:28)
                        .foregroundStyle(.white).background(coral,in:Capsule())
                }.buttonStyle(.plain).help("添加任务  ⌘N").disabled(board.draft != nil || board.deleteTarget != nil || board.online == false || board.saving)
                Spacer()
                if board.saving { ProgressView().controlSize(.small) }
                Button { board.openReport() } label: {
                    HStack(spacing:4) {
                        if board.generating { ProgressView().controlSize(.small) }
                        else { Image(systemName:"doc.text") }
                        Text(board.generating ? "生成中" : "日报")
                    }.font(.system(size:12,weight:.medium))
                        .frame(width:66,height:29)
                        .background(.primary.opacity(0.065),in:Capsule()).contentShape(Rectangle())
                }.buttonStyle(.plain).disabled(board.generating).help("打开日报中心，离线时查看本地日报")
                let restore = board.manualSize != nil || board.enlarged
                Glyph(icon:restore ? "arrow.down.right.and.arrow.up.left" : "arrow.up.left.and.arrow.down.right",
                      tip:restore ? "恢复自动大小" : "放大面板 · 拖动边缘或角落可调整大小",color:.primary) { board.toggleSize() }

            }
        }
        .foregroundStyle(scheme == .dark ? Color.white : Color.black)
        .padding(.horizontal,14).padding(.top,11).padding(.bottom,13)
        .overlay(alignment:.bottomTrailing) {
            Image(systemName:"line.diagonal").font(.system(size:10,weight:.medium))
                .foregroundStyle(scheme == .dark ? Color.white.opacity(0.7) : Color.black.opacity(0.6))
                .padding(7).allowsHitTesting(false)
        }

    }

    @ViewBuilder private var content: some View {
        if board.tab == .summary {
            DeskSummary(board:board)
        } else if board.tab == .todos && board.hasDesk {
            ScrollView {
                LazyVStack(spacing:8) {
                    DeskTop(board:board)
                    if board.visibleRows.isEmpty {
                        Text("此分组暂无任务").font(.caption).foregroundStyle(.secondary).padding()
                    }
                    ForEach(board.visibleRows) { t in TodoTile(todo:t,board:board) }
                }
            }
        } else if (board.tab == .sessions ? board.state.sessions.isEmpty : board.state.todos.isEmpty) {
            VStack(spacing:9) {
                Image(systemName:board.tab == .sessions ? "bubble.left.and.bubble.right" : "checkmark.circle")
                    .font(.system(size:25)).foregroundStyle(coral)
                Text(board.online == nil ? "正在连接…" : (board.tab == .sessions ? "暂无会话" : "今天还没有待办"))
                    .font(.system(size:13,weight:.medium)).foregroundStyle(.secondary)
            }.frame(maxWidth:.infinity,maxHeight:.infinity)
        } else {
            ScrollView {
                LazyVStack(spacing:7) {
                    if board.tab == .sessions {
                        ForEach(board.state.sessions) { s in SessionTile(session:s,board:board) }
                    } else {
                        ForEach(board.rows) { t in TodoTile(todo:t,board:board) }
                    }
                }.padding(.vertical,1)
            }.scrollIndicators(.automatic).id(board.tab.rawValue + (board.tab == .sessions ? String(board.state.waiting) : ""))
        }
    }
}
