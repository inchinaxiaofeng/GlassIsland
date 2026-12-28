using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;

namespace ClawdIsland
{
    internal sealed partial class Island
    {
        const int MailPage=16;
        const int ThreadPage=10;
        const int MailPort=8766;
        static readonly string MailWeb="http://127.0.0.1:"+MailPort+"/";
        readonly object mailGate=new object();
        AgentMailStore mailStore;
        string mailHome;
        MailSnapshot mail;
        bool mailEnabled, showMail, mailBusy, mailChecked;
        TeamMailStore teamStore;
        MailSnapshot teamMail;
        bool teamEnabled, localEnabled, teamSelected, teamBusy, teamChecked, teamOffline, teamBusyShown;
        string teamStatus="连接中";
        DateTime nextTeamCheck;
        DateTime nextMailCheck;
        enum MailView { All, Inbox, Unread }
        MailView mailView;
        int mailLimit=MailPage, threadRequest, threadStart;
        double mailOffset;
        MailItem mailSelection;
        List<MailItem> conversation;
        bool threadFailed;
        MailSnapshot CurrentMail { get { return teamSelected?teamMail:mail; } }
        int MailUnread { get { return (mail==null?0:mail.Unread.Count)+(teamMail==null?0:teamMail.Unread.Count); } }

        // Each source is opted into separately. Never infer a team mount from
        // an internal mailbox, or pass an external store to the local reader.
        void ConfigureMail()
        {
            var folder=Path.Combine(Profile,".config","clawd-studio");
            var path=Path.Combine(folder,"island-mail.txt");
            var teamPath=Path.Combine(folder,"island-team.json");
            teamEnabled=File.Exists(teamPath);
            localEnabled=File.Exists(path);
            mailEnabled=localEnabled || teamEnabled;
            teamSelected=teamEnabled && !localEnabled;
            if (teamEnabled)
            {
                try { teamStore=new TeamMailStore(teamPath); }
                catch (Exception) { teamChecked=teamOffline=true; teamStatus="请检查配置"; }
            }
            if (!localEnabled) return;
            try
            {
                var info=new FileInfo(path);
                if ((info.Attributes&FileAttributes.ReparsePoint)!=0 || info.Length>8192)
                    throw new InvalidDataException();
                mailHome=File.ReadAllText(path).Trim();
                mailStore=new AgentMailStore(mailHome);
            }
            catch (Exception) { mailChecked=true; }
        }

        static bool SameMail(MailSnapshot a,MailSnapshot b)
        {
            if (a==null || b==null) return a==b;
            return a.Unread.SetEquals(b.Unread) && a.Messages.Select(m=>
                new { m.Id,m.ThreadId,m.Subject,m.From,m.To,m.Incoming,m.CreatedAt,m.Kind }).SequenceEqual(
                b.Messages.Select(m=>new { m.Id,m.ThreadId,m.Subject,m.From,m.To,m.Incoming,m.CreatedAt,m.Kind }));
        }

        static int Arrivals(MailSnapshot before,MailSnapshot after)
        {
            if (before==null || after==null || after.Unread.Count==0) return 0;
            // A changed cursor or initial connection isn't a new delivery.
            return after.Unread.Except(before.Messages.Select(x=>x.Id)).Count();
        }

        static bool ThreadChanged(MailSnapshot before,MailSnapshot after,MailItem selected)
        {
            if (selected==null || before==null || after==null) return false;
            return !before.Messages.Where(m=>m.ThreadId==selected.ThreadId).Select(m=>m.Id).SequenceEqual(
                after.Messages.Where(m=>m.ThreadId==selected.ThreadId).Select(m=>m.Id));
        }

        async void RefreshMail()
        {
            if (mailBusy || closed || mailStore==null) return;
            mailBusy=true;
            MailSnapshot next=null;
            try { next=await Task.Run(()=> { lock (mailGate) return mailStore.Read(); }); }
            catch (Exception) { /* A detached store stays separate from the Kit HUD. */ }
            finally { mailBusy=false; }
            if (closed) return;
            nextMailCheck=DateTime.UtcNow.AddSeconds(next==null?15:5);
            if (mailChecked && SameMail(mail,next)) return;
            mailChecked=true;
            UpdateMailbox(false,next,false);
        }

        async void RefreshTeam(bool manual=false)
        {
            if (teamBusy || closed || teamStore==null) return;
            // Paint the verified cache before waiting for a network round trip.
            // Reopening the panel never starts an extra remote check.
            bool pull=teamChecked && DateTime.UtcNow>=nextTeamCheck;
            if (pull) nextTeamCheck=DateTime.UtcNow.AddMinutes(1);
            teamBusy=true;
            if (manual && showMail && teamSelected) Render(false);
            string state=null;
            MailSnapshot next=null;
            try { next=await Task.Run(()=>teamStore.Read(pull,out state)); }
            catch (Exception) { state="blocked"; }
            finally { teamBusy=false; }
            if (closed) return;
            string previous=teamStatus;
            if (pull || !teamChecked || next==null || teamMail==null)
            {
                teamOffline=state=="offline" || state=="blocked" || state=="pending";
                switch (state)
                {
                    case "synced": teamStatus="刚刚同步"; break;
                    case "shared": teamStatus="接收器同步"; break;
                    case "pending": teamStatus="待发 · 显示缓存"; break;
                    case "busy": teamStatus="同步中 · 缓存"; break;
                    case "offline": teamStatus="离线 · 显示缓存"; break;
                    case "cache": teamStatus="本地缓存"; break;
                    default: teamStatus="请检查连接"; break;
                }
            }
            teamChecked=true;
            UpdateMailbox(true,next,manual || previous!=teamStatus || (showMail && teamSelected && teamBusyShown));
        }

        void UpdateMailbox(bool team,MailSnapshot next,bool force)
        {
            var before=team?teamMail:mail;
            if (team && !force && SameMail(before,next)) return;
            int count=Arrivals(before,next);
            bool active=teamSelected==team;
            bool reload=active && ThreadChanged(before,next,mailSelection);
            if (team) teamMail=next; else mail=next;
            if (active && mailSelection!=null && (next==null || !next.Messages.Any(
                m=>m.Id==mailSelection.Id && m.ThreadId==mailSelection.ThreadId)))
                ClearThread();
            if (active && (reload || threadFailed) && mailSelection!=null) ShowThread(mailSelection);
            else if (dragging || editing) pendingLayout=true;
            else Render(false);
            if (count>0 && tray!=null)
                tray.ShowBalloonTip(3500,team?"Agent Mail · 团队":"Agent Mail","收到 "+count+" 封新邮件",System.Windows.Forms.ToolTipIcon.Info);
        }

        void SelectMailbox(bool team)
        {
            if (team==teamSelected || !(team?teamEnabled:localEnabled)) return;
            ClearThread();
            teamSelected=team;
            mailView=MailView.All;
            mailOffset=0;
            mailLimit=MailPage;
            Render(false);
        }

        void RefreshSelectedMailbox()
        {
            if (teamSelected) RefreshTeam(true); else RefreshMail();
        }

        void ExpandMail()
        {
            if (!mailEnabled || closed) return;
            ClearOriginal();
            ClearThread();
            bool animate=!expanded;
            if (!showMail)
            {
                if (teamEnabled && teamMail!=null && (mail==null || (mail.Unread.Count==0 && teamMail.Unread.Count>0)))
                    teamSelected=true;
                else if (localEnabled && mail!=null && (teamMail==null || (teamMail.Unread.Count==0 && mail.Unread.Count>0)))
                    teamSelected=false;
                mailView=MailView.All;
                mailLimit=MailPage;
            }
            expanded=showMail=true;
            editing=showTodos=false;
            scroll=null;
            message="";
            Render(animate);
            Activate();
            if (!teamSelected) RefreshMail();
        }

        void ClearThread()
        {
            ++threadRequest;
            mailSelection=null;
            conversation=null;
            threadFailed=false;
            threadStart=0;
            scroll=null;
        }

        void LeaveMail()
        {
            ClearThread();
            showMail=false;
            message="";
        }

        void BackToMail()
        {
            ClearThread();
            Render(false);
            if (scroll!=null) scroll.ScrollToVerticalOffset(mailOffset);
        }

        async void ShowThread(MailItem item)
        {
            bool team=teamSelected;
            if (!showMail || closed || CurrentMail==null || item==null ||
                (team?teamStore==null:mailStore==null)) return;
            if (mailSelection==null) mailOffset=scroll==null ? 0 : scroll.VerticalOffset;
            ClearThread();
            mailSelection=item;
            int version=threadRequest;
            Render(false);
            List<MailItem> result=null;
            try
            {
                result=await Task.Run(()=> {
                    if (team) return teamStore.Thread(item);
                    lock (mailGate) return mailStore.Thread(item);
                });
            }
            catch (Exception) { /* Never put paths or message data into error text. */ }
            if (closed || version!=threadRequest) return;
            conversation=result;
            threadFailed=result==null || result.Count==0;
            if (!threadFailed)
            {
                int selected=result.FindIndex(m=>m.Id==item.Id);
                threadStart=Math.Max(0,Math.Min(selected-ThreadPage/2,result.Count-ThreadPage));
            }
            Render(false);
            if (!threadFailed && scroll!=null)
            {
                var current=scroll;
                current.Loaded+=delegate {
                    if (current!=scroll || version!=threadRequest) return;
                    var rows=(System.Windows.Controls.StackPanel)current.Content;
                    foreach (FrameworkElement row in rows.Children)
                        if (Object.Equals(row.Tag,item.Id))
                            current.ScrollToVerticalOffset(row.TranslatePoint(new Point(),rows).Y);
                };
            }
        }

        sealed class MailOverview
        {
            public string agent { get; set; }
            public string home { get; set; }
        }

        void OpenMailWeb() { OpenMailWeb(false); }

        void StartMailWeb()
        {
            string exe=Path.Combine(Profile,".local","bin","amail-web.exe");
            if (!File.Exists(exe)) { Notice("找不到 amail-web.exe"); return; }
            if (mailStore==null) { Notice("请检查本机邮箱路径"); return; }
            try
            {
                var start=new ProcessStartInfo(exe,"--host 127.0.0.1 --port "+MailPort+" --no-open") {
                    UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Profile };
                start.EnvironmentVariables["AGENT_MAIL_HOME"]=mailHome;
                using (Process.Start(start)) { }
                Notice("已请求启动邮箱；如工作台已运行，无需重复启动");
            }
            catch (Exception) { Notice("无法启动 Agent Mail"); }
        }

        async void OpenMailWeb(bool fromTray)
        {
            // Keep replies and changes to read state in Agent Mail. Check that
            // the optional workbench is serving this same local mailbox.
            try
            {
                using (var http=new HttpClient(new HttpClientHandler {
                    AllowAutoRedirect=false,UseProxy=false,UseCookies=false }) {
                    Timeout=TimeSpan.FromSeconds(4),MaxResponseContentBufferSize=128*1024 })
                {
                    var json=await http.GetStringAsync(MailWeb+"api/overview?agent=human");
                    var data=new JavaScriptSerializer().Deserialize<MailOverview>(json);
                    if (data==null || data.agent!="human" ||
                        !String.Equals(data.home,mailHome,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException();
                }
                if (closed || (!fromTray && (!showMail || teamSelected))) return;
                using (Process.Start(new ProcessStartInfo(MailWeb) { UseShellExecute=true })) { }
                Collapse();
            }
            catch (Exception) { if (fromTray || (showMail && !teamSelected)) Notice("未能连接该邮箱的本机工作台"); }
        }
    }
}
