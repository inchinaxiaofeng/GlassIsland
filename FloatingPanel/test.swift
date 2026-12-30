import SwiftUI
import AppKit
import Carbon.HIToolbox

extension PanelApp {
    func runChecks() {
        Task { @MainActor in
            func pause() async { try? await Task.sleep(for:.milliseconds(360)) }
            func verify(_ ok: Bool, _ label:String) {
                guard ok else { print("FAIL",label); exit(1) }
                print("PASS",label)
            }
            @MainActor func capture(_ name:String) async {
                await pause()
                guard let path = ProcessInfo.processInfo.environment["CLAWD_TEST_PREVIEW"] else { return }
                let v = panel.contentView!
                v.layoutSubtreeIfNeeded()
                let rep = v.bitmapImageRepForCachingDisplay(in:v.bounds)!
                v.effectiveAppearance.performAsCurrentDrawingAppearance {
                    v.cacheDisplay(in:v.bounds,to:rep)
                }
                try! rep.representation(using:.png, properties:[:])!.write(to:URL(fileURLWithPath:path+"-"+name+".png"))
            }
            for path in ["chat/open?openChatId=oc_demo&position=48",
                         "thread/open?open_chat_id=oc_demo&open_thread_id=omt_demo&openchatid=oc_demo&openthreadid=omt_demo&thread_position=9"] {
                let link = URL(string:"https://applink.feishu.cn/client/" + path)!
                verify(MessageLink.direct(link)?.absoluteString == "feishu://applink.feishu.cn/client/" + path,
                       "Feishu direct link keeps chat or thread position")
            }
            for invalid in ["file:///example.html", "https://applink.feishu.cn.other.example/client/chat/open?a=b",
                            "https://applink.feishu.cn/client/other/open?a=b","https://applink.feishu.cn/client/chat/open"] {
                verify(MessageLink.direct(URL(string:invalid)!) == nil,"leave other links alone")
            }
            do {
                let chat = "https://applink.feishu.cn/client/chat/open?openChatId=oc_a1_B-X&position=103"
                let thread = "https://applink.feishu.cn/client/thread/open?open_chat_id=oc_ab&open_thread_id=omt_A-b_1&openchatid=oc_ab&openthreadid=omt_A-b_1&thread_position=9"
                let invalid = [chat + "&next=1", chat + "#fragment", chat + "\n", " " + chat,
                               chat.replacingOccurrences(of:"103",with:"１２３"),
                               chat.replacingOccurrences(of:"oc_a1_B-X",with:"oc_%41"),
                               thread.replacingOccurrences(of:"openchatid=oc_ab",with:"openchatid=oc_other"),
                               thread.replacingOccurrences(of:"openthreadid=omt_A-b_1",with:"openthreadid=omt_other")]
                verify(invalid.allSatisfy { MessageLink.source($0) == nil }, "reject altered Feishu links")
                let links: [Any] = [chat,thread,NSNull(),42,["link":chat],"file:///example.html"]
                let todos = links.enumerated().map { i,link -> [String:Any] in
                    ["id":i+1,"title":"任务","status":i == 1 ? "done" : "todo","priority":"P1",
                     "due_time":"","is_daily":0,"pomo_count":0,"inbox_url":link]
                }
                let data = try! JSONSerialization.data(withJSONObject:["sessions":[],"todos":todos])
                let rows = try! JSONDecoder().decode(Snapshot.self,from:data).todos
                let probe = Board()
                verify(rows.count == links.count && rows[1].done &&
                       probe.sourceURL(for:rows[0])?.absoluteString == chat &&
                       probe.sourceURL(for:rows[1])?.absoluteString == thread &&
                       rows.dropFirst(2).allSatisfy { probe.sourceURL(for:$0) == nil },
                       "HUD links for pending and completed tasks ignore malformed and local sources")
                probe.desk.tasks = [DeskItem(id:1,title:"任务",priority:"P1",due:"",origin:"",project:"",
                                             url:thread,status:"todo",note:"",created:"",following:false)]
                verify(probe.sourceURL(for:rows[0])?.absoluteString == thread &&
                       MessageLink.source("file:///example.html",allowLocal:true)?.isFileURL == true,
                       "Desk links take precedence and local board pages remain available")
            }
            do {
                let sample = Session(id:"codex:sample",status:"RUNNING",source:"codex",workspace:"orchard")
                let done = Session(id:"codex:done",status:"DONE",source:"codex",workspace:" orchard ",unread:true)
                let agy = Session(id:"agy:sample",status:"DONE",source:"antigravity",workspace:"-",workspacePath:#"C:\src\Orchard\"#)
                let cli = Session(id:"claude:sample",status:"RUNNING",source:"claude",workspace:"/Users/demo/orchard/")
                verify(agy.project == "Orchard" && cli.project == "orchard" &&
                       [done,agy,cli].allSatisfy { SignalColor.project($0) == SignalColor.project(sample) } &&
                       SignalColor.project(sample) != SignalColor.projectName("atlas-kit"),
                       "project color follows the folder across clients, paths, status and unread changes")
                verify(SignalColor.project(Session(id:"codex:none",status:"DONE")) == .secondary &&
                       SignalColor.projectName("Session") == .secondary &&
                       ProjectColor.shortName(workspace:"https://example.com/a",workspacePath:nil).isEmpty &&
                       ProjectColor.shortName(workspace:"",workspacePath:"C:").isEmpty,
                       "missing, generic and URL workspaces have no project accent")
                let names = ["orchard", "atlas-kit", "agy", "项目乙", "island", "Clawd Studio", "Relay"]
                verify(names.compactMap(ProjectColor.slot) == Array(0...6),
                       "stable project swatches match ClawdKit reference values for ASCII and Unicode")
                for dark in [false,true] {
                    var env = EnvironmentValues()
                    env.colorScheme = dark ? .dark : .light
                    func luminance(_ color:Color) -> Double {
                        let c = color.resolve(in:env)
                        return 0.2126 * Double(c.linearRed) + 0.7152 * Double(c.linearGreen) + 0.0722 * Double(c.linearBlue)
                    }
                    let bg = luminance(Color(white:dark ? 0.28 : 0.90))
                    verify(names.allSatisfy { name in
                        let fg = luminance(SignalColor.projectName(name))
                        return (max(fg,bg) + 0.05) / (min(fg,bg) + 0.05) >= 4.5
                    }, "project labels contrast on " + (dark ? "dark" : "light") + " sample cards")
                }
            }
            let command = SecondAccount.executable + " --user-data-dir=" + SecondAccount.desktop.path
            verify(SecondAccount.matches(command) && !SecondAccount.matches(SecondAccount.executable) && !SecondAccount.matches(command+"-copy"),"only the exact second desktop profile")
            verify(SecondAccount.uniquePID([]) == nil && SecondAccount.uniquePID([1,2]) == nil && SecondAccount.uniquePID([7]) == 7,"no default for absent or ambiguous instance")
            verify(Bundle.main.object(forInfoDictionaryKey:"CFBundleName") as? String == "Glass Island" &&
                   Bundle.main.executableURL?.lastPathComponent == "GlassIsland" &&
                   panel.title == "Glass Island" && item.button?.toolTip == "Glass Island","consistent Glass Island identity")
            verify(Bundle.main.url(forResource:"GlassIsland",withExtension:"icns")
                .flatMap { NSImage(contentsOf:$0) } != nil,"bundled Glass Island icon loads")
            // Send events only to the isolated test panel, without moving the user's cursor.
            @MainActor func mouse(_ type: NSEvent.EventType, at point: NSPoint, clicks: Int = 1) {
                let event = NSEvent.mouseEvent(with:type,location:point,modifierFlags:[],
                    timestamp:ProcessInfo.processInfo.systemUptime,windowNumber:panel.windowNumber,
                    context:nil,eventNumber:0,clickCount:type == .mouseMoved ? 0 : clicks,pressure:0)!
                panel.sendEvent(event)
            }
            let titleCard = try! JSONDecoder().decode(Session.self,from:Data(#"{"id":"example","status":"RUNNING","conversationTitle":"原始标题","summarizedTitle":true,"requestPreview":"最新请求","task":"旧请求","isCLI":true}"#.utf8))
            verify(titleCard.cardText.summarized && titleCard.cardText.title == "原始标题" && titleCard.cardText.preview == "最新请求" &&
                   titleCard.commandLine && titleCard.cardText.rowHeight == 78,"decode separate title, request and CLI without growing the two-line card")
            verify(["claude","codex","antigravity"].allSatisfy { name in
                Bundle.main.url(forResource:name,withExtension:"png").flatMap { NSImage(contentsOf:$0) } != nil
            },"all three session marks load from the bundle")
            var sampleCard = titleCard
            sampleCard.requestPreview = ""
            verify(sampleCard.cardText.preview == nil && sampleCard.cardText.rowHeight == 60,"explicit empty preview suppresses stale task")
            sampleCard.requestPreview = "  原始标题\n"
            verify(sampleCard.cardText.preview == nil,"do not repeat normalized title")
            let noise = ["收到！", "OK.", "继续吧", "keep going", "<task-notification>已完成",
                         "<system-reminder>通知", "<image name=\"[Image #1]\">", "/Users/demo/hidden.png",
                         #"C:\work\hidden.png"#, "https://example.org/session", "www.example.org"]
            verify(noise.allSatisfy { value in
                sampleCard.requestPreview = value
                return sampleCard.cardText.preview == nil && sampleCard.cardText.title == "原始标题"
            },"ignore acknowledgements, notifications, attachments, paths and standalone links")
            sampleCard.requestPreview = "继续检查 [同步报告](https://example.org/log) \n<task-id>hidden</task-id>"
            verify(sampleCard.cardText.preview == "继续检查 同步报告","retain the request and the link label")
            sampleCard.conversationTitle = "# AGENTS.md instructions\n<instructions>private</instructions>\n## My request for Codex:\n核对提交"
            verify(sampleCard.cardText.title == "核对提交","extract a request after the instruction envelope")
            sampleCard.conversationTitle = "https://example.org/"
            sampleCard.requestPreview = "继续检查日志"
            verify(sampleCard.cardText.title == "继续检查日志" && !sampleCard.cardText.summarized &&
                   sampleCard.cardText.preview == nil,"an invalid summary falls back to the actual request")
            sampleCard.workspace = "https-github-com-demo-project"
            verify(sampleCard.project.isEmpty,"hide URL-derived project names")
            sampleCard.workspace = nil
            sampleCard.conversationTitle = nil
            sampleCard.workspacePath = "/work/历史记录容错-深度4/workspaces/3"
            sampleCard.requestPreview = ""
            verify(sampleCard.cardText.title == "历史记录容错-深度4 · 3","numeric CLI workspace identifies its run")
            var legacy = Session(id:"legacy",status:"DONE",task:"# Files mentioned by the user:\n/path/hidden.png\n## My request for Codex:\n检查导出\n<image name=\"[Image #1]\"></image>")
            verify(legacy.cardText.title == "检查导出" && legacy.cardText.preview == nil,"legacy attachment wrapper stripped")
            legacy.task = "# Files mentioned by the user:\n/path/hidden.png"
            verify(!legacy.cardText.title.contains("hidden.png"),"truncated attachment list is not a request")
            legacy.task = "等待新任务"
            verify(legacy.cardText.title == "会话 legacy","no fabricated idle message for an unnamed card")
            // Reproduce a laptop anchor that is technically still on the new main screen.
            typealias Display = IslandPlacement.Display
            let laptop = Display(id:"laptop",visible:NSRect(x:0,y:0,width:1470,height:923))
            let wide = Display(id:"wide",visible:NSRect(x:0,y:63,width:2048,height:1059))
            let portrait = Display(id:"portrait",visible:NSRect(x:-1152,y:512,width:1152,height:2048))
            let top = IslandPlacement.dragged(NSRect(x:577,y:878,width:316,height:38),on:laptop,primary:true)
            verify(top == .primary && top.resolve([laptop])?.anchor == NSPoint(x:735,y:916),"top snap follows primary")
            verify(top.resolve([wide,portrait])?.anchor == NSPoint(x:1024,y:1115),"recenter when old anchor remains on-screen")
            verify(top.resolve([portrait,wide])?.anchor == NSPoint(x:-576,y:2553),"primary swap with negative origin")
            verify(top.resolve([]) == nil,"allow empty display list during reconnect")
            let pinned = IslandPlacement.dragged(NSRect(x:-734,y:2515,width:316,height:38),on:portrait,primary:false)
            let saved = try! JSONEncoder().encode(pinned)
            let restored = try! JSONDecoder().decode(IslandPlacement.self,from:saved)
            verify(restored.resolve([wide])?.anchor == NSPoint(x:1024,y:1115),"disconnected secondary falls back to primary")
            let moved = Display(id:"portrait",visible:NSRect(x:2048,y:-240,width:900,height:1600))
            verify(restored.resolve([wide,moved])?.anchor == NSPoint(x:2498,y:1353),"reconnected screen restores pinned location after scale and origin change")
            let free = IslandPlacement.dragged(NSRect(x:290,y:400,width:316,height:38),on:wide,primary:true)
            let changed = Display(id:"wide",visible:NSRect(x:100,y:0,width:1031,height:555.5))
            let scaled = free.resolve([changed])!.anchor
            verify(abs(scaled.x-327.5) < 0.01 && abs(scaled.y-210) < 0.01,"custom position scales relative to visible area")
            let edge = IslandPlacement.dragged(NSRect(x:1732,y:63,width:316,height:38),on:wide,primary:true)
            verify(edge.resolve([changed])?.anchor == NSPoint(x:1124,y:45),"right and bottom snap survive resize")
            do {
                var memory = IslandPlacements.restore(saved)
                verify(memory.position(on:[wide,portrait]) == pinned, "migrate the legacy single display preference")
                memory.remember(free,on:wide)
                memory.remember(pinned,on:portrait)
                let persisted = try! JSONEncoder().encode(memory)
                var afterRestart = IslandPlacements.restore(persisted)
                verify(afterRestart.position(on:[wide,portrait]) == pinned &&
                       afterRestart.position(on:[portrait,wide]) == pinned,
                       "restart and primary switch keep the last explicit display")
                verify(afterRestart.position(on:[changed]).resolve([changed])?.anchor == scaled,
                       "unplug falls back to the other display's own scaled position")
                verify(afterRestart.position(on:[laptop]) == .primary &&
                       afterRestart.position(on:[]).resolve([]) == nil,
                       "unknown display uses top center and an empty screen list is safe")
                verify(afterRestart.position(on:[changed,moved]).resolve([changed,moved])?.anchor == NSPoint(x:2498,y:1353),
                       "reconnect after fallback restores the preferred display without overwriting it")
                afterRestart.remember(.primary,on:wide)
                verify(afterRestart.position(on:[wide,portrait]) == .primary &&
                       afterRestart.position(on:[portrait]) == pinned,
                       "top center clears only the primary's saved offset")
                verify(IslandPlacements.restore(Data("invalid".utf8)).position(on:[wide]) == .primary,
                       "malformed display preferences safely reset to the primary")
                let real = NSScreen.screens.map { IslandPlacement.describe($0) }
                if real.count >= 2, let other = real.dropFirst().first(where: { $0.id != real[0].id }) {
                    let first = real[0]
                    var actual = IslandPlacements()
                    for (screen,dx) in [(first,CGFloat(-42)), (other,CGFloat(42))] {
                        let frame = NSRect(x:screen.visible.midX + dx - 100,y:screen.visible.maxY - 45,width:200,height:38)
                        actual.remember(.dragged(frame,on:screen,primary:screen.id == first.id,snap:false),on:screen)
                    }
                    let loaded = IslandPlacements.restore(try! JSONEncoder().encode(actual))
                    let fallback = loaded.position(on:[first]).resolve([first])?.anchor
                    let reattached = loaded.position(on:real).resolve(real)?.anchor
                    verify(fallback?.x.rounded() == (first.visible.midX - 42).rounded() &&
                           fallback?.y.rounded() == (first.visible.maxY - 7).rounded() &&
                           reattached?.x.rounded() == (other.visible.midX + 42).rounded() &&
                           reattached?.y.rounded() == (other.visible.maxY - 7).rounded(),
                           "two connected Mac displays restore separate positions from the same saved record")
                }
            }
            panel.orderFrontRegardless()
            await board.refresh()
            verify(board.online == true && board.state.running == 2 && board.state.unread == 1 && board.state.remaining == 4,"read state")
            verify(panel.frame.height == 38 && panel.level == .floating && !panel.hidesOnDeactivate,"island")
            guard let glass = panel.contentView as? NSGlassEffectView else { exit(1) }
            verify(glass.style == .regular && glass.contentView?.bounds.size == panel.frame.size,"system Liquid Glass")
            verify(glass.tintColor == nil && glass.appearance == nil,"compact glass does not force a dark tint")
            for appearance in [NSAppearance.Name.aqua,.darkAqua] {
                panel.appearance = NSAppearance(named:appearance)
                verify(glass.effectiveAppearance.bestMatch(from:[.aqua,.darkAqua]) == appearance,
                       "compact glass inherits " + appearance.rawValue)
            }
            panel.appearance = nil
            verify(!panel.hasShadow,"compact glass has no window shadow")
            verify(glass.layer?.masksToBounds == true && glass.layer?.cornerRadius == 19,"clip compact glass to its curved edge")
            let probe = Board()
            probe.apply(board.state)
            verify(probe.highlight == nil,"initial unread snapshot is quiet")
            var incoming = probe.state
            incoming.sessions[2].unread = false
            incoming.sessions[1].unread = true
            probe.apply(incoming)
            let firstSignal = probe.highlight
            verify(firstSignal?.source == .session,"new unread ID pulses even when count is unchanged")
            incoming.sessions.reverse()
            probe.apply(incoming)
            incoming.sessions[1].unread = false
            probe.apply(incoming)
            verify(probe.highlight == firstSignal,"refresh, reorder and read do not repeat a pulse")
            probe.online = false
            probe.apply(board.state)
            verify(probe.highlight == firstSignal,"reconnect resets unread baseline silently")
            probe.setMode(.expanded)
            probe.apply(incoming)
            probe.apply(board.state)
            probe.setMode(.compact)
            verify(probe.highlight == firstSignal,"expanding and folding do not replay notifications")
            do {
                let reminders = Board()
                let a = Session(id:"a",status:"WAITING_FOR_INPUT",workspace:"Orchard")
                let b = Session(id:"b",status:"WAITING_FOR_APPROVAL")
                let c = Session(id:"c",status:"ATTENTION")
                let baseline = Snapshot(sessions:[a,b])
                reminders.apply(baseline)
                verify(reminders.highlight == nil && reminders.notice == nil && reminders.state.waiting == 2,
                       "startup waiting cards are counted without a banner queue or flash")
                reminders.apply(Snapshot(sessions:[b,a]))
                reminders.apply(Snapshot(sessions:[a]))
                reminders.apply(baseline)
                verify(reminders.highlight == nil, "temporarily absent or reordered waiting cards stay quiet")
                reminders.apply(Snapshot(sessions:[a,c]))
                let first = reminders.pulse(for:.waiting)
                verify(first != nil && reminders.state.waiting == 2 && !c.active,
                       "ATTENTION flashes for a new ID at the same total")
                reminders.apply(Snapshot(sessions:[a,c]))
                reminders.apply(Snapshot(sessions:[c,a]))
                verify(reminders.highlight == first && reminders.mode == .compact && reminders.notice == nil &&
                       reminders.size.height == IslandMetrics.height, "polling does not replay or resize a waiting flash")
                reminders.apply(Snapshot(sessions:[Session(id:"a",status:"RUNNING"),c]))
                reminders.apply(Snapshot(sessions:[a,c]))
                verify(reminders.highlight != first, "a later request in the same session flashes again")
                let second = reminders.highlight
                reminders.online = false
                reminders.apply(Snapshot(sessions:[Session(id:"new",status:"WAITING_FOR_USER")]))
                verify(reminders.highlight == second && reminders.notice == nil, "offline backlog is silent on reconnect")
                reminders.setMode(.expanded)
                reminders.apply(baseline)
                reminders.setMode(.compact)
                reminders.apply(baseline)
                verify(reminders.highlight == second && reminders.notice == nil, "expanded requests never replay when folded")
            }
            await capture("island")
            bridge.start()
            bridge.receive(["expanded":true,"unread":-1,"online":true],at:0)
            bridge.receive(["expanded":2,"unread":1,"online":"true"],at:0)
            verify(board.mail == nil, "invalid peer messages ignored")
            bridge.receive(["expanded":false,"unread":3,"online":true],at:1)
            verify(panel.frame.width == 238 && board.mail?.unread == 3,"shared slots")
            verify(board.highlight == nil,"first mail heartbeat does not animate")
            await capture("shared")
            let idleRelay:[String:Any] = ["visible":true,"expanded":false,"phase":"idle","calls":0,"limit":0]
            let busyRelay:[String:Any] = ["visible":true,"expanded":false,"phase":"running","calls":4,"limit":7]
            var openRelay = busyRelay
            openRelay["expanded"] = true
            bridge.receiveRelay(["visible":true,"expanded":false,"phase":"running","calls":9,"limit":7],at:1)
            verify(board.relay == nil,"invalid Relay counters ignored")
            bridge.receiveRelay(idleRelay,at:1)
            verify(panel.frame.width == 280 && board.relay?.label == "Relay","separate Relay slot on shared bar")
            await capture("relay-idle")
            await checkMailReviews(verify:verify,capture:capture) { p in
                mouse(.leftMouseDown,at:p)
                mouse(.leftMouseUp,at:p)
            }
            bridge.receiveRelay(idleRelay,at:8)
            bridge.expire(at:8)
            verify(board.mail == nil && panel.frame.width == 218,"icon-only Relay also fits without mail")
            board.announce("Test")
            let relayOnly = panel.frame
            bridge.receiveRelay(openRelay,at:9)
            verify(!panel.isVisible && panel.frame == relayOnly && relayOnly.height == 60,
                   "Relay alone keeps the compact anchor during a notice")
            board.advanceNotice()
            bridge.receiveRelay(idleRelay,at:10)
            verify(panel.isVisible && panel.frame.size == NSSize(width:218,height:38),"Relay alone restores the compact bar")
            bridge.receive(["expanded":false,"unread":3,"online":true],at:10)
            // Exercise the actual handle, including multiple drag events after
            // the window has moved. All coordinates here are AppKit screen points.
            @MainActor func dragBar(to topCenter:NSPoint) {
                let grab = NSPoint(x:32,y:19)
                let from = panel.convertPoint(toScreen:grab)
                let end = NSPoint(x:topCenter.x+grab.x-panel.frame.width/2,y:topCenter.y-19)
                mouse(.leftMouseDown,at:grab)
                let midway = NSPoint(x:(from.x+end.x)/2,y:(from.y+end.y)/2)
                mouse(.leftMouseDragged,at:panel.convertPoint(fromScreen:midway))
                mouse(.leftMouseDragged,at:panel.convertPoint(fromScreen:end))
                mouse(.leftMouseUp,at:panel.convertPoint(fromScreen:end))
            }
            let display = NSScreen.screens[0]
            let centerX = display.visibleFrame.midX.rounded()
            let topY = (display.visibleFrame.maxY-7).rounded()
            let menuY = display.frame.maxY-1
            dragBar(to:NSPoint(x:centerX,y:display.visibleFrame.midY.rounded()+19))
            verify(panel.frame.midY == display.visibleFrame.midY.rounded() && board.mode == .compact,
                   "drag from top to center without clicking")
            let beforeDrop = bridge.events.count
            dragBar(to:NSPoint(x:centerX+105,y:menuY+19))
            verify(bridge.events.count == beforeDrop+1,"only publish the final drag position")
            verify(panel.frame.maxY == topY && panel.frame.midX == centerX+105,
                   "menu bar drop docks at release X not middle of screen")
            dragBar(to:NSPoint(x:centerX+16,y:menuY+19))
            verify(panel.frame.maxY == topY && panel.frame.midX == centerX+16,
                   "slide along top inside old center snap threshold")
            dragBar(to:NSPoint(x:centerX-60,y:topY-33))
            verify(panel.frame.midX == centerX-60 && panel.frame.maxY == topY-33,
                   "drag away after menu bar docking")
            dragBar(to:NSPoint(x:centerX,y:menuY+19))
            verify(panel.frame.maxY == topY && panel.frame.midX == centerX &&
                   bridge.events.last?.1["frame"] as? String == NSStringFromRect(panel.frame),
                   "return to top center and publish corrected anchor")
            bridge.receiveRelay(busyRelay,at:1)
            verify(panel.frame.width == 280 && board.relay?.label == "4/7","stable Relay slot during task")
            await capture("relay-progress")
            let branchPoint = NSPoint(x:panel.frame.width-IslandMetrics.relay/2,y:19)
            mouse(.leftMouseDown,at:branchPoint)
            mouse(.leftMouseUp,at:branchPoint)
            await pause()
            verify(bridge.events.last?.1["target"] as? String == "relay" &&
                   bridge.events.last?.1["action"] as? String == "show","Relay slot requests its own window")
            @MainActor func drop(_ source:String, _ dx:CGFloat, _ dy:CGFloat = 0) {
                let frame = NSRect(x:centerX+dx-190,y:topY+dy-260,width:380,height:260)
                bridge.move(Notification(name:SharedIsland.moveName,userInfo:["source":source,"frame":NSStringFromRect(frame)]))
            }
            let oldFrame = panel.frame
            drop("relay",60)
            verify(panel.frame == oldFrame,"closed panels cannot move the island")
            bridge.receiveRelay(openRelay,at:2)
            verify(!panel.isVisible && panel.frame == oldFrame && board.mode == .compact,"Relay takes over host anchor")
            drop("mail",60)
            drop("relay",100000)
            verify(panel.frame == oldFrame,"ignore wrong owner and offscreen drops")
            drop("relay",73,-42)
            verify(!panel.isVisible && panel.frame == oldFrame.offsetBy(dx:73,dy:-42) &&
                   bridge.events.last?.1["panelDrag"] as? Bool == true,"Relay moves the hidden shared anchor")
            drop("relay",0)
            layout(on:[laptop])
            verify(!panel.isVisible && panel.frame.midX == 735 && panel.frame.maxY == 916,"Relay keeps anchor on simulated laptop")
            layout(on:[wide,portrait])
            verify(!panel.isVisible && panel.frame.midX == 1024 && panel.frame.maxY == 1115 &&
                bridge.events.last?.1["frame"] as? String == NSStringFromRect(panel.frame) &&
                bridge.events.last?.1["visible"] as? Bool == true,"Relay gets updated frame while host yields")
            layout()
            bridge.receiveRelay(busyRelay,at:3)
            verify(panel.isVisible && panel.frame == oldFrame,"Relay returns bar on fold")
            bridge.receiveRelay(openRelay,at:4)
            expand()
            verify(panel.isVisible && board.mode == .expanded &&
                bridge.events.contains { $0.1["target"] as? String == "relay" && $0.1["action"] as? String == "hide" },
                "host panel closes Relay")
            bridge.receiveRelay(idleRelay,at:5)
            fold()
            bridge.receive(["expanded":false,"unread":3,"online":true],at:10)
            bridge.expire(at:12)
            verify(board.relay == nil && board.mail != nil && panel.frame.width == 238,"Relay expiry leaves mail attached")
            bridge.receiveRelay(idleRelay,at:13)
            bridge.receiveRelay(["visible":false],at:14)
            verify(board.relay == nil && panel.frame.width == 238,"Relay quit releases its slot")
            await pause()
            mouse(.mouseMoved,at:NSPoint(x:panel.frame.width-30,y:19))
            await pause()
            verify(board.mode == .compact, "envelope hover stays compact")
            let envelope = NSPoint(x:panel.frame.width - 31,y:19)
            mouse(.leftMouseDown,at:envelope)
            mouse(.leftMouseUp,at:envelope)
            await pause()
            verify(bridge.events.last?.1["frame"] as? String == NSStringFromRect(panel.frame),"mail receives current anchor")
            verify(bridge.events.last?.1["action"] as? String == "show","request mail panel")
            verify(bridge.events.last?.1["mailReplacesIsland"] as? Bool == true,"show advertises replacement")
            let shared = panel.frame
            let mailOpen: [String:Any] = ["expanded":true,"unread":3,"online":true]
            let mailClosed: [String:Any] = ["expanded":false,"unread":3,"online":true]
            let start = bridge.events.count
            bridge.receive(mailOpen,at:2)
            await pause()
            verify(!panel.isVisible && board.mode == .compact,"mail replaces the bar")
            board.focus = Focus(id:1,end:Date().addingTimeInterval(1200))
            layout()
            for time in [4.0,6,8] {
                bridge.receive(mailOpen,at:time)
                bridge.publish(force:true)
                verify(!panel.isVisible && panel.frame == shared,"stable hidden bar during mail heartbeat")
            }
            let heartbeats = bridge.events.dropFirst(start)
            verify(heartbeats.count == 3 && heartbeats.allSatisfy { name, info in
                name == SharedIsland.hostName && info["visible"] as? Bool == true &&
                info["expanded"] as? Bool == false && info["mailReplacesIsland"] as? Bool == true &&
                info["frame"] as? String == NSStringFromRect(shared)
            },"no false detach or repeated commands while ordered out")
            board.focus = nil
            bridge.expire(at:14)
            verify(!panel.isVisible && board.mail != nil,"identical heartbeats keep ownership alive")
            drop("mail",-66,-55)
            bridge.receive(mailClosed,at:15)
            verify(panel.isVisible && panel.frame == shared.offsetBy(dx:-66,dy:-55),"mail collapse restores bar at its new anchor")
            dragBar(to:NSPoint(x:centerX,y:menuY+19))
            bridge.receive(mailOpen,at:16)
            verify(!panel.isVisible,"yield again before switching from menu")
            expand()
            let hide = bridge.events.last { $0.0 == SharedIsland.commandName }?.1
            verify(hide?["action"] as? String == "hide" && hide?["mailReplacesIsland"] as? Bool == true &&
                   hide?["frame"] as? String == NSStringFromRect(shared),"menu switches back with compact hide anchor")
            verify(panel.isVisible && board.mode == .expanded && panel.frame.width == 380,"Clawd reopens from hidden state")
            bridge.receive(mailOpen,at:17)
            verify(panel.isVisible && board.mode == .expanded,"late open heartbeat cannot steal Clawd")
            bridge.receive(mailClosed,at:18)
            fold()
            await pause()
            let center = NSPoint(x:100,y:19)
            mouse(.leftMouseDown,at:center)
            mouse(.leftMouseUp,at:center)
            await pause()
            verify(board.mode == .expanded && panel.frame.width == 380 && panel.islandFocused,"click expands and focuses")
            verify(!panel.hasShadow,"expanded panel has no dark window rim")
            verify(glass.style == .regular,"expanded text uses regular glass")
            verify(glass.appearance == nil && glass.tintColor == nil,"expanded panel inherits system appearance")
            @MainActor func roundedPanel() -> Bool {
                glass.layer?.masksToBounds == true && glass.layer?.cornerCurve == .continuous &&
                glass.cornerRadius == 26 && glass.layer?.cornerRadius == glass.cornerRadius
            }
            verify(roundedPanel(),"expanded backdrop follows the glass corners")
            await capture("sessions")
            let baseFrame = panel.frame
            let corner = NSPoint(x:baseFrame.width-3,y:3)
            let dragPoint = NSPoint(x:corner.x+150,y:corner.y-220)
            mouse(.leftMouseDown,at:corner)
            mouse(.leftMouseDragged,at:dragPoint)
            mouse(.leftMouseUp,at:panel.convertPoint(fromScreen:NSPoint(x:baseFrame.minX+dragPoint.x,y:baseFrame.minY+dragPoint.y)))
            let resized = panel.frame
            verify(resized.width == 530 && resized.height == baseFrame.height + 220 &&
                   resized.minX == baseFrame.minX && resized.maxY == baseFrame.maxY,
                   "corner resize keeps the opposite corner fixed")
            verify(board.manualSize == resized.size && Board.restoredSize([530,Double(resized.height)]) == resized.size &&
                   Board.restoredSize([1,2]) == nil && Board.restoredSize([530,.nan]) == nil,"validated saved panel size")
            board.select(.todos)
            verify(panel.frame.size == resized.size,"manual size survives tab changes")
            fold()
            verify(panel.frame.height == 38 && panel.frame.width == 238,"manual size leaves compact bar metrics intact")
            board.select(.sessions)
            verify(panel.frame == resized,"manual size survives collapse and reopen")
            layout(on:[Display(id:"small",visible:NSRect(x:0,y:0,width:480,height:420))])
            verify(panel.frame.width <= 468 && panel.frame.height <= 408 && board.manualSize == resized.size,
                   "small display limits the frame without losing preferred size")
            layout()
            verify(panel.frame == resized,"larger display restores preferred size")
            let originalSessions = board.state.sessions
            let claude = Session(id:"claude:00000000-0000-0000-0000-00000000000a",status:"RUNNING",source:"claude",
                                 workspace:"Atlas",conversationTitle:"核对共享窗口位置",summarizedTitle:true,
                                 requestPreview:"检查多屏切换",unread:true)
            verify(claude.isClaude && claude.hasTerminal && claude.agentID == nil &&
                   claude.resumeCommand == "claude --resume " + claude.conversationID!,"Claude cards never route to Antigravity")
            board.state.sessions.append(claude)
            for name in ["claude","codex","antigravity"] {
                verify(Bundle.main.url(forResource:name,withExtension:"png").flatMap { NSImage(contentsOf:$0) } != nil,
                       "bundled client icon " + name)
            }
            await capture("resized")
            panel.appearance = NSAppearance(named:.darkAqua)
            await capture("dark-resized")
            panel.appearance = nil
            board.state.sessions = originalSessions
            mouse(.leftMouseDown,at:NSPoint(x:panel.frame.width-3,y:panel.frame.height/2),clicks:2)
            mouse(.leftMouseUp,at:NSPoint(x:panel.frame.width-3,y:panel.frame.height/2),clicks:2)
            verify(board.manualSize == nil && panel.frame.size == baseFrame.size,"double-click restores automatic size")
            reset()
            await pause()
            @MainActor func footer(_ trailing: CGFloat) async {
                let point = NSPoint(x:panel.frame.width-trailing,y:28)
                mouse(.leftMouseDown,at:point)
                mouse(.leftMouseUp,at:point)
                await pause()
            }
            await footer(26)
            verify(panel.frame.width == 540 && board.enlarged,"footer enlarges")
            verify(roundedPanel() && !panel.hasShadow,"enlargement keeps clipped glass edge")
            await footer(26)
            verify(panel.frame.width == 380 && !board.enlarged,"footer restores")
            var openedFile: URL?
            board.openDocument = { openedFile = $0; return true }
            let index = board.reportDirectory.deletingLastPathComponent().appendingPathComponent("index.json")
            try! Data(#"{"reports":[]}"#.utf8).write(to:index)
            await footer(80)
            verify(openedFile == Service.base.appendingPathComponent("reports",isDirectory:true)
                   && board.mode == .compact,"empty report index opens local web page")
            board.select(.sessions)
            openedFile = nil
            try! Data(#"{"reports":false}"#.utf8).write(to:index)
            await pause()
            await footer(80)
            try! FileManager.default.removeItem(at:index)
            verify(board.reportPrompt && openedFile == nil,"missing report asks before generation")
            await capture("report")
            let file = board.todayReport
            board.generate = { _ in
                do {
                    try FileManager.default.createDirectory(at:file.deletingLastPathComponent(),withIntermediateDirectories:true)
                    try Data("test".utf8).write(to:file)
                    return true
                } catch {
                    print("Cannot write test report", error)
                    return false
                }
            }
            await board.generateReport()
            verify(openedFile == file && !board.reportPrompt && !board.generating,"generated report opens")
            openedFile = nil
            await pause()
            await footer(80)
            verify(openedFile == file && board.mode == .compact,"footer opens existing report")
            board.select(.sessions)
            await pause()
            @MainActor func mailShortcut() {
                panel.focusIsland()
                let event = NSEvent.keyEvent(with:.keyDown,location:.zero,modifierFlags:.command,
                    timestamp:ProcessInfo.processInfo.systemUptime,windowNumber:panel.windowNumber,
                    context:nil,characters:"3",charactersIgnoringModifiers:"3",isARepeat:false,keyCode:20)!
                verify(panel.performKeyEquivalent(with:event),"focused Command-3 opens Mail")
            }
            for count in [3,0] {
                bridge.receive(["expanded":false,"unread":count,"online":true],at:3)
                for width in [380,540] {
                    if Int(panel.frame.width) != width { await footer(26) }
                    await footer(149)
                    verify(board.mode == .expanded && Int(panel.frame.width) == width,
                           "no Mail shortcut in Clawd Studio Kit footer at width " + String(width))
                }
            }
            await footer(26)
            mailShortcut()
            verify(board.mode == .compact && bridge.events.last?.1["action"] as? String == "show","Command-3 switches to Mail")
            bridge.receive(["expanded":true,"unread":0,"online":true],at:3)
            bridge.receive(["expanded":false,"unread":0,"online":true],at:4)
            board.select(.sessions)
            await pause()
            mailShortcut()
            try? await Task.sleep(for:.milliseconds(2650))
            verify(board.mode == .expanded && board.message?.contains("邮箱未响应") == true,"no acknowledgement restores panel")
            board.message = nil
            let workerFile = CodexThreads.home.appendingPathComponent("rollout-test-00000000-0000-0000-0000-000000000004_00000000-0000-0000-0000-000000000068.jsonl")
            func append(_ obj: [String:Any], to url:URL) {
                let handle = try! FileHandle(forWritingTo:url)
                _ = try! handle.seekToEnd()
                try! handle.write(contentsOf:JSONSerialization.data(withJSONObject:obj) + Data([10]))
                try! handle.close()
            }
            append(["type":"event_msg","payload":["type":"task_started","turn_id":"turn4"]],to:workerFile)
            append(["type":"response_item","payload":["type":"function_call","name":"request_user_input_async","call_id":"call_test"]],to:workerFile)
            append(["type":"response_item","payload":["type":"function_call_output","call_id":"call_test"]],to:workerFile)
            board.select(.todos)
            fold()
            await board.refresh()
            verify(board.pulse(for:.waiting) != nil && board.pulse(for:.session) == nil &&
                   board.pulse(for:.mail) == nil,"new reply request lights only the waiting count")
            verify(board.state.waiting == 1 && board.state.running == 2 && board.state.sessions.first?.waiting == true,"async prompt remains pinned beyond HUD list")
            verify(board.state.sessions.first?.target?.id?.hasSuffix("004") == true,"waiting card links to verified thread")
            verify(board.mode == .compact && panel.frame.height == IslandMetrics.height && board.notice == nil,
                   "native request keeps the compact bar at its original height until clicked")
            await capture("waiting")
            let noticePoint = NSPoint(x:100,y:11)
            mouse(.leftMouseDown,at:noticePoint)
            mouse(.leftMouseUp,at:noticePoint)
            await pause()
            verify(board.tab == .sessions && board.mode == .expanded,"waiting count opens sessions")
            await capture("pending")
            func answer(_ id:String) {
                append(["type":"response_item","payload":["type":"message","role":"user","content":[["text":"<send_user_message_question_reply>\\n"+id]]]],to:workerFile)
            }
            answer("different")
            await board.refresh()
            verify(board.state.waiting == 1,"unrelated reply keeps request")
            answer("call_test")
            await board.refresh()
            verify(board.state.waiting == 0 && board.state.sessions.count == 3,"reply clears waiting")
            board.advanceNotice()
            let firstFile = CodexThreads.home.appendingPathComponent("rollout-test-00000000-0000-0000-0000-000000000001.jsonl")
            append(["type":"event_msg","payload":["type":"task_started","turn_id":"turn1"]],to:firstFile)
            append(["type":"response_item","payload":["type":"function_call","name":"request_user_input","call_id":"sync"]],to:firstFile)
            await board.refresh()
            verify(board.state.waiting == 1 && board.state.running == 1 && board.state.sessions.count == 3,"matching card is not duplicated or counted as running")
            append(["type":"response_item","payload":["type":"function_call_output","call_id":"sync"]],to:firstFile)
            await board.refresh()
            verify(board.state.waiting == 0 && board.state.running == 2,"sync answer restores running")
            board.advanceNotice()
            await pause()
            mouse(.mouseMoved,at:NSPoint(x:panel.frame.width+60,y:19))
            await pause()
            await pause()
            verify(board.mode == .expanded,"leaving keeps panel open")
            fold()
            await pause()
            mouse(.mouseMoved,at:center)
            await pause()
            verify(board.mode == .compact && panel.frame.height == 38,"hover stays compact after folding")
            verify(glass.style == .regular && glass.tintColor == nil && glass.appearance == nil,"fold retains untinted system glass")
            verify(!panel.hasShadow && glass.layer?.masksToBounds == true && glass.layer?.cornerRadius == 19,"fold restores clean edge")
            board.select(.todos)
            verify(board.mode == .expanded && board.size.height <= 630,"explicit tab selection")
            verify(roundedPanel() && !panel.hasShadow,"reopening to-dos restores expanded corners")
            do {
                let home = URL(fileURLWithPath:ProcessInfo.processInfo.environment["HOME"]!)
                Board.testDeskScript = home.appendingPathComponent(".gemini/config/scripts/test_desk.py")
                defer { Board.testDeskScript = nil }
                let probe = Board()
                probe.hasDesk = true
                probe.state = board.state
                await probe.refreshDesk(force:true)
                let pending = probe.rows.first { !$0.done }!
                let done = probe.rows.first { $0.done }!
                verify(!probe.deskError && probe.meta(pending.id)?.following == false, "Desk reads initial follow flags")
                probe.deskFilter = .follow
                await probe.toggleFollow(pending)
                verify(probe.visibleRows == [pending] && !probe.saving, "marking a task updates the follow filter")
                let reopened = Board()
                reopened.hasDesk = true
                reopened.state = probe.state
                reopened.deskFilter = .follow
                await reopened.refreshDesk(force:true)
                verify(reopened.visibleRows == [pending], "a fresh Desk process restores the flag after reopening")
                board.hasDesk = true
                board.desk = reopened.desk
                layout()
                let previousAppearance = panel.appearance
                panel.appearance = NSAppearance(named:.aqua)
                await capture("flags")
                panel.appearance = NSAppearance(named:.darkAqua)
                await capture("flags-dark")
                panel.appearance = previousAppearance
                @MainActor func clickTask(at point:NSPoint) async {
                    mouse(.leftMouseDown,at:point)
                    mouse(.leftMouseUp,at:point)
                    await pause()
                }
                await clickTask(at:NSPoint(x:panel.frame.width * 0.61,y:panel.frame.height - 125))
                verify(board.deskFilter == .follow && board.visibleRows == [pending], "click follow filter on the native task panel")
                await capture("following")
                let flag = NSPoint(x:panel.frame.width - 64,y:panel.frame.height - 175)
                await clickTask(at:flag)
                verify(board.visibleRows.isEmpty && board.meta(pending.id)?.following == false, "click filled flag to remove the task from follow")
                board.deskFilter = .all
                await pause()
                await clickTask(at:flag)
                verify(board.meta(pending.id)?.following == true, "click outline flag to restore follow")
                board.hasDesk = false
                board.desk = DeskData()
                let before = reopened.deskVersion
                await reopened.toggleFollow(done)
                verify(reopened.deskVersion == before && !reopened.deskError, "completed tasks cannot toggle follow")
                await reopened.toggleFollow(pending)
                verify(reopened.visibleRows.isEmpty && !reopened.deskError, "removing a flag immediately leaves the follow filter")
                await probe.refreshDesk(force:true)
                verify(probe.visibleRows.isEmpty && probe.meta(pending.id)?.following == false, "other Desk views reload the removed flag")
                probe.deskFilter = .all
                verify(probe.visibleRows.contains(pending) && probe.state.todos == board.state.todos, "unfollowing does not complete or duplicate tasks")
            }
            board.hasDesk = true
            board.desk.date = DeskSummary.day(Date())
            let pendingCount = board.state.remaining
            board.desk.items = [Suggestion(source:"om_demo",version:"ab",title:"确认演示范围",level:"P1",project:"Orchard",origin:"项目群",note:"确认范围",due:"",url:"",previous:"",closed:false)]
            verify(board.visibleRows.count == pendingCount,"suggestions do not count as tasks")
            if let path = ProcessInfo.processInfo.environment["CLAWD_TEST_PREVIEW"] {
                let content = VStack(spacing:10) {
                    DeskTop(board:self.board)
                }.padding().frame(width:380).background(Color(nsColor:.windowBackgroundColor))
                let renderer = ImageRenderer(content:content)
                renderer.scale = 2
                let bitmap = NSBitmapImageRep(cgImage:renderer.cgImage!)
                try! bitmap.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:path+"-inbox.png"))
            }
            board.deskFilter = .follow
            verify(board.visibleRows.isEmpty, "follow filter excludes unmarked tasks")
            board.deskFilter = .done
            verify(board.visibleRows.allSatisfy { $0.done }, "completed filter")
            board.deskFilter = .all
            let point = NSPoint(x:panel.frame.width-80,y:panel.frame.height-28)
            await pause()
            mouse(.leftMouseDown,at:point)
            mouse(.leftMouseUp,at:point)
            await capture("summary")
            verify(board.tab == .summary && board.mode == .expanded,"open summary")
            board.select(.todos)
            board.desk = DeskData()
            board.hasDesk = false
            await capture("todos")
            panel.appearance = NSAppearance(named:.aqua)
            await capture("light")
            board.edit()
            board.draft?.title = "Review 'macOS' & UI"
            board.draft?.due = "25:00"
            verify(board.draft?.valid == false,"reject invalid time")
            board.draft?.due = "17:30"
            board.draft?.daily = true
            await capture("editor")
            await board.save()
            guard let t = board.state.todos.first(where: { $0.title == "Review 'macOS' & UI" }) else { print("FAIL add");exit(1) }
            verify(t.is_daily == 1 && t.due_time == "17:30","add")
            board.edit(t)
            board.draft?.title = "中文 · 修改"
            await board.refresh()
            await board.save()
            verify(board.state.todos.first(where:{$0.id == t.id})?.title == "中文 · 修改","edit same id")
            verify(!board.drop(["external"],priority:"P2"),"foreign drop ignored")
            await board.move(t.id,to:"P0",before:1)
            verify(board.rows.first?.id == t.id && board.rows.first?.priority == "P0","move and reprioritize")
            await board.move(t.id,to:"P0",before:1,after:true)
            verify(board.rows[1].id == t.id, "move below")
            board.focus = Focus(id:t.id,end:Date().addingTimeInterval(-1))
            await board.tick()
            verify(board.rows.first(where:{$0.id == t.id})?.pomo_count == 1 && board.focus == nil,"focus timer")
            await board.toggle(t)
            verify(board.state.todos.first(where:{$0.id == t.id})?.done == true,"mark complete")
            board.deleteTarget = t
            await board.remove()
            verify(!board.state.todos.contains(where:{$0.id == t.id}),"delete")
            fold()
            let beforeFinish = board.highlight
            var next = board.state
            next.sessions[0] = Session(id:next.sessions[0].id,status:"DONE",source:"codex",workspace:"Clawd Studio")
            board.apply(next)
            verify(board.highlight?.source == .session && board.highlight != beforeFinish,"completion triggers fresh pulse")
            verify(board.notice != nil && panel.frame.height == 60 && panel.frame.width == 238,"completion retains slots")
            bridge.receive(["expanded":false,"unread":4,"online":true],at:5)
            let mailSignal = board.highlight
            verify(board.pulse(for:.mail) != nil && board.pulse(for:.session) == nil &&
                   board.pulse(for:.waiting) == nil,"incoming mail lights only the envelope")
            verify(mailSignal?.source == .mail,"mail increase triggers blue pulse")
            bridge.receive(["expanded":false,"unread":4,"online":true],at:6)
            verify(board.highlight == mailSignal,"unchanged mail count stays quiet")
            verify(board.notice?.contains("专注完成") == true,"timer retains priority")
            board.advanceNotice()
            verify(board.notice?.contains("Clawd Studio") == true,"no notification overwrite")
            board.advanceNotice()
            verify(board.notice?.contains("Agent Mail") == true,"mail notification queued")
            await capture("notice")
            board.advanceNotice()
            board.edit()
            board.draft?.title = "temporary draft"
            bridge.receive(["expanded":true,"unread":4,"online":true],at:ProcessInfo.processInfo.systemUptime+3)
            verify(board.mode == .compact && board.draft?.title == "temporary draft","mail activation yields and retains draft")
            bridge.expire(at:ProcessInfo.processInfo.systemUptime+12)
            verify(board.mail == nil && panel.isVisible && panel.frame.width == 176,"timeout restores single island")
            bridge.receive(mailClosed,at:30)
            bridge.receive(mailOpen,at:31)
            toggle()
            bridge.publish(force:true)
            verify(!panel.isVisible && bridge.events.last?.1["visible"] as? Bool == false,"manual hide while yielding detaches")
            bridge.receive(mailClosed,at:32)
            verify(!panel.isVisible,"collapse respects manual hide")
            bridge.receive(mailOpen,at:33)
            bridge.expire(at:40)
            verify(!panel.isVisible && board.mail == nil,"timeout respects manual hide")
            toggle()
            verify(panel.isVisible && bridge.events.last?.1["visible"] as? Bool == true,"explicit show reattaches")
            panel.hidePanel()
            bridge.receive(mailOpen,at:41)
            verify(!panel.isVisible && manuallyHidden,"command-W stays hidden on peer arrival")
            expand()
            verify(panel.isVisible && board.mode == .expanded && !manuallyHidden,"explicit expand overrides manual hide")
            bridge.receive(mailClosed,at:42)
            bridge.expire(at:49)
            board.cancel()
            board.select(.sessions)
            await board.refresh()
            let running = board.state.sessions[0], agy = board.state.sessions[1], done = board.state.sessions[2]
            if ProcessInfo.processInfo.environment["CLAWD_TEST_PREVIEW"] != nil {
                let saved = board.state.sessions
                let now = Date().timeIntervalSince1970
                var example = running
                example.workspace = "TreeV3"
                example.conversationTitle = "树搜索实验记录"
                example.requestPreview = "对比最近两轮的评测结果"
                board.state.sessions = [
                    example,
                    Session(id:"s2",status:"BG_WAIT",source:"antigravity",workspace:"lark-cli",
                            conversationTitle:"消息监听与重连",requestPreview:"检查断线后的恢复策略",updatedAt:now-420),
                    Session(id:"s3",status:"DONE",source:"antigravity",workspace:"lark-cli",
                            conversationTitle:"飞书日报投递",requestPreview:"整理今天的摘要",unread:true,updatedAt:now-900),
                    Session(id:"s4",status:"DONE",source:"antigravity",workspace:"3",
                            conversationTitle:"历史记录容错-深度4 · 3",requestPreview:"",isCLI:true,updatedAt:now-1800)
                ]
                layout()
                let priorAppearance = panel.appearance
                panel.appearance = NSAppearance(named:.aqua)
                await capture("cards")
                panel.appearance = NSAppearance(named:.darkAqua)
                await capture("cards-dark")
                panel.appearance = priorAppearance
                board.state.sessions = saved
                layout()
            }
            verify(running.project == done.project && running.link != done.link,"same project, distinct links")
            verify(running.link?.absoluteString == "codex://threads/00000000-0000-0000-0000-000000000001","Codex thread URL")
            verify(agy.link == nil,"never send agent UUIDs to the Gemini chat URL handler")
            let agentID = UUID(uuidString:agy.conversationID!)!
            let root = UUID(uuidString:"00000000-0000-0000-0000-000000000004")!
            let db = URL(fileURLWithPath:ProcessInfo.processInfo.environment["HOME"]!).appendingPathComponent("test.db")
            verify(Antigravity.Index(database:db).destination(agentID).id == root,"resolve nested agent parents")
            let cliDB = db.deletingLastPathComponent().appendingPathComponent("cli.db")
            verify(Antigravity.Index(database:cliDB).destination(root).terminal,"identify terminal-only source when available")
            var search = Antigravity.SidebarSearch()
            let middle = UUID()
            verify(search.next(first:agentID,last:middle) == middle,"scroll to last loaded conversation")
            verify(search.next(first:middle,last:root) == root,"follow newly loaded links")
            verify(search.next(first:middle,last:root) == middle,"reverse when bottom repeats")
            verify(search.next(first:agentID,last:middle) == agentID,"search above starting viewport")
            verify(search.next(first:agentID,last:middle) == nil,"stop at repeated top")
            var bounded = Antigravity.SidebarSearch()
            verify(bounded.next(first:root,last:root) == nil,"never scroll a single sidebar entry")
            let edges = (0..<12).compactMap { _ in bounded.next(first:UUID(),last:UUID()) }
            verify(edges.count == 8,"scroll limits hold even if every edge changes")
            let scan = Antigravity.Scan(nodes:2)
            try! scan.visit()
            try! scan.visit()
            verify((try? scan.visit()) == nil,"shared tree budget stops recursive traversal")
            let expired = Antigravity.Scan(duration:.zero)
            verify((try? expired.check()) == nil,"expired scan cannot perform another action")
            try! search.checkPage(agentID)
            verify((try? search.checkPage(root)) == nil,"stop navigating if user switches conversations")
            let page = URL(string:"http://127.0.0.1:54500/c/\(root)?example=true")!
            verify(Antigravity.conversation(page,on:page) == root,"verify destination by UUID without query")
            let mismatch = URL(string:"http://127.0.0.1:54499/c/\(root)")!
            verify(Antigravity.conversation(mismatch,on:page) == nil,"reject unrelated local service")
            let initialPage = URL(string:"http://127.0.0.1:54500/c/\(agentID)")!
            var nav = Antigravity.Navigation<Int>(target:root)
            verify(try! nav.step(frontmost:false,focused:1,page:page,alreadyOpen:nil) == .wait,
                   "launching app does not confirm even a matching background URL")
            verify(try! nav.step(frontmost:true,focused:nil,page:page,alreadyOpen:nil) == .wait,
                   "wait for a focused AGY window after the island folds")
            verify(try! nav.step(frontmost:true,focused:1,page:initialPage,alreadyOpen:2) == .raise(2),
                   "prefer an existing target over pressing a link in the wrong window")
            verify(try! nav.step(frontmost:true,focused:1,page:initialPage,alreadyOpen:2) == .wait,
                   "raise alone does not acknowledge a background conversation")
            verify(try! nav.step(frontmost:true,focused:2,page:initialPage,alreadyOpen:nil) == .wait,
                   "focus alone does not confirm a different conversation")
            verify(try! nav.step(frontmost:true,focused:2,page:page,alreadyOpen:nil) == .confirmed,
                   "focused destination confirms after raise")
            var active = Antigravity.Navigation<Int>(target:root)
            verify(try! active.step(frontmost:true,focused:1,page:initialPage,alreadyOpen:nil) == .search,
                   "already active AGY searches its focused sidebar")
            verify((try? active.step(frontmost:true,focused:2,page:page,alreadyOpen:nil)) == nil,
                   "manual window change cancels sidebar selection")
            active.pressed = true
            verify(try! active.step(frontmost:true,focused:1,page:initialPage,alreadyOpen:nil) == .wait,
                   "press is never retried during navigation")
            verify(try! active.step(frontmost:true,focused:1,page:mismatch,alreadyOpen:nil) == .wait,
                   "another local origin cannot confirm after press")
            verify(try! active.step(frontmost:true,focused:1,page:page,alreadyOpen:nil) == .confirmed,
                   "verify the target in the original focused window")
            verify((try? active.step(frontmost:false,focused:1,page:page,alreadyOpen:nil)) == nil,
                   "switching away cancels pending acknowledgement")
            var empty = Antigravity.SidebarSearch()
            try! empty.retryEmptyPane()
            verify((try? empty.retryEmptyPane()) == nil,"an empty sidebar receives only one loading retry")
            try! empty.checkPage(nil)
            verify((try? empty.checkPage(agentID)) == nil,"manual selection from a blank page aborts the search")
            verify(Session(id:"codex:../other?x",status:"IDLE",source:"codex").link == nil,"reject malformed ID")
            let codex = CodexThreads()
            func worker(_ number: Int, _ cwd: String = "/work/missing") -> Session {
                var s = Session(id:"codex:00000000-0000-0000-0000-" + String(format:"%012x",number),
                                status:"DONE", source:"codex",workspacePath:cwd,createdAt:1099,lastEvent:"SessionEnd",unread:true,updatedAt:1106)
                s.target = codex.resolve(s)
                return s
            }
            let only = worker(11,"/work/only")
            let rotated = worker(4)
            verify(rotated.target == .exact(rotated.conversationID!) && rotated.link?.lastPathComponent == rotated.conversationID,
                   "rotated rollout links to the desktop thread and never its history suffix")
            verify(codex.desktopThread(historyID:worker(104).conversationID!)?.id == rotated.conversationID &&
                   codex.desktopThread(historyID:rotated.conversationID!) == nil,"current segment alone supplies input-monitor offsets")
            verify(worker(16).target == .unavailable && worker(18).target == .unavailable,
                   "neither legacy nor rotated files may borrow another session's metadata")
            verify(worker(17).target == .unavailable,"malformed rollout suffix rejected")
            verify(codex.desktopThread(historyID:worker(118).conversationID!) == nil,"wrong owner rejected by input monitor")
            let cli = worker(14)
            let lockFolder = CodexThreads.home.appendingPathComponent("thread-writer-locks")
            try! FileManager.default.createDirectory(at:lockFolder,withIntermediateDirectories:true)
            let lock = lockFolder.appendingPathComponent(cli.conversationID! + ".lock")
            try! Data().write(to:lock)
            let plain = await TerminalNavigation.locate(cli, resume:false)
            let explicit = await TerminalNavigation.locate(cli, resume:true)
            verify(plain == .unavailable && explicit == .stopped,"only explicit restore can use an unowned CLI lock")
            let handle = try! FileHandle(forReadingFrom:lock)
            let occupied = await TerminalNavigation.locate(cli, resume:true)
            verify(occupied == .unavailable,"unrelated lock owner cannot focus or trigger a second launch")
            try! handle.close()
            verify(TerminalNavigation.focusScript("/dev/ttys001") != nil &&
                   TerminalNavigation.focusScript("/dev/ttys001\"") == nil,"terminal lookup only accepts valid TTY names")
            let focusScript = NSAppleScript(source: TerminalNavigation.focusScript("/dev/ttys001")!)!
            var scriptError: NSDictionary?
            let compiled = focusScript.compileAndReturnError(&scriptError)
            if let scriptError { print(scriptError) }
            verify(compiled,"Terminal tab selection script compiles")
            verify(TerminalNavigation.restoreScript("codex resume bad; echo",directory:"/tmp") == nil &&
                   TerminalNavigation.restoreScript(cli.resumeCommand!,directory:"/tmp/../bad\n") == nil,
                   "reject malformed terminal IDs and paths")
            verify(cli.link == nil && cli.resumeCommand == "codex resume " + cli.conversationID!,"CLI history is not a desktop destination")
            verify(worker(15).link == nil,"do not open exec workers")
            verify(worker(8).target == .parent(running.conversationID!),"explicit spawn parent")
            verify(worker(7).target == .parent(only.target!.id!),"attached conversation parent")
            verify(worker(9).target == .unavailable,"parent cycle blocked")
            verify(worker(5).link == nil && worker(6).link == nil,"no links for missing files or archived threads")
            verify(worker(12,"/work/shared").target == .ambiguous,"no guessing between multiple conversations")
            verify(only.target == .project("00000000-0000-0000-0000-000000000004"),"labelled same-project fallback")
            var old = only
            old.createdAt = 5000
            old.updatedAt = 5010
            verify(codex.resolve(old) == .unavailable,"stale project rejected")
            var launched = false
            board.openConversation = { _ in launched = true; return true }
            let absent = worker(13)
            await board.jump(cli)
            verify(!launched && board.mode == .expanded,"CLI click stays in panel")
            await board.jump(absent)
            verify(!launched && absent.link == nil && absent.resumeCommand == nil && board.mode == .expanded,"missing thread never reaches macOS")
            await board.jump(old)
            verify(!launched,"recheck stale card before dispatch")
            board.openConversation = { _ in false }
            await board.jump(done)
            verify(board.mode == .expanded && board.state.unread == 1,"failed open keeps unread")
            var opened: URL?
            board.openConversation = { url in opened = url; return true }
            await board.jump(only)
            verify(opened == only.link && board.mode == .compact && board.state.unread == 1,"alternate opens saved target without clearing original unread")
            board.advanceNotice()
            board.select(.sessions)
            await board.jump(done)
            verify(opened == done.link && board.mode == .compact && board.state.unread == 0,"open selected thread then fold and mark read")
            board.select(.sessions)
            await capture("jump")
            opened = nil
            var agentOpened: UUID?
            var releasedBeforeLaunch = false
            board.launchAgent = { [unowned panel = self.panel] in
                releasedBeforeLaunch = !panel.isKeyWindow
                return 123
            }
            board.selectAgent = { [unowned board = self.board] id, pid in
                if board.mode == .compact && pid == 123 { agentOpened = id }
                return id
            }
            let secondRow = NSPoint(x:115, y:panel.frame.height-138)
            mouse(.leftMouseDown,at:secondRow)
            mouse(.leftMouseUp,at:secondRow)
            await pause()
            verify(releasedBeforeLaunch && !panel.isKeyWindow, "release keyboard before AGY activation and stay released")
            verify(agentOpened == agentID && opened == nil && board.mode == .compact,"click agent card without opening Gemini chat URL")
            board.advanceNotice()
            board.select(.sessions)
            var unread = agy
            unread.unread = true
            board.state.sessions[1] = unread
            func focusReceipts() async -> [String] {
                let data = try! await board.service.request("test/focus")
                return try! JSONDecoder().decode([String].self,from:data)
            }
            let beforeAGY = await focusReceipts()
            func agent(_ n:Int, cli:Bool? = nil) -> Session {
                Session(id:"00000000-0000-0000-0000-" + String(format:"%012x",n),
                        status:"DONE", source:"antigravity",isCLI:cli,unread:true)
            }
            let cases = await InputMonitor().enrich([agent(2,cli:true),agent(5),agent(6),agent(9,cli:true),agent(7,cli:true)])
            var calls = [String]()
            board.launchAgent = { calls.append("launch"); return 123 }
            board.selectAgent = { id,_ in calls.append("select"); return id }
            for card in cases.prefix(4) {
                board.state.sessions[1] = card
                await board.jump(card)
                verify(calls.isEmpty && board.mode == .expanded && !board.saving &&
                       board.message == Antigravity.Failure.terminal.rawValue &&
                       board.state.sessions[1].unread == true, "CLI stays unread without launch or AX: " + card.id.suffix(2))
            }
            verify(cases[0].resumeCommand == "agy --conversation " + agy.id &&
                   cases[2].resumeCommand == "agy --conversation " + cases[1].id,
                   "only validated terminal UUIDs yield AGY resume commands")
            let malformed = Session(id:"bad; echo",status:"DONE",source:"antigravity",isCLI:true)
            await board.jump(malformed)
            verify(malformed.resumeCommand == nil && calls.isEmpty,"reject malformed AGY terminal IDs")
            var stale = cases[1]
            stale.agentTarget = Antigravity.Destination(id:stale.agentID!,terminal:false)
            await board.jump(stale)
            verify(calls.isEmpty && board.mode == .expanded, "click revalidates stale desktop metadata before launch")
            let child = cases[4]
            verify(!child.commandLine && child.resumeCommand == nil && child.agentTarget?.id == root,
                   "a resolved desktop parent overrides the child CLI hint")
            board.state.sessions[1] = unread
            board.launchAgent = { throw Antigravity.Failure.unavailable }
            await board.jump(unread)
            verify(board.mode == .expanded && !board.saving && board.message != nil, "failed app launch keeps panel open")
            var actions: [String] = []
            board.launchAgent = { actions.append("launch"); return 123 }
            board.selectAgent = { [unowned board = self.board] id, pid in
                try await Antigravity.selectIfAllowed(id, pid:pid, trusted: {
                    actions.append(board.mode == .compact ? "folded" : "expanded")
                    return false
                })
            }
            await board.jump(unread)
            verify(actions == ["launch","folded"] && board.message == nil && board.notice == nil,
                   "fold on activation before optional navigation and clear old errors")
            board.select(.sessions)
            await board.jump(unread)
            verify(actions == ["launch","folded","launch","folded"] && board.mode == .compact &&
                   board.message == nil && board.notice == nil, "repeat clicks fold silently without permission")
            verify(board.state.sessions.first(where: { $0.id == agy.id })?.unread == true && !board.saving,
                   "app activation alone does not send a read acknowledgement")
            board.select(.sessions)
            board.selectAgent = { _, _ in throw Antigravity.Failure.unconfirmed }
            await board.jump(unread)
            verify(board.mode == .compact && !board.saving && board.notice == Antigravity.Failure.unconfirmed.rawValue,
                   "unconfirmed selection never reopens the panel")
            board.advanceNotice()
            board.select(.sessions)
            board.selectAgent = { _, _ in throw Antigravity.Failure.missing }
            await board.jump(unread)
            verify(board.state.sessions.first(where: { $0.id == agy.id })?.unread == true &&
                   board.notice == Antigravity.Failure.missing.rawValue && !board.saving,
                   "exhausted sidebar search preserves unread and explains how to retry")
            board.advanceNotice()
            board.select(.sessions)
            board.selectAgent = { _,_ in root }
            await board.jump(unread)
            verify(board.notice == Antigravity.Failure.unconfirmed.rawValue && board.state.sessions[1].unread == true,
                   "wrong confirmed UUID cannot acknowledge the card")
            board.advanceNotice()
            verify(await focusReceipts() == beforeAGY,"all CLI and failed desktop attempts sent zero focus requests")
            board.select(.sessions)
            var refreshedDuringSelection = false
            board.launchAgent = { calls.append("launch"); return 123 }
            board.selectAgent = { [unowned board = self.board] id,_ in
                calls.append(id.uuidString)
                if calls.count == 2 {
                    await board.jump(unread)
                    board.online = nil
                    await board.refresh()
                    refreshedDuringSelection = board.online == true
                }
                return id
            }
            var readChild = child
            readChild.unread = false
            await board.jump(readChild)
            verify(refreshedDuringSelection,"pending AGY selection allows the HUD to refresh")
            verify(calls == ["launch",root.uuidString] && board.notice == "已定位到子任务所属的主会话",
                   "nested child selects only its desktop root and suppresses duplicate launch")
            board.advanceNotice()
            board.select(.sessions)
            await board.jump(unread)
            verify(await focusReceipts() == beforeAGY + [agy.id] && board.mode == .compact,
                   "confirmed AGY desktop alone sends one acknowledgement for the original card")
            verify(agy.resumeCommand == nil,"no Gemini CLI fallback for standalone sessions")
            verify(Antigravity.bundleID == "com.google.antigravity","standalone desktop bundle only")
            fold()
            board.state.sessions = (1...101).map { Session(id:String($0),status:"RUNNING",unread:true) }
            board.state.todos = (1...101).map {
                Todo(id:$0,title:"Test",priority:"P1",status:"pending",due_time:"",is_daily:0,pomo_count:0)
            }
            bridge.receive(["expanded":false,"unread":101,"online":true],at:20)
            verify(panel.frame.size == NSSize(width:238,height:38),"large counts keep slot positions")
            await capture("large")
            board.focus = Focus(id:1,end:Date().addingTimeInterval(1200))
            layout()
            verify(panel.frame.width == 292,"timer reserves space without shrinking mail")
            await capture("timer")
            bridge.receive(["expanded":true,"unread":101,"online":true],at:51)
            verify(!panel.isVisible,"yield before shutdown")
            checkShortcuts(mailOpen:mailOpen, mailClosed:mailClosed, relayOpen:openRelay,
                           relayClosed:idleRelay, verify:verify)
            bridge.receive(mailOpen,at:ProcessInfo.processInfo.systemUptime+10)
            verify(!panel.isVisible,"yield after shortcut checks")
            bridge.stop()
            verify(bridge.events.last?.1["visible"] as? Bool == false,"release on quit")
            exit(0)
        }
    }

    private func checkMailReviews(verify:(Bool,String)->Void,
                                  capture:(String) async -> Void, click:(NSPoint)->Void) async {
        let initial = panel.frame
        let legacy:[String:Any] = ["expanded":false,"unread":3,"online":true]
        func presence(_ reviews:Any, _ confirmations:Any, online:Bool = true, expanded:Bool = false) -> [String:Any] {
            ["expanded":expanded,"unread":21,"online":online,"reviews":reviews,"confirmations":confirmations]
        }
        func lastCommand() -> [String:Any] {
            bridge.events.last { $0.0 == SharedIsland.commandName }?.1 ?? [:]
        }
        verify(board.mail?.reviews == 0 && board.mail?.confirmations == 0,"legacy mail leaves review slot hidden")
        for invalid:Any in [true,-1,1.5,"3",Int(Int32.max) + 1] {
            verify(MailPresence(presence(invalid,0)) == nil &&
                   MailPresence(presence(5,invalid)) == nil,"reject malformed review counts")
        }
        verify(MailPresence(presence(1,2)) == nil,"confirmations must be a subset of reviews")
        var partial = legacy
        partial["reviews"] = 1
        verify(MailPresence(partial)?.confirmations == 0,"review-only clients may omit confirmations")
        bridge.receive(presence(3,1,online:false),at:1)
        verify(panel.frame == initial && board.mail?.hasReviews == false,"offline counts stay hidden")
        bridge.receive(presence(3,1),at:1)
        verify(board.highlight == nil && board.mail?.unread == 21 && board.mail?.reviews == 3 &&
               board.mail?.reviewLabel.contains("1 封待确认") == true,"reconnecting preserves separate counts without a pulse")
        let full = panel.frame
        verify(full.width == initial.width + IslandMetrics.review && full.height == initial.height &&
               full.midX == initial.midX && full.maxY == initial.maxY,"review slot grows around same anchor")
        panel.appearance = NSAppearance(named:.aqua)
        await capture("review-light")
        panel.appearance = NSAppearance(named:.darkAqua)
        await capture("review-dark")
        panel.appearance = nil
        bridge.receive(presence(3,2),at:1)
        let pulse = board.highlight
        verify(pulse?.source == .review && board.pulse(for:.mail) == nil && panel.frame == full,
               "new confirmation lights only the review slot without moving the envelope")
        bridge.receive(presence(3,2),at:1)
        verify(board.highlight == pulse,"duplicate review heartbeat is quiet")
        bridge.receive(presence(105,100),at:1)
        let narrow = IslandPlacement.Display(id:"narrow",visible:NSRect(x:initial.midX-172,y:0,width:344,height:800))
        layout(on:[narrow])
        verify(panel.frame.width == 332 && panel.frame.midX == initial.midX,"narrow display keeps the other slots intact")
        await capture("review-narrow")
        layout()
        await capture("review-large")
        board.focus = Focus(id:1,end:Date().addingTimeInterval(1200))
        layout()
        verify(panel.frame.width == full.width + IslandMetrics.timer &&
               panel.frame.midX == full.midX,"timer and review reserve separate slots")
        await capture("review-timer")
        board.focus = nil
        layout()
        bridge.receive(presence(3,1),at:1)
        let envelope = IslandMetrics.status + IslandMetrics.mail/2
        func open(at x:CGFloat) async {
            click(NSPoint(x:x,y:19))
            try? await Task.sleep(for:.milliseconds(180))
        }
        await open(at:envelope)
        verify(lastCommand()["target"] as? String == "mail" && lastCommand()["review"] == nil,
               "blue envelope still opens ordinary mail")
        bridge.receive(presence(3,1,expanded:true),at:1)
        bridge.receive(presence(3,1),at:1)
        await open(at:IslandMetrics.status + IslandMetrics.mail + IslandMetrics.review/2)
        let command = lastCommand()
        verify(command["target"] as? String == "mail" && command["action"] as? String == "show" &&
               command["review"] as? Bool == true && command["focus"] as? Bool == true &&
               command["frame"] as? String == NSStringFromRect(full),
               "orange button requests the review screen at the current anchor")
        bridge.receive(presence(3,1,expanded:true),at:1)
        bridge.receive(presence(0,0,expanded:true),at:1)
        verify(!panel.isVisible && panel.frame == full,"review completion cannot move an open mail panel")
        bridge.receive(presence(0,0),at:1)
        verify(panel.isVisible && panel.frame == initial && board.mail?.unread == 21,
               "last review restores original width and leaves unread alone")
        let count = bridge.events.count
        board.showReviews()
        verify(bridge.events.count == count,"stale review action is ignored")
        bridge.receive(presence(1,0),at:1)
        await capture("review-single")
        expand()
        panel.focusIsland()
        let shortcut = NSEvent.keyEvent(with:.keyDown,location:.zero,modifierFlags:.command,
            timestamp:ProcessInfo.processInfo.systemUptime,windowNumber:panel.windowNumber,
            context:nil,characters:"4",charactersIgnoringModifiers:"4",isARepeat:false,keyCode:UInt16(kVK_ANSI_4))!
        verify(panel.performKeyEquivalent(with:shortcut) && board.mode == .compact &&
               lastCommand()["review"] as? Bool == true,"Command-4 on focused Clawd switches directly to review")
        bridge.receive(presence(1,0,expanded:true),at:1)
        bridge.yieldMailIfNeeded()
        verify(lastCommand()["action"] as? String == "hide" && lastCommand()["review"] == nil,
               "hide never carries review navigation")
        bridge.receive(legacy,at:1)
        verify(panel.isVisible && panel.frame == initial,"legacy packet drops review state")
    }

    private func checkShortcuts(mailOpen:[String:Any], mailClosed:[String:Any],
                                relayOpen:[String:Any], relayClosed:[String:Any],
                                verify:(Bool,String)->Void) {
        let time = ProcessInfo.processInfo.systemUptime + 4
        func key(_ code:Int, _ flags:NSEvent.ModifierFlags = [], up:Bool = false, repeating:Bool = false) -> NSEvent {
            NSEvent.keyEvent(with:up ? .keyUp : .keyDown,location:.zero,modifierFlags:flags,timestamp:time,
                windowNumber:panel.windowNumber,context:nil,characters:code == kVK_Tab ? "\t" : "\u{1B}",
                charactersIgnoringModifiers:code == kVK_Tab ? "\t" : "\u{1B}",
                isARepeat:repeating,keyCode:UInt16(code))!
        }
        func lastCommand(_ target:String, _ action:String) -> Bool {
            let last = bridge.events.last { $0.0 == SharedIsland.commandName }?.1
            return last?["target"] as? String == target && last?["action"] as? String == action
        }
        let before = bridge.events.count
        shortcuts.navigate(["source":"relay","direction":"next"])
        shortcuts.navigate(["source":"mail","direction":"run"])
        verify(bridge.events.count == before && shortcuts.surface == .mail,"ignore invalid or inactive peer")
        bridge.receive(mailClosed,at:time)
        verify(shortcuts.surface == .bar && shortcuts.keys(for:.bar).isEmpty,"compact bar has no shortcuts")
        bridge.receiveRelay(relayClosed,at:time)
        expand()
        verify(!shortcuts.handleLocal(key(kVK_Tab)) && !shortcuts.handleLocal(key(kVK_Escape)),
               "unselected panel cannot handle keys")
        panel.focusIsland()
        verify(panel.islandFocused,"click selects panel")
        panel.resignKey()
        verify(!shortcuts.handleLocal(key(kVK_Tab)) && shortcuts.surface == .clawd,
               "Tab does nothing after focus loss")
        panel.focusIsland()
        verify(!shortcuts.handleLocal(key(kVK_Tab,up:true)),"refocus cannot replay key-up")
        verify(!shortcuts.handleLocal(key(kVK_Tab,.command)) && !shortcuts.handleLocal(key(kVK_Escape,.option)),
               "system shortcuts pass through")
        verify(!shortcuts.handleLocal(key(kVK_Tab,up:true)),"unmatched Tab release passes through")
        panel.sendEvent(key(kVK_Tab,repeating:true))
        verify(shortcuts.surface == .clawd,"held Tab cannot skip a panel on repeat")
        panel.sendEvent(key(kVK_Tab))
        verify(lastCommand("mail","show") && board.mode == .compact,"Tab down immediately opens Mail")
        let sent = bridge.events.count
        panel.sendEvent(key(kVK_Tab,up:true))
        verify(bridge.events.count == sent,"Tab up sends no command")
        bridge.receive(mailOpen,at:time)
        shortcuts.navigate(["source":"mail","direction":"next"])
        verify(lastCommand("relay","show"),"Tab from Mail opens Relay")
        bridge.receiveRelay(relayOpen,at:time)
        bridge.receive(mailClosed,at:time)
        verify(!shortcuts.perform(.escape,on:.mail),"stale mail shortcut rejected")
        shortcuts.navigate(["source":"relay","direction":"next"])
        verify(panel.islandFocused && shortcuts.surface == .clawd &&
               lastCommand("relay","hide"),"Tab wraps Relay to Clawd")
        bridge.receiveRelay(relayClosed,at:time)
        panel.sendEvent(key(kVK_Tab,.shift))
        verify(lastCommand("relay","show"),"Shift Tab down immediately opens Relay")
        panel.sendEvent(key(kVK_Tab,up:true))
        bridge.receiveRelay(relayOpen,at:time)
        shortcuts.navigate(["source":"relay","direction":"previous"])
        verify(lastCommand("mail","show"),"Shift Tab from Relay opens Mail")
        bridge.receiveRelay(relayClosed,at:time)
        bridge.receive(mailOpen,at:time)
        shortcuts.navigate(["source":"mail","direction":"previous"])
        verify(panel.islandFocused && shortcuts.surface == .clawd,"Shift Tab from Mail opens Clawd")
        bridge.receive(mailClosed,at:time)
        panel.sendEvent(key(kVK_Escape))
        verify(shortcuts.surface == .bar,"Escape down immediately folds Clawd")
        panel.sendEvent(key(kVK_Escape,up:true))
        verify(shortcuts.surface == .bar && panel.isVisible,"local Escape folds Clawd without hiding")
        verify(!panel.islandFocused && !shortcuts.handleLocal(key(kVK_Tab)),"fold releases island focus")
        bridge.receiveRelay(["visible":false],at:time)
        board.reveal()
        panel.sendEvent(key(kVK_Tab,.shift))
        panel.sendEvent(key(kVK_Tab,up:true))
        verify(lastCommand("mail","show"),"skip missing Relay")
        bridge.receive(mailOpen,at:time)
        bridge.receive(mailClosed,at:time)
        bridge.expire(at:time+7)
        verify(shortcuts.keys(for:.bar).isEmpty && shortcuts.keys(for:.clawd) == [.escape],"single app leaves Tab alone")
        bridge.receive(mailClosed,at:time)
        board.edit()
        board.draft?.title = "keep me"
        verify(!shortcuts.handleLocal(key(kVK_Tab)) && !shortcuts.handleLocal(key(kVK_Tab,.shift)),
               "task editor keeps Tab focus traversal")
        panel.sendEvent(key(kVK_Escape))
        verify(shortcuts.surface == .bar,"Escape down immediately folds Clawd")
        panel.sendEvent(key(kVK_Escape,up:true))
        verify(shortcuts.surface == .bar && board.draft?.title == "keep me" && board.focus != nil,
               "fold preserves draft and timer")
        board.cancel()
        toggle()
        verify(shortcuts.surface == nil && !shortcuts.perform(.next,on:.bar),"hidden host ignores shortcuts")
        toggle()
    }
}
