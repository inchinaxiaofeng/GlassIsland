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
        const string MailWeb="http://127.0.0.1:8765/";
        readonly object mailGate=new object();
        AgentMailStore mailStore;
        string mailHome;
        MailSnapshot mail;
        bool mailEnabled, showMail, mailBusy, mailChecked;
        DateTime nextMailCheck;
        enum MailView { All, Inbox, Unread }
        MailView mailView;
        int mailLimit=MailPage, threadRequest, threadStart;
        double mailOffset;
        MailItem mailSelection;
        List<MailItem> conversation;
        bool threadFailed;
        int MailUnread { get { return mail==null ? 0 : mail.Unread.Count; } }

        // Only an explicitly configured internal mailbox. Never discover other
        // identities or read team mount settings, shortcuts or CLI scripts.
        void ConfigureMail()
        {
            var path=Path.Combine(Profile,".config","clawd-studio","island-mail.txt");
            if (!File.Exists(path)) return;
            mailEnabled=true;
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
            int count=Arrivals(mail,next);
            bool reload=ThreadChanged(mail,next,mailSelection);
            mail=next;
            if (mailSelection!=null && (mail==null || !mail.Messages.Any(
                m=>m.Id==mailSelection.Id && m.ThreadId==mailSelection.ThreadId)))
                ClearThread();
            if (reload && mailSelection!=null) ShowThread(mailSelection);
            else if (dragging || editing) pendingLayout=true;
            else Render(false);
            if (count>0 && tray!=null)
                tray.ShowBalloonTip(3500,"Agent Mail","收到 "+count+" 封新邮件",System.Windows.Forms.ToolTipIcon.Info);
        }

        void ExpandMail()
        {
            if (!mailEnabled || closed) return;
            ClearOriginal();
            ClearThread();
            bool animate=!expanded;
            if (!showMail)
            {
                mailView=MailView.All;
                mailLimit=MailPage;
            }
            expanded=showMail=true;
            editing=showTodos=false;
            scroll=null;
            message="";
            Render(animate);
            Activate();
            RefreshMail();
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
            if (!showMail || closed || mail==null || mailStore==null || item==null) return;
            if (mailSelection==null) mailOffset=scroll==null ? 0 : scroll.VerticalOffset;
            ClearThread();
            mailSelection=item;
            int version=threadRequest;
            Render(false);
            List<MailItem> result=null;
            try { result=await Task.Run(()=> { lock (mailGate) return mailStore.Thread(item); }); }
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

        async void OpenMailWeb()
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
                if (closed || !showMail) return;
                using (Process.Start(new ProcessStartInfo(MailWeb) { UseShellExecute=true })) { }
                Collapse();
            }
            catch (Exception) { if (showMail) Notice("未能连接该邮箱的本机工作台"); }
        }
    }
}
