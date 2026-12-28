using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClawdIsland
{
    internal sealed partial class Island
    {
        static string Status(Session s)
        {
            if (Waiting(s)) return s.Status=="WAITING_FOR_APPROVAL" ? "待批准" : "待回复";
            switch (s.Status) {
                case "RUNNING": return "运行中";
                case "BG_WAIT": return "后台中";
                case "DONE": return "已完成";
                case "ERROR": return "出错";
                case "CANCELED": return "已中断";
                default: return "空闲";
            }
        }

        static string Timestamp(double timestamp)
        {
            if (timestamp<=0 || timestamp>253402300799) return "";
            return Epoch.AddSeconds(timestamp).ToLocalTime().ToString("HH:mm");
        }

        void OpenSession(Session s,bool resume=false)
        {
            Act(async delegate {
                string notice=await hud.FocusAsync(s,resume);
                if (String.IsNullOrEmpty(notice)) Collapse();
                else Notice(notice);
            });
        }

        FrameworkElement SessionCard(Session s)
        {
            var p=palette;
            bool active=Active(s), done=s.Status=="DONE", waiting=Waiting(s), error=s.Status=="ERROR";
            Brush accent=waiting ? p.Amber : active ? p.Orange : done ? p.Green : error ? p.Red : p.Secondary;
            var agent=AgentStyle.For(s.Source);
            var name=agent.Name+(s.IsBackground ? " · BG" : s.IsCli ? " · CLI" : "");
            string project=Session.ProjectLabel(s.Workspace);
            var projectText=Text(project,12.5,p.Secondary);
            projectText.Margin=new Thickness(8,0,4,0);
            var label=Text(Status(s),12,accent,true);
            var status=Row();
            if (s.Unread) status.Children.Add(new Border {
                Width=6,Height=6,Background=p.Emphasis,CornerRadius=new CornerRadius(3),Margin=new Thickness(0,0,5,0)
            });
            if (!active && !done)
            {
                status.Children.Add(Art.Icon(waiting||error ? "alert" : "pause",accent,14,2.3));
                status.Children.Add(Space(3));
            }
            status.Children.Add(label);
            status.Children.Add(Space(4));
            bool claude=s.Source=="claude" && s.ResumeCommand.Length>0;
            status.Children.Add(Art.Icon(s.IsCli ? "terminal" : "go",claude?p.Orange:p.Muted,s.IsCli ? 15 : 12,2.4));
            status.Margin=new Thickness(7,2,0,0);
            status.VerticalAlignment=VerticalAlignment.Top;
            var block=new StackPanel();
            // Lead with the session's purpose. Keep status and timing in
            // separate auto-sized columns so long labels cannot push them out.
            var title=Text(s.Title,14.5,p.Ink,true);
            title.TextWrapping=TextWrapping.Wrap;
            title.LineHeight=21;
            title.MaxHeight=42;
            block.Children.Add(Columns(null,title,status));
            var stamp=Text(active ? Elapsed(s.StartedAt) : Timestamp(s.UpdatedAt),11.5,p.Muted);
            if (active) runningClocks[stamp]=s.StartedAt;
            stamp.Margin=new Thickness(9,0,0,0);
            var second=Columns(Text(name,12.5,agent.Label(p.Dark),true),projectText,stamp);
            second.Margin=new Thickness(0,2,0,0);
            block.Children.Add(second);
            if (!String.IsNullOrWhiteSpace(s.Preview))
            {
                var preview=Columns(Text("最近要求 · ",12,p.Muted),Text(s.Preview,12,p.Secondary),null);
                preview.Margin=new Thickness(0,4,0,0);
                block.Children.Add(preview);
            }
            var contents=Columns(agent.Mark(),block,null);
            contents.Margin=new Thickness(10,9,11,10);
            var border=Box(contents,agent.Wash,14);
            border.BorderThickness=new Thickness(1);
            border.BorderBrush=waiting ? p.Emphasis : s.Unread ? agent.UnreadRim : p.Line;
            string details=(s.SummarizedTitle?"会话目标 · ":"")+s.Title+"\n"+name+
                (project.Length>0?" · "+project:"")+
                (String.IsNullOrWhiteSpace(s.Preview)?"":"\n最近要求 · "+s.Preview);
            if (s.HasClaudeJob) details+="\n单击在新终端连接后台会话 · "+s.BackgroundJobId;
            else if (claude || s.HasClientTerminal)
                details+=s.Source=="codex" ? "\n单击切回原终端或打开对应的 Codex 对话，右键可恢复" :
                    "\n单击切回原终端，已退出时可右键恢复会话";
            else if (s.Source=="codex" && s.CanRestoreInTerminal) details+="\n单击打开 Codex 对话，右键可在终端恢复";
            else if (s.Source=="antigravity" && s.ConversationId.Length>0) details+="\n单击切到 Antigravity 对应会话";
            else if (s.IsCli && s.ResumeCommand.Length>0) details+="\n右键复制恢复命令";
            var button=ButtonFor(border,details,()=>OpenSession(s),p.Card,14);
            AutomationProperties.SetName(button,Status(s)+(s.Unread?" · 未读":"")+" · "+details);
            button.Margin=new Thickness(0,0,0,7);
            button.ToolTip=new ToolTip { Content=new TextBlock {
                Text=details,MaxWidth=380,TextWrapping=TextWrapping.Wrap,FontSize=13,FontFamily=Art.Typeface }};
            var options=new List<Tuple<string,Action>>();
            if (s.HasClaudeJob) options.Add(Choice("连接后台会话",()=>OpenSession(s)));
            else if ((claude || s.CanRestoreInTerminal) && !String.IsNullOrEmpty(s.WorkspacePath))
                options.Add(Choice("打开终端，已退出时恢复会话",()=>OpenSession(s,true)));
            if (s.Unread) options.Add(Choice("标为已读",()=>Act(()=>hud.MarkReadAsync(s.Id))));
            string commandName=s.HasClaudeJob ? "连接命令" : "恢复命令";
            if (s.ResumeCommand.Length>0) options.Add(Choice("复制"+commandName,delegate {
                try { Clipboard.SetText(s.ResumeCommand); Notice("已复制"+commandName); }
                catch (Exception) { Notice("剪贴板不可用"); }
            }));
            if (options.Count>0) Popup(button,options.ToArray());
            return button;
        }

        void AddInbox(StackPanel rows)
        {
            var p=palette;
            string label="飞书待确认  "+state.Inbox.Count;
            var heading=Columns(Row(Art.Icon("plane",p.Blue,16,2.2),Space(7)),
                Text(label,13,p.Blue,true),Art.Icon(inboxOpen?"up":"down",p.Blue,15,2.2));
            heading.Margin=new Thickness(6,4,8,5);
            var disclosure=ButtonFor(heading,(inboxOpen?"收起":"展开")+label,delegate {
                inboxOpen=!inboxOpen;
                scroll=null;
                Render(false);
            },Brushes.Transparent,9,p.BlueTint);
            disclosure.Margin=new Thickness(0,0,0,5);
            rows.Children.Add(disclosure);
            if (inboxOpen)
            {
                // Bound the initial number of controls even for a large backlog.
                foreach (var item in state.Inbox.Take(inboxLimit))
                    rows.Children.Add(InboxCard(item));
                if (state.Inbox.Count>inboxLimit)
                {
                    var more=Text("更多待确认事项  ·  剩余 "+(state.Inbox.Count-inboxLimit)+" 项",12,p.Blue,true);
                    more.HorizontalAlignment=HorizontalAlignment.Center;
                    more.Margin=new Thickness(4,6,4,7);
                    rows.Children.Add(ButtonFor(more,more.Text,delegate { inboxLimit+=InboxPage; Render(false); }));
                }
            }
            if (state.Todos.Count>0)
            {
                var tasks=Text("今日待办",12.5,p.Secondary,true);
                tasks.Margin=new Thickness(6,4,0,7);
                rows.Children.Add(tasks);
            }
        }

        FrameworkElement InboxCard(InboxItem item)
        {
            var p=palette;
            bool update=!String.IsNullOrWhiteSpace(item.Previous);
            var block=new StackPanel { Margin=new Thickness(11,9,10,9) };
            var title=Text(item.Title,14,p.Ink,true);
            title.TextWrapping=TextWrapping.Wrap;
            title.MaxHeight=42;
            bool linked=!String.IsNullOrWhiteSpace(item.Url);
            var jump=Row(Text(linked?"飞书原文":"查看原文",12,p.Blue,true),Space(3),
                Art.Icon(linked?"go":"eye",p.Blue,13,2.3));
            jump.Margin=new Thickness(6,0,0,0);
            jump.VerticalAlignment=VerticalAlignment.Top;
            block.Children.Add(Columns(null,title,jump));
            var detail=new List<string> {item.Title};
            if (update)
            {
                string prior="将更新「"+item.Previous+"」";
                var original=Text(prior,12,p.Amber);
                original.Margin=new Thickness(0,3,0,0);
                detail.Add(prior);
                block.Children.Add(original);
            }
            string note=String.Join(" · ",new[]{item.Project,item.Note}.Where(v=>!String.IsNullOrWhiteSpace(v)));
            if (note.Length>0)
            {
                detail.Add(note);
                var sub=Text(note,12,p.Secondary);
                sub.Margin=new Thickness(0,3,0,0);
                block.Children.Add(sub);
            }
            detail.Add(linked?"单击定位飞书消息，右键可预览或复制链接":"单击查看原消息");
            var priority=Text(item.Level,11.5,item.Level=="P0"?p.Red:item.Level=="P1"?p.Amber:p.Muted,true);
            priority.Margin=new Thickness(0,0,8,0);
            var due=Text(item.Due,12,p.Secondary);
            if (!String.IsNullOrWhiteSpace(item.Due)) due.ToolTip=item.Due;
            var dismiss=Text("忽略",12.5,p.Secondary,true);
            dismiss.Margin=new Thickness(9,5,9,5);
            var ignore=ButtonFor(dismiss,"忽略这条建议",()=>Act(()=>hud.ReviewAsync(item,false)));
            string label=update?"更新待办":"加入待办";
            var confirm=Row(Art.Icon(update?"check":"plus",Brushes.White,14,2.5),Space(4),
                            Text(label,12.5,Brushes.White,true));
            confirm.Margin=new Thickness(10,5,11,5);
            var accept=ButtonFor(confirm,label,()=>Act(()=>hud.ReviewAsync(item,true)),
                Art.Brush("2866C6"),14,Art.Brush("1E54AB"));
            // Keep all three controls separate from the link button. A routed
            // click on one of them must never launch the desktop client.
            var preview=Tool("eye","在灵动岛预览原消息",()=>ShowOriginal(item),p.Blue,16);
            var controls=Row(preview,Space(2),ignore,Space(5),accept);
            controls.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            var actions=Columns(priority,due,new Border { Width=controls.DesiredSize.Width+4,Height=controls.DesiredSize.Height });
            actions.Margin=new Thickness(0,7,0,0);
            block.Children.Add(actions);
            var target=ButtonFor(block,"查看飞书原文 · "+item.Title,()=>JumpToOriginal(item,false),
                Brushes.Transparent,14,p.BlueTint);
            target.ToolTip=new ToolTip {Content=new TextBlock {Text=String.Join("\n",detail),MaxWidth=380,
                TextWrapping=TextWrapping.Wrap,FontSize=13,FontFamily=Art.Typeface}};
            var layer=new Grid();
            layer.Children.Add(target);
            controls.HorizontalAlignment=HorizontalAlignment.Right;
            controls.VerticalAlignment=VerticalAlignment.Bottom;
            controls.Margin=new Thickness(0,0,10,9);
            layer.Children.Add(controls);
            var card=Box(layer,p.BlueTint,14);
            var menu=new List<Tuple<string,Action>> {
                Choice("在灵动岛预览原消息",()=>ShowOriginal(item))
            };
            if (linked)
            {
                menu.Add(Choice("在浏览器中打开",()=>JumpToOriginal(item,true)));
                menu.Add(Choice("复制飞书原文链接",()=>CopyOriginalLink(item)));
            }
            Popup(card,menu.ToArray());
            card.BorderBrush=p.Color("363D75D6","5077B1FF");
            card.BorderThickness=new Thickness(1);
            card.Margin=new Thickness(0,0,0,7);
            return card;
        }

        FrameworkElement TodoCard(Todo t)
        {
            var p=palette;
            var priorityBrush=t.Priority=="P0" ? p.Red : t.Priority=="P1" ? p.Amber : p.Muted;
            var mark=Box(Art.Icon(t.Done?"check":"circle",t.Done?Brushes.White:p.Muted,t.Done?14:20,2.3),
                         t.Done ? p.Green : Brushes.Transparent,10);
            mark.Width=mark.Height=20;
            mark.Margin=new Thickness(0,0,10,0);
            mark.VerticalAlignment=VerticalAlignment.Center;
            var title=Text(t.Title,14,t.Done?p.Muted:p.Ink,true);
            if (t.Done) title.TextDecorations=TextDecorations.Strikethrough;
            var meta=Row(Text(t.Priority,11.5,priorityBrush,true));
            meta.Margin=new Thickness(0,3,0,0);
            if (!String.IsNullOrWhiteSpace(t.Due))
            {
                bool overdue=t.DueState=="overdue" && !t.Done;
                meta.Children.Add(Space(10));
                meta.Children.Add(Text(t.Due+(overdue?" 已逾期":""),11.5,overdue?p.Red:
                    (t.DueState=="soon" && !t.Done?p.Amber:p.Muted),true));
            }
            if (t.Daily)
            {
                meta.Children.Add(Space(10));
                meta.Children.Add(Art.Icon("repeat",p.Muted,13));
                meta.Children.Add(Space(3));
                meta.Children.Add(Text("每天",11.5,p.Muted));
            }
            var block=new StackPanel();
            block.Children.Add(title);
            var linked=!String.IsNullOrEmpty(t.Url);
            var options=new List<Tuple<string,Action>>();
            var toggleLabel=(t.Done?"恢复":"完成")+" · "+t.Title;
            Action toggle=()=>Act(()=>hud.ToggleAsync(t.Id));
            FrameworkElement left=null;
            Button body;
            if (linked)
            {
                // The check circle and the link must be separate hit targets.
                // Use the whole title area for the link, as on a pending card.
                mark.Margin=new Thickness(11,8,10,8);
                left=ButtonFor(mark,toggleLabel,toggle,Brushes.Transparent,12,p.GreyTint);
                AutomationProperties.SetAutomationId(left,"todo-toggle");
                title.TextWrapping=TextWrapping.Wrap;
                title.LineHeight=21;
                title.MaxHeight=42;
                var link=Row(Art.Icon("plane",p.Blue,13,2.2),Space(4),
                    Text("飞书原文",12,p.Blue,true),Space(2),Art.Icon("go",p.Blue,12,2.4));
                link.Margin=new Thickness(6,3,0,0);
                block.Children.Add(Columns(null,meta,link));
                block.Margin=new Thickness(0,8,7,9);
                body=ButtonFor(block,"定位飞书原消息 · "+t.Title,()=>JumpToTask(t,false),
                    Brushes.Transparent,9,p.BlueTint);
                AutomationProperties.SetAutomationId(body,"todo-feishu");
                options.Add(Choice("定位到飞书原消息",()=>JumpToTask(t,false)));
                options.Add(Choice("在浏览器中打开原文",()=>JumpToTask(t,true)));
                options.Add(Choice("复制飞书原文链接",()=>CopyOriginalLink(t)));
            }
            else
            {
                block.Children.Add(meta);
                var contents=Columns(mark,block,null);
                contents.Margin=new Thickness(11,8,7,9);
                body=ButtonFor(contents,toggleLabel,toggle,Brushes.Transparent,13,p.GreyTint);
            }
            var focus=Tool("timer",focusId==t.Id?"结束专注":"开始 25 分钟专注",
                           ()=>FocusTask(t),focusId==t.Id?p.Orange:p.Secondary,17);
            focus.Margin=new Thickness(4,0,7,0);
            var card=Box(Columns(left,body,t.Done?null:focus),p.Card,14);
            card.BorderBrush=focusId==t.Id?p.Emphasis:p.Line;
            card.BorderThickness=new Thickness(1);
            card.Margin=new Thickness(0,0,0,7);
            options.Add(Choice("删除待办…",delegate {
                if (MessageBox.Show(this,"确定要删除这条待办吗？\n\n"+t.Title,"Clawd Island",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                    Act(()=>hud.DeleteAsync(t.Id),()=>{ if(focusId==t.Id) focusId=0; });
            }));
            Popup(card,options.ToArray());
            return card;
        }

        void FocusTask(Todo task)
        {
            if (focusId!=0)
            {
                bool stop=task==null || task.Id==focusId;
                if (MessageBox.Show(this,stop?"结束本次专注？未完成的计时不会记入待办。":"结束当前专注，改为这项任务计时？",
                    "Clawd Island",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                    return;
                focusId=0;
                if (stop) { Render(false); return; }
            }
            if (task==null) return;
            focusId=task.Id;
            deadline=DateTime.UtcNow.AddMinutes(25);
            Collapse();
        }

        void BeginAdd()
        {
            editing=true;
            Expand(true);
        }

        FrameworkElement Editor()
        {
            var p=palette;
            var stack=new StackPanel { Margin=new Thickness(0,10,0,0) };
            var input=new TextBox { Background=Brushes.Transparent, Foreground=p.Ink,
                CaretBrush=p.Orange, BorderThickness=new Thickness(0), Padding=new Thickness(9,7,8,7),
                FontSize=14, FontFamily=Art.Typeface, MaxLength=200, Text=draft };
            AutomationProperties.SetName(input,"任务内容，可附截止时间");
            var overlay=new Grid();
            var hint=Text("输入任务和时间，例如「整理周报 16:30」",12.5,p.Muted);
            hint.Margin=new Thickness(12,0,0,0);
            hint.Visibility=draft.Length==0 ? Visibility.Visible : Visibility.Collapsed;
            hint.IsHitTestVisible=false;
            overlay.Children.Add(hint);
            overlay.Children.Add(input);
            var field=Box(overlay,p.Field,11);
            field.BorderBrush=p.Line;
            field.BorderThickness=new Thickness(1);
            input.TextChanged+=delegate {
                draft=input.Text;
                hint.Visibility=draft.Length==0 ? Visibility.Visible : Visibility.Collapsed;
            };
            input.Loaded+=delegate { input.Focus(); Keyboard.Focus(input); input.CaretIndex=input.Text.Length; };
            Action submit=delegate {
                if (String.IsNullOrWhiteSpace(draft)) { input.Focus(); return; }
                string submitted=draft;
                Act(()=>hud.AddAsync(submitted,priority,daily),delegate {
                    if (submitted==draft) { draft=""; editing=false; daily=false; priority="P1"; }
                    scroll=null; Render(false);
                });
            };
            input.KeyDown+=(sender,e)=>{ if (e.Key==Key.Enter) { e.Handled=true; submit(); } };
            stack.Children.Add(field);
            var priorityLabel=Text(priority,12,p.Orange,true);
            priorityLabel.Margin=new Thickness(10,6,10,6);
            var priorityButton=ButtonFor(priorityLabel,"切换优先级",delegate {
                priority=priority=="P1"?"P0":priority=="P0"?"P2":"P1";
                priorityLabel.Text=priority;
                priorityLabel.Foreground=priority=="P1"?p.Orange:priority=="P0"?p.Red:p.Muted;
            },p.GreyTint);
            var repeat=new CheckBox {Content="每天", Foreground=p.Secondary, FontSize=12,
                IsChecked=daily, VerticalAlignment=VerticalAlignment.Center, VerticalContentAlignment=VerticalAlignment.Center};
            repeat.Click+=delegate { daily=repeat.IsChecked==true; };
            var cancel=Text("取消",13,p.Secondary);
            cancel.Margin=new Thickness(8,5,8,5);
            var buttons=Row(ButtonFor(cancel,"取消添加",delegate {
                draft=""; editing=false; daily=false; priority="P1"; Render(false);
            }),Space(6),Primary("添加","plus",submit));
            var bottom=Columns(Row(priorityButton,Space(12),repeat),null,buttons);
            bottom.Margin=new Thickness(0,9,0,0);
            stack.Children.Add(bottom);
            return stack;
        }
    }
}
