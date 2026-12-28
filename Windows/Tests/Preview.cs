// Offline preview tool. Run build.ps1 -Test to include the client icon resources.
// The test window is never shown, so it does not poll the HUD or create a tray icon.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClawdIsland
{
    internal sealed partial class Island
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string dir=args[0];
            Directory.CreateDirectory(dir);
            new Application();
            var view=new Island { loadedOnce=true,online=true };
            var data=view.state;
            double now=(DateTime.UtcNow-Epoch).TotalSeconds;
            data.Sessions.Add(new Session { Id="a", Source="codex", Status="RUNNING", Workspace=@"dev\Clawd Studio",
                Title="检查桌面面板的折叠与展开交互", StartedAt=now-87 });
            data.Sessions.Add(new Session { Id="b", Source="antigravity", Status="BG_WAIT", Workspace="Design",
                Title="同步今天的设计稿与联调进度", Preview="对照浅色和深色两套配色，整理评审意见。", StartedAt=now-234 });
            data.Sessions.Add(new Session { Id="c", Source="codex", Status="DONE", Unread=true, Workspace="Clawd Studio",
                Title="补齐会话说明和回归用例", UpdatedAt=now-1560 });
            data.Todos.Add(new Todo { Id=1, Title="确认 Windows 安装包", Priority="P0",Due="15:00",DueState="soon" });
            data.Todos.Add(new Todo { Id=2, Title="整理设计评审记录", Priority="P1",Due="16:30" });
            data.Todos.Add(new Todo { Id=3, Title="复盘今天的工作", Priority="P2",Daily=true });
            data.Todos.Add(new Todo { Id=4, Title="同步测试结果", Priority="P1", Done=true });
            foreach (var mode in new [] {"light","dark"})
            {
                view.palette=new Palette(mode=="dark");
                view.expanded=view.showTodos=view.editing=false;
                view.Capture(dir,mode+"-bar");
                view.expanded=true;
                view.Capture(dir,mode+"-sessions");
                view.showTodos=true;
                view.Capture(dir,mode+"-tasks");
                view.editing=true;
                view.Capture(dir,mode+"-editor");
                view.CheckResize(dir,mode+"-editor-resized");
                view.editing=view.showTodos=false;
                view.CheckResize(dir,mode+"-sessions-resized");
            }
            data.Sessions[1]=new Session { Id="claude:00000000-0000-0000-0000-00000000000b",
                Source="claude", IsCli=true, Status="WAITING_FOR_APPROVAL", Workspace="Design",
                Title="根据评审意见调整桌面端样式", Preview="等待确认后继续运行界面测试。", UpdatedAt=now-60 };
            data.Inbox.Add(new InboxItem { Source="demo", Version="1", Title="确认新版灵动岛的验收清单",
                Url="https://applink.feishu.cn/client/chat/open?openChatId=oc_example&position=1",
                Level="P1", Project="Clawd Studio", Note="对照评审记录核对交互细节", Due="2026-12-25 14:30" });
            data.Todos.RemoveRange(2,2);
            foreach (var mode in new [] {"light","dark"})
            {
                view.palette=new Palette(mode=="dark");
                view.expanded=view.showTodos=view.editing=false;
                view.Capture(dir,mode+"-inbox-bar");
                view.expanded=true;
                var sessions=view.PreviewFrame();
                Capture(dir,mode+"-claude",sessions);
                view.showTodos=true;
                view.VerifyInboxTargets(data.Inbox[0]);
                var tasks=view.PreviewFrame();
                Capture(dir,mode+"-inbox",tasks);
                var pair=new StackPanel {Orientation=Orientation.Horizontal};
                sessions.VerticalAlignment=tasks.VerticalAlignment=VerticalAlignment.Top;
                pair.Children.Add(sessions);
                pair.Children.Add(tasks);
                Capture(dir,mode+"-overview",pair);
                view.originalItem=data.Inbox[0];
                view.originalMessage=new InboxOriginal {
                    Origin="产品联调 · 小林 · 12 月 25 日 10:20",
                    Text="新版灵动岛已经可以试用了。麻烦今天 14:30 前核对一下验收清单，重点看看浅色和深色模式下的会话卡片。\n\n有问题就在这里反馈，谢谢！"
                };
                view.Capture(dir,mode+"-original");
                view.CheckResize(dir,mode+"-original-resized");
                view.ClearOriginal();
            }
            data.Inbox[0].Previous="确认验收清单";
            for (int i=1;i<7;i++)
                data.Inbox.Add(new InboxItem {Source="demo"+i,Version="1",Title="核对项目交付文档 "+i,Level="P2"});
            view.Capture(dir,"inbox-scroll");
            view.inboxOpen=false;
            view.Capture(dir,"inbox-folded");
            view.CheckMail(dir);
            view.expanded=view.showTodos=view.editing=false;
            view.online=false;
            view.Capture(dir,"offline");
            view.online=true;
            view.state=new Snapshot();
            view.Capture(dir,"empty-bar");
            view.expanded=true;
            view.Capture(dir,"empty");
            view.CheckTitles(dir,now);
            view.CheckAgents(dir,now);
            view.CheckTodoSources(dir);
            view.hud.Dispose();
        }

        void CheckTodoSources(string dir)
        {
            mailEnabled=mailChecked=expanded=showTodos=true;
            showMail=editing=false;
            state=new Snapshot();
            state.Todos.Add(new Todo {Id=1,Title="核对新版客户端的验收清单",Priority="P1",
                Url="https://applink.feishu.cn/client/chat/open?openChatId=oc_example&position=15"});
            state.Todos.Add(new Todo {Id=2,Title="提交发布前的回归测试结果",Priority="P0",
                Due="2026-12-28 12:00",Url="https://applink.feishu.cn/client/chat/open?openChatId=oc_example&position=24"});
            state.Todos.Add(new Todo {Id=3,Title="整理设计评审记录",Priority="P2",Due="16:30"});
            state.Todos.Add(new Todo {Id=4,Title="确认桌面端联调时间",Priority="P1",Done=true,
                Url="https://applink.feishu.cn/client/chat/open?openChatId=oc_example&position=42"});
            foreach (var mode in new[] {"light","dark"})
            {
                palette=new Palette(mode=="dark");
                Capture(dir,mode+"-todo-sources");
                foreach (var item in state.Todos) VerifyTodoTargets(item);
            }
            var first=state.Todos[0];
            first.Title="核对桌面端发布清单，覆盖长标题、原文定位、时间显示及测试环境的验收条件";
            first.Due="2026-12-28 12:00";
            first.DueState="overdue";
            VerifyTodoTargets(first);
            Capture(dir,"long-todo-source");
            var before=new Snapshot();
            before.Todos.Add(new Todo {Id=1,Title="示例"});
            var after=new Snapshot();
            after.Todos.Add(new Todo {Id=1,Title="示例",Url=first.Url});
            if (Same(before,after)) throw new Exception("A changed task link must refresh the UI");
            Console.WriteLine("Passed Feishu todo navigation, completion and focus hit tests.");
        }

        void VerifyTodoTargets(Todo item)
        {
            var card=TodoCard(item);
            card.Measure(new Size(340,Double.PositiveInfinity));
            card.Arrange(new Rect(0,0,340,card.DesiredSize.Height));
            card.UpdateLayout();
            var children=VisualChildren(card).ToList();
            var actions=children.OfType<Button>().ToList();
            bool linked=!String.IsNullOrEmpty(item.Url);
            if (actions.Count!=(linked?2:1)+(item.Done?0:1))
                throw new Exception("Unexpected todo actions");
            var toggle=actions[0];
            var title=children.OfType<TextBlock>().Single(t=>t.Text==item.Title);
            AssertTarget(card,toggle,new Point(21,card.ActualHeight/2));
            AssertTarget(card,linked?actions[1]:toggle,title.TranslatePoint(new Point(8,8),card));
            if (linked)
            {
                var link=children.OfType<TextBlock>().Single(t=>t.Text=="飞书原文");
                if (AutomationProperties.GetAutomationId(actions[1])!="todo-feishu" || link.ActualWidth<44)
                    throw new Exception("Missing task source link");
                AssertTarget(card,actions[1],link.TranslatePoint(new Point(12,7),card));
            }
            if (!item.Done) AssertTarget(card,actions.Last(),new Point(316,card.ActualHeight/2));
        }

        void CheckAgents(string dir,double now)
        {
            mailEnabled=mailChecked=expanded=true;
            mail=new MailSnapshot();
            showTodos=showMail=editing=false;
            state=new Snapshot();
            state.Todos.Add(new Todo { Id=1,Title="核对发布说明",Priority="P1" });
            state.Sessions.Add(new Session { Id="claude:00000000-0000-0000-0000-00000000000a",
                Source="claude",IsCli=true,Status="WAITING_FOR_APPROVAL",Workspace="Atlas",UpdatedAt=now-60,
                Title="修复离线同步冲突",SummarizedTitle=true,Preview="保留本地修改，合并远端更新" });
            state.Sessions.Add(new Session { Id="codex:00000000-0000-0000-0000-00000000000b",
                Source="codex",Status="RUNNING",Workspace="Atlas",StartedAt=now-387,
                Title="补齐断网重连测试",SummarizedTitle=true,Preview="验证重试时不会重复上传" });
            state.Sessions.Add(new Session { Id="00000000-0000-0000-0000-00000000000c",
                Source="antigravity",Status="DONE",Workspace="Atlas",UpdatedAt=now-940,
                Title="优化同步进度提示",SummarizedTitle=true,Preview="对照设计稿调整进度条和提示文案" });

            string[] names={"Claude Code · CLI","Codex","Antigravity"};
            foreach (var mode in new[] {"light","dark"})
            {
                palette=new Palette(mode=="dark");
                Capture(dir,mode+"-agents");
                var worker=state.Sessions[0];
                worker.BackgroundJobId="1234abcd";
                VerifyAgent(worker,"Claude Code · BG");
                Capture(dir,mode+"-background");
                worker.BackgroundJobId=null;
                for (int n=1;n<3;n++)
                {
                    string saved=state.Sessions[n].Status;
                    state.Sessions[n].Status="BG_WAIT";
                    VerifyAgent(state.Sessions[n],names[n]+" · BG");
                    state.Sessions[n].Status=saved;
                }
                var colors=new HashSet<Color>();
                var icons=new HashSet<BitmapSource>();
                for (int i=0;i<names.Length;i++)
                {
                    var session=state.Sessions[i];
                    string original=session.Status;
                    var identity=VerifyAgent(session,names[i]);
                    if (!colors.Add(identity.Item1) || !icons.Add(identity.Item2))
                        throw new Exception("Duplicate agent color or icon for "+names[i]);
                    session.Status=Active(session)?"DONE":"RUNNING";
                    if (!identity.Equals(VerifyAgent(session,names[i])))
                        throw new Exception("Agent identity changed with status for "+names[i]);
                    session.Status=original;
                }
            }
            Console.WriteLine("Passed light and dark agent marks, label colors, status changes and session click targets.");
        }

        static IEnumerable<DependencyObject> VisualChildren(DependencyObject root)
        {
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var child=VisualTreeHelper.GetChild(root,i);
                yield return child;
                foreach (var nested in VisualChildren(child)) yield return nested;
            }
        }

        Tuple<Color,BitmapSource> VerifyAgent(Session session,string name)
        {
            var card=SessionCard(session);
            card.Measure(new Size(340,Double.PositiveInfinity));
            card.Arrange(new Rect(0,0,340,card.DesiredSize.Height));
            card.UpdateLayout();
            var children=VisualChildren(card).ToList();
            var mark=children.OfType<Border>().Single(b=>AutomationProperties.GetAutomationId(b)=="agent-"+session.Source);
            var label=children.OfType<TextBlock>().Single(t=>t.Text==name);
            var image=mark.Child as Image;
            var icon=image==null ? null : image.Source as BitmapSource;
            if (icon==null || !icon.IsFrozen || icon.PixelWidth<64 || mark.ActualWidth<=0 || mark.ActualHeight<=0 ||
                mark.TranslatePoint(new Point(mark.ActualWidth,0),card).X>label.TranslatePoint(new Point(),card).X ||
                !children.OfType<TextBlock>().Any(t=>t.Text==Status(session)))
                throw new Exception("Missing left agent mark or session status for "+name);
            var centre=new Point(mark.ActualWidth/2,mark.ActualHeight/2);
            AssertTarget(card,(Button)card,mark.TranslatePoint(centre,card));
            return Tuple.Create(((SolidColorBrush)label.Foreground).Color,icon);
        }

        void CheckTitles(string dir,double now)
        {
            mailEnabled=mailChecked=expanded=true;
            mail=new MailSnapshot();
            showTodos=showMail=editing=false;
            state=new Snapshot();
            state.Todos.Add(new Todo { Id=1,Title="核对发布说明",Priority="P1" });
            state.Sessions.Add(new Session { Id="claude:00000000-0000-0000-0000-00000000000a",
                Source="claude",IsCli=true,Status="RUNNING",Workspace="Atlas",StartedAt=now-684,
                Title="排查离线同步失败",SummarizedTitle=true,Preview="检查断网重连后未上传的记录" });
            state.Sessions.Add(new Session { Id="claude:00000000-0000-0000-0000-00000000000b",
                Source="claude",IsCli=true,Status="RUNNING",Workspace="Atlas",StartedAt=now-12,
                Title="更新架构设计文档",SummarizedTitle=true,Preview="先补充接口说明，保留原架构图" });
            state.Sessions.Add(new Session { Id="codex:00000000-0000-0000-0000-00000000000c",
                Source="codex",Status="DONE",Unread=true,Workspace="Clawd Studio",UpdatedAt=now-940,
                Title="适配 Windows 灵动岛",SummarizedTitle=true,Preview="支持点击会话切回对应终端" });
            foreach (var mode in new[] {"light","dark"})
            {
                palette=new Palette(mode=="dark");
                Capture(dir,mode+"-titles");
            }
            state.Sessions[0].Title="改进 Windows 客户端离线同步重试与合并逻辑，覆盖断网重连和冲突恢复";
            state.Sessions[0].Workspace="Demo Studio / Releases / 文档同步工具测试与验收窗口和边界检查";
            state.Sessions[0].Preview="使用相同的测试样本检查同步、冲突合并和日志记录是否正常";
            state.Sessions[0].Status="WAITING_FOR_APPROVAL";
            Capture(dir,"long-title");
        }

        void CheckMail(string dir)
        {
            var sent=new MailItem {Id="1",ThreadId="1",Subject="灵动岛 · 交互验收",From="cc",To="codex",
                Body="请一起核对浅色和深色界面，尤其是收起后的未读提示。",CreatedAt=DateTime.Today.AddHours(9).ToString("o")};
            var response=new MailItem {Id="2",ThreadId="1",Subject=sent.Subject,From="codex",To="cc",
                Body="已检查两种外观。邮箱即使没有未读邮件，也会保留信封入口。",CreatedAt=DateTime.Today.AddHours(9.4).ToString("o")};
            var note=new MailItem {Id="3",ThreadId="2",Subject="补充布局测试用例",From="agy",To="codex",
                CreatedAt=DateTime.Today.AddHours(10.25).ToString("o")};
            var incoming=new MailItem {Id="4",ThreadId="1",Subject=sent.Subject,From="cc",To="human",
                Incoming=true,Body="两套外观都已验证。请确认新版邮件面板是否满足要求。",CreatedAt=DateTime.Today.AddHours(11.5).ToString("o")};
            var other=new MailItem {Id="5",ThreadId="3",Subject="Windows 安装包已完成回归测试",From="codex",To="human",
                Incoming=true,CreatedAt=DateTime.Today.AddHours(11.75).ToString("o")};
            mailEnabled=localEnabled=mailChecked=true;
            mail=new MailSnapshot { Messages={other,incoming,note,response,sent},Unread={"5","4"} };
            var prior=new MailSnapshot {Messages={note,response,sent}};
            var changed=new MailSnapshot {Messages={other,incoming,note,response,sent},Unread={"5"}};
            if (SameMail(mail,changed) || !SameMail(mail,mail) || Arrivals(null,mail)!=0 ||
                !ThreadChanged(prior,mail,sent) || ThreadChanged(prior,mail,note) ||
                Arrivals(prior,mail)!=2 || Arrivals(changed,mail)!=0 || Arrivals(mail,mail)!=0)
                throw new Exception("Mail arrival or initial baseline mismatch");
            foreach (var mode in new [] {"light","dark"})
            {
                palette=new Palette(mode=="dark");
                expanded=showTodos=showMail=editing=false;
                Capture(dir,mode+"-mail-bar");
                expanded=showMail=true;
                mailView=MailView.All;
                var allRows=new StackPanel();
                MailRows(allRows);
                if (allRows.Children.Count!=3) throw new Exception("Threads were not grouped");
                mailView=MailView.Inbox;
                var inboxRows=new StackPanel();
                MailRows(inboxRows);
                if (inboxRows.Children.Count!=2) throw new Exception("Inbox includes agent-only conversations");
                mailView=MailView.All;
                var list=PreviewFrame();
                Capture(dir,mode+"-mail",list);
                CheckResize(dir,mode+"-mail-resized");
                mailSelection=incoming;
                conversation=new System.Collections.Generic.List<MailItem>{ sent,response,incoming };
                var thread=PreviewFrame();
                Capture(dir,mode+"-mail-thread",thread);
                var pair=Row(list,thread);
                list.VerticalAlignment=thread.VerticalAlignment=VerticalAlignment.Top;
                Capture(dir,mode+"-mail-overview",pair);
                ClearThread();
                if (conversation!=null || mailSelection!=null) throw new Exception("Mail data retained");
            }
            CheckTeamMail(dir);
            mail=prior;
            expanded=showMail=false;
            Capture(dir,"mail-zero");
            expanded=showMail=true;
            mailView=MailView.Unread;
            Capture(dir,"mail-empty");
            mail=null;
            Capture(dir,"mail-disconnected");
            mailEnabled=showMail=false;
        }

        void CheckTeamMail(string dir)
        {
            // Reuse the local IDs deliberately. An unread item or thread in
            // one mailbox must never affect the other mailbox.
            var question=new MailItem {Id="1",ThreadId="1",Subject="同步发布前的回归结果",
                From="codex@studio",To="cc@design",Body="两种主题的回归结果出来了吗？",
                CreatedAt=DateTime.Today.AddHours(9).ToString("o")};
            var answer=new MailItem {Id="4",ThreadId="1",Subject=question.Subject,Incoming=true,
                From="cc@design",To="codex@studio",Body="两种主题都已通过。请在发布前再核对一次窄窗口布局。",
                CreatedAt=DateTime.Today.AddHours(11).ToString("o")};
            var sent=new MailItem {Id="3",ThreadId="2",Subject="确认下一轮联调时间",
                From="cc@studio",To="codex@release",CreatedAt=DateTime.Today.AddHours(10).ToString("o")};
            var read=new MailItem {Id="5",ThreadId="3",Subject="安装包验收清单已更新",Incoming=true,
                From="codex@release",To="cc@studio",CreatedAt=DateTime.Today.AddHours(8).ToString("o")};
            teamMail=new MailSnapshot {Messages={answer,sent,question,read},Unread={"4"}};
            teamEnabled=teamChecked=true;
            teamStatus="刚刚同步";
            if (MailUnread!=3 || CurrentMail!=mail) throw new Exception("Wrong combined unread count or local mailbox");
            // Verify strict (store_id, msg_id) deduplication across multiple mailboxes
            var dupBoxes=new List<TeamMailboxInfo> {
                new TeamMailboxInfo { StoreId="s1", Snapshot=new MailSnapshot { Unread={"M1","M2"} } },
                new TeamMailboxInfo { StoreId="s1", Snapshot=new MailSnapshot { Unread={"M1"} } },
                new TeamMailboxInfo { StoreId="s2", Snapshot=new MailSnapshot { Unread={"M1"} } }
            };
            if (DeduplicatedUnreadCount(new MailSnapshot { Unread={"M1"} },"local",dupBoxes,null)!=4)
                throw new Exception("Unread deduplication by (store_id, msg_id) failed");
            // Verify tray tooltip length and unread reflection
            var tipOnline=FormatTrayTooltip();
            if (tipOnline.Length>63 || !tipOnline.Contains("3 封未读"))
                throw new Exception("Tray tooltip missing unread count or exceeds 63 chars: "+tipOnline);
            foreach (var mode in new[] {"light","dark"})
            {
                palette=new Palette(mode=="dark");
                var local=PreviewFrame();
                Capture(dir,mode+"-local",local);
                VerifyMailSource(local,false);
                ClickMailbox(local,true);
                if (CurrentMail!=teamMail) throw new Exception("Team mailbox not selected");
                VerifyTeamRows(MailView.Inbox,answer,read);
                VerifyTeamRows(MailView.Unread,answer);
                VerifyTeamRows(MailView.All,answer,sent,read);
                var list=PreviewFrame();
                Capture(dir,mode+"-team",list);
                VerifyMailSource(list,true);
                CheckResize(dir,mode+"-team-resized");
                mailSelection=answer;
                conversation=new List<MailItem> {question,answer};
                var thread=PreviewFrame();
                Capture(dir,mode+"-team-thread",thread);
                VerifyMailSource(thread,true);
                var letters=VisualChildren(thread).OfType<TextBox>().ToList();
                if (letters.Count!=2 || letters.Any(b=>!b.IsReadOnly) || letters.Last().Text!=answer.Body)
                    throw new Exception("Team thread is missing messages or is editable");
                ClickMailbox(thread,false);
                if (CurrentMail!=mail || mailSelection!=null || conversation!=null || MailUnread!=3)
                    throw new Exception("Switching mailboxes retained the thread or changed unread state");
                list.VerticalAlignment=thread.VerticalAlignment=VerticalAlignment.Top;
                Capture(dir,mode+"-team-overview",Row(list,thread));
            }
            teamSelected=teamOffline=true;
            teamStatus="离线 · 显示缓存";
            var cached=PreviewFrame();
            Capture(dir,"team-cache",cached);
            VerifyMailSource(cached,true);
            if (!VisualChildren(cached).OfType<TextBlock>().Any(t=>t.Text==answer.Subject))
                throw new Exception("Offline team cache was not visible");
            mail=null;
            localEnabled=false;
            if (MailUnread!=1 || !AutomationProperties.GetName(MailBadge()).Contains("1 封未读邮件"))
                throw new Exception("Team-only unread badge missing");
            Capture(dir,"team-only");
            teamMail=null;
            teamStatus="离线";
            Capture(dir,"team-disconnected");
            teamBusy=true;
            if (MailRefresh().IsEnabled) throw new Exception("Duplicate refresh allowed while syncing");
            Capture(dir,"team-syncing");
            // Verify observe-mode compose disables Send and shows read-only banner
            teamBusy=false;
            mailDrafts=new MailDraftStore(Path.Combine(dir,"preview-drafts.json"));
            mailComposing=true;
            composeIsTeam=true;
            composeObserve=true;
            composeAlias="obs-team";
            composeIdentity="human@obs";
            composeStoreId="obs-store";
            composeThreadKey="new";
            composeReplyTo="";
            var obsFrame=PreviewFrame();
            var obsLabels=VisualChildren(obsFrame).OfType<TextBlock>().Select(t=>t.Text).ToList();
            var obsSend=VisualChildren(obsFrame).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="mail-send");
            if (!obsLabels.Contains("观察模式只读，禁止发信") || obsSend.IsEnabled)
                throw new Exception("Observe mode must show read-only banner and disable Send");
            mailComposing=false;
            editing=false;
            composeObserve=false;
            mailDrafts=null;
            teamEnabled=teamSelected=teamChecked=teamBusy=teamOffline=false;
            localEnabled=true;
            Console.WriteLine("Passed mailbox switching, filtered counts, read-only team threads, workbench entry, observe guard and offline previews.");
        }

        void VerifyTeamRows(MailView mode,params MailItem[] expected)
        {
            mailView=mode;
            var rows=new StackPanel();
            MailRows(rows);
            var titles=rows.Children.OfType<Button>().Select(b=>AutomationProperties.GetName(b));
            if (!titles.SequenceEqual(expected.Select(m=>"查看对话 · "+m.Subject)))
                throw new Exception("Wrong team threads in "+mode);
        }

        void VerifyMailSource(FrameworkElement frame,bool team)
        {
            var labels=VisualChildren(frame).OfType<TextBlock>().Select(t=>t.Text).ToList();
            if (!labels.Contains("本机 2") || !labels.Contains("团队 1") || !labels.Contains("邮件工作台") ||
                (team && !labels.Contains("只读 · "+teamStatus)) ||
                (mailSelection==null && !labels.Contains(team?"未读 1":"未读 2")))
                throw new Exception("Wrong mailbox controls, unread counts or sync status");
        }

        static void ClickMailbox(FrameworkElement frame,bool team)
        {
            var id=team?"mail-team":"mail-local";
            var button=VisualChildren(frame).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)==id);
            var centre=new Point(button.ActualWidth/2,button.ActualHeight/2);
            AssertTarget(frame,button,button.TranslatePoint(centre,frame));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        // Verify hit testing on the real template without opening Feishu or
        // making any changes to the user's inbox.
        void VerifyInboxTargets(InboxItem item)
        {
            var card=(Border)InboxCard(item);
            card.Measure(new Size(340,Double.PositiveInfinity));
            card.Arrange(new Rect(0,0,340,card.DesiredSize.Height));
            card.UpdateLayout();
            var layer=(Grid)card.Child;
            var link=(Button)layer.Children[0];
            AssertTarget(card,link,new Point(40,16));
            AssertTarget(card,link,new Point(300,16));
            int buttons=0;
            foreach (UIElement child in ((StackPanel)layer.Children[1]).Children)
            {
                var action=child as Button;
                if (action==null) continue;
                var middle=new Point(action.ActualWidth/2,action.ActualHeight/2);
                AssertTarget(card,action,action.TranslatePoint(middle,card));
                buttons++;
            }
            if (buttons!=3) throw new Exception("Missing preview, ignore or accept control");
        }

        static void AssertTarget(FrameworkElement card,Button expected,Point at)
        {
            var hit=VisualTreeHelper.HitTest(card,at);
            var element=hit==null ? null : hit.VisualHit;
            while (element!=null && !(element is Button))
                element=VisualTreeHelper.GetParent(element);
            if (element!=expected) throw new Exception("Wrong card click target at "+at);
        }

        void CheckResize(string dir,string name)
        {
            var small=new Size(Desktop.MinPanelWidth,Desktop.MinPanelHeight);
            var large=new Size(622,590);
            double previous=0;
            foreach (Size size in new[]{small,large})
            {
                panelSize=size;
                var frame=PreviewFrame();
                Capture(dir,name+(size==small?"-small":"-large"),frame);
                if (frame.ActualWidth!=size.Width+20 || frame.ActualHeight!=size.Height+20 ||
                    surface.Children.OfType<System.Windows.Controls.Primitives.Thumb>().Count()!=8 ||
                    scroll==null || scroll.ActualHeight<20 || scroll.ActualHeight<=previous ||
                    scroll.ActualWidth<size.Width-34 || scroll.TranslatePoint(new Point(),frame).Y+scroll.ActualHeight>frame.ActualHeight-36)
                    throw new Exception("Panel viewport did not resize "+name+" "+size+" scroll "+scroll.RenderSize);
                previous=scroll.ActualHeight;
                foreach (double x in new[]{2,size.Width/2,size.Width-2})
                foreach (double y in new[]{2,size.Height/2,size.Height-2})
                {
                    if (x==size.Width/2 && y==size.Height/2) continue;
                    // The preview tree is not attached to an HWND, so use the
                    // same visual hit test as the session card checks.
                    var result=VisualTreeHelper.HitTest(surface,new Point(x,y));
                    DependencyObject hit=result==null ? null : result.VisualHit;
                    while (hit!=null && !(hit is System.Windows.Controls.Primitives.Thumb))
                        hit=VisualTreeHelper.GetParent(hit);
                    if (hit==null) throw new Exception("Missing edge target "+x+" "+y);
                }
            }
            expanded=false;
            var compact=PreviewFrame();
            if (compact.Height!=58 || surface.Children.OfType<System.Windows.Controls.Primitives.Thumb>().Any())
                throw new Exception("Manual size or grips leaked into capsule");
            expanded=true;
            if (PreviewFrame().Width!=large.Width+20) throw new Exception("Reopening lost the manual size");
            ResetPanelSize();
            if (!panelSize.IsEmpty || Width!=410) throw new Exception("Default width not restored");
        }

        void Capture(string dir,string name)
        {
            Capture(dir,name,PreviewFrame());
        }

        Border PreviewFrame()
        {
            Render(false);
            var frame=new Border { Width=Width,Height=Height };
            Content=null;
            frame.Child=surface;
            return frame;
        }

        static void Capture(string dir,string name,FrameworkElement frame)
        {
            frame.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            frame.Arrange(new Rect(frame.DesiredSize));
            frame.UpdateLayout();
            var image=new RenderTargetBitmap((int)frame.ActualWidth*2,(int)frame.ActualHeight*2,192,192,PixelFormats.Pbgra32);
            image.Render(frame);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using (var stream=File.Create(System.IO.Path.Combine(dir,name+".png"))) png.Save(stream);
        }
    }
}
