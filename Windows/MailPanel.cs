using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClawdIsland
{
    internal sealed partial class Island
    {
        string MailSourceLabel(bool team)
        {
            var source=team?teamMail:mail;
            return (team?"团队 ":"本机 ")+(source==null?"–":Number(source.Unread.Count));
        }

        FrameworkElement MailBadge()
        {
            var p=palette;
            bool active=MailUnread>0;
            bool ready=mail!=null || teamMail!=null;
            var color=ready ? p.Green : p.Muted;
            var contents=Row(Art.Icon("mail",color,17,2.2),Space(5),
                Text(ready?Number(MailUnread):"–",14,color,true));
            contents.HorizontalAlignment=HorizontalAlignment.Center;
            var badge=Box(contents,active?p.GreenTint:Brushes.Transparent,13);
            badge.Width=45+CountPadding(MailUnread);
            badge.Height=26;
            bool pending=(localEnabled && !mailChecked) || (teamEnabled && !teamChecked);
            string status=ready ? MailUnread+" 封未读邮件" : pending?"正在连接":"邮箱不可用";
            if (localEnabled && teamEnabled) status+="  ·  "+MailSourceLabel(false)+"  "+MailSourceLabel(true);
            badge.ToolTip="Agent Mail  ·  "+status;
            AutomationProperties.SetName(badge,"Agent Mail，"+status);
            return badge;
        }

        static string MailLabel(string raw,string fallback)
        {
            var text=(raw ?? "").Replace('\r',' ').Replace('\n',' ').Replace('\t',' ').Trim();
            return text.Length==0 ? fallback : text.Length>250 ? text.Substring(0,249)+"…" : text;
        }

        static string MailName(string id)
        {
            switch (id)
            {
                case "human": return "我";
                case "cc": return "Claude Code";
                case "agy": return "Antigravity";
                case "codex": return "Codex";
                case "all": case "*": return "所有人";
                default: return MailLabel(id,"未知");
            }
        }

        static string MailTime(string raw)
        {
            DateTimeOffset time;
            if (!DateTimeOffset.TryParse(raw,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out time))
                return "";
            var local=time.LocalDateTime;
            return local.ToString(local.Date==DateTime.Today?"HH:mm":local.Year==DateTime.Today.Year?
                "M/d HH:mm":"yyyy/M/d HH:mm",CultureInfo.InvariantCulture);
        }

        FrameworkElement MailRoute(MailItem item,bool detail=false)
        {
            var p=palette;
            string from=teamSelected?MailLabel(item.From,"未知"):MailName(item.From);
            string sender=teamSelected?from.Split('@')[0]:item.From;
            var color=sender=="cc"?p.Orange:sender=="codex"?p.Green:sender=="human"?p.Blue:
                p.Color("7041AF","CEADFF");
            string recipient=teamSelected ? MailLabel(item.To,"收件人") :
                String.Join("、",MailLabel(item.To,"收件人").Split(',').Select(v=>MailName(v.Trim())));
            var when=Text(MailTime(item.CreatedAt),11.5,p.Muted);
            when.Margin=new Thickness(8,0,0,0);
            if (detail && teamSelected)
            {
                var address=Text(from,12,color,true);
                address.Inlines.Add(new System.Windows.Documents.Run(" → "+recipient){Foreground=p.Secondary,FontWeight=FontWeights.Normal});
                address.TextWrapping=TextWrapping.Wrap;
                return Columns(null,address,when);
            }
            var name=Text(from,12,color,true);
            name.MaxWidth=wide?165:teamSelected?120:100;
            var route=Row(name,Space(5),Art.Icon("next",p.Muted,11,2.6),Space(4));
            var row=Columns(route,Text(recipient,12,p.Secondary),when);
            row.ToolTip=from+" → "+recipient;
            return row;
        }

        FrameworkElement MailFilters()
        {
            var p=palette;
            var tabs=Row();
            var source=CurrentMail;
            foreach (var mode in new[] {MailView.All,MailView.Inbox,MailView.Unread})
            {
                bool selected=mailView==mode;
                string label=mode==MailView.All ? "全部通信" : mode==MailView.Inbox ? "收件箱" :
                    "未读 "+(source==null?"–":Number(source.Unread.Count));
                var text=Text(label,12.5,selected?p.Green:p.Secondary,true);
                text.Margin=new Thickness(9,5,9,5);
                tabs.Children.Add(ButtonFor(text,label,delegate {
                    mailView=mode; mailLimit=MailPage; scroll=null; Render(false);
                },selected?p.GreenTint:Brushes.Transparent,10));
            }
            return Columns(tabs,null,MailRefresh());
        }

        Button MailRefresh()
        {
            bool busy=teamSelected && teamBusy;
            string label=busy?"同步中":teamSelected?"刷新团队邮箱":mailSelection==null?"刷新本机邮箱":"重新读取对话";
            var refresh=Tool("repeat",label,delegate {
                if (!teamSelected && mailSelection!=null) ShowThread(mailSelection);
                else RefreshSelectedMailbox();
            },busy?palette.Muted:palette.Secondary,15);
            refresh.IsEnabled=!busy;
            return refresh;
        }

        FrameworkElement MailCard(MailItem item,int count,bool unread)
        {
            var p=palette;
            string title=MailLabel(item.Subject,"无主题");
            var block=new StackPanel { Margin=new Thickness(12,9,12,10) };
            block.Children.Add(MailRoute(item));
            var caption=Text(title,14,p.Ink,true);
            var dot=unread?new Border { Width=7,Height=7,CornerRadius=new CornerRadius(4),
                Margin=new Thickness(0,0,6,0),Background=p.Green }:null;
            var total=Text(count+" 封",11.5,p.Secondary);
            total.Margin=new Thickness(8,0,0,0);
            var second=Columns(dot,caption,count>1?total:null);
            second.Margin=new Thickness(0,4,0,0);
            block.Children.Add(second);
            var button=ButtonFor(block,"查看对话 · "+title,()=>ShowThread(item),unread?p.GreenTint:p.Card,13);
            button.Margin=new Thickness(0,0,0,6);
            button.ToolTip=new ToolTip { Content=new TextBlock { Text=title,MaxWidth=360,TextWrapping=TextWrapping.Wrap } };
            return button;
        }

        void MailHint(StackPanel rows,string info,string note)
        {
            var p=palette;
            var hint=new StackPanel { Margin=new Thickness(10,22,10,24) };
            hint.Children.Add(Art.Icon("mail",p.Green,26));
            var heading=Text(info,14,p.Ink,true);
            heading.Margin=new Thickness(0,9,0,4);
            heading.HorizontalAlignment=HorizontalAlignment.Center;
            hint.Children.Add(heading);
            var sub=Text(note,12.5,p.Secondary);
            sub.TextWrapping=TextWrapping.Wrap;
            sub.TextAlignment=TextAlignment.Center;
            hint.Children.Add(sub);
            rows.Children.Add(Box(hint,p.GreyTint,14));
        }

        void MailRows(StackPanel rows)
        {
            var source=CurrentMail;
            if (source==null)
            {
                if (teamSelected)
                {
                    bool pending=teamBusy || !teamChecked;
                    MailHint(rows,pending?"正在同步团队邮箱":"团队邮箱暂不可用",
                        pending?"正在获取团队邮件列表":"请检查团队邮箱连接后刷新");
                }
                else MailHint(rows,mailChecked?"本机邮箱不可用":"正在连接邮箱",
                    mailChecked?"请检查内部邮箱路径和访问权限":"正在读取邮件列表");
                return;
            }
            var groups=source.Messages.GroupBy(m=>m.ThreadId).ToList();
            int shown=0;
            foreach (var group in groups)
            {
                var item=mailView==MailView.All ? group.First() : mailView==MailView.Inbox ?
                    group.FirstOrDefault(m=>m.Incoming) : group.FirstOrDefault(m=>source.Unread.Contains(m.Id));
                if (item==null) continue;
                if (shown++==mailLimit)
                {
                    var more=Text("查看更多对话",12.5,palette.Green,true);
                    more.HorizontalAlignment=HorizontalAlignment.Center;
                    more.Margin=new Thickness(6);
                    rows.Children.Add(ButtonFor(more,more.Text,delegate { mailLimit+=MailPage; Render(false); }));
                    break;
                }
                rows.Children.Add(MailCard(item,group.Count(),group.Any(m=>source.Unread.Contains(m.Id))));
            }
            if (shown==0)
            {
                if (mailView==MailView.All) MailHint(rows,"暂无邮件",teamSelected?
                    "团队邮件会显示在这里":"本机 Agent 之间的往来会显示在这里");
                else if (mailView==MailView.Inbox) MailHint(rows,"收件箱为空",teamSelected?
                    "发给你和你的 Agent 的团队邮件会显示在这里":"发给 human 的邮件会显示在这里");
                else MailHint(rows,"没有未读邮件","可切到「全部通信」查看历史对话");
            }
        }

        FrameworkElement ThreadHeader()
        {
            var p=palette;
            var back=Row(Art.Icon("back",p.Green,14,2.6),Space(2),Text("返回",12.5,p.Green,true));
            back.Margin=new Thickness(2,5,8,5);
            string subject=MailLabel(mailSelection.Subject,"无主题");
            var title=Text(subject,13,p.Ink,true);
            title.ToolTip=subject;
            title.Margin=new Thickness(6,0,4,0);
            return Columns(ButtonFor(back,"返回邮件列表  Esc",BackToMail),title,MailRefresh());
        }

        FrameworkElement Letter(MailItem item)
        {
            var p=palette;
            var block=new StackPanel { Margin=new Thickness(12,10,12,12) };
            block.Children.Add(MailRoute(item,true));
            if (item.Subject!=mailSelection.Subject && !String.IsNullOrWhiteSpace(item.Subject))
            {
                var label=Text(MailLabel(item.Subject,""),13,p.Ink,true);
                label.Margin=new Thickness(0,6,0,0);
                label.TextWrapping=TextWrapping.Wrap;
                block.Children.Add(label);
            }
            // Mail is untrusted text. Do not load HTML, images, links or commands.
            var body=new TextBox { Text=String.IsNullOrWhiteSpace(item.Body)?"（无正文）":item.Body,
                IsReadOnly=true,IsUndoEnabled=false,TextWrapping=TextWrapping.Wrap,
                BorderThickness=new Thickness(0),Background=Brushes.Transparent,Foreground=p.Ink,
                Padding=new Thickness(0),FontSize=13.5,FontFamily=Art.Typeface,Margin=new Thickness(0,6,0,0),
                VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
            TextBlock.SetLineHeight(body,21);
            AutomationProperties.SetName(body,"来自 "+MailName(item.From)+" 的邮件");
            block.Children.Add(body);
            var card=Box(block,item.Id==mailSelection.Id?p.GreenTint:p.Card,13);
            card.Tag=item.Id;
            card.Margin=new Thickness(0,0,0,7);
            return card;
        }

        Button ThreadPageLink(string label,int start)
        {
            var link=Text(label,12,palette.Green,true);
            link.HorizontalAlignment=HorizontalAlignment.Center;
            link.Margin=new Thickness(8);
            return ButtonFor(link,label,delegate { threadStart=start; scroll=null; Render(false); });
        }

        void ThreadRows(StackPanel rows)
        {
            if (threadFailed) MailHint(rows,"暂时无法读取对话","请刷新或返回列表重新选择");
            else if (conversation==null) MailHint(rows,"正在打开对话","仅读取当前会话");
            else
            {
                // Bound the number of WPF text editors even for long histories.
                if (threadStart>0) rows.Children.Add(ThreadPageLink("查看更早邮件",Math.Max(0,threadStart-ThreadPage)));
                foreach (var item in conversation.Skip(threadStart).Take(ThreadPage)) rows.Children.Add(Letter(item));
                if (threadStart+ThreadPage<conversation.Count)
                    rows.Children.Add(ThreadPageLink("查看后续邮件",threadStart+ThreadPage));
                if (!teamSelected && conversation.Count>=100)
                    rows.Children.Add(Text("最多展示 100 封，完整记录可在工作台查看",12,palette.Muted));
            }
        }

        Button MailSourceButton(bool team)
        {
            var p=palette;
            bool selected=teamSelected==team;
            var label=Text(MailSourceLabel(team),12.5,selected?p.Green:p.Secondary,true);
            label.Margin=new Thickness(8,4,8,4);
            string hint=team?"团队邮箱 · 只读":"本机邮箱 · human";
            var button=ButtonFor(label,hint,()=>SelectMailbox(team),selected?p.Selection:Brushes.Transparent,10);
            AutomationProperties.SetName(button,(selected?"当前，":"")+label.Text+"，"+hint);
            AutomationProperties.SetAutomationId(button,team?"mail-team":"mail-local");
            return button;
        }

        FrameworkElement MailFooter()
        {
            var p=palette;
            FrameworkElement source;
            if (localEnabled && teamEnabled)
            {
                var tabs=Box(Row(MailSourceButton(false),MailSourceButton(true)),p.GreyTint,12);
                tabs.Padding=new Thickness(2);
                source=tabs;
            }
            else
            {
                var status=Row(new Border {Width=6,Height=6,CornerRadius=new CornerRadius(3),
                    Background=CurrentMail==null || (teamSelected && teamOffline)?p.Amber:p.Green},Space(6),
                    Text(teamSelected?MailSourceLabel(true):mail==null?"未连接":"本机 · human",12,p.Secondary));
                status.Margin=new Thickness(6,0,3,0);
                source=status;
            }
            FrameworkElement footer;
            if (teamSelected)
            {
                string status=teamBusy || !teamChecked?"同步中":teamStatus;
                var note=Text("只读 · "+status,12,teamOffline?p.Amber:p.Secondary);
                note.Margin=new Thickness(6,0,4,0);
                note.TextAlignment=TextAlignment.Right;
                note.ToolTip="团队邮箱 · "+status+"，预览不会标记已读";
                footer=Columns(source,note,SizeTool());
            }
            else
            {
                var web=Row(Text("邮件工作台",12.5,p.Green,true),Space(5),Art.Icon("go",p.Green,14,2.2));
                web.Margin=new Thickness(9,6,9,6);
                var actions=Row(ButtonFor(web,"在浏览器打开本机 Agent Mail",OpenMailWeb),Space(4),SizeTool());
                source.ToolTip="本机内部邮箱 · human，预览不会标记已读";
                footer=Columns(source,null,actions);
            }
            footer.Margin=new Thickness(0,0,0,11);
            return footer;
        }

        FrameworkElement MailPanel(double maxHeight)
        {
            teamBusyShown=teamSelected && teamBusy;
            var p=palette;
            var top=mailSelection==null ? MailFilters() : ThreadHeader();
            top.Margin=new Thickness(0,0,0,8);
            var rows=new StackPanel();
            if (mailSelection==null) MailRows(rows); else ThreadRows(rows);
            if (rows.Children.Count>0) ((FrameworkElement)rows.Children[rows.Children.Count-1]).Margin=new Thickness(0);
            scroll=new ScrollViewer {
                Content=rows,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false,
                MaxHeight=Math.Max(64,Math.Min(wide?510:355,maxHeight-175)),
                PanningMode=PanningMode.VerticalOnly
            };
            var line=new Border {Height=1,Background=p.Line,Margin=new Thickness(0,11,0,8)};
            return StretchRows(scroll,top,scroll,line,MailFooter());
        }
    }
}
