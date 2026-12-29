using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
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
        MailSnapshot mail;
        bool mailEnabled, showMail, mailBusy, mailChecked;
        TeamMailStore teamStore;
        MailSnapshot teamMail;
        List<TeamMailboxInfo> teamMailboxes=new List<TeamMailboxInfo>();
        string selectedTeamStoreId="";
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

        // Floating window compose/reply & isolated draft state
        MailDraftStore mailDrafts;
        bool mailComposing, mailSending;
        bool composeIsTeam, composeObserve, composeExpectsReply;
        string composeStoreId="", composeIdentity="", composeThreadKey="new", composeReplyTo="", composeAlias="";
        string composeTo="", composeSubject="", composeBody="", composeKind="note";

        TeamMailboxInfo SelectedTeamMailbox
        {
            get
            {
                if (teamMailboxes==null || teamMailboxes.Count==0) return null;
                if (!String.IsNullOrEmpty(selectedTeamStoreId))
                {
                    var found=teamMailboxes.FirstOrDefault(b=>b.StoreId==selectedTeamStoreId);
                    if (found!=null) return found;
                }
                return teamMailboxes[0];
            }
        }

        MailSnapshot CurrentMail
        {
            get
            {
                if (!teamSelected) return mail;
                var box=SelectedTeamMailbox;
                return box!=null && box.Snapshot!=null ? box.Snapshot : teamMail;
            }
        }

        int TeamTotalUnread
        {
            get { return DeduplicatedUnreadCount(null,null,teamMailboxes,teamMail); }
        }

        int MailUnread
        {
            get
            {
                string localStoreId=mailStore!=null && !String.IsNullOrEmpty(mailStore.StoreId) ? mailStore.StoreId : "local";
                return DeduplicatedUnreadCount(mail,localStoreId,teamMailboxes,teamMail);
            }
        }

        internal static int DeduplicatedUnreadCount(
            MailSnapshot local,
            string localStoreId,
            IEnumerable<TeamMailboxInfo> teamBoxes,
            MailSnapshot fallbackTeam)
        {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            if (local!=null && local.Unread!=null)
            {
                string sid=String.IsNullOrEmpty(localStoreId) ? "local" : localStoreId;
                foreach (var id in local.Unread)
                    if (!String.IsNullOrEmpty(id)) seen.Add(sid+"\0"+id);
            }
            bool hadTeamBoxes=false;
            if (teamBoxes!=null)
            {
                foreach (var box in teamBoxes)
                {
                    if (box==null || box.Snapshot==null || box.Snapshot.Unread==null) continue;
                    hadTeamBoxes=true;
                    string sid=String.IsNullOrEmpty(box.StoreId) ? "team" : box.StoreId;
                    foreach (var id in box.Snapshot.Unread)
                        if (!String.IsNullOrEmpty(id)) seen.Add(sid+"\0"+id);
                }
            }
            if (!hadTeamBoxes && fallbackTeam!=null && fallbackTeam.Unread!=null)
            {
                foreach (var id in fallbackTeam.Unread)
                    if (!String.IsNullOrEmpty(id)) seen.Add("team\0"+id);
            }
            return seen.Count;
        }

        string CurrentStoreId()
        {
            if (!teamSelected)
                return mailStore!=null && !String.IsNullOrEmpty(mailStore.StoreId) ? mailStore.StoreId : "local";
            var box=SelectedTeamMailbox;
            if (box!=null && !String.IsNullOrEmpty(box.StoreId)) return box.StoreId;
            return teamStore!=null ? teamStore.PrimaryStoreId : "";
        }

        string CurrentAlias()
        {
            if (!teamSelected) return "local";
            var box=SelectedTeamMailbox;
            if (box!=null && !String.IsNullOrEmpty(box.Alias)) return box.Alias;
            return teamStore!=null ? teamStore.PrimaryAlias : "";
        }

        string CurrentIdentity()
        {
            if (!teamSelected) return "human";
            var box=SelectedTeamMailbox;
            if (box!=null && !String.IsNullOrEmpty(box.Identity)) return box.Identity;
            return teamStore!=null ? teamStore.PrimaryIdentity : "";
        }

        bool CurrentObserve()
        {
            if (!teamSelected) return false;
            var box=SelectedTeamMailbox;
            if (box!=null) return box.Observe;
            return teamStore!=null && teamStore.PrimaryObserve;
        }

        void EnsureDraftStore()
        {
            if (mailDrafts==null)
                mailDrafts=new MailDraftStore(MailDraftStore.DefaultPath(Profile));
        }

        // Each source is opted into separately. Never infer a team mount from
        // an internal mailbox, or pass an external store to the local reader.
        void ConfigureMail()
        {
            EnsureDraftStore();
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
                mailStore=new AgentMailStore(File.ReadAllText(path).Trim());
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
            List<TeamMailboxInfo> boxes=null;
            try { next=await Task.Run(()=>teamStore.ReadAll(pull,out state,out boxes)); }
            catch (Exception) { state="blocked"; }
            finally { teamBusy=false; }
            if (closed) return;
            if (boxes!=null && boxes.Count>0)
            {
                teamMailboxes=boxes;
                if (String.IsNullOrEmpty(selectedTeamStoreId) || !teamMailboxes.Any(b=>b.StoreId==selectedTeamStoreId))
                    selectedTeamStoreId=teamMailboxes[0].StoreId ?? "";
                var chosen=SelectedTeamMailbox;
                if (chosen!=null && chosen.Snapshot!=null) next=chosen.Snapshot;
            }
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
            UpdateTrayTooltip();
            if (active && mailSelection!=null && (next==null || !next.Messages.Any(
                m=>m.Id==mailSelection.Id && m.ThreadId==mailSelection.ThreadId)))
                ClearThread();
            if (active && (reload || threadFailed) && mailSelection!=null) ShowThread(mailSelection);
            else if (dragging || editing || mailComposing) pendingLayout=true;
            else Render(false);
            if (count>0 && tray!=null)
                tray.ShowBalloonTip(3500,team?"Agent Mail · 团队":"Agent Mail","收到 "+count+" 封新邮件",System.Windows.Forms.ToolTipIcon.Info);
        }

        void SelectMailbox(bool team)
        {
            if (team==teamSelected || !(team?teamEnabled:localEnabled)) return;
            CloseCompose(false);
            ClearThread();
            teamSelected=team;
            mailView=MailView.All;
            mailOffset=0;
            mailLimit=MailPage;
            Render(false);
        }

        void SelectTeamMailbox(string storeId)
        {
            if (String.IsNullOrEmpty(storeId) || storeId==selectedTeamStoreId) return;
            CloseCompose(false);
            ClearThread();
            selectedTeamStoreId=storeId;
            var box=SelectedTeamMailbox;
            if (box!=null && box.Snapshot!=null) teamMail=box.Snapshot;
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
            CloseCompose(false);
            ClearThread();
            bool animate=!expanded;
            if (!showMail)
            {
                int localUnread=mail==null ? 0 : mail.Unread.Count;
                int teamUnread=TeamTotalUnread;
                if (teamEnabled && (teamMail!=null || teamMailboxes.Count>0) && (mail==null || (localUnread==0 && teamUnread>0)))
                    teamSelected=true;
                else if (localEnabled && mail!=null && ((teamMail==null && teamMailboxes.Count==0) || (teamUnread==0 && localUnread>0)))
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
            CloseCompose(false);
            ClearThread();
            showMail=false;
            message="";
        }

        void BackToMail()
        {
            CloseCompose(false);
            ClearThread();
            Render(false);
            if (scroll!=null) scroll.ScrollToVerticalOffset(mailOffset);
        }

        async void ShowThread(MailItem item)
        {
            bool team=teamSelected;
            if (!showMail || closed || CurrentMail==null || item==null ||
                (team?teamStore==null:mailStore==null)) return;
            CloseCompose(false);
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

        void BeginCompose()
        {
            EnsureDraftStore();
            composeIsTeam=teamSelected;
            composeStoreId=CurrentStoreId();
            composeIdentity=CurrentIdentity();
            composeAlias=CurrentAlias();
            composeObserve=CurrentObserve();
            composeThreadKey="new";
            composeReplyTo="";
            var saved=mailDrafts.Get(composeStoreId,composeIdentity,composeThreadKey);
            if (saved!=null)
            {
                composeTo=saved.To ?? "";
                composeSubject=saved.Subject ?? "";
                composeBody=saved.Body ?? "";
                composeKind=String.IsNullOrEmpty(saved.Kind) ? "note" : saved.Kind;
                composeExpectsReply=saved.ExpectsReply;
            }
            else
            {
                composeTo="";
                composeSubject="";
                composeBody="";
                composeKind="note";
                composeExpectsReply=false;
            }
            mailComposing=true;
            editing=true;
            Render(false);
        }

        void BeginReply(MailItem target)
        {
            if (target==null) return;
            EnsureDraftStore();
            composeIsTeam=teamSelected;
            composeStoreId=String.IsNullOrEmpty(target.StoreId) ? CurrentStoreId() : target.StoreId;
            composeIdentity=CurrentIdentity();
            composeAlias=String.IsNullOrEmpty(target.Alias) ? CurrentAlias() : target.Alias;
            composeObserve=CurrentObserve();
            composeThreadKey=String.IsNullOrEmpty(target.ThreadId) ? target.Id : target.ThreadId;
            composeReplyTo=target.Id ?? "";
            string defaultTo=target.Incoming ? (target.From ?? "") : (target.To ?? "");
            string rawSubj=target.Subject ?? "";
            string defaultSubj=rawSubj.StartsWith("Re:",StringComparison.OrdinalIgnoreCase) ? rawSubj : "Re: "+rawSubj;
            var saved=mailDrafts.Get(composeStoreId,composeIdentity,composeThreadKey);
            if (saved!=null)
            {
                composeTo=String.IsNullOrEmpty(saved.To) ? defaultTo : saved.To;
                composeSubject=String.IsNullOrEmpty(saved.Subject) ? defaultSubj : saved.Subject;
                composeBody=saved.Body ?? "";
                composeKind=String.IsNullOrEmpty(saved.Kind) ? "note" : saved.Kind;
                composeExpectsReply=saved.ExpectsReply;
            }
            else
            {
                composeTo=defaultTo;
                composeSubject=defaultSubj;
                composeBody="";
                composeKind="note";
                composeExpectsReply=false;
            }
            mailComposing=true;
            editing=true;
            Render(false);
        }

        void SaveCurrentDraft()
        {
            if (!mailComposing) return;
            EnsureDraftStore();
            mailDrafts.Set(new MailDraft {
                StoreId=composeStoreId,
                Identity=composeIdentity,
                ThreadKey=composeThreadKey,
                ReplyTo=composeReplyTo,
                To=composeTo,
                Subject=composeSubject,
                Body=composeBody,
                Kind=composeKind,
                ExpectsReply=composeExpectsReply
            });
        }

        void CloseCompose(bool discard)
        {
            if (!mailComposing) return;
            EnsureDraftStore();
            if (discard)
                mailDrafts.Remove(composeStoreId,composeIdentity,composeThreadKey);
            else
                SaveCurrentDraft();
            mailComposing=false;
            editing=false;
        }

        static List<string> ParseRecipients(string raw)
        {
            var list=new List<string>();
            if (String.IsNullOrWhiteSpace(raw)) return list;
            foreach (var part in raw.Split(new[] {',',';','\n','\r'},StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed=part.Trim();
                if (trimmed.Length>0 && !list.Contains(trimmed)) list.Add(trimmed);
            }
            return list;
        }

        async void SendMailAsync()
        {
            if (mailSending || closed || !mailComposing) return;
            // Second hard guard: observe/read-only mailboxes MUST NEVER send.
            if (composeObserve)
            {
                Notice("观察模式只读，禁止发信");
                return;
            }
            if (composeIsTeam && (String.IsNullOrEmpty(composeIdentity) ||
                (String.IsNullOrEmpty(composeAlias) && String.IsNullOrEmpty(composeStoreId))))
            {
                Notice("缺少团队邮箱发信身份配置，禁止发信");
                return;
            }
            var recipients=ParseRecipients(composeTo);
            if (recipients.Count==0)
            {
                Notice("请填写收件人");
                return;
            }
            if (String.IsNullOrWhiteSpace(composeSubject) && String.IsNullOrWhiteSpace(composeBody))
            {
                Notice("请填写主题或正文");
                return;
            }

            SaveCurrentDraft();
            mailSending=true;
            Render(false);

            string sentStoreId=composeStoreId;
            string sentIdentity=composeIdentity;
            string sentThreadKey=composeThreadKey;
            bool sentIsTeam=composeIsTeam;
            string errorText=null;

            try
            {
                var serializer=new JavaScriptSerializer { RecursionLimit=8 };
                string url;
                string payloadJson;
                if (sentIsTeam)
                {
                    url=MailWeb+"api/mailboxes";
                    var bodyObj=new Dictionary<string,object> {
                        {"action","send"},
                        {"mailbox",String.IsNullOrEmpty(composeAlias) ? composeStoreId : composeAlias},
                        {"identity",composeIdentity},
                        {"to",recipients},
                        {"subject",composeSubject ?? ""},
                        {"body",composeBody ?? ""},
                        {"type",String.IsNullOrEmpty(composeKind) ? "note" : composeKind},
                        {"expects_reply",composeExpectsReply}
                    };
                    if (!String.IsNullOrEmpty(composeReplyTo))
                        bodyObj["reply_to"]=composeReplyTo;
                    payloadJson=serializer.Serialize(bodyObj);
                }
                else
                {
                    url=MailWeb+"api/messages";
                    var bodyObj=new Dictionary<string,object> {
                        {"from","human"},
                        {"to",recipients},
                        {"subject",composeSubject ?? ""},
                        {"body",composeBody ?? ""},
                        {"type",String.IsNullOrEmpty(composeKind) ? "note" : composeKind},
                        {"expects_reply",composeExpectsReply}
                    };
                    if (!String.IsNullOrEmpty(composeReplyTo))
                        bodyObj["reply_to"]=composeReplyTo;
                    payloadJson=serializer.Serialize(bodyObj);
                }

                using (var http=new HttpClient(new HttpClientHandler {
                    AllowAutoRedirect=false, UseProxy=false, UseCookies=false }) {
                    Timeout=TimeSpan.FromSeconds(15), MaxResponseContentBufferSize=256*1024 })
                {
                    var req=new HttpRequestMessage(HttpMethod.Post,url);
                    if (sentIsTeam) req.Headers.Add("X-Amail","mailboxes");
                    req.Content=new StringContent(payloadJson,Encoding.UTF8,"application/json");
                    var resp=await http.SendAsync(req);
                    string respText=await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode)
                    {
                        errorText=ExtractErrorMessage(serializer,respText) ?? ("HTTP "+(int)resp.StatusCode);
                    }
                    else
                    {
                        string apiErr=ExtractErrorMessage(serializer,respText);
                        if (!String.IsNullOrEmpty(apiErr)) errorText=apiErr;
                    }
                }
            }
            catch (Exception)
            {
                errorText="未能连接本机工作台";
            }
            finally
            {
                mailSending=false;
            }

            if (closed) return;
            if (errorText==null)
            {
                EnsureDraftStore();
                mailDrafts.Remove(sentStoreId,sentIdentity,sentThreadKey);
                mailComposing=false;
                editing=false;
                Notice("邮件已发送");
                if (sentIsTeam) RefreshTeam(true); else RefreshMail();
            }
            else
            {
                Notice("发送失败，草稿已保留："+errorText);
                Render(false);
            }
        }

        static string ExtractErrorMessage(JavaScriptSerializer serializer,string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            try
            {
                var map=serializer.DeserializeObject(raw) as Dictionary<string,object>;
                if (map==null) return null;
                object err;
                if (map.TryGetValue("error",out err) && err is string && !String.IsNullOrWhiteSpace((string)err))
                    return (string)err;
                object ok;
                if (map.TryGetValue("ok",out ok) && ok is bool && !(bool)ok)
                {
                    object msg;
                    if (map.TryGetValue("message",out msg) && msg is string && !String.IsNullOrWhiteSpace((string)msg))
                        return (string)msg;
                    return "服务端拒绝请求";
                }
            }
            catch (Exception) { }
            return null;
        }

        sealed class MailOverview
        {
            public string agent { get; set; }
            public string home { get; set; }
        }

        static string MatchTeamMailboxInWorkbench(string rawJson,string targetStoreId,string targetAlias,string targetIdentity)
        {
            var serializer=new JavaScriptSerializer { RecursionLimit=8, MaxJsonLength=256*1024 };
            object parsed=serializer.DeserializeObject(rawJson);
            object[] entries=null;
            var rootDict=parsed as Dictionary<string,object>;
            if (rootDict!=null)
            {
                object mbObj;
                if (rootDict.TryGetValue("mailboxes",out mbObj))
                    entries=mbObj as object[];
            }
            else
            {
                entries=parsed as object[];
            }
            if (entries==null) return null;

            foreach (var item in entries)
            {
                var box=item as Dictionary<string,object>;
                if (box==null) continue;
                string sid=DictString(box,"store_id");
                string al=DictString(box,"alias");
                bool boxMatch=(!String.IsNullOrEmpty(targetStoreId) && String.Equals(sid,targetStoreId,StringComparison.Ordinal)) ||
                              (!String.IsNullOrEmpty(targetAlias) && String.Equals(al,targetAlias,StringComparison.Ordinal));
                if (!boxMatch) continue;

                string me=DictString(box,"me");
                string ident=DictString(box,"identity");
                bool idMatch=String.Equals(me,targetIdentity,StringComparison.Ordinal) ||
                             String.Equals(ident,targetIdentity,StringComparison.Ordinal);
                if (!idMatch)
                {
                    object idListObj;
                    if ((box.TryGetValue("identities",out idListObj) || box.TryGetValue("senders",out idListObj)) &&
                        idListObj is object[])
                    {
                        foreach (var candidate in (object[])idListObj)
                        {
                            if (candidate is string && String.Equals((string)candidate,targetIdentity,StringComparison.Ordinal))
                            {
                                idMatch=true;
                                break;
                            }
                        }
                    }
                }
                if (idMatch)
                    return !String.IsNullOrEmpty(sid) ? sid : al;
            }
            return null;
        }

        static string DictString(Dictionary<string,object> map,string key)
        {
            object val;
            return map!=null && map.TryGetValue(key,out val) && val is string ? (string)val : "";
        }

        async void OpenMailWeb()
        {
            if (teamSelected)
            {
                string targetStoreId=CurrentStoreId();
                string targetAlias=CurrentAlias();
                string targetIdentity=CurrentIdentity();
                if ((String.IsNullOrEmpty(targetStoreId) && String.IsNullOrEmpty(targetAlias)) ||
                    String.IsNullOrEmpty(targetIdentity))
                {
                    Notice("未找到该团队邮箱的绑定身份，已阻止回退到本机邮箱");
                    return;
                }
                string matchedMailbox=null;
                try
                {
                    using (var http=new HttpClient(new HttpClientHandler {
                        AllowAutoRedirect=false,UseProxy=false,UseCookies=false }) {
                        Timeout=TimeSpan.FromSeconds(4),MaxResponseContentBufferSize=256*1024 })
                    {
                        var json=await http.GetStringAsync(MailWeb+"api/mailboxes");
                        matchedMailbox=MatchTeamMailboxInWorkbench(json,targetStoreId,targetAlias,targetIdentity);
                    }
                }
                catch (Exception)
                {
                    if (showMail && teamSelected) Notice("未能连接本机邮件工作台，请先启动 amail-web");
                    return;
                }
                if (closed || !showMail || !teamSelected) return;
                if (String.IsNullOrEmpty(matchedMailbox))
                {
                    Notice("工作台未挂载该团队邮箱或身份，已阻止回退到本机邮箱");
                    return;
                }
                string url=MailWeb+"?mailbox="+Uri.EscapeDataString(matchedMailbox)+
                           "&identity="+Uri.EscapeDataString(targetIdentity);
                if (mailSelection!=null && !String.IsNullOrEmpty(mailSelection.ThreadId))
                    url+="&thread="+Uri.EscapeDataString(mailSelection.ThreadId);
                try
                {
                    using (Process.Start(new ProcessStartInfo(url) { UseShellExecute=true })) { }
                    Collapse();
                }
                catch (Exception) { if (showMail && teamSelected) Notice("无法打开默认浏览器"); }
                return;
            }

            // Local/internal mailbox: check that the optional workbench is serving this same local mailbox.
            try
            {
                using (var http=new HttpClient(new HttpClientHandler {
                    AllowAutoRedirect=false,UseProxy=false,UseCookies=false }) {
                    Timeout=TimeSpan.FromSeconds(4),MaxResponseContentBufferSize=128*1024 })
                {
                    var json=await http.GetStringAsync(MailWeb+"api/overview?agent=human");
                    var data=new JavaScriptSerializer().Deserialize<MailOverview>(json);
                    if (data==null || data.agent!="human" || mailStore==null || !mailStore.MatchesHome(data.home))
                        throw new InvalidDataException();
                }
                if (closed || !showMail || teamSelected) return;
                string url=MailWeb;
                if (mailSelection!=null && !String.IsNullOrEmpty(mailSelection.ThreadId))
                    url+="?thread="+Uri.EscapeDataString(mailSelection.ThreadId);
                using (Process.Start(new ProcessStartInfo(url) { UseShellExecute=true })) { }
                Collapse();
            }
            catch (Exception) { if (showMail && !teamSelected) Notice("未能连接该邮箱的本机工作台"); }
        }

        async void OpenPolicyWeb()
        {
            if (closed) return;
            try
            {
                using (var http=new HttpClient(new HttpClientHandler {
                    AllowAutoRedirect=false,UseProxy=false,UseCookies=false }) {
                    Timeout=TimeSpan.FromSeconds(4),MaxResponseContentBufferSize=64*1024 })
                using (var resp=await http.GetAsync(MailWeb,HttpCompletionOption.ResponseHeadersRead))
                {
                    if (!resp.IsSuccessStatusCode) throw new InvalidDataException();
                }
            }
            catch (Exception)
            {
                Notice("未能连接本机邮件工作台，请先启动 amail-web");
                return;
            }
            if (closed) return;
            try
            {
                using (Process.Start(new ProcessStartInfo(MailWeb+"?open=policy") { UseShellExecute=true })) { }
                Collapse();
            }
            catch (Exception) { Notice("无法打开默认浏览器"); }
        }
    }
}
