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

        FrameworkElement SessionCard(Session s)
        {
            var p=palette;
            bool active=Active(s), done=s.Status=="DONE", waiting=Waiting(s), error=s.Status=="ERROR";
            Brush accent=waiting ? p.Amber : active ? p.Orange : done ? p.Green : error ? p.Red : p.Secondary;
            var glyph=active ? Art.Wave(accent,false) : Art.Icon(waiting||error ? "alert" : done?"chat":"pause",accent,16,2.3);
            var mark=Box(glyph,done?p.GreenTint:active||waiting||error?p.OrangeTint:p.GreyTint,14);
            mark.Height=mark.Width=26;
            mark.Margin=new Thickness(0,1,9,0);
            mark.VerticalAlignment=VerticalAlignment.Top;

            var name=s.Source=="codex" ? "Codex" : "Antigravity";
            if (s.IsCli) name+=" · CLI";
            string project=(s.Workspace??"").TrimEnd('\\','/').Split('\\','/').Last();
            if (project=="-") project="";
            var projectText=Text(project,12.5,p.Project(project));
            projectText.Margin=new Thickness(6,0,4,0);
            var label=Text(Status(s),12,accent,true);
            var status=Row();
            if (s.Unread) status.Children.Add(new Border {
                Width=6,Height=6,Background=p.Emphasis,CornerRadius=new CornerRadius(3),Margin=new Thickness(0,0,5,0)
            });
            status.Children.Add(label);
            status.Children.Add(Space(4));
            status.Children.Add(Art.Icon("go",p.Muted,12,2.4));
            var block=new StackPanel();
            block.Children.Add(Columns(Text(name,12.5,p.Secondary,true),projectText,status));
            var title=Text(s.Title,14,p.Ink,true);
            var stamp=Text(active ? Elapsed(s.StartedAt) : Timestamp(s.UpdatedAt),11.5,p.Muted);
            if (active) runningClocks[stamp]=s.StartedAt;
            stamp.Margin=new Thickness(9,0,0,0);
            var second=Columns(null,title,stamp);
            second.Margin=new Thickness(0,3,0,0);
            block.Children.Add(second);
            if (!String.IsNullOrWhiteSpace(s.Preview))
            {
                var preview=Text(s.Preview,12,p.Secondary);
                preview.Margin=new Thickness(0,3,0,0);
                block.Children.Add(preview);
            }
            var contents=Columns(mark,block,null);
            contents.Margin=new Thickness(10,9,11,10);
            var border=Box(contents,Brushes.Transparent,14);
            border.BorderThickness=new Thickness(1);
            border.BorderBrush=s.Unread||waiting?p.Emphasis:p.Line;
            string details=s.Title+(String.IsNullOrWhiteSpace(s.Preview)?"":"\n"+s.Preview);
            var button=ButtonFor(border,details,()=>Act(async delegate {
                string notice=await hud.FocusAsync(s);
                if (String.IsNullOrEmpty(notice)) Collapse();
                else Notice(notice);
            }),p.Card,14);
            button.Margin=new Thickness(0,0,0,7);
            button.ToolTip=new ToolTip { Content=new TextBlock {
                Text=details,MaxWidth=380,TextWrapping=TextWrapping.Wrap,FontSize=13,FontFamily=Art.Typeface }};
            var options=new List<Tuple<string,Action>>();
            if (s.Unread) options.Add(Choice("标为已读",()=>Act(()=>hud.MarkReadAsync(s.Id))));
            if (s.ResumeCommand.Length>0) options.Add(Choice("复制恢复命令",delegate {
                try { Clipboard.SetText(s.ResumeCommand); Notice("已复制恢复命令"); }
                catch (Exception) { Notice("剪贴板不可用"); }
            }));
            if (options.Count>0) Popup(button,options.ToArray());
            return button;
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
            block.Children.Add(meta);
            var contents=Columns(mark,block,null);
            contents.Margin=new Thickness(11,8,7,9);
            var toggle=ButtonFor(contents,(t.Done?"恢复":"完成")+" · "+t.Title,
                ()=>Act(()=>hud.ToggleAsync(t.Id)),Brushes.Transparent,13,p.GreyTint);
            var focus=Tool("timer",focusId==t.Id?"结束专注":"开始 25 分钟专注",
                           ()=>FocusTask(t),focusId==t.Id?p.Orange:p.Secondary,17);
            focus.Margin=new Thickness(4,0,7,0);
            var card=Box(Columns(null,toggle,t.Done?null:focus),p.Card,14);
            card.BorderBrush=focusId==t.Id?p.Emphasis:p.Line;
            card.BorderThickness=new Thickness(1);
            card.Margin=new Thickness(0,0,0,7);
            Popup(card,Choice("删除待办…",delegate {
                if (MessageBox.Show(this,"确定要删除这条待办吗？\n\n"+t.Title,"Clawd Island",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                    Act(()=>hud.DeleteAsync(t.Id),()=>{ if(focusId==t.Id) focusId=0; });
            }));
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
