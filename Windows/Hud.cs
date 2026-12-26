using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ClawdIsland
{
    public sealed class Snapshot
    {
        public List<Session> Sessions { get; set; }
        public List<Todo> Todos { get; set; }
        public List<InboxItem> Inbox { get; set; }

        public Snapshot()
        {
            Sessions = new List<Session>();
            Todos = new List<Todo>();
            Inbox = new List<InboxItem>();
        }
    }

    public sealed class Session
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Preview { get; set; }
        public bool SummarizedTitle { get; set; }
        public string Workspace { get; set; }
        public string WorkspacePath { get; set; }
        public string Source { get; set; }
        public string Status { get; set; }
        public bool Unread { get; set; }
        public bool IsCli { get; set; }
        internal string BackgroundJobId { get; set; }
        internal bool HasClaudeJob
        {
            get { return Source=="claude" && ConversationId.Length>0 && ClaudeResume.ValidJobId(BackgroundJobId); }
        }
        internal bool IsBackground { get { return HasClaudeJob || Status=="BG_WAIT"; } }
        internal bool CanRestoreInTerminal
        {
            get { return HasClientTerminal || (Source=="codex" && ConversationId.Length>0); }
        }
        internal bool HasClientTerminal
        {
            get { return IsCli && (Source=="codex" || Source=="antigravity") && ConversationId.Length>0; }
        }
        public double UpdatedAt { get; set; }
        public double StartedAt { get; set; }

        // Keep the full workspace for activation. The display label should not
        // be the generated URL slug of a projectless desktop thread.
        internal static string ProjectLabel(string workspace)
        {
            if (String.IsNullOrWhiteSpace(workspace) || workspace.Contains("://")) return "";
            var parts=(workspace ?? "").Trim().TrimEnd('\\','/').Split('\\','/');
            var label=parts[parts.Length-1].Trim();
            if (label=="-" || label=="." || label==".." ||
                Regex.IsMatch(label,@"^(?:https?[-_](?:github|gitlab|www)[-_]|[a-z]:$)",RegexOptions.IgnoreCase)) return "";
            return label;
        }

        // Never open a link or copy shell text supplied by a session payload.
        internal string ConversationId
        {
            get
            {
                var raw = Id ?? "";
                if ((Source == "codex" || Source == "claude" || Source == "antigravity") && raw.StartsWith(Source + ":", StringComparison.Ordinal))
                    raw = raw.Substring(Source.Length + 1);
                Guid id;
                return raw.Length == 36 && Guid.TryParseExact(raw, "D", out id) && id!=Guid.Empty ? id.ToString("D") : "";
            }
        }

        public string ResumeCommand
        {
            get
            {
                var id = ConversationId;
                if (id.Length == 0) return "";
                if (Source == "codex") return "codex resume " + id;
                if (HasClaudeJob) return "claude attach " + BackgroundJobId;
                if (Source == "claude") return "claude --resume " + id;
                return Source == "antigravity" ? "agy --conversation " + id : "";
            }
        }
    }

    public sealed class Todo : FeishuSource
    {
        public int Id { get; set; }
        public string Title { get; set; }
        public string Priority { get; set; }
        public string Due { get; set; }
        public string DueState { get; set; }
        public bool Done { get; set; }
        public bool Daily { get; set; }
    }

    public sealed class InboxItem : FeishuSource
    {
        public string Source { get; set; }
        public string Version { get; set; }
        public string Title { get; set; }
        public string Level { get; set; }
        public string Project { get; set; }
        public string Note { get; set; }
        public string Due { get; set; }
        public string Previous { get; set; }
    }

    // Suggestions and accepted tasks share only the optional navigation link.
    // Reviewing or fetching a preview still requires an InboxItem and its version.
    public abstract class FeishuSource
    {
        // Match the two canonical Feishu URLs emitted by inbox/desk.py. Check
        // the raw string, before any URI or shell normalization can occur.
        static readonly Regex SourceUrl = new Regex(
            @"\Ahttps://applink\.feishu\.cn/client/(?:chat/open\?openChatId=oc_[a-zA-Z0-9_-]+&position=[0-9]+|" +
            @"thread/open\?open_chat_id=(oc_[a-zA-Z0-9_-]+)&open_thread_id=(omt_[a-zA-Z0-9_-]+)" +
            @"&openchatid=\1&openthreadid=\2&thread_position=[0-9]+)\z", RegexOptions.CultureInvariant);
        string url = "";

        public string Url
        {
            get { return url; }
            set { url = value != null && value.Length <= 2048 && SourceUrl.IsMatch(value) ? value : ""; }
        }

        internal string OriginalTarget(bool web)
        {
            string link = Url;
            return web || link.Length == 0 ? link : "feishu:" + link.Substring("https:".Length);
        }

        internal bool OpenOriginal(bool web)
        {
            string target = OriginalTarget(web);
            if (target.Length == 0) return false;
            try
            {
                if (!web)
                    using (var key = Registry.ClassesRoot.OpenSubKey("feishu"))
                        if (key == null || key.GetValue("URL Protocol") == null) return false;
                using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Verb = "open" })) { }
                return true;
            }
            catch (Win32Exception) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
            catch (IOException) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public sealed class InboxOriginal
    {
        public string Text { get; set; }
        public string Origin { get; set; }
    }

    internal sealed class InboxConflictException : InvalidOperationException { }

    public sealed class Hud : IDisposable
    {
        readonly HttpClient client;
        readonly HttpClient originals;
        readonly Func<string, bool> open;
        readonly Func<string,string,bool,Task<string>> focusClaude;
        readonly Func<string> readKey;
        readonly Func<string,string,string,bool,Task<string>> focusClient;
        readonly Func<string,Task<string>> focusAntigravity;
        readonly Func<Dictionary<string,string>> backgroundJobs;
        Dictionary<string,string> jobs;
        DateTime nextScan;

        public Hud() : this(new HttpClientHandler {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false
        }, OpenCodex, ReadInboxKey, ClaudeTerminal.FocusAsync, ClaudeTerminal.BackgroundJobs, AgentTerminal.OpenAsync,
           AntigravityWindow.FocusAsync) { }

        internal Hud(HttpMessageHandler handler, Func<string, bool> openThread, Func<string> inboxKey = null,
                     Func<string,string,bool,Task<string>> claude = null,
                     Func<Dictionary<string,string>> listJobs = null,
                     Func<string,string,string,bool,Task<string>> terminal = null,
                     Func<string,Task<string>> antigravity = null)
        {
            open = openThread;
            focusClaude = claude;
            backgroundJobs = listJobs;
            focusClient = terminal;
            focusAntigravity = antigravity;
            readKey = inboxKey;
            client = new HttpClient(handler) {
                BaseAddress = new Uri("http://127.0.0.1:23338/api/"),
                Timeout = TimeSpan.FromSeconds(4),
                MaxResponseContentBufferSize = 2 * 1024 * 1024
            };
            // Original text can require a Feishu fetch. Keep the loopback
            // transport, but do not extend the four-second polling timeout.
            originals = new HttpClient(handler, false) {
                BaseAddress = client.BaseAddress,
                Timeout = TimeSpan.FromSeconds(18),
                MaxResponseContentBufferSize = 64 * 1024
            };
        }

        public void Dispose() { originals.Dispose(); client.Dispose(); }

        static string ReadInboxKey()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                       ".config", "clawd-studio", "inbox-read.key");
            if (new FileInfo(path).Length != 64) return "";
            return Encoding.ASCII.GetString(File.ReadAllBytes(path));
        }

        // Keep the wire format separate from the view model. An explicitly
        // empty requestPreview suppresses task, which may contain file paths.
        sealed class State
        {
            public SessionRow[] sessions { get; set; }
            public TodoRow[] todos { get; set; }
            public InboxRow[] inbox { get; set; }
        }

        sealed class SessionRow
        {
            public string id { get; set; }
            public string status { get; set; }
            public string source { get; set; }
            public string workspace { get; set; }
            public string workspacePath { get; set; }
            public string conversationTitle { get; set; }
            public bool? summarizedTitle { get; set; }
            public string task { get; set; }
            public string requestPreview { get; set; }
            public string lastEvent { get; set; }
            public bool unread { get; set; }
            public bool isCLI { get; set; }
            public double updatedAt { get; set; }
            public double statusSince { get; set; }

            // Also protect old HUDs whose last request was replaced by a task
            // completion event or whose default title was an attachment/URL.
            static readonly Regex Metadata = new Regex(
                @"</?(?:task-notification|task-id|tool-use-id|system-reminder|local-command-\w+|command-\w+|image|hook_event|" +
                @"send_user_message_question_reply|environment_context|instructions|teammate-message|user-prompt-submit-hook)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            static readonly Regex Link = new Regex(
                @"(?:https?|file|ftp|vscode|codex)://[^\s，。！？；（）<>]+|www\.[^\s，。！？；（）<>]+",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            static string Clean(string value)
            {
                var text = (value ?? "").Trim();
                if (text.StartsWith("# Files mentioned by the user:", StringComparison.Ordinal)
                    || text.StartsWith("# AGENTS.md instructions", StringComparison.Ordinal))
                {
                    var match = Regex.Match(text, @"## My request(?: for Codex)?:");
                    if (!match.Success) return "";
                    text = text.Substring(match.Index + match.Length);
                }
                var internalText = Metadata.Match(text);
                if (internalText.Success) text = text.Substring(0, internalText.Index);
                if (Link.IsMatch(text))
                    text = Link.Replace(text," ").Trim(' ', '\t', '\r', '\n', '[', ']', '(', ')', '<', '>', '，', '。', '…');
                text = Regex.Replace(text.Trim(), @"\s+", " ");
                if (Regex.IsMatch(text, @"^(?:[a-zA-Z]:[/\\]|[/\\]{2}|(?:~|\.{1,2})?/[^/\s]+/|https?[-_]github[-_]|# Environment|# AGENTS\.md)",RegexOptions.IgnoreCase))
                    return "";
                return text == "等待新任务" ? "" : text;
            }

            public Session ToSession()
            {
                var name = Clean(conversationTitle);
                var summarized = summarizedTitle == true && name.Length > 0;
                var preview = Clean(requestPreview ?? task);
                if (Regex.IsMatch(preview,@"^(?:继续[吧]?|可以[了]?|好的?|收到|加一下|推上去|ok(?:ay)?|continue|keep going)[！!。.]*$",RegexOptions.IgnoreCase))
                    preview="";
                if (name.Length == 0) name = preview;
                if (name.Length == 0)
                {
                    var project=Session.ProjectLabel(workspace ?? workspacePath);
                    var suffix=id.Substring(Math.Max(id.LastIndexOf(':')+1,id.Length-8));
                    name=(project.Length>0 ? project+" · " : "会话 ")+suffix;
                }
                var client = source ?? (id.StartsWith("codex:", StringComparison.Ordinal) ? "codex" :
                                        id.StartsWith("claude:", StringComparison.Ordinal) ? "claude" : "antigravity");
                return new Session {
                    Id = id, Title = name, Preview = preview == name ? "" : preview, SummarizedTitle = summarized,
                    Workspace = workspace ?? workspacePath ?? "", WorkspacePath = workspacePath ?? "",
                    Source = client,
                    Status = lastEvent == "PermissionRequest" ? "WAITING_FOR_APPROVAL" : status,
                    Unread = unread, IsCli = isCLI || client == "claude", UpdatedAt = updatedAt,
                    StartedAt = statusSince > 0 ? statusSince : updatedAt
                };
            }
        }

        sealed class TodoRow
        {
            public int id { get; set; }
            public string title { get; set; }
            public string priority { get; set; }
            public string due_time { get; set; }
            public string inbox_due { get; set; }
            public object inbox_url { get; set; }
            public string due_state { get; set; }
            public string status { get; set; }
            public int is_daily { get; set; }
        }

        sealed class InboxRow
        {
            public string source { get; set; }
            public string version { get; set; }
            public string title { get; set; }
            public string level { get; set; }
            public string project { get; set; }
            public string note { get; set; }
            public string due { get; set; }
            public string previous { get; set; }
            public object url { get; set; }
        }

        void LabelBackgroundSessions(List<Session> sessions)
        {
            if (backgroundJobs==null || !sessions.Exists(s=>s.Source=="claude")) return;
            if (DateTime.UtcNow>=nextScan)
            {
                try { jobs=backgroundJobs(); }
                catch (Exception) { jobs=null; } // Metadata must not take the HUD offline.
                nextScan=DateTime.UtcNow.AddSeconds(3);
            }
            if (jobs==null || jobs.Count==0) return;
            foreach (var session in sessions)
            {
                string job;
                if (session.Source=="claude" && jobs.TryGetValue(session.ConversationId,out job))
                    session.BackgroundJobId=job;
            }
        }

        public async Task<Snapshot> ReadAsync()
        {
            var text = await client.GetStringAsync("state").ConfigureAwait(false);
            var state = new JavaScriptSerializer().Deserialize<State>(text);
            if (state == null || state.sessions == null || state.todos == null)
                throw new InvalidDataException("面板数据不完整");
            var snapshot = new Snapshot();
            foreach (var row in state.sessions)
                if (row != null && !String.IsNullOrEmpty(row.id) && !String.IsNullOrEmpty(row.status))
                    snapshot.Sessions.Add(row.ToSession());
            LabelBackgroundSessions(snapshot.Sessions);
            foreach (var row in state.todos)
                if (row != null && row.id > 0)
                    snapshot.Todos.Add(new Todo {
                        Id = row.id, Title = row.title ?? "", Priority = row.priority ?? "P1",
                        Due = String.IsNullOrWhiteSpace(row.inbox_due) ? row.due_time ?? "" : row.inbox_due,
                        DueState = row.due_state ?? "", Url = row.inbox_url as string,
                        Done = row.status == "done", Daily = row.is_daily != 0
                    });
            // Older HUDs have no inbox. Never offer a mutation without both
            // identifiers for the exact suggestion the user has reviewed.
            if (state.inbox != null)
                foreach (var row in state.inbox)
                    if (row != null && !String.IsNullOrWhiteSpace(row.title) &&
                        !String.IsNullOrWhiteSpace(row.source) && !String.IsNullOrWhiteSpace(row.version))
                        snapshot.Inbox.Add(new InboxItem {
                            Source = row.source, Version = row.version, Title = row.title,
                            Level = row.level ?? "P1", Project = row.project ?? "", Note = row.note ?? "",
                            Due = row.due ?? "", Previous = row.previous ?? "", Url = row.url as string
                        });
            return snapshot;
        }

        sealed class Reply
        {
            public bool ok { get; set; }
            public object text { get; set; }
            public object origin { get; set; }
        }

        async Task<Reply> PostAsync(string path, object body)
        {
            var json = new JavaScriptSerializer();
            using (var request = new HttpRequestMessage(HttpMethod.Post, path))
            {
                request.Content = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json");
                var sender = client;
                if (path == "inbox/original")
                {
                    // Read on demand so a rotated key takes effect immediately.
                    // Never put the key in a URL, default headers or errors.
                    string key = readKey == null ? "" : readKey();
                    if (key == null || !Regex.IsMatch(key, @"\A[0-9a-f]{64}\z"))
                        throw new InvalidDataException("原文读取密钥无效");
                    request.Headers.Add("X-Clawd-Inbox-Key", key);
                    sender = originals;
                }
                using (var response = await sender.SendAsync(request).ConfigureAwait(false))
                {
                    if (response.StatusCode == System.Net.HttpStatusCode.Conflict &&
                        path.StartsWith("inbox/", StringComparison.Ordinal)) throw new InboxConflictException();
                    response.EnsureSuccessStatusCode();
                    var reply = json.Deserialize<Reply>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    if (reply == null || !reply.ok) throw new InvalidDataException("面板未确认本次操作");
                    return reply;
                }
            }
        }

        static object InboxReference(InboxItem item)
        {
            if (item == null || String.IsNullOrWhiteSpace(item.Source) || String.IsNullOrWhiteSpace(item.Version))
                throw new ArgumentException("待确认事项标识不完整");
            return new { source = item.Source, version = item.Version };
        }

        public Task ReviewAsync(InboxItem item, bool accept)
        {
            return PostAsync(accept ? "inbox/accept" : "inbox/ignore", InboxReference(item));
        }

        public async Task<InboxOriginal> OriginalAsync(InboxItem item)
        {
            var reply = await PostAsync("inbox/original", InboxReference(item)).ConfigureAwait(false);
            string text = reply.text as string;
            if (String.IsNullOrWhiteSpace(text) || !(reply.origin is string))
                throw new InvalidDataException("原文数据不完整");
            return new InboxOriginal { Text = text, Origin = (string)reply.origin };
        }

        public Task AddAsync(string title, string priority, bool daily)
        {
            if (String.IsNullOrWhiteSpace(title)) throw new ArgumentException("请填写待办内容");
            return PostAsync("todo/add", new { title = title.Trim(), prio = priority, is_daily = daily });
        }

        public Task ToggleAsync(int id) { return PostAsync("todo/toggle", new { id }); }
        public Task DeleteAsync(int id) { return PostAsync("todo/delete", new { id }); }
        public Task PomoAsync(int id) { return PostAsync("todo/pomo", new { id }); }
        public Task MarkReadAsync(string id) { return PostAsync("session/focus", new { id, workspace = "" }); }

        static bool OpenCodex(string link)
        {
            try
            {
                using (var key = Registry.ClassesRoot.OpenSubKey("codex"))
                    if (key == null || key.GetValue("URL Protocol") == null) return false;
                using (Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })) { }
                return true;
            }
            catch (Win32Exception) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public async Task<string> FocusAsync(Session session, bool resume = false)
        {
            var id = session.ConversationId;
            if (session.Source == "claude" && focusClaude != null && id.Length > 0)
            {
                var status = await focusClaude(id, session.WorkspacePath, resume).ConfigureAwait(false);
                if (status == "" && session.Unread) await MarkReadAsync(session.Id).ConfigureAwait(false);
                return status;
            }
            if ((session.HasClientTerminal || (resume && session.CanRestoreInTerminal)) && focusClient!=null)
            {
                var status=await focusClient(session.Source,id,session.WorkspacePath,resume).ConfigureAwait(false);
                if (status!=null)
                {
                    if (status=="" && session.Unread) await MarkReadAsync(session.Id).ConfigureAwait(false);
                    return status;
                }
                if (session.Source!="codex" || !open("codex://threads/"+id))
                    return "无法打开原会话，请右键复制恢复命令";
                if (session.Unread) await MarkReadAsync(session.Id).ConfigureAwait(false);
                return "";
            }
            if (session.IsCli || session.Source == "claude")
                return session.ResumeCommand.Length > 0 ? "命令行会话，请右键复制恢复命令" : "请切换到原终端";
            if (session.Source == "codex" && id.Length > 0 && open("codex://threads/" + id))
            {
                // A non-empty workspace would invoke the HUD's window search
                // and could steal focus back from the requested conversation.
                if (session.Unread) await MarkReadAsync(session.Id).ConfigureAwait(false);
                return "";
            }
            if (session.Source == "antigravity" && focusAntigravity != null && id.Length > 0)
            {
                var status = await focusAntigravity(id).ConfigureAwait(false);
                if (status == "" && session.Unread) await MarkReadAsync(session.Id).ConfigureAwait(false);
                return status;
            }
            if (String.IsNullOrWhiteSpace(session.Workspace) || session.Workspace == "-")
                return "未找到可切换的项目窗口";
            await PostAsync("session/focus", new { id = session.Id, workspace = session.Workspace }).ConfigureAwait(false);
            return "";
        }
    }
}
